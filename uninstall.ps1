<#
.SYNOPSIS
    Removes Xbox Library Manager and takes back what it changed.

.DESCRIPTION
    Run it from an unzipped release (double-click Uninstall.cmd). It puts back the covers, the launchers' files and the
    games with OptiScaler, removes the widget with its settings, and then asks whether its certificate can go too.
    Games that were added to the Xbox app stay there.
#>
param([switch]$Yes)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$packageName = 'SteamGridDBforXbox.Community'
$signer = 'BFF084C2DE8DB1D0954F498926B9A8F95F39B3A8'   # the certificate install.ps1 trusted

function Write-Step($message) { Write-Host "`n> $message" -ForegroundColor Cyan }
function Confirm-Step($question) { $Yes -or (Read-Host "$question (y/n)") -match '^\s*y' }

# The package takes its helper along when it goes, so a copy does this
function Undo-Changes($package) {
    $state = "$env:LOCALAPPDATA\Packages\$($package.PackageFamilyName)\LocalState"
    $copy = Join-Path ([IO.Path]::GetTempPath()) "XboxLibraryManager-$([Guid]::NewGuid().ToString('N'))"

    if (-not (Test-Path $state)) { return }

    try {
        Copy-Item (Join-Path $package.InstallLocation 'Helper') $copy -Recurse
        $process = Start-Process "$copy\LibraryManagerHelper.exe" -ArgumentList 'undo', '--state', "`"$state`"" -RedirectStandardOutput "$copy\result.txt" -PassThru -WindowStyle Hidden
        $null = $process.Handle   # keeps ExitCode readable

        if (-not $process.WaitForExit(180000)) { throw 'it took too long' }

        $result = "$(Get-Content "$copy\result.txt" -Raw)".Trim()

        if ($process.ExitCode -ne 0 -or $result -notlike 'ok;*') { throw "the helper stopped ($($process.ExitCode))" }

        $done = @{}
        foreach ($part in $result.Split(';')) { $name, $value = $part.Split('=', 2); $done[$name] = $value }

        Write-Host "  Original covers back: $($done.covers)"
        if ([int]$done.steam + [int]$done.ubisoft + [int]$done.ea -gt 0) { Write-Host "  The launchers' files are as they were" }
        if ([int]$done.optiscaler -gt 0) { Write-Host "  OptiScaler removed from games: $($done.optiscaler)" }

        $notes = @("$($done.notes)".Split('|') | Where-Object { $_ })
        foreach ($note in $notes) { Write-Host "  $note" -ForegroundColor Yellow }

        return $notes.Count -eq 0
    }
    catch {
        Write-Host "  Could not put everything back: $($_.Exception.Message)" -ForegroundColor Yellow
        return $false
    }
    finally {
        Remove-Item $copy -Recurse -Force -ErrorAction SilentlyContinue
    }
}

try {
    Write-Host 'Xbox Library Manager uninstaller' -ForegroundColor Green
    $package = Get-AppxPackage -Name $packageName

    if ($package) {
        Write-Host "`nThis gives your games their original covers back, undoes the widget's other changes and removes it with its settings."
        Write-Host 'The Xbox app and the widget close. Games you added to the Xbox app stay.'

        if (-not (Confirm-Step "`nGo on?")) { return }

        # Only the widget's own programs, or it would put covers back while they are taken out
        Get-Process | Where-Object { $_.Path -and $_.Path.StartsWith("$($package.InstallLocation)\", [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue

        Write-Step 'Putting everything back'
        $clean = Undo-Changes $package

        # Its notes of what it changed go with it, so this is the last chance
        if ($clean -eq $false -and -not (Confirm-Step "`nNot everything is back. Remove the widget anyway?")) { return }

        Write-Step 'Removing the widget'
        Remove-AppxPackage -Package $package.PackageFullName
        Write-Host '  Removed'
    }
    else {
        Write-Host "`nThe widget is not installed."
    }

    if ((Test-Path "Cert:\LocalMachine\TrustedPeople\$signer") -and (Confirm-Step "`nRemove its certificate from Windows too? This needs administrator permission.")) {
        $process = Start-Process powershell -Verb RunAs -Wait -PassThru -WindowStyle Hidden -ArgumentList '-NoProfile', '-Command', "Remove-Item Cert:\LocalMachine\TrustedPeople\$signer"
        Write-Host $(if (Test-Path "Cert:\LocalMachine\TrustedPeople\$signer") { '  It is still there' } else { '  Removed' })
    }

    $player = "$env:LOCALAPPDATA\XboxLibraryManager"
    if (Test-Path $player) { Write-Host "`nGames you stream from your PC start from $player. Remove them in the Xbox app first, then you can delete that folder." }

    Write-Host "`nDone." -ForegroundColor Green
}
catch {
    Write-Host "`nThat did not work: $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    # Keep the window open when started by double-clicking Uninstall.cmd
    if ($env:SGDB_INSTALLER_PAUSE -eq '1') { Read-Host "`nPress Enter to close" | Out-Null }
}
