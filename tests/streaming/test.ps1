# Runs the helper's streaming job against stand-ins for Moonlight and the PC, with everything going wrong that can go wrong.
# It opens windows and takes the focus, so it is meant for the build server:  test.ps1 -Work <folder with helper\ and fake\bin\>
param([Parameter(Mandatory)][string]$Work, [switch]$Setup, [switch]$Clean)
$ErrorActionPreference='Continue'
$Base=$Work; $F="$Base\fake\bin"; $W="$Base\fake\state"; $R="$Base\fake\root"
$K='HKCU:\Software\XlmStreamTest'
function Kill-Mine { Get-Process Moonlight,LibraryManagerHelper,StreamPlay -ea 0 | ? { $_.Path -like "$Base\*" } | Stop-Process -Force }
if($Clean){ Kill-Mine; Remove-Item $K -Recurse -ea 0; 'clean'; return }
Kill-Mine; Start-Sleep -Milliseconds 400
Remove-Item $W,$R -Recurse -Force -ea 0; Remove-Item $K -Recurse -ea 0
[void](New-Item -ItemType Directory -Force $W,$R,"$F\art")
Add-Type -AssemblyName System.Drawing
$games=@(@(101,'Alpha Run'),@(102,"Plants vs. Zombies$([char]0x2122): Replanted"),@(103,"Yoku's Island, Express"),@(104,"$([char]0x6771)$([char]0x4EAC)"),@(678579218,'Desktop'))
[IO.File]::WriteAllLines("$F\games.txt",($games | % { "$($_[0]);$($_[1])" })); Remove-Item "$F\current.txt","$F\calls.txt","$F\asleep","$F\blocked","$F\hanglist","$F\hang","$F\slow" -ea 0
foreach($g in $games){ $b=New-Object Drawing.Bitmap 600,900; $q=[Drawing.Graphics]::FromImage($b); $q.Clear([Drawing.Color]::FromArgb(255,(40+$g[0]%7*25),(60+$g[0]%5*30),110)); $q.DrawString($g[1],(New-Object Drawing.Font 'Segoe UI',48),[Drawing.Brushes]::White,(New-Object Drawing.RectangleF 40,350,520,400)); $b.Save("$F\art\$($g[0]).png"); $b.Dispose() }
# the same PC twice: a reinstall gave it a new identity
$i=0; foreach($id in 'AAAA1111-0000-4000-8000-000000000001','AAAA1111-0000-4000-8000-000000000002'){ $i++; $h="$K\hosts\$i"; [void](New-Item "$h\apps" -Force)
  Set-ItemProperty $h uuid $id; Set-ItemProperty $h hostname 'TestPC'; Set-ItemProperty $h localaddress '127.0.0.1'; Set-ItemProperty $h localport 48999 -Type DWord; Set-ItemProperty $h srvcert ('x'*40); Set-ItemProperty $h mac ('@ByteArray('+[char]2+[char]0+[char]0+[char]0x99+[char]0xE9+[char]1+')')
  $n=0; foreach($g in $games){ $n++; [void](New-Item "$h\apps\$n" -Force); Set-ItemProperty "$h\apps\$n" name $g[1]; Set-ItemProperty "$h\apps\$n" id $g[0] -Type DWord } }
Set-ItemProperty $K width 1920 -Type DWord; Set-ItemProperty $K height 1080 -Type DWord; Set-ItemProperty $K fps 116 -Type DWord; Set-ItemProperty $K bitrate 28000 -Type DWord; Set-ItemProperty $K hdr 'false'
[void](Start-Process "$F\Moonlight.exe" server -WindowStyle Hidden -PassThru)
if($Setup){ 'ready'; return }

$a="stream --dir `"$W`" --root `"$R`" --registry Software\XlmStreamTest --client `"$F\Moonlight.exe`""
$bad=0; $last=0
function Ping { [IO.File]::WriteAllText("$W\ping",'') }
function State { for($t=0;$t -lt 10;$t++){ try { return [IO.File]::ReadAllText("$W\state.json") | ConvertFrom-Json } catch { Start-Sleep -Milliseconds 40 } } }
function Send($cmd,$key='',$value=''){ $script:last=[Math]::Max([DateTime]::UtcNow.Ticks,$script:last+1); $id=$script:last; [IO.File]::WriteAllText("$W\r.tmp",(@{id=1;cmd=$cmd;key=$key;value=$value}|ConvertTo-Json),(New-Object Text.UTF8Encoding $false)); Move-Item "$W\r.tmp" "$W\req-$id.json" }
function Wait($what,$test,$sec=12){ $c=[Diagnostics.Stopwatch]::StartNew(); while($c.Elapsed.TotalSeconds -lt $sec){ Ping; $s=State; if($s -and (& $test $s)){ "ok    $what ($([math]::Round($c.Elapsed.TotalSeconds,1)) s)"; return }; Start-Sleep -Milliseconds 120 }; $script:bad++; "FAIL  $what : $($s|ConvertTo-Json -Compress -Depth 4)" }

