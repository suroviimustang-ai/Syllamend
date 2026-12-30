# Package an existing self-contained desktop build and frozen worker without a staging copy.
[CmdletBinding()]
param(
    [switch]$CheckOnly,
    [switch]$Compact,
    [switch]$CompressWeights,
    [string]$PayloadPath,
    [string]$IsccPath = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
)

$ErrorActionPreference = 'Stop'
$project = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).ProviderPath
$payload = if ($PayloadPath) {
    (Resolve-Path -LiteralPath $PayloadPath).ProviderPath
}
else {
    $project
}
$manifest = [xml](Get-Content -LiteralPath (Join-Path $project 'src\Syllamend.Avalonia.csproj') -Raw -Encoding UTF8)
$version = ($manifest.Project.PropertyGroup.Version -split '[-+]')[0]

function Get-VerifiedModelFile {
    param(
        [string]$Root,
        [string]$RelativePath,
        [long]$ExpectedBytes,
        [string]$ExpectedHash
    )

    if ($RelativePath -notmatch '^[A-Za-z0-9._/-]+$' -or $RelativePath -match '(^|/)\.{0,2}(/|$)') {
        throw "Invalid model path: $RelativePath"
    }
    $path = Join-Path $Root $RelativePath
    $file = Get-Item -LiteralPath $path
    if ($file.Extension -in '.json', '.txt', '.ini' -and $file.Length -le 2 * $ExpectedBytes) {
        # Match the worker's LF normalization of Windows model metadata.
        $utf8 = [Text.Encoding]::UTF8
        $raw = $utf8.GetString([IO.File]::ReadAllBytes($file.FullName))
        $stream = [IO.MemoryStream]::new($utf8.GetBytes($raw.Replace("`r`n", "`n")))
        try {
            $size = $stream.Length
            $hash = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
        }
        finally {
            $stream.Dispose()
        }
    }
    else {
        $size = $file.Length
        $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    }
    if ($size -ne $ExpectedBytes -or $hash -ne $ExpectedHash) {
        throw "Incorrect size or SHA-256 for $file"
    }
    return $file
}

$required = @(
    'app\Syllamend.Avalonia.exe', 'app\Syllamend.Avalonia.dll', 'app\coreclr.dll',
    'app\Syllamend.Avalonia.deps.json', 'app\Avalonia.Fonts.Inter.dll',
    'engine\Syllamend.Engine.exe', 'engine\_internal\assets\model-downloads.json',
    'engine\_internal\assets\translations\ru.json', 'engine\_internal\licenses\dependencies.json',
    'engine\_internal\assets\model-catalog.json', 'demo\source.npy', 'demo\deepfilter.npy',
    'demo\transcript.json', 'demo\Voice in noise.wav', 'demo\Stereo test.wav'
)
foreach ($name in $required) {
    $item = Get-Item -LiteralPath (Join-Path $payload $name)
    if ($item.PSIsContainer -or $item.Length -le 0) {
        throw "Expected a nonempty file: $name"
    }
}
$app = Get-Item -LiteralPath (Join-Path $payload 'app\Syllamend.Avalonia.exe')
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $app.VersionInfo.FileVersion -ne "$version.0") {
    throw "Rebuild the desktop app for version $version before packaging."
}
if (-not $CheckOnly) {
    & (Join-Path $PSScriptRoot 'collect-desktop-notices.ps1') -DesktopPath $app.Directory.FullName
}
$licenseFile = Join-Path $payload 'app\DESKTOP-LICENSES.txt'
if ($payload -ne $project -or (Test-Path -LiteralPath $licenseFile -PathType Leaf)) {
    $notices = Get-Content -LiteralPath $licenseFile -Raw -Encoding UTF8
    $deps = Get-Content -LiteralPath (Join-Path $payload 'app\Syllamend.Avalonia.deps.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($item in $deps.libraries.PSObject.Properties) {
        $name = $item.Name -replace '^runtimepack\.', ''
        if ($item.Value.type -ne 'project' -and -not $notices.Contains("$name  (")) {
            throw "No desktop license entry for $name"
        }
    }
}

