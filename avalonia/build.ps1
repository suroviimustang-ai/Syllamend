[CmdletBinding()]
param([string]$PackageSource)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'src\Syllamend.Avalonia.csproj'
$dotnet = (Get-Command dotnet).Source
$restore = @()
if ($PackageSource) {
    $restore = @('--source', $PackageSource)
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& $dotnet restore $project -r win-x64 @restore
if ($LASTEXITCODE -ne 0) { throw 'Restore failed' }
& $dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o (Join-Path $PSScriptRoot 'app')
if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
