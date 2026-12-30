# Read the exact runtime dependency graph that dotnet publish put next to the EXE.
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$DesktopPath
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).ProviderPath
$packages = $env:NUGET_PACKAGES
$sdk = $env:DOTNET_ROOT
$assets = Join-Path $root 'src\obj\project.assets.json'
if (-not $packages -and (Test-Path -LiteralPath $assets -PathType Leaf)) {
    $restore = Get-Content -LiteralPath $assets -Raw -Encoding UTF8 | ConvertFrom-Json
    $packages = $restore.packageFolders.PSObject.Properties.Name | Select-Object -First 1
}
if (-not $packages) {
    $packages = Join-Path $HOME '.nuget\packages'
}
if (-not $sdk -or -not (Test-Path -LiteralPath $sdk -PathType Container)) {
    $sdk = Split-Path -Path (Get-Command 'dotnet.exe').Source
}

$deps = Get-Content -LiteralPath (Join-Path $DesktopPath 'Syllamend.Avalonia.deps.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$items = $deps.libraries.PSObject.Properties | Where-Object { $_.Value.type -ne 'project' }
$index = [Collections.Generic.List[string]]::new()
$notices = [Collections.Generic.List[string]]::new()
$mit = ''
$index.Add('Syllamend Avalonia - desktop component notices')
$index.Add('The common MIT license below applies to every entry marked MIT. Additional notices follow.')
foreach ($item in $items) {
    $key = $item.Name -replace '^runtimepack\.', ''
    $id, $version = $key -split '/', 2
    if ($key -notmatch '^[A-Za-z0-9][A-Za-z0-9_.-]*/\d[\w.+-]*$') {
        throw "Invalid dependency key $key"
    }
    $dir = Join-Path $packages $key.ToLowerInvariant()
    $nuspec = [xml](Get-Content -LiteralPath (Join-Path $dir "$id.nuspec") -Raw -Encoding UTF8)
    $info = $nuspec.package.metadata
    $license = $info.license.'#text'
    if ($info.id -ne $id -or $info.version -ne $version) {
        throw "Incorrect package metadata for $key"
    }
    if ($info.license.type -eq 'file') {
        if (-not (Test-Path -LiteralPath (Join-Path $dir $license) -PathType Leaf)) {
            throw "Declared license file missing for $key"
        }
    }
    elseif ($license -ne 'MIT') {
        throw "Review the license expression for $key"
    }
    $index.Add("")
    $index.Add("$key  ($license)")
    $index.Add("Authors: $($info.authors)")
    $index.Add("Copyright: $($info.copyright)")
    $index.Add("https://www.nuget.org/packages/$key")
    $files = Get-ChildItem -LiteralPath $dir -File | Where-Object { $_.Name -match '^(license|third-party-notices)(\.txt)?$' }
    foreach ($file in $files) {
        $text = [IO.File]::ReadAllText($file.FullName)
        $notices.Add("$key - $($file.Name)")
        $notices.Add($text)
        if ($item.Value.type -eq 'runtimepack' -and $file.Name -eq 'LICENSE.TXT') {
            $mit = $text.Substring($text.IndexOf('Permission is hereby granted', [StringComparison]::Ordinal))
        }
    }
}
if (-not $mit) {
    throw 'The Microsoft.NETCore.App runtime license was not found.'
}
$index.Add('')
$index.Add('MIT License')
$index.Add($mit)

# The managed font wrapper uses MIT, while the embedded Inter fonts carry SIL OFL 1.1.
if ($items.Name -match '^Avalonia.Fonts.Inter/') {
    $font = [Text.Encoding]::BigEndianUnicode.GetBytes('Copyright 2020 The Inter Project Authors (https://github.com/rsms/inter)')
    $data = [IO.File]::ReadAllBytes((Join-Path $DesktopPath 'Avalonia.Fonts.Inter.dll'))
    $encoding = [Text.Encoding]::GetEncoding(28591)
    $bytes = $encoding.GetString($data)
    if (-not $bytes.Contains($encoding.GetString($font)) -or
        -not $bytes.Contains($encoding.GetString([Text.Encoding]::BigEndianUnicode.GetBytes('SIL Open Font License, Version 1.1')))) {
        throw 'Check the copyright and terms of the new embedded font.'
    }
    $licenses = Join-Path (Split-Path -Parent $root) 'licenses\fonttools'
    $external = Get-ChildItem -LiteralPath $licenses -Recurse -File -Filter LICENSE.external | Select-Object -First 1
    $ofl = [regex]::Match([IO.File]::ReadAllText($external.FullName), '(?s)SIL OPEN FONT LICENSE Version 1\.1 - 26 February 2007.*?OTHER DEALINGS IN THE FONT SOFTWARE\.')
    if (-not $ofl.Success) {
        throw 'The local SIL OFL 1.1 license text is missing.'
    }
    $notices.Add([Text.Encoding]::BigEndianUnicode.GetString($font))
    $notices.Add($ofl.Value)
}

foreach ($file in 'LICENSE.txt', 'ThirdPartyNotices.txt') {
    $notices.Add("Build tool reference - .NET SDK - $file")
    $notices.Add([IO.File]::ReadAllText((Join-Path $sdk $file)))
}
$licenseFile = Join-Path $DesktopPath 'DESKTOP-LICENSES.txt'
$index.AddRange($notices)
[IO.File]::WriteAllLines($licenseFile, $index, [Text.Encoding]::UTF8)
Write-Output "Collected desktop notices for $($items.Count) packages in $licenseFile"
