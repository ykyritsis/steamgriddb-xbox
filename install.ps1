<#
.SYNOPSIS
    Installs or updates Xbox Library Manager.

.DESCRIPTION
    Run it from an unzipped release (double-click Install.cmd), or use the one-line install from the README.

    It only installs packages signed with this project's certificate. If you built your own fork, use -OwnBuild.

    It picks the package for this PC's CPU, downloading the latest release when it is not next to the script,
    trusts the package's signing certificate (one administrator prompt, only the first time), installs any
    runtime packages that are missing, installs or updates the widget, removes the older separate widgets it
    replaces, and opens the file system permission page.
#>
param([switch]$OwnBuild)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repo = 'ykyritsis/steamgriddb-xbox'
$packageName = 'SteamGridDBforXbox.Community'   # the same since its first version, so an older one is always replaced

# Every release is signed with this certificate. Anything else is not from this project, wherever it was downloaded
$signer = 'BFF084C2DE8DB1D0954F498926B9A8F95F39B3A8'

# Widgets that are tabs of this one now
$replacedPackages = 'OptiHelper.Widget', 'OptiHelper.TaskManager'

function Write-Step($message) { Write-Host "`n> $message" -ForegroundColor Cyan }

function Get-Architecture {
    # PROCESSOR_ARCHITEW6432 is set when 32-bit PowerShell runs on 64-bit Windows
    $arch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }

    switch ($arch) {
        'AMD64' { 'x64' }
        'ARM64' { 'ARM64' }
        default { throw "This PC's processor ($arch) is not supported. Builds are available for x64 and ARM64." }
    }
}

function Get-PackageFolder($arch) {
    # Installing from an unzipped release: the package is next to this script
    if ($PSScriptRoot -and (Get-ChildItem -Path $PSScriptRoot -Filter '*.msix' -ErrorAction SilentlyContinue)) {
        return $PSScriptRoot
    }

    Write-Step "Downloading the latest release for $arch"

    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/latest" -Headers @{ 'User-Agent' = 'SteamGridDB-Xbox-Installer' }
    $asset = $release.assets | Where-Object { $_.name -like "*_$arch.zip" } | Select-Object -First 1

    if (-not $asset) {
        throw "The latest release ($($release.tag_name)) has no $arch package."
    }

    $work = Join-Path ([IO.Path]::GetTempPath()) "SteamGridDB.Xbox.Community-$([Guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $work | Out-Null
    $zip = Join-Path $work $asset.name

    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -UseBasicParsing -Headers @{ 'User-Agent' = 'SteamGridDB-Xbox-Installer' }
    # GitHub keeps the checksum of what was published: a download that broke off or was changed on the way differs
    if ("sha256:$((Get-FileHash $zip -Algorithm SHA256).Hash)" -ne $asset.digest) {
        throw 'The download is not the file that was published, so nothing was installed. Please try again.'
    }

    Expand-Archive -Path $zip -DestinationPath $work -Force

    Write-Host "  $($release.tag_name) downloaded and checked"

    return $work
}

function Assert-Signer($msixPath, $certificatePath) {
    if ($OwnBuild) { return }

    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $certificatePath
    $signature = Get-AuthenticodeSignature $msixPath

    if ($certificate.Thumbprint -ne $signer -or $signature.SignerCertificate.Thumbprint -ne $signer) {
        throw 'This package is not signed by this project, so nothing was installed. Get it from the releases page on GitHub. (Your own build? Use -OwnBuild.)'
    }

    Write-Host "  Signed by this project"
}

function Install-Certificate($certificatePath) {
    $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $certificatePath
    $trusted = Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $certificate.Thumbprint

    if ($trusted) {
        Write-Host '  Certificate already trusted'
        return
    }

    Write-Host '  Windows will ask for administrator permission to trust the package certificate (one time only)' -ForegroundColor Yellow

    # A visible administrator window that runs one command (execution policy does not apply to -Command)
    $command = "Import-Certificate -FilePath '$($certificatePath.Replace("'", "''"))' -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null"
    $process = Start-Process powershell -Verb RunAs -Wait -PassThru -ArgumentList '-NoProfile', '-Command', $command

    if ($process.ExitCode -ne 0 -or -not (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $certificate.Thumbprint)) {
        throw 'The certificate was not trusted, so Windows will not install the package. Run the installer again and accept the administrator prompt.'
    }

    Write-Host '  Certificate trusted'
}

function Select-Extras {
    # Tabs of the widget that not everybody needs. Whoever had them as separate widgets keeps them
    $extras = @(
        @{ Tab = 'opti'; Package = 'OptiHelper.Widget'; Question = 'OptiHelper: better performance and picture in games, with OptiScaler' }
        @{ Tab = 'tasks'; Package = 'OptiHelper.TaskManager'; Question = 'Task Manager: CPU, GPU and memory use, and ending tasks' }
    )

    Write-Step 'Optional extras (Enter = no, you can change this later in Settings)'

    $chosen = foreach ($extra in $extras) {
        if (Get-AppxPackage -Name $extra.Package) { $extra.Tab; continue }

        # Without somebody to ask, it stays off
        $answer = try { Read-Host "  $($extra.Question)? (y/n)" } catch { '' }
        if ($answer -match '^\s*y') { $extra.Tab }
    }

    return $chosen -join ','
}

