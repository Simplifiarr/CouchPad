<#
    One-line install or update of CouchPad on Windows. Paste into PowerShell:

        irm https://raw.githubusercontent.com/Simplifiarr/CouchPad/main/scripts/get.ps1 | iex

    Downloads CouchPad-Setup.exe from the latest GitHub release and runs it silently (Windows asks for
    admin once). Your PIN and settings are kept. To also add the UAC / lock screen helper:

        & ([scriptblock]::Create((irm https://raw.githubusercontent.com/Simplifiarr/CouchPad/main/scripts/get.ps1))) -SecureDesktop
#>
param([switch]$SecureDesktop)

& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'   # Windows PowerShell downloads much faster without the progress bar
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    Write-Host 'Finding the latest CouchPad...' -ForegroundColor Cyan
    $release = Invoke-RestMethod 'https://api.github.com/repos/Simplifiarr/CouchPad/releases/latest' -Headers @{ 'User-Agent' = 'CouchPad-installer' }
    $asset = $release.assets | Where-Object name -eq 'CouchPad-Setup.exe' | Select-Object -First 1
    if (-not $asset) { Write-Host "The latest release ($($release.tag_name)) has no CouchPad-Setup.exe." -ForegroundColor Red; return }

    $setup = Join-Path $env:TEMP 'CouchPad-Setup.exe'
    Write-Host "Downloading CouchPad $($release.tag_name) ($([math]::Round($asset.size / 1MB)) MB)..." -ForegroundColor Cyan
    Invoke-WebRequest $asset.browser_download_url -OutFile $setup -UseBasicParsing

    Write-Host 'Installing (Windows asks for admin)...' -ForegroundColor Cyan
    $setupArgs = @('/silent') + $(if ($SecureDesktop) { '/securedesktop' } else { @() })
    try {
        $p = Start-Process $setup -ArgumentList $setupArgs -Verb RunAs -Wait -PassThru
    } catch {
        Write-Host 'Cancelled: CouchPad needs admin to install.' -ForegroundColor Yellow
        return
    } finally {
        Start-Sleep -Milliseconds 300
    }
    Remove-Item $setup -ErrorAction SilentlyContinue

    if ($p.ExitCode -eq 0) {
        Write-Host "CouchPad $($release.tag_name) is installed and running." -ForegroundColor Green
        Write-Host 'Click its tray icon (by the clock) and scan the QR code with your phone.'
    } else {
        Write-Host "Install failed (code $($p.ExitCode)). Details:" -ForegroundColor Red
        Get-Content (Join-Path $env:TEMP 'CouchPad-setup.log') -ErrorAction SilentlyContinue | Select-Object -Last 15
    }
}
