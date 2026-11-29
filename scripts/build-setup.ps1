<#
    Builds the Windows release files in out\:
      CouchPad-Setup.exe   the installer (app is self-contained: no .NET needed on the PC)
    Needs the .NET 10 SDK. The version comes from CouchPad.csproj.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'out'
$app = Join-Path $out 'app'
$zip = Join-Path $out 'payload.zip'
$version = ([xml](Get-Content (Join-Path $root 'CouchPad.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $out | Out-Null

Write-Host "Publishing CouchPad $version..." -ForegroundColor Cyan
dotnet publish (Join-Path $root 'CouchPad.csproj') -c Release -r win-x64 --self-contained true `
    -p:SatelliteResourceLanguages=en -p:DebugType=none -o $app --nologo -v quiet
if ($LASTEXITCODE) { throw 'Publishing the app failed' }

Write-Host 'Packing...' -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($app, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host 'Building the installer...' -ForegroundColor Cyan
dotnet build (Join-Path $root 'installer\Setup.csproj') -c Release -o (Join-Path $out 'setup') `
    "-p:PayloadZip=$zip" "-p:Version=$version" --nologo -v quiet
if ($LASTEXITCODE) { throw 'Building the installer failed' }
Copy-Item (Join-Path $out 'setup\CouchPad-Setup.exe') $out

Remove-Item $app, $zip, (Join-Path $out 'setup') -Recurse -Force
$mb = [math]::Round((Get-Item (Join-Path $out 'CouchPad-Setup.exe')).Length / 1MB, 1)
Write-Host "Built out\CouchPad-Setup.exe ($mb MB)" -ForegroundColor Green
