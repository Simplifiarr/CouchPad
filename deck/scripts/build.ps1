<#
    Builds the Decky plugin zip: deck\out\CouchPad.zip
    Needs Node.js and pnpm. In Decky: Settings > Developer > Install Plugin from ZIP,
    or run scripts\install-to-deck.ps1 to copy it over SSH.
#>
$ErrorActionPreference = 'Stop'
$deck = Split-Path $PSScriptRoot -Parent
$root = Split-Path $deck -Parent

Push-Location $deck
try {
    # Reinstall if packages are missing or unreadable (e.g. installed by another Windows session).
    if (-not (Test-Path node_modules\rollup\dist\bin\rollup) -or -not (Test-Path node_modules\@decky\rollup)) {
        Remove-Item node_modules -Recurse -Force -ErrorAction SilentlyContinue
        pnpm install --frozen-lockfile
        if ($LASTEXITCODE) { throw "Installing build packages failed" }
    }
    pnpm build
    if ($LASTEXITCODE) { throw "Frontend build failed" }
} finally { Pop-Location }

$stage = Join-Path $deck 'build\CouchPad'
$out = Join-Path $deck 'out'
Remove-Item (Join-Path $deck 'build') -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage, $out, "$stage\dist" | Out-Null

Copy-Item "$deck\plugin.json", "$deck\package.json", "$deck\main.py" $stage
Copy-Item "$deck\dist\index.js" "$stage\dist\"
Copy-Item "$root\LICENSE" $stage
Copy-Item "$deck\README.md" $stage
Copy-Item "$deck\py_modules" $stage -Recurse
Copy-Item "$root\wwwroot" "$stage\web" -Recurse
Get-ChildItem $stage -Recurse -Directory -Filter __pycache__ | Remove-Item -Recurse -Force

$zip = Join-Path $out 'CouchPad.zip'
Remove-Item $zip -ErrorAction SilentlyContinue
# Decky expects forward slashes inside the zip, so build it with Python's zipfile rather than Compress-Archive.
python -c @"
import os, sys, zipfile
stage, zip_path = sys.argv[1], sys.argv[2]
base = os.path.dirname(stage)
with zipfile.ZipFile(zip_path, 'w', zipfile.ZIP_DEFLATED) as z:
    for d, _, files in os.walk(stage):
        for f in files:
            full = os.path.join(d, f)
            z.write(full, os.path.relpath(full, base).replace(os.sep, '/'))
"@ $stage $zip
if ($LASTEXITCODE) { throw "Zipping failed" }
Write-Host "Built $zip" -ForegroundColor Green
