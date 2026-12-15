param([string]$Version, [switch]$UpgradeFixture, [string]$OfflineToolRoot)
$ErrorActionPreference = 'Stop'
$env:DOTNET_ROLL_FORWARD = 'Major'
$root = Split-Path $PSScriptRoot
$sourceVersion = ([xml](Get-Content -Raw -LiteralPath "$root/Directory.Build.props")).Project.PropertyGroup.Version
if ($sourceVersion -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version.' }
if ($UpgradeFixture) {
    if ($Version) { throw 'The upgrade fixture uses its own test version.' }
    $Version = '0.0.1'
} elseif (!$Version) {
    $Version = $sourceVersion
} elseif ($Version -ne $sourceVersion) {
    throw "Expected project version $sourceVersion."
}
Push-Location $root
try {
    function Checked([scriptblock]$Command) {
        & $Command
        if ($LASTEXITCODE -ne 0) { throw "Command failed ($LASTEXITCODE): $Command" }
    }
    function Get-CleanRevision {
        if (!(Test-Path -LiteralPath "$root/.git")) { return }
        $changes = git --no-optional-locks status --porcelain --untracked-files=normal
        if ($LASTEXITCODE) { throw 'Cannot read Git status.' }
        if ($changes) { return }
        $rev = git rev-parse --verify HEAD
        if ($LASTEXITCODE) { throw 'Cannot identify source commit.' }
        return $rev
    }
    function Get-SourceFiles {
        $inputs = @('Core','Desktop','Tests','Installer','licenses','docs','.config','.github',
            'Directory.Build.props','global.json','AnyHide.slnx','LICENSE','README.md','CHANGELOG.md',
            '.gitattributes','.gitignore','CONTRIBUTING.md','SECURITY.md')
        $files = foreach ($item in $inputs) {
            if (Test-Path -LiteralPath $item) {
                Get-ChildItem -LiteralPath $item -Recurse -Force -File | Where-Object {
                    $_.FullName -notmatch '\\(bin|obj|\.wix|__pycache__|\.vs)\\' -and $_.Name -notlike '*.user'
                }
            }
        }
        [string[]]$paths = $files | ForEach-Object { [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\','/') }
        [array]::Sort($paths, [StringComparer]::Ordinal)
        foreach ($path in $paths) {
            [ordered]@{ path = $path; sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
        }
    }
    function Get-SourceDigest($files) {
        $lines = foreach ($item in $files) { "$($item.sha256)  $($item.path)" + [char]10 }
        $bytes = [Text.Encoding]::UTF8.GetBytes($lines -join '')
        return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
    }
    $revision = Get-CleanRevision
    $sources = @(Get-SourceFiles)
    $digest = Get-SourceDigest $sources
    $buildId = if ($revision) { $revision } else { "snapshot.$digest" }
    $out = Join-Path $root "artifacts/$Version"
    if (Test-Path -LiteralPath $out) {
        $out = Join-Path $root "artifacts/$Version-$([Guid]::NewGuid().ToString('N'))"
    }
    $publish = Join-Path $out "app"
    New-Item -ItemType Directory -Path $out | Out-Null
    $archive = "$out/AnyHide-$Version-source.zip"
    $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($item in $sources) {
            $entry = $zip.CreateEntry($item.path)
            $data = [IO.File]::ReadAllBytes((Join-Path $root $item.path))
            if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($data)) -ne $item.sha256) {
                throw "Source changed while archiving $($item.path)"
            }
            $stream = $entry.Open()
            try { $stream.Write($data, 0, $data.Length) } finally { $stream.Dispose() }
        }
    } finally { $zip.Dispose() }
    Checked { & "$PSScriptRoot/build-actions.cmd" $out }
    $wixVersion = (Get-Content -Raw .config/dotnet-tools.json | ConvertFrom-Json).tools.wix.version
    if ($OfflineToolRoot) {
        $cache = (Resolve-Path -LiteralPath $OfflineToolRoot).Path
        $wix = @("$cache/tools/.store/wix/$wixVersion/wix/$wixVersion/tools/net6.0/any/wix.dll")
        $uiExtension = "$cache/wixtoolset.ui.wixext.$wixVersion/wixext5/WixToolset.UI.wixext.dll"
        $balExtension = "$cache/wixtoolset.bal.wixext.$wixVersion/wixext5/WixToolset.BootstrapperApplications.wixext.dll"
        Checked { dotnet restore Desktop/AnyHide.csproj --locked-mode --source "$cache/feed" -p:NuGetAudit=false }
    } else {
        Checked { dotnet tool restore }
        Checked { dotnet restore Desktop/AnyHide.csproj --locked-mode }
        $wix = @('tool', 'run', 'wix')
        $uiExtension = "WixToolset.UI.wixext/$wixVersion"
        Checked { dotnet tool run wix extension add $uiExtension }
        Checked { dotnet tool run wix extension add "WixToolset.Bal.wixext/$wixVersion" }
        $balExtension = Join-Path $root ".wix/extensions/WixToolset.Bal.wixext/$wixVersion/wixext5/WixToolset.BootstrapperApplications.wixext.dll"
    }
    Checked { dotnet publish Desktop/AnyHide.csproj -c Release --no-restore -p:Version=$Version "-p:SourceRevisionId=$buildId" -p:DebugType=None -o $publish }
    $info = (Get-Item -LiteralPath "$publish/AnyHide.exe").VersionInfo
    if ($info.FileVersion -ne "$Version.0" -or $info.ProductVersion -ne "$Version+$buildId") {
        throw "Published application metadata differs from release source: $($info.ProductVersion)"
    }
    Checked { python Installer/package.py $publish "$out/package.wxs" --version $Version }
    $setup = "$out/AnyHide-$Version-Setup-x64.exe"
    $msi = "$out/AnyHide-$Version-x64.msi"
    Checked { dotnet @wix build "$out/package.wxs" -arch x64 -ext $uiExtension -o $msi }
    Checked { dotnet @wix build Installer/Bundle.wxs -arch x64 -d "Version=$Version" -d "MsiPath=$msi" -d "FinishActions=$out/FinishActions.dll" -ext $balExtension -o $setup }
    if ((Get-Item -LiteralPath $setup).VersionInfo.FileVersion -ne $Version) { throw "Setup version mismatch" }
    if ((Get-SourceDigest @(Get-SourceFiles)) -ne $digest -or ($revision -and (Get-CleanRevision) -ne $revision)) {
        throw 'Source changed during packaging.'
    }
    foreach ($file in $msi,$setup,$archive) {
        $sha = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
        "$sha  $(Split-Path $file -Leaf)" | Out-File "$file.sha256" -Encoding ascii
    }
    $artifacts = foreach ($path in @($setup, $msi, $archive, "$out/FinishActions.dll") + @(Get-ChildItem $publish -File -Recurse | Sort-Object FullName | Select-Object -ExpandProperty FullName)) {
        [ordered]@{
            path = [IO.Path]::GetRelativePath($out, $path).Replace('\','/')
            sha256 = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    [ordered]@{
        version = $Version
        commit = $revision
        buildId = $buildId
        sourceSha256 = $digest
        sources = $sources
        sdk = (dotnet --version)
        wix = $wixVersion
        files = $artifacts
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$out/build-manifest.json" -Encoding utf8
    Write-Host "Build output: $out"
} finally { Pop-Location }
