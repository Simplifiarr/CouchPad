#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Removes CouchPad: the logon task, the helper service, the firewall rule and the Program Files folder.
  Your PIN and log in %APPDATA%\CouchPad are kept unless you pass -RemoveSettings.
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'CouchPad'),
    [switch]$RemoveSettings
)

$ErrorActionPreference = 'Stop'

Get-ScheduledTask -TaskName 'CouchPad' -ErrorAction SilentlyContinue | ForEach-Object {
    $_ | Stop-ScheduledTask -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName 'CouchPad' -Confirm:$false
}
if (Get-Service CouchPadSecure -ErrorAction SilentlyContinue) {
    Stop-Service CouchPadSecure -Force -ErrorAction SilentlyContinue
    sc.exe delete CouchPadSecure | Out-Null
}
Get-Process CouchPad -ErrorAction SilentlyContinue | Stop-Process -Force
Get-NetFirewallRule -DisplayName 'CouchPad' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Remove-Item (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\CouchPad.lnk') -ErrorAction SilentlyContinue
Remove-Item 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CouchPad' -Recurse -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
# Settings > Apps runs this script from inside the folder; step out of it so the folder can go.
Set-Location $env:SystemRoot
if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force -ErrorAction SilentlyContinue }

if ($RemoveSettings) {
    $user = (Get-CimInstance Win32_ComputerSystem).UserName.Split('\')[-1]
    $settings = Join-Path $env:SystemDrive "Users\$user\AppData\Roaming\CouchPad"
    if (Test-Path $settings) { Remove-Item $settings -Recurse -Force }
}

Write-Host 'CouchPad is uninstalled.' -ForegroundColor Green
