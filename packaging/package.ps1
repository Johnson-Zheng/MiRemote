param([string]$Tag)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot)
$version = ([xml](Get-Content .\ui\MiRemote.csproj -Raw)).Project.PropertyGroup.Version
if ($Tag -and $Tag -cne "v$version") { throw "Expected tag v$version" }
$crate = (cargo metadata --format-version 1 --locked --no-deps | ConvertFrom-Json).packages | Where-Object name -eq 'mi-remote'
if ($crate.version -ne $version) { throw 'Rust and UI versions differ' }
$root = Join-Path $PWD 'artifacts'
$stage = Join-Path $root ([guid]::NewGuid().ToString('N'))
$app = Join-Path $stage 'app'
$out = Join-Path $root "v$version"
New-Item -ItemType Directory -Path $app,$out -Force | Out-Null
& .\build.ps1 -Standalone -OutputPath $app
foreach ($file in 'MiRemote.exe','MiRemoteCore.exe','App.xbf','MainWindow.xbf','MiRemote.pri','coreclr.dll','Microsoft.UI.Xaml.dll','RC003.png','MiRemote.ico','Presets\navigation.json') {
    if (!(Test-Path -LiteralPath (Join-Path $app $file))) { throw "Missing $file" }
}
foreach ($asset in 'RC003.png','Presets\app_profiles.json','Presets\base.json','Presets\navigation.json') {
    $hash = git rev-parse "HEAD:ui/$($asset.Replace('\','/'))"
    if ($LASTEXITCODE -or $hash -ne (git hash-object "--path=ui/$($asset.Replace('\','/'))" (Join-Path $app $asset))) { throw "Unexpected source for $asset" }
}
if (Get-ChildItem $app -File -Recurse | Where-Object Name -in 'settings.json','schemes.json','key_bindings.json','activity-settings.json','personal.json','activity.jsonl','runtime.log') { throw 'Private files in package' }

$packages=(Get-Content .\ui\obj\project.assets.json -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys | Select-Object -First 1
$notices=New-Item -ItemType Directory -Path "$app\Licenses" -Force
$deps=(Get-Content .\ui\obj\project.assets.json -Raw | ConvertFrom-Json -AsHashtable).libraries.Values
foreach($dep in $deps){
    if(!$dep.path){continue}
    $dir=Join-Path $packages $dep.path
    foreach ($file in Get-ChildItem $dir -File -Filter '*.txt' | Where-Object Name -match '^(license|notice|third.party.notices)'){
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $notices ($dep.path.Replace('/','-')+'-'+$file.Name))
    }
}
$base="MiRemote-$version-win-x64"
dotnet tool restore
if ($LASTEXITCODE) { throw 'Could not restore WiX' }
dotnet tool run wix -- build packaging\MiRemote.wxs -arch x64 -d "Version=$version" -d "Payload=$app" -o "$stage\$base.msi"
if ($LASTEXITCODE) { throw 'WiX build failed' }
Copy-Item -LiteralPath "$stage\$base.msi" -Destination $out -Force
[System.IO.Compression.ZipFile]::CreateFromDirectory($app, "$stage\$base.zip")
Copy-Item -LiteralPath "$stage\$base.zip" -Destination $out -Force
$files = "$out\$base.msi","$out\$base.zip"
$files | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash.ToLowerInvariant() + '  ' + (Split-Path -Leaf $_) } | Set-Content "$out\SHA256SUMS.txt" -Encoding ascii
Write-Host "Packages: $out"
