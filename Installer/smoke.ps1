param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$PreviousMsi)
$ErrorActionPreference='Stop'
function Run-Installer($file,$arguments) {
    Write-Host "Running $(Split-Path -Leaf $file) $arguments"
    $result=Start-Process $file -ArgumentList $arguments -PassThru
    if (!$result.WaitForExit(120000)) {
        $result.Kill($true)
        throw "$file did not exit within 120 seconds."
    }
    if ($result.ExitCode -notin 0,3010) { throw "$file exited with $($result.ExitCode)" }
}
$setupPath=(Resolve-Path $Setup).Path
$exe=Join-Path $env:ProgramFiles 'AnyHide\AnyHide.exe'
if (Test-Path $exe) { throw 'Use an isolated Windows test machine.' }
$fixture=(Resolve-Path "$PSScriptRoot/../Tests/Vectors/valid.Anyxh").Path
$hash=(Get-FileHash $fixture).Hash
$desktopLink=Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) 'AnyHide.lnk'
$startLink=Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'AnyHide.lnk'
Run-Installer msiexec.exe "/i `"$(Resolve-Path $PreviousMsi)`" /qn /norestart"
Run-Installer $setupPath '/install /quiet /norestart DesktopShortcut=1'
try {
    foreach ($path in $exe,$desktopLink,$startLink) { if (!(Test-Path $path)) { throw "Missing $path" } }
    $reg=(Get-Item 'HKLM:\SOFTWARE\Classes\AnyHide.Archive\shell\open\command').GetValue('')
    if ($reg -ne ('"' + $exe + '" "%1"')) { throw "Invalid shell command: $reg" }
    $icon=(Get-Item 'HKLM:\SOFTWARE\Classes\AnyHide.Archive\DefaultIcon').GetValue('')
    if ($icon -notlike '*Anyxh-file.ico*,0') { throw 'Archive icon missing.' }
    Start-Process $fixture
    $limit=(Get-Date).AddSeconds(100)
    do {
        Start-Sleep -Milliseconds 400
        $app=Get-Process AnyHide -ErrorAction SilentlyContinue | Where-Object MainWindowTitle -eq 'AnyHide' | Select-Object -First 1
    } until ($app -or (Get-Date) -ge $limit)
    if (!$app) { throw 'WPF window did not appear when opening archive.' }
    try {
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $window=[Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        function Control([string]$id) {
            $condition=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,$id)
            $window.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
        }
        $restore=(Control 'RestoreMode').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
        if (!$restore.Current.IsSelected) { throw 'Shell open did not select Restore mode.' }
        $verify=(Control 'VerifyMode').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)
        $verify.Select()
        $inputs=Control 'Inputs'
        $listType=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::ListItem)
        if ($inputs.FindAll([Windows.Automation.TreeScope]::Children,$listType).Count -ne 1) { throw 'Changing mode lost archive selection.' }
    } finally { $app.Kill(); $app.WaitForExit() }
} finally { Run-Installer $setupPath '/uninstall /quiet /norestart' }
if ((Test-Path $exe) -or (Test-Path $desktopLink) -or (Test-Path $startLink)) { throw 'Uninstall left application or shortcuts.' }
$alternate=Join-Path $env:SystemDrive 'AnyHideSmokeTest'
Run-Installer $setupPath "/install /quiet /norestart InstallFolder=`"$alternate`" DesktopShortcut=0"
try {
    if (!(Test-Path "$alternate/AnyHide.exe") -or (Test-Path $desktopLink)) { throw 'Custom path or unchecked shortcut failed.' }
} finally { Run-Installer $setupPath '/uninstall /quiet /norestart' }
if ((Get-FileHash $fixture).Hash -ne $hash) { throw 'The archive changed.' }
Write-Host 'PASS upgrade, Start and Desktop links, .Anyxh shell registration, Restore/Verify transition, custom install, unchecked shortcut and uninstall.'
