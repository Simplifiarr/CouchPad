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
  - Adds CouchPad to Start and to Settings > Apps (with an uninstaller).
  Re-run this script any time to update to the latest code.

.PARAMETER From
  Install ready-built files from this folder instead of building from source (CouchPad-Setup.exe uses this).

.PARAMETER SecureDesktop
  Also install the "CouchPadSecure" helper service (runs as SYSTEM) so the phone can click and type on
  UAC prompts and the lock screen. Once installed, later re-runs keep it; -RemoveSecureDesktop removes it.

.PARAMETER RemoveSecureDesktop
  Remove the helper service again.

.PARAMETER AllowPublicNetworks
  Also allow the firewall rule on networks Windows marks as Public. Leave off unless your home
  network is set to Public and you can't change it.
#>
param(
    [string]$InstallDir = (Join-Path $env:ProgramFiles 'CouchPad'),
    [switch]$AllowPublicNetworks,
    [switch]$SecureDesktop,
    [switch]$RemoveSecureDesktop,
    [string]$From
)

$ErrorActionPreference = 'Stop'
$TaskName = 'CouchPad'
$ServiceName = 'CouchPadSecure'
$hadService = [bool](Get-Service $ServiceName -ErrorAction SilentlyContinue)
$wantService = ($SecureDesktop -or $hadService) -and -not $RemoveSecureDesktop
$Exe = Join-Path $InstallDir 'CouchPad.exe'

# The task runs for the person signed in at the desktop, even if this window was elevated with another admin account.
$User = (Get-CimInstance Win32_ComputerSystem).UserName
if (-not $User) { $User = "$env:USERDOMAIN\$env:USERNAME" }

Write-Host "Installing CouchPad to $InstallDir for $User" -ForegroundColor Cyan

if (-not $From -and -not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Building from source needs the .NET 10 SDK: https://dotnet.microsoft.com/download (or use CouchPad-Setup.exe)'
}

# Stop a running copy so its files can be replaced (the helper service first; it runs the same exe).
if ($hadService) { Stop-Service $ServiceName -Force -ErrorAction SilentlyContinue }
Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue | Stop-ScheduledTask -ErrorAction SilentlyContinue
Get-Process CouchPad -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if ($From) {
    Write-Host 'Copying files...'
    # Replace the old files completely (an older copy may have been built differently).
    if (Test-Path $InstallDir) { Get-ChildItem $InstallDir -Force | Remove-Item -Recurse -Force }
    New-Item -ItemType Directory -Force $InstallDir | Out-Null
    Copy-Item (Join-Path $From '*') $InstallDir -Recurse -Force
} else {
    Write-Host 'Building...'
    $Project = Join-Path $PSScriptRoot '..\CouchPad.csproj' | Resolve-Path
    dotnet publish $Project -c Release -o $InstallDir --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $InstallDir -Force
$Version = (Get-Item $Exe).VersionInfo.ProductVersion -replace '\+.*$', ''

Write-Host 'Setting up the firewall rule...'
Get-NetFirewallRule -DisplayName 'CouchPad' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$profiles = if ($AllowPublicNetworks) { 'Private,Public' } else { 'Private' }
New-NetFirewallRule -DisplayName 'CouchPad' -Direction Inbound -Action Allow -Protocol TCP -LocalPort 7171,7172 `
    -Program $Exe -Profile $profiles -Description 'CouchPad phone touchpad and keyboard' | Out-Null

if ($wantService) {
    Write-Host 'Setting up the UAC / lock screen helper service...'
    $bin = "`"$Exe`" --service"
    if ($hadService) {
        Set-Service $ServiceName -StartupType Automatic   # same exe path every time, so only this can drift
    } else {
        New-Service -Name $ServiceName -BinaryPathName $bin -DisplayName 'CouchPad secure desktop helper' `
            -Description 'Lets CouchPad click and type on UAC prompts and the lock screen.' -StartupType Automatic | Out-Null
    }
    sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/5000/restart/60000 | Out-Null
    Start-Service $ServiceName
} elseif ($hadService) {
    Write-Host 'Removing the UAC / lock screen helper service...'
    sc.exe delete $ServiceName | Out-Null
}

Write-Host 'Registering the logon task...'
$action = New-ScheduledTaskAction -Execute $Exe -Argument '--autostart' -WorkingDirectory $InstallDir
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $User
$principal = New-ScheduledTaskPrincipal -UserId $User -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal `
    -Settings $settings -Description 'Starts CouchPad at logon' -Force | Out-Null

Write-Host 'Adding CouchPad to Start and to Settings > Apps...'
# The Start shortcut runs the logon task, so CouchPad starts with the same rights as at logon.
$lnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\CouchPad.lnk'
$sh = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$sh.TargetPath = Join-Path $env:SystemRoot 'System32\schtasks.exe'
$sh.Arguments = "/run /tn $TaskName"
$sh.IconLocation = "$Exe,0"
$sh.WindowStyle = 7   # minimized: no console flash
$sh.Description = 'Start CouchPad'
$sh.Save()

$uninstallKey = 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\CouchPad'
New-Item $uninstallKey -Force | Out-Null
$ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$values = @{
    DisplayName = 'CouchPad'; DisplayVersion = $Version; Publisher = 'CouchPad'; DisplayIcon = "$Exe,0"
    InstallLocation = $InstallDir; URLInfoAbout = 'https://github.com/Simplifiarr/CouchPad'
    # Settings > Apps doesn't elevate; this asks for admin (UAC), then runs the uninstaller.
    UninstallString = "`"$ps`" -NoProfile -WindowStyle Hidden -Command `"Start-Process '$ps' -Verb RunAs -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File \`"$InstallDir\uninstall.ps1\`"'`""
}
foreach ($k in $values.Keys) { Set-ItemProperty $uninstallKey $k $values[$k] }
Set-ItemProperty $uninstallKey NoModify 1 -Type DWord
Set-ItemProperty $uninstallKey NoRepair 1 -Type DWord
$kb = [int]((Get-ChildItem $InstallDir -Recurse -File | Measure-Object Length -Sum).Sum / 1KB)
Set-ItemProperty $uninstallKey EstimatedSize $kb -Type DWord

Start-ScheduledTask -TaskName $TaskName
Start-Sleep -Seconds 2

if (Get-Process CouchPad -ErrorAction SilentlyContinue) {
    Write-Host ''
    Write-Host 'CouchPad is installed and running.' -ForegroundColor Green
    Write-Host 'It starts by itself when you log in. Click its tray icon for the PIN and phone address.'
    if ($wantService) { Write-Host 'UAC prompts and the lock screen can be controlled from the phone too.' }
} else {
    Write-Warning "CouchPad didn't start. Check $env:APPDATA\CouchPad\couchpad.log"
}
