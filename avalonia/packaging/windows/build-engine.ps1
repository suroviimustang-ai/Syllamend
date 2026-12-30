[CmdletBinding()]
param(
    [switch]$Compact,
    [string]$PythonPath
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$core = Split-Path -Parent $root
$python = if ($PythonPath) { (Resolve-Path -LiteralPath $PythonPath).Path } else { Join-Path $core '.venv311\Scripts\python.exe' }
if (-not (Test-Path -LiteralPath $python -PathType Leaf)) {
    throw "Prepare the Python 3.11 environment at $core\.venv311 before building the engine."
}
$previousMode = $env:SYLLAMEND_COMPACT
$env:PYTHONUTF8 = '1'
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:PYINSTALLER_CONFIG_DIR = Join-Path $root 'build\cache'
$env:HF_HUB_OFFLINE = '1'
$env:TRANSFORMERS_OFFLINE = '1'
Push-Location -LiteralPath $root
try {
    $env:SYLLAMEND_COMPACT = if ($Compact) { '1' } else { '0' }
    & $python -B -m PyInstaller --noconfirm --distpath $root --workpath (Join-Path $root 'build\worker') (Join-Path $PSScriptRoot 'engine.spec')
    if ($LASTEXITCODE) { throw 'Engine build failed' }
}
finally {
    $env:SYLLAMEND_COMPACT = $previousMode
    Pop-Location
}
