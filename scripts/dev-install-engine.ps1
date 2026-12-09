# Geliştirme için SsayCare.Engine'i Windows servisi olarak kurar (LocalSystem, elle başlatma).
# Üretim kurulumu MSIX/WiX ile yapılır (ADR-0012); bu betik yalnızca geliştirme makinesi içindir.
# Yönetici PowerShell'den çalıştırın. Kaldırmak için: scripts/dev-uninstall-engine.ps1
#Requires -RunAsAdministrator
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [switch]$Start
)

$ErrorActionPreference = 'Stop'
$serviceName = 'SsayCareEngine'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$exe = Join-Path $root "src\SsayCare.Engine\bin\$Configuration\net10.0-windows10.0.19041.0\Simurg.Engine.exe"

if (-not (Test-Path -LiteralPath $exe)) {
    throw "Engine bulunamadı: $exe. Önce 'dotnet build -c $Configuration' çalıştırın."
}

if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue) {
    throw "$serviceName zaten kurulu. Önce scripts/dev-uninstall-engine.ps1 çalıştırın."
}

# Servis ikili dosyası kullanıcının yazabildiği bir dizinden çalışır: yalnızca geliştirme içindir,
# çünkü o dizine yazabilen herkes SYSTEM olarak kod çalıştırabilir.
Write-Warning "Geliştirme kurulumu: $exe kullanıcı tarafından yazılabilir bir konumda; bu makineyi paylaşmayın."

New-Service -Name $serviceName `
    -BinaryPathName "`"$exe`"" `
    -DisplayName 'Simurg Engine (dev)' `
    -Description 'Simurg yetkili bakım motoru (geliştirme kurulumu).' `
    -StartupType Manual | Out-Null

# Kurtarma: 3 kez yeniden başlat, sonra dur (ADR-0003).
& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/5000/restart/5000 | Out-Null
# Ayrıcalık budaması (ADR-0003). DOĞRULA: modüller büyüdükçe gereken ayrıcalık listesi.
& sc.exe privs $serviceName SeBackupPrivilege/SeRestorePrivilege/SeChangeNotifyPrivilege/SeImpersonatePrivilege/SeCreatePagefilePrivilege | Out-Null

Write-Host "$serviceName kuruldu: $exe"
if ($Start) {
    Start-Service -Name $serviceName
    Write-Host "$serviceName başlatıldı."
}
