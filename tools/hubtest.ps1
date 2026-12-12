param([string]$Msix, [string]$Folder = 'C:\Dev\installed\GameHubTest', [switch]$Remove)
# A throwaway side-by-side copy for UI checks: own identity, no Game Bar entry. Never touches the installed widget.
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
# Only ever the test copy: matched on its fixed folder, never on what Windows reports (that can be empty)
Get-Process SteamGridDB.Xbox, GameHubHelper -ErrorAction SilentlyContinue | Where-Object { $_.Path -like 'C:\Dev\installed\GameHubTest\*' } | Stop-Process -Force
if ($Remove -or (Get-AppxPackage GameHub.Test)) { Get-AppxPackage GameHub.Test | Remove-AppxPackage }
if ($Remove) { Get-AppxPackage GameHub.Test | Remove-AppxPackage; Remove-Item $Folder -Recurse -Force -ErrorAction SilentlyContinue; 'removed'; return }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$target = Join-Path $Folder (Get-Date -Format 'HHmmss')
[IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $Msix).Path, $target)
foreach ($f in 'AppxSignature.p7x', 'AppxBlockMap.xml', '[Content_Types].xml') { Remove-Item -LiteralPath (Join-Path $target $f) -Force -ErrorAction SilentlyContinue }
$m = Join-Path $target 'AppxManifest.xml'
$x = [IO.File]::ReadAllText($m)
$x = $x.Replace('Name="SteamGridDBforXbox.Community"', 'Name="GameHub.Test"').Replace('Game Hub<', 'Game Hub Test<').Replace('DisplayName="Game Hub"', 'DisplayName="Game Hub Test"')
$x = [regex]::Replace($x, '(?s)<uap3:Extension Category="windows.appExtension">.*?</uap3:Extension>', '')
[IO.File]::WriteAllText($m, $x)
Add-AppxPackage -Register $m -ForceUpdateFromAnyVersion
Get-ChildItem $Folder -Directory | Where-Object FullName -ne $target | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
$p = Get-AppxPackage GameHub.Test; "RESULT: ok $($p.Version) $($p.PackageFamilyName)"
