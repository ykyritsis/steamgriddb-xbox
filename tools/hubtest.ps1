param([string]$Msix, [string]$Folder = 'C:\Dev\installed\LibraryManagerTest', [switch]$Remove, [switch]$Keep, [string]$Version)
# A throwaway side-by-side copy for UI checks: own identity, no Game Bar entry. Never touches the installed widget.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
# Only ever the test copy: matched on its fixed folder, never on what Windows reports (that can be empty)
Get-Process SteamGridDB.Xbox, LibraryManagerHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -like 'C:\Dev\installed\LibraryManagerTest\*' } | Stop-Process -Force
if ($Remove -or -not $Keep -and (Get-AppxPackage LibraryManager.Test)) { Get-AppxPackage LibraryManager.Test | Remove-AppxPackage }
if ($Remove) { Get-AppxPackage LibraryManager.Test | Remove-AppxPackage; Remove-Item $Folder -Recurse -Force -ErrorAction SilentlyContinue; 'removed'; return }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$target = Join-Path $Folder (Get-Date -Format 'HHmmss')
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $Msix).Path, $target)
foreach ($f in 'AppxSignature.p7x', 'AppxBlockMap.xml', '[Content_Types].xml') { Remove-Item -LiteralPath (Join-Path $target $f) -Force -ErrorAction SilentlyContinue }
$m = Join-Path $target 'AppxManifest.xml'
$x = [IO.File]::ReadAllText($m)
$x = $x.Replace('Name="SteamGridDBforXbox.Community"', 'Name="LibraryManager.Test"').Replace('Xbox Library Manager<', 'Xbox Library Manager Test<').Replace('DisplayName="Xbox Library Manager"', 'DisplayName="Xbox Library Manager Test"')
$x = [regex]::Replace($x, '(?s)<uap3:Extension Category="windows.appExtension">.*?</uap3:Extension>', '')
if ($Version) { $x = [regex]::Replace($x, '(<Identity[^>]*?Version=")[^"]+', "`${1}$Version") }   # an old number makes the updater offer the live release
[IO.File]::WriteAllText($m, $x)
Add-AppxPackage -Register $m -ForceUpdateFromAnyVersion
Get-ChildItem $Folder -Directory | Where-Object FullName -ne $target | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
$p = Get-AppxPackage LibraryManager.Test; "RESULT: ok $($p.Version) $($p.PackageFamilyName)"