function Current { [IO.File]::ReadAllText("$F\current.txt") }
function Check($what,$ok){ if($ok){ "ok    $what" } else { $script:bad++; "FAIL  $what" } }
function Lists { @(Get-CimInstance Win32_Process -Filter "Name='Moonlight.exe'" | ? { $_.CommandLine -match ' list ' -and $_.ExecutablePath -like "$Base\*" }).Count }
# closes the full-screen message at once, so it does not stay on this PC's screen
function Dismiss { for($i=0;$i -lt 150;$i++){ Ping; $p=Get-Process StreamPlay -ea 0 | ? { $_.Path -like "$Base\*" -and $_.MainWindowHandle -ne 0 }; if($p){ [void]$p.CloseMainWindow(); return }; Start-Sleep -Milliseconds 100 } }
function Note($l){ (Get-Content "$R\player.log" -Raw) -match $l }

# a list an earlier version left behind
[IO.File]::WriteAllText("$F\hanglist",''); $old=Start-Process "$F\Moonlight.exe" 'list AAAA1111-0000-4000-8000-000000000002 --csv' -WindowStyle Hidden -PassThru; Start-Sleep 1
Ping; $h=Start-Process "$Base\helper\LibraryManagerHelper.exe" $a -PassThru
Wait 'online' { param($s) $s.link -eq 'online' }
Check 'left-behind list ended' $old.HasExited
Wait 'saved games shown, nothing said about the update' { param($s) -not $s.listing -and @($s.games).Count -eq 5 -and (Lists) -eq 1 }
# a game the PC got new: Moonlight writes it down long before it has all pictures
$n="$K\hosts\2\apps\6"; [void](New-Item $n -Force); Set-ItemProperty $n name 'Brand New'; Set-ItemProperty $n id 106 -Type DWord
Wait 'new game shown while the list hangs' { param($s) @($s.games).Count -eq 6 -and (Lists) -eq 1 }
Remove-Item $n; Wait 'and a removed one goes' { param($s) @($s.games).Count -eq 5 -and (Lists) -eq 1 }
Send 'refresh'; Wait 'a pressed refresh is shown' { param($s) $s.listing }
Stop-Process -Id $h.Id -Force; Start-Sleep 1; Check 'list gone together with the helper' ((Lists) -eq 0)
# a press while the helper starts counts, one of an earlier session does not
Remove-Item "$F\hanglist"; Send 'set' 'fps' '30'; $old=(Get-ChildItem "$W\req-*.json")[0]; $old.LastWriteTimeUtc=[DateTime]::UtcNow.AddMinutes(-1); Send 'set' 'stats' 'on'
Ping; $h=Start-Process "$Base\helper\LibraryManagerHelper.exe" $a -PassThru
Wait 'press during the start counts' { param($s) $s.quality.stats -eq 'on' }
Check 'old press forgotten' ((State).quality.fps -ne 30)
Send 'set' 'stats' ''; Send 'refresh'; Wait 'reading' { param($s) $s.listing }
Wait 'games read' { param($s) @($s.games).Count -eq 5 -and -not $s.listing } 15

