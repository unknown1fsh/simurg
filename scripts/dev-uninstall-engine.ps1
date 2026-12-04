# scripts/dev-install-engine.ps1 ile kurulan geliştirme servisini durdurur ve kaldırır.
# Journal, karantina ve log'lar (%ProgramData%\SsayCare) bilinçli olarak silinmez: karantinadaki dosyalar
# kullanıcıya aittir ve geri alınabilir olmalıdır. Onları ayrıca ve bilerek temizleyin.
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
$serviceName = 'SsayCareEngine'

$service = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Host "$serviceName kurulu değil."
    return
}

if ($service.Status -ne 'Stopped') {
    Stop-Service -Name $serviceName -Force
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}

& sc.exe delete $serviceName | Out-Null
Write-Host "$serviceName kaldırıldı. Veriler korunuyor: $env:ProgramData\SsayCare"
