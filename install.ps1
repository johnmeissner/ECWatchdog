#Requires -RunAsAdministrator
<#
  Installs ECWatchdog as a Windows service.
  Run from the folder containing ECWatchdog.exe and appsettings.json:
      powershell -ExecutionPolicy Bypass -File .\install.ps1
#>
param(
    [string]$InstallDir = "C:\Program Files\ECWatchdog"
)

$ErrorActionPreference = 'Stop'
$svcName = 'ECWatchdog'

if (Get-Service $svcName -ErrorAction SilentlyContinue) {
    Write-Host "Stopping existing $svcName service..."
    Stop-Service $svcName -Force -ErrorAction SilentlyContinue
    sc.exe delete $svcName | Out-Null
    Start-Sleep 2
}

New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item "$PSScriptRoot\ECWatchdog.exe" $InstallDir -Force
# Don't overwrite a config the admin has already tuned.
if (-not (Test-Path "$InstallDir\appsettings.json")) {
    Copy-Item "$PSScriptRoot\appsettings.json" $InstallDir
}

if (-not [System.Diagnostics.EventLog]::SourceExists($svcName)) {
    New-EventLog -LogName Application -Source $svcName
}

New-Service -Name $svcName `
    -BinaryPathName "`"$InstallDir\ECWatchdog.exe`"" `
    -DisplayName 'Endpoint Central SQL Watchdog' `
    -Description 'Restarts ManageEngine Endpoint Central when its web console shows a SQL Server connection error.' `
    -StartupType Automatic | Out-Null

# Delayed auto-start so EC and SQL get a head start at boot; restart the watchdog itself if it crashes.
sc.exe config $svcName start= delayed-auto | Out-Null
sc.exe failure $svcName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null

Start-Service $svcName
Write-Host "Installed and started. Log: $env:ProgramData\ECWatchdog\watchdog.log"
