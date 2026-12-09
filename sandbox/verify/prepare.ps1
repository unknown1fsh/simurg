# Ana makinede çalışır; sistemde hiçbir şey değiştirmez. MSI'ı üretir, Sandbox'a bağlanacak klasörleri hazırlar ve
# mutlak yollarla bir .wsb yazar (.wsb göreli yol desteklemez). Sonra .wsb'yi açmak yeterlidir; doğrulama Sandbox'ta
# oturum açılınca kendiliğinden başlar. Bkz. docs/SANDBOX-VERIFY.md.
param(
    [string]$Version = '0.1.2',
    [switch]$SkipBuild,
    [switch]$Launch
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$platform = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { 'arm64' } else { 'x64' }
$out = Join-Path $root 'sandbox\verify-out'
$payload = Join-Path $out 'payload'
$results = Join-Path $out 'results'

if (-not $SkipBuild) {
    & (Join-Path $root 'scripts\build-installer.ps1') -Platform $platform -Version $Version
}

# MSI <kültür>\ alt klasöründedir (build-installer.ps1); sessiz kurulum için MSI doğrudan kullanılır.
$msi = Get-ChildItem (Join-Path $root "artifacts\installer\$platform") -Recurse -Filter "Simurg-$Version-$platform.msi" | Select-Object -First 1
if ($null -eq $msi) { throw "MSI bulunamadı: artifacts\installer\$platform. -SkipBuild olmadan çalıştırın." }

# Önceki çalıştırmanın sonuçları karışmasın.
foreach ($dir in $payload, $results) {
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

Copy-Item -LiteralPath $msi.FullName -Destination $payload
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'verify.ps1') -Destination $payload
Copy-Item -LiteralPath (Join-Path $root 'scripts\measure-idle.ps1') -Destination $payload

$wsb = Join-Path $out 'SsayCare.Verify.wsb'
$command = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\SsayCareVerify\verify.ps1'
@"
<!-- prepare.ps1 tarafından üretildi. Ağ kapalı: doğrulama çevrimdışı çalışmalıdır (CLAUDE.md §1.5). -->
<Configuration>
  <Networking>Disable</Networking>
  <vGPU>Disable</vGPU>
  <MemoryInMB>4096</MemoryInMB>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($payload))</HostFolder>
      <SandboxFolder>C:\SsayCareVerify</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$([Security.SecurityElement]::Escape($results))</HostFolder>
      <SandboxFolder>C:\SsayCareResults</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>$command</Command>
  </LogonCommand>
</Configuration>
"@ | Set-Content -LiteralPath $wsb -Encoding utf8

Write-Host "Hazır: $wsb"
Write-Host "Sonuçlar: $results\results.md (Sandbox'ta doğrulama bitince 'DONE' dosyası oluşur; yaklaşık 10-35 dakika, çoğu DISM)."
if ($Launch) {
    Start-Process -FilePath $wsb
}
