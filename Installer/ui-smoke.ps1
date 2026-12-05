param([Parameter(Mandatory)][string]$Setup,[string]$Screenshots)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class WizardClick {
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
}
'@
$root=[Windows.Automation.AutomationElement]::RootElement
function Window($name) {
    $test=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name)
    $root.FindFirst([Windows.Automation.TreeScope]::Children,$test)
}
function Find-Control($window,$type,$name) {
    $test=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,$type)
    foreach ($control in $window.FindAll([Windows.Automation.TreeScope]::Descendants,$test)) {
        if (!$control.Current.IsOffscreen -and $control.Current.IsEnabled -and (!$name -or $control.Current.Name.Replace('&','') -match $name)) { return $control }
    }
}
function Await-Element([scriptblock]$lookup,[string]$description,[int]$seconds=150) {
    $end=(Get-Date).AddSeconds($seconds)
    do {
        try { $item=& $lookup; if ($item) {return $item} } catch [Windows.Automation.ElementNotAvailableException] { }
        Start-Sleep -Milliseconds 250
    } until ((Get-Date) -gt $end)
    throw "Timeout waiting for $description"
}
function Click-Control($item) {
    $handle=$item.Current.NativeWindowHandle
    if ($handle) {
        if (!([WizardClick]::PostMessage([IntPtr]$handle,0xF5,[IntPtr]::Zero,[IntPtr]::Zero))) { throw 'Button click failed.' }
    } else { $item.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
}
function Capture($window,$label) {
    if (!$Screenshots) {return}
    New-Item -ItemType Directory -Force $Screenshots | Out-Null
    Start-Sleep -Milliseconds 250
    $r=$window.Current.BoundingRectangle
    $bmp=[System.Drawing.Bitmap]::new([int]$r.Width,[int]$r.Height)
    $g=[System.Drawing.Graphics]::FromImage($bmp)
    try { $g.CopyFromScreen([int]$r.Left,[int]$r.Top,0,0,$bmp.Size); $bmp.Save((Join-Path $Screenshots "$label.png"),[System.Drawing.Imaging.ImageFormat]::Png) }
    finally { $g.Dispose(); $bmp.Dispose() }
}
$button=[Windows.Automation.ControlType]::Button
$check=[Windows.Automation.ControlType]::CheckBox
$edit=[Windows.Automation.ControlType]::Edit
$bar=[Windows.Automation.ControlType]::ProgressBar
$setupPath=(Resolve-Path $Setup).Path
$desktopLink=Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'AnyHide.lnk'
$exe=Join-Path $env:ProgramFiles 'AnyHide\AnyHide.exe'
if (Test-Path $exe) { throw 'Use an isolated Windows test machine.' }
Start-Process $setupPath
$wizard=Await-Element {Window 'AnyHide Setup'} 'wizard'
$shortcut=Await-Element {Find-Control $wizard $check 'desktop shortcut'} 'checkbox'
$location=Find-Control $wizard $edit
$path=$location.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
if ($path.TrimEnd('\') -ne (Split-Path $exe)) { throw "Unexpected default path: $path" }
if (!(Find-Control $wizard $button '^Change$')) { throw 'Folder browser missing.' }
if ($shortcut.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne 'On') { throw 'Desktop shortcut must default to checked.' }
Capture $wizard 'install'
Click-Control (Await-Element {Find-Control $wizard $button '^Install$'} 'Install')
$progress=Await-Element {Find-Control $wizard $bar} 'visible progress bar'
Capture $wizard 'progress'
$launch=Await-Element {Find-Control $wizard $check '^Launch AnyHide$'} 'Launch checkbox' 600
if ($launch.GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne 'On') { throw 'Launch must default to checked.' }
Capture $wizard 'finished'
if (!(Test-Path $desktopLink)) { throw 'Checked option did not create its link.' }
Click-Control (Await-Element {
    $done=Find-Control $wizard $button '^Done$'
    if ($done) { return $done }
    Find-Control $wizard ([Windows.Automation.ControlType]::Hyperlink) '^Done$'
} 'Done')
$app=Await-Element {Window 'AnyHide'} 'app window'
Capture $app 'application'
Stop-Process -Id $app.Current.ProcessId -Force
$uninstall=Start-Process $setupPath -ArgumentList '/uninstall /quiet /norestart' -Wait -PassThru
if ($uninstall.ExitCode -notin 0,3010) { throw 'Uninstall failed.' }
Write-Host 'PASS interactive welcome, location, desktop checkbox, progress, completion, launch and uninstall.'