$catalogFile = Join-Path $payload 'engine\_internal\assets\model-downloads.json'
$catalog = (Get-Content -LiteralPath $catalogFile -Raw -Encoding UTF8 | ConvertFrom-Json).models
$expected = @(
    'whisper-base', 'whisper-small', 'whisper-large-v3-turbo', 'DeepFilterNet3', 'flexsed',
    'query-ru-en', 'vosk-en', 'vosk-ru', 'wespeaker-resnet34', 'squim-objective'
)
foreach ($name in $expected) {
    if (-not $catalog.$name.files.PSObject.Properties.Name) {
        throw "The download catalog is missing $name"
    }
}

$root = Join-Path $payload 'engine\_internal\models'
$flavor = if ($Compact) { 'Compact' } else { 'Offline' }
# The Inno wildcard excludes the entire weights directory, including for
# pre-built offline payloads. Only verified files in this list are re-added.
$packs = if (-not $Compact) { $catalog.PSObject.Properties }
$models = foreach ($pack in $packs) {
    $folder = if ($pack.Value.bundled_folder) {
        $pack.Value.bundled_folder
    }
    else {
        $pack.Name
    }
    Write-Output "Checking $($pack.Name)" | Out-Host
    foreach ($entry in $pack.Value.files.PSObject.Properties) {
        $relative = "$folder/$($entry.Name)"
        $file = Get-VerifiedModelFile -Root $root -RelativePath $relative -ExpectedBytes $entry.Value.bytes -ExpectedHash $entry.Value.sha256
        $local = 'engine\_internal\models\' + $relative.Replace('/', '\')
        $destination = [IO.Path]::GetDirectoryName($local)
        $line = 'Source: "{#BundleRoot}\' + $local + '"; DestDir: "{app}\' + $destination + '"; Flags: ignoreversion'
        # Only the large model files with minimal compression savings bypass LZMA.
        $store = $file.Length -gt 100MB -and -not $CompressWeights
        if ($store) {
            $line += ' nocompression'
        }
        [pscustomobject]@{ Line = $line; Store = $store; Bytes = $file.Length }
    }
}
if ($Compact) {
    Write-Output "Compact Syllamend Avalonia $version - optional model packs excluded."
}
else {
    $bytes = ($models | Measure-Object -Property Bytes -Sum).Sum
    Write-Output "Verified $($models.Count) model files ($bytes bytes) for Syllamend Avalonia $version"
}
if ($CheckOnly) {
    return
}
if (-not (Test-Path -LiteralPath $IsccPath -PathType Leaf)) {
    throw 'Install Inno Setup 6 or specify -IsccPath.'
}

$release = Join-Path $project 'release'
$null = New-Item -ItemType Directory -Path $release -Force
$stem = "Syllamend-Avalonia-Setup-$version-$flavor-win-x64"
$setup = Join-Path $release "$stem.exe"
$temporaryName = 'compile-' + [guid]::NewGuid().ToString('N')
$include = Join-Path $release "$temporaryName.iss"
$pending = Join-Path $release "$temporaryName.exe"
try {
    $lines = if ($Compact) {
        '; Optional model packs are available through Models.'
    }
    else {
        $models | Sort-Object -Property Store, Line | Select-Object -ExpandProperty Line
    }
    [IO.File]::WriteAllLines($include, [string[]]$lines, [Text.Encoding]::UTF8)
    $script = Join-Path $PSScriptRoot 'Syllamend-Avalonia.iss'
    Write-Output "Building $setup"
    & $IsccPath /Q "/O$release" "/F$temporaryName" "/DAppVersion=$version" "/DModelList=$include" "/DBundleRoot=$payload" $script
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $pending -PathType Leaf)) {
        throw "ISCC failed with exit code $LASTEXITCODE. For size errors retry with -CompressWeights."
    }
    if ($Compact -and (Get-Item -LiteralPath $pending).Length -ge 2GB) {
        throw 'The compact installer exceeds the GitHub release asset limit.'
    }
    if ((Get-Item -LiteralPath $pending).Length -ge 4GB) {
        throw 'The installer exceeds the single EXE limit. Retry with -CompressWeights.'
    }
    $digest = (Get-FileHash -LiteralPath $pending -Algorithm SHA256).Hash.ToLowerInvariant()
    Move-Item -LiteralPath $pending -Destination $setup -Force
    Set-Content -LiteralPath "$setup.sha256" -Value "$digest  $stem.exe" -Encoding ASCII
    Write-Output "$digest  $setup"
}
finally {
    foreach ($generated in $include, $pending) {
        if (Test-Path -LiteralPath $generated -PathType Leaf) {
            Remove-Item -LiteralPath $generated -Force
        }
    }
}
