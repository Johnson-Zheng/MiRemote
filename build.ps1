param([string]$OutputPath = "$PSScriptRoot\dist", [switch]$Standalone)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

cargo test --workspace --locked
if ($LASTEXITCODE) { throw 'Rust tests failed' }
cargo build --release --locked
if ($LASTEXITCODE) { throw 'Rust build failed' }

$dist = [System.IO.Path]::GetFullPath($OutputPath)
$bundle = $Standalone.IsPresent.ToString().ToLowerInvariant()
dotnet publish .\ui\MiRemote.csproj -c Release -o $dist -r win-x64 --self-contained $bundle "-p:WindowsAppSDKSelfContained=$bundle" -p:DebugType=None
if ($LASTEXITCODE) { throw 'WinUI build failed' }

$compiled = Join-Path $PSScriptRoot 'ui\bin\Release\net8.0-windows10.0.26100.0\win-x64'
foreach ($name in 'App.xbf','MainWindow.xbf','MiRemote.pri') {
    Copy-Item -LiteralPath (Join-Path $compiled $name) -Destination $dist -Force
}
$target = if ($env:CARGO_TARGET_DIR) { $env:CARGO_TARGET_DIR } else { 'target' }
Copy-Item -LiteralPath (Join-Path $target 'release\MiRemoteCore.exe') -Destination $dist -Force
Copy-Item -LiteralPath .\LICENSE.md,.\THIRD_PARTY_NOTICES.md -Destination $dist -Force
Write-Host "Built $dist\MiRemote.exe"