# today: video blocked, nothing open before
[IO.File]::WriteAllText("$F\blocked",'')
Send 'play' 'Desktop'; Dismiss
Wait 'says why' { param($s) -not $s.busy -and $s.note -like 'TestPC answers, but the picture*' } 20
Wait 'nothing left on the tab' { param($s) -not $s.running -and -not $s.stream }
Check 'PC closed it again' ((Current) -eq '0'); Check 'message named the cause' (Note 'picture does not get through')
# was open already: keep it, and let it be ended
Remove-Item "$F\blocked"; Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'disconnect'; Wait 'paused' { param($s) -not $s.stream -and $s.running.id -eq 101 -and -not $s.busy }
[IO.File]::WriteAllText("$F\blocked",''); Send 'play' 'Alpha Run'; Dismiss
Wait 'blocked on return: still on the tab' { param($s) $s.running.id -eq 101 -and -not $s.busy -and $s.note -like 'TestPC answers*' } 20
Check 'game left open on the PC' ((Current) -eq '101')
Send 'end'; Wait 'and can be ended' { param($s) -not $s.running -and -not $s.busy -and $s.note -eq 'Stream ended on TestPC' }; Check 'closed on the PC' ((Current) -eq '0')
# reconnect that fails
Remove-Item "$F\blocked"; Send 'play' 'Alpha Run'; Wait 'streams again' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
[IO.File]::WriteAllText("$F\blocked",''); Send 'again'; Dismiss
Wait 'failed reconnect: still on the tab' { param($s) $s.running.id -eq 101 -and -not $s.stream -and -not $s.busy -and $s.note -like 'TestPC answers*' } 20
Remove-Item "$F\blocked"; Send 'play' 'Alpha Run'; Wait 'comes back when the way is free' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'again'; Wait 'reconnecting' { param($s) $s.busy -eq 'reconnecting' }; Wait 'normal reconnect' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'end'; Wait 'ended' { param($s) -not $s.stream -and -not $s.running -and -not $s.busy } 20; Check 'PC free' ((Current) -eq '0')
# something this device knows nothing about
[IO.File]::WriteAllText("$F\current.txt",'103'); Send 'end'; Wait 'end without a card' { param($s) -not $s.busy -and $s.note -eq 'Stream ended on TestPC' -and (Current) -eq '0' }
# End stream, whatever is going on
function Streams { @(Get-CimInstance Win32_Process -Filter "Name='Moonlight.exe' or Name='StreamPlay.exe'" | ? { $_.ExecutablePath -like "$Base\*" -and $_.CommandLine -match ' stream | play ' }).Count }
function Over($what,$sec=30){ Wait $what { param($s) -not $s.stream -and -not $s.running -and -not $s.busy -and $s.note -eq 'Stream ended on TestPC' -and (Current) -eq '0' -and (Streams) -eq 0 } $sec; Start-Sleep 4; Check "  and stays ended" ((Current) -eq '0' -and (Streams) -eq 0) }
[IO.File]::WriteAllText("$F\hang",''); Send 'play' 'Alpha Run'; Wait 'stream that will hang' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'end'; Over 'ended although its window hangs'; Remove-Item "$F\hang"
[IO.File]::WriteAllText("$F\slow",''); Send 'play' 'Alpha Run'; Wait 'starting' { param($s) $s.busy -eq 'starting' }; Start-Sleep 1
Send 'end'; Over 'ended while starting'
[IO.File]::WriteAllText("$F\blocked",''); Send 'play' 'Alpha Run'; Wait 'starting, blocked' { param($s) $s.busy -eq 'starting' }; Start-Sleep 7
Send 'end'; Over 'ended while a blocked start goes on'; Remove-Item "$F\blocked","$F\slow"
Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
[IO.File]::WriteAllText("$F\slow",''); Send 'again'; Wait 'reconnecting' { param($s) $s.busy -eq 'reconnecting' }; Start-Sleep 2
Send 'end'; Over 'ended while reconnecting'; Remove-Item "$F\slow"
Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'disconnect'; Send 'end'; Over 'ended right after disconnect'
Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
Send 'end'; Send 'end'; Send 'end'; Over 'pressed three times'
Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
[IO.File]::WriteAllText("$F\asleep",''); Send 'end'
Wait 'PC silent: says so, stays on the tab' { param($s) -not $s.stream -and -not $s.busy -and $s.running.id -eq 101 -and $s.note -like 'TestPC does not answer*' } 40
Remove-Item "$F\asleep"; Over 'ended by itself once the PC answers' 40
Send 'play' 'Alpha Run'; Wait 'streams' { param($s) $s.stream.id -eq 101 -and -not $s.busy }
[IO.File]::WriteAllText("$F\asleep",''); Send 'end'; for($i=0;$i -lt 30;$i++){ Ping; Start-Sleep 1; if((State).note -like 'TestPC does not answer*'){ break } }
Start-Sleep 20; Check 'waits on after the tab is left' (-not $h.HasExited); Remove-Item "$F\asleep"; Start-Sleep 25; Check 'and ends it' ((Current) -eq '0')
if($h.WaitForExit(30000)){ 'ok    helper gone after the tab is left' } else { $bad++; 'FAIL  still running' }
'--- log'; Get-Content "$W\streaming.log"; Get-Content "$R\player.log"; "problems: $bad"
Kill-Mine; Remove-Item $K -Recurse -ea 0
if($bad){ exit 1 }
exit 0
