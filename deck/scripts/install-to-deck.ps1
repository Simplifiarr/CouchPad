<#
    Builds the CouchPad Decky plugin and installs it on a Steam Deck over SSH.
      deck\scripts\install-to-deck.ps1 -DeckHost 192.168.1.50 [-User deck] [-Key ~\.ssh\id_ed25519]
    The Deck needs SSH turned on. You type the Deck's sudo password when asked; Decky's plugin
    folder belongs to root. Settings and PIN (in ~/homebrew/settings/CouchPad) are kept.
#>
param(
    [Parameter(Mandatory)][string]$DeckHost,
    [string]$User = 'deck',
    [string]$Key
)
$ErrorActionPreference = 'Stop'

& (Join-Path $PSScriptRoot 'build.ps1')
$zip = Join-Path (Split-Path $PSScriptRoot -Parent) 'out\CouchPad.zip'

$sshArgs = @()
if ($Key) { $sshArgs += @('-i', $Key, '-o', 'IdentitiesOnly=yes') }
$target = "$User@$DeckHost"

Write-Host "Copying to the Deck..." -ForegroundColor Cyan
scp @sshArgs $zip "${target}:/tmp/CouchPad.zip"
if ($LASTEXITCODE) { throw "Copy failed. Is SSH on, and is the address right?" }

# Unzip next to the old copy, then swap, so a failed unzip never leaves the plugin half-installed.
$remote = @'
set -e
P="$HOME/homebrew/plugins"
[ -d "$P" ] || { echo "Decky Loader isn't installed ($P missing)"; exit 1; }
sudo rm -rf /tmp/couchpad-new
sudo mkdir -p /tmp/couchpad-new
sudo python3 -m zipfile -e /tmp/CouchPad.zip /tmp/couchpad-new
sudo rm -rf "$P/CouchPad"
sudo mv /tmp/couchpad-new/CouchPad "$P/CouchPad"
sudo rm -rf /tmp/couchpad-new /tmp/CouchPad.zip
sudo systemctl restart plugin_loader
echo "Installed. Decky is restarting; CouchPad is back in a few seconds."
echo "If the Steam screen freezes after this, restart the Deck (hold power > Restart)."
'@ -replace "`r", ''
Write-Host "Installing (enter the Deck's sudo password if asked)..." -ForegroundColor Cyan
# Sent base64-encoded: Windows PowerShell mangles quotes inside arguments to native programs.
$b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($remote))
ssh -t @sshArgs $target "echo $b64 | base64 -d > /tmp/couchpad-install.sh && bash /tmp/couchpad-install.sh; s=`$?; rm -f /tmp/couchpad-install.sh; exit `$s"
if ($LASTEXITCODE) { throw "Install on the Deck failed" }
Write-Host "Done." -ForegroundColor Green
