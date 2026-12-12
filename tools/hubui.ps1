param([string]$Steps, [string]$Out)
# Drives only the Task Manager widget's own window. Steps: "press:Name;wait:2;shot:name;type:text;list"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class W {
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
 [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int hh,bool r);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
 public struct R { public int L,T,Rt,B; }
}
'@
[void][W]::SetProcessDpiAwarenessContext([IntPtr]-4)
$A = [Windows.Automation.AutomationElement]; $C = [Windows.Automation.TreeScope]
$proc = Get-Process SteamGridDB.Xbox | Where-Object Path -like 'C:\Dev\installed\LibraryManagerTest\*'
$win = $A::RootElement.FindAll($C::Children, [Windows.Automation.Condition]::TrueCondition) | Where-Object {
  $_.Current.ClassName -eq 'ApplicationFrameWindow' -and $_.Current.Name -eq 'Xbox Library Manager Test' } | Select-Object -First 1
if (-not $win) { 'window not found'; return }
$h = [IntPtr]$win.Current.NativeWindowHandle
function Find($name) {
  $all = $win.FindAll($C::Descendants, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Button)))
  $all | Where-Object { $_.Current.Name -like $name } | Select-Object -First 1
}
foreach ($s in $Steps.Split(';')) {
  $k, $v = $s.Split(':', 2)
  switch ($k) {
    'wait' { Start-Sleep -Milliseconds ([int]([double]$v * 1000)) }
    'press' { $b = Find $v; if (-not $b) { "no button $v" } elseif (-not $b.Current.IsEnabled) { "$v is disabled" } else { $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); "pressed $($b.Current.Name)" } }
    'type' { $e = $win.FindFirst($C::Descendants, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Edit))); $e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($v) }
    'text' { $win.FindAll($C::Descendants, (New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty, ([Windows.Automation.ControlType]::Text))) | Where-Object { $_.Current.Name -like $v } | ForEach-Object { "text: $($_.Current.Name)" } }
    'pick' { $m=$win.FindAll($C::Descendants,(New-Object Windows.Automation.PropertyCondition $A::NameProperty,$v)) | Where-Object { $_.Current.ControlType.ProgrammaticName -match 'MenuItem' } | Select-Object -First 1; if(-not $m){"no menu item $v"}else{ $p=$null; if($m.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$p)){$p.Toggle()}else{$m.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}; "picked $v" } }
    'menu' { $walk=[Windows.Automation.TreeWalker]::RawViewWalker; $items=@(); foreach($root in @($win)+@($A::RootElement.FindAll($C::Children,[Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.ClassName -match 'Popup|CoreWindow|Xaml' })) { $items+=@($root.FindAll($C::Descendants,[Windows.Automation.Condition]::TrueCondition) | ? { $_.Current.ClassName -match 'MenuFlyoutItem' }) }
      $items | % { "item: $($_.Current.Name) | enabled=$($_.Current.IsEnabled)" }
      if($v -ne '-'){ $m=$items | ? { $_.Current.Name -like $v } | select -First 1; if($m){ $q=$null; if($m.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern,[ref]$q)){$q.Toggle()}else{$m.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}; "picked $($m.Current.Name)" } else {"nothing like $v"} } }
    'buttons' { $win.FindAll($C::Descendants,(New-Object Windows.Automation.PropertyCondition $A::ControlTypeProperty,([Windows.Automation.ControlType]::Button))) | Select-Object -First 14 | ForEach-Object { "btn: $($_.Current.Name)" } }
    'size' { $w,$hh=$v.Split('x'); $r=New-Object W+R; [void][W]::GetWindowRect($h,[ref]$r); [void][W]::MoveWindow($h,$r.L,$r.T,[int]$w,[int]$hh,$true) }
    'shot' {
      $r = New-Object W+R; [void][W]::GetWindowRect($h, [ref]$r)
      $b = New-Object Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc()
      [void][W]::PrintWindow($h, $dc, 2); $g.ReleaseHdc($dc); $b.Save("$Out\$v.png"); "$v $($b.Width)x$($b.Height)"
    }
  }
}
