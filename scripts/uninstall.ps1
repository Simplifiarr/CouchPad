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
Start-Sleep -Milliseconds 500
if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force }

if ($RemoveSettings) {
    $user = (Get-CimInstance Win32_ComputerSystem).UserName.Split('\')[-1]
    $settings = Join-Path $env:SystemDrive "Users\$user\AppData\Roaming\CouchPad"
    if (Test-Path $settings) { Remove-Item $settings -Recurse -Force }
}

Write-Host 'CouchPad is uninstalled.' -ForegroundColor Green