function Install-Dependencies($folder) {
    # Runtime packages (VCLibs, .NET Native) that the widget needs. Skip any already installed at the same or a
    # newer version: reinstalling one that Game Bar or the Xbox app has open fails.
    foreach ($dependency in Get-ChildItem -Path $folder -Recurse -Filter '*.appx') {
        $manifest = Get-AppxPackageManifestFromFile $dependency.FullName

        if (-not $manifest) { continue }

        $installed = Get-AppxPackage -Name $manifest.Name | Where-Object { $_.Architecture -eq $manifest.Architecture -and [version]$_.Version -ge [version]$manifest.Version }

        if ($installed) { continue }

        Write-Host "  Installing $($manifest.Name) $($manifest.Version)"
        Add-AppxPackage -Path $dependency.FullName
    }
}

function Get-AppxPackageManifestFromFile($path) {
    # Read Name/Version/Architecture from the package's AppxManifest.xml without installing it
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($path)

    try {
        $entry = $archive.Entries | Where-Object FullName -eq 'AppxManifest.xml' | Select-Object -First 1

        if (-not $entry) { return $null }

        $reader = New-Object IO.StreamReader $entry.Open()
        [xml]$xml = $reader.ReadToEnd()
        $reader.Dispose()

        $architecture = $xml.Package.Identity.ProcessorArchitecture
        if (-not $architecture) { $architecture = 'Neutral' }

        return [pscustomobject]@{
            Name         = $xml.Package.Identity.Name
            Version      = $xml.Package.Identity.Version
            Architecture = $architecture
        }
    }
    finally {
        $archive.Dispose()
    }
}

function Remove-ReplacedWidgets($installed) {
    foreach ($old in $replacedPackages | ForEach-Object { Get-AppxPackage -Name $_ }) {
        Write-Step "Removing the old $($old.Name -replace '^.*\.Widget$', 'OptiHelper' -replace '^.*\.TaskManager$', 'Task Manager') widget"

        try {
            # First take over what OptiHelper knows about the games it changed, so they can still be restored
            $from = "$env:LOCALAPPDATA\Packages\$($old.PackageFamilyName)\LocalState\Companion"
            $to = "$env:LOCALAPPDATA\Packages\$($installed.PackageFamilyName)\LocalState\Companion"

            if ((Test-Path "$from\optiscaler") -and -not (Test-Path "$to\optiscaler")) {
                New-Item -ItemType Directory -Force $to | Out-Null
                Copy-Item "$from\optiscaler" $to -Recurse

                if ((Test-Path "$from\settings.json") -and -not (Test-Path "$to\settings.json")) {
                    Copy-Item "$from\settings.json" $to
                }

                Write-Host '  Kept its games and settings'
            }

            Remove-AppxPackage -Package $old.PackageFullName
            Write-Host '  Removed'
        }
        catch {
            Write-Host "  Could not remove it: $($_.Exception.Message). You can uninstall it in Settings > Apps." -ForegroundColor Yellow
        }
    }
}

function Restart-GameBar {
    # Game Bar reads a widget's name once, when it starts. It starts again by itself the next time it is opened.
    Get-Process GameBar, XboxGameBarWidgets, GameBarFTServer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

try {
    Write-Host 'Xbox Library Manager installer' -ForegroundColor Green

    $arch = Get-Architecture
    $folder = Get-PackageFolder $arch

    $msix = Get-ChildItem -Path $folder -Recurse -Filter '*.msix' | Select-Object -First 1
    $certificate = Get-ChildItem -Path $folder -Recurse -Filter '*.cer' | Select-Object -First 1

    if (-not $msix -or -not $certificate) {
        throw "Could not find the package (.msix) and certificate (.cer) in $folder."
    }

    Write-Step 'Checking the signing certificate'
    Assert-Signer $msix.FullName $certificate.FullName
    Install-Certificate $certificate.FullName

    $existing = Get-AppxPackage -Name $packageName
    if (-not $existing) { $extras = Select-Extras }

    Write-Step 'Installing required Windows runtime packages'
    Install-Dependencies $folder

    Write-Step $(if ($existing) { "Updating from version $($existing.Version)" } else { 'Installing the widget' })

    # Closes the widget if it is open, so an update does not fail
    Add-AppxPackage -Path $msix.FullName -ForceApplicationShutdown

    $installed = Get-AppxPackage -Name $packageName
    Write-Host "  Installed version $($installed.Version)" -ForegroundColor Green

    if (-not $existing) {
        # The widget reads this the first time it opens
        $state = "$env:LOCALAPPDATA\Packages\$($installed.PackageFamilyName)\LocalState"
        New-Item -ItemType Directory -Force $state | Out-Null
        [IO.File]::WriteAllText("$state\extras.txt", $extras)
    }

    Remove-ReplacedWidgets $installed
    Restart-GameBar

    if (-not $existing) {
        Write-Step 'One more step: allow file system access'
        Write-Host '  Opening Settings. Turn on "Xbox Library Manager" so it can read the Xbox app''s artwork.'
        Start-Process 'ms-settings:privacy-broadfilesystemaccess'
    }

    Write-Host "`nDone! Open Game Bar (Win+G), find 'Xbox Library Manager' in the widget menu. It shows you the rest." -ForegroundColor Green
    Write-Host 'To remove it again, with everything it changed: Uninstall.cmd, in the same zip.'
}
catch {
    Write-Host "`nInstallation failed: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "If this keeps happening, please open an issue at https://github.com/$repo/issues"
}

# Keep the window open when started by double-clicking Install.cmd
if ($Host.Name -eq 'ConsoleHost' -and $env:SGDB_INSTALLER_PAUSE -eq '1') {
    Read-Host "`nPress Enter to close"
}
