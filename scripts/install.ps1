#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Installs (or updates) CouchPad and starts it automatically, with admin rights, when you log in.

.DESCRIPTION
  - Builds CouchPad and copies it to Program Files (only admins can change files there, which
    matters because it runs with admin rights).
  - Adds a Windows Firewall rule for ports 7171 (http) and 7172 (optional Tailscale HTTPS) on Private networks.
  - Registers a "CouchPad" scheduled task that starts it at logon with highest privileges, so it can
    control admin windows without a UAC prompt each time.
  Re-run this script any time to update to the latest code.

.PARAMETER AllowPublicNetworks
  Also allow the firewall rule on networks Windows marks as Public. Leave off unless your home
  network is set to Public and you can't change it.
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'CouchPad'),
    [switch]$AllowPublicNetworks
)

$ErrorActionPreference = 'Stop'
$TaskName = 'CouchPad'
$Project = Join-Path $PSScriptRoot '..\CouchPad.csproj' | Resolve-Path
$Exe = Join-Path $InstallDir 'CouchPad.exe'

# The task runs for the person signed in at the desktop, even if this window was elevated with another admin account.
$User = (Get-CimInstance Win32_ComputerSystem).UserName
if (-not $User) { $User = "$env:USERDOMAIN\$env:USERNAME" }

Write-Host "Installing CouchPad to $InstallDir for $User" -ForegroundColor Cyan

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'The .NET 10 SDK is required: https://dotnet.microsoft.com/download'
}

# Stop a running copy so its files can be replaced.
Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue | Stop-ScheduledTask -ErrorAction SilentlyContinue
Get-Process CouchPad -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Write-Host 'Building...'
dotnet publish $Project -c Release -o $InstallDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Write-Host 'Setting up the firewall rule...'
Get-NetFirewallRule -DisplayName 'CouchPad' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$profiles = if ($AllowPublicNetworks) { 'Private,Public' } else { 'Private' }
New-NetFirewallRule -DisplayName 'CouchPad' -Direction Inbound -Action Allow -Protocol TCP -LocalPort 7171,7172 `
    -Program $Exe -Profile $profiles -Description 'CouchPad phone touchpad and keyboard' | Out-Null

Write-Host 'Registering the logon task...'
$action = New-ScheduledTaskAction -Execute $Exe -Argument '--autostart' -WorkingDirectory $InstallDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $User
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal `
    -Settings $settings -Description 'Starts CouchPad at logon' -Force | Out-Null

Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 2

if (Get-Process CouchPad -ErrorAction SilentlyContinue) {
    Write-Host ''
    Write-Host 'CouchPad is installed and running.' -ForegroundColor Green
    Write-Host 'It starts by itself when you log in. Click its tray icon for the PIN and phone address.'
} else {
    Write-Warning "CouchPad didn't start. Check $env:APPDATA\CouchPad\couchpad.log"
}
