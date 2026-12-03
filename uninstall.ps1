#Requires -RunAsAdministrator
param([string]$InstallDir = "C:\Program Files\ECWatchdog")

$svcName = 'ECWatchdog'
if (Get-Service $svcName -ErrorAction SilentlyContinue) {
    Stop-Service $svcName -Force -ErrorAction SilentlyContinue
    sc.exe delete $svcName | Out-Null
}
Remove-Item $InstallDir -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "ECWatchdog removed. Logs left in $env:ProgramData\ECWatchdog"
