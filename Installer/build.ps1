param([string]$Version = '0.3.4')
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROLL_FORWARD = 'Major'
$root = Split-Path $PSScriptRoot
Push-Location $root
try {
    function Checked([scriptblock]$Command) {
        & $Command
        if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE): $Command" }
    }
    $out = Join-Path $root "artifacts/$Version"
    $publish = Join-Path $out "app"
    New-Item -ItemType Directory -Force $out | Out-Null
    Checked { & "$PSScriptRoot/build-actions.cmd" $out }
    Checked { dotnet tool restore }
    Checked { dotnet restore Desktop/AnyHide.csproj --locked-mode }
    Checked { dotnet publish Desktop/AnyHide.csproj -c Release --no-restore -p:Version=$Version -p:DebugType=None -o $publish }
    Checked { python Installer/package.py $publish "$out/package.wxs" --version $Version }
    Checked { dotnet tool run wix extension add WixToolset.UI.wixext/5.0.2 }
    Checked { dotnet tool run wix extension add WixToolset.Bal.wixext/5.0.2 }
    # The Bal NuGet package ships a differently named extension assembly.
    $balExtension = Join-Path $root '.wix/extensions/WixToolset.Bal.wixext/5.0.2/wixext5/WixToolset.BootstrapperApplications.wixext.dll'
    $setup = "$out/AnyHide-$Version-Setup-x64.exe"
    $msi = "$out/AnyHide-$Version-x64.msi"
    Checked { dotnet tool run wix build "$out/package.wxs" -arch x64 -ext WixToolset.UI.wixext/5.0.2 -o $msi }
    Checked { dotnet tool run wix build Installer/Bundle.wxs -arch x64 -d "Version=$Version" -d "MsiPath=$msi" -d "FinishActions=$out/FinishActions.dll" -ext $balExtension -o $setup }
    foreach ($file in $msi,$setup) {
        $sha = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$sha  $(Split-Path $file -Leaf)" | Out-File "$file.sha256" -Encoding ascii
    }
} finally { Pop-Location }
