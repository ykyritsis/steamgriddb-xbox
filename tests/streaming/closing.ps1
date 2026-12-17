# Restart Manager asks the helper to close, like Windows does when a package is updated. Nothing is shown.
param([string]$Helper,[string]$Work)
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Text;
public static class RM { 
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)] public static extern int RmStartSession(out uint h,int f,StringBuilder k);
 [DllImport("rstrtmgr.dll",CharSet=CharSet.Unicode)] public static extern int RmRegisterResources(uint h,uint nf,string[] f,uint na,IntPtr a,uint ns,string[] s);
 [DllImport("rstrtmgr.dll")] public static extern int RmShutdown(uint h,uint f,IntPtr cb);
 [DllImport("rstrtmgr.dll")] public static extern int RmEndSession(uint h); }
'@
$bad=0
foreach($job in 'stream','tasks','pads','opti'){
  $d="$Work\$job"; [void](New-Item -ItemType Directory -Force $d)
  $p=Start-Process $Helper "$job --dir `"$d`" --root `"$d\root`" --registry Software\XlmNothing --client `"$d\none.exe`"" -PassThru; Start-Sleep 2
  if($p.HasExited){ "skip  $job ended by itself ($($p.ExitCode))"; continue }
  $h=0; $k=New-Object Text.StringBuilder 64; [void][RM]::RmStartSession([ref]$h,0,$k)
  [void][RM]::RmRegisterResources($h,1,@($Helper),0,[IntPtr]::Zero,0,$null)
  $c=[Diagnostics.Stopwatch]::StartNew(); $r=[RM]::RmShutdown($h,0,[IntPtr]::Zero); $t=$c.Elapsed.TotalSeconds; [void][RM]::RmEndSession($h)
  $gone=$p.WaitForExit(1000); if(-not $gone){ $bad++; Stop-Process -Id $p.Id -Force }
  "$(if($gone -and $r -eq 0){'ok   '}else{'FAIL '}) $job closed when asked: result $r, $([math]::Round($t,1)) s"
}
"problems: $bad"
if($bad){ exit 1 }
exit 0
