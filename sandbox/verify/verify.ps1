# SSAY Care uçtan uca kurulum doğrulaması. YALNIZCA Windows Sandbox / tek kullanımlık VM içinde çalışır: servis kurar,
# HKLM politikalarını değiştirip geri alır, kaldırır. Ana makinede çalıştırılmaz (CLAUDE.md §10.2).
# Sonuçlar C:\SsayCareResults altına yazılır (ana makinede sandbox\verify-out\results). Bkz. docs/SANDBOX-VERIFY.md.
param(
    [string]$Payload = 'C:\SsayCareVerify',
    [string]$Results = 'C:\SsayCareResults'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force -Path $Results | Out-Null
Start-Transcript -Path (Join-Path $Results 'console.log') -Force | Out-Null

$script:checks = [System.Collections.Generic.List[object]]::new()
$install = Join-Path $env:ProgramFiles 'SSAY Care'
$scc = Join-Path $install 'scc.exe'
$data = Join-Path $env:ProgramData 'SsayCare'
$service = 'SsayCareEngine'
$taskName = '\SSAY Care\Quick Clean'

function Add-Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $script:checks.Add([pscustomobject]@{ Name = $Name; Passed = $Passed; Detail = $Detail })
    $mark = if ($Passed) { 'PASS' } else { 'FAIL' }
    Write-Host ("[{0}] {1} {2}" -f $mark, $Name, $Detail)
}

function Invoke-Msi([string]$Arguments, [string]$Log) {
    $p = Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList "$Arguments /qn /norestart /l*v `"$(Join-Path $Results $Log)`"" -Wait -PassThru
    return $p.ExitCode
}

function Invoke-Scc([string[]]$Arguments, [string]$Exe = $scc) {
    $out = & $Exe @Arguments 2>&1 | Out-String
    return [pscustomobject]@{ Code = $LASTEXITCODE; Output = $out }
}

function Wait-Engine {
    for ($i = 0; $i -lt 60; $i++) {
        $r = Invoke-Scc @('status')
        if ($r.Code -eq 0) { return $r }
        Start-Sleep -Seconds 2
    }
    return $r
}

function Get-LatestChangeset([string]$Action) {
    $history = (Invoke-Scc @('history')).Output -split "`r?`n"
    $line = $history | Where-Object { $_ -match [regex]::Escape($Action) } | Select-Object -First 1
    if ($line -match '^([0-9a-fA-F-]{36})') { return $Matches[1] }
    return $null
}

function Get-PolicyValues {
    $file = Join-Path $env:TEMP ("policies-{0}.reg" -f [guid]::NewGuid())
    & reg.exe export 'HKLM\SOFTWARE\Policies' $file /y | Out-Null
    # Yalnızca değer satırları: geri almada boş kalan anahtar başlıkları karşılaştırmaya girmez.
    $values = Get-Content -LiteralPath $file | Where-Object { $_ -match '^\s*("|@)' } | Sort-Object
    Remove-Item -LiteralPath $file
    return ($values -join "`n")
}

$msi = Get-ChildItem -LiteralPath $Payload -Filter 'SsayCare-*.msi' | Select-Object -First 1
$elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
Add-Check 'Ortam: yönetici oturumu' $elevated
Add-Check 'Ortam: MSI bulundu' ($null -ne $msi) "$($msi.Name)"
if (-not $elevated -or $null -eq $msi) { Stop-Transcript | Out-Null; exit 1 }

try {
    # --- 1. Kurulum ---------------------------------------------------------------------------------------------------
    $code = Invoke-Msi "/i `"$($msi.FullName)`"" 'install-1.log'
    Add-Check 'Kurulum: msiexec /i' ($code -eq 0) "exit=$code"

    $svc = Get-CimInstance Win32_Service -Filter "Name='$service'"
    Add-Check 'Servis: kayıtlı' ($null -ne $svc)
    Add-Check 'Servis: LocalSystem' ($svc.StartName -eq 'LocalSystem') "$($svc.StartName)"
    Add-Check 'Servis: Program Files altında' ($svc.PathName -like "*$install\SsayCare.Engine.exe*") "$($svc.PathName)"
    $reg = Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$service"
    Add-Check 'Servis: gecikmeli otomatik başlatma' ($reg.Start -eq 2 -and $reg.DelayedAutostart -eq 1) "Start=$($reg.Start) Delayed=$($reg.DelayedAutostart)"
    $expected = @('SeBackupPrivilege', 'SeChangeNotifyPrivilege', 'SeImpersonatePrivilege', 'SeRestorePrivilege')
    $privs = @($reg.RequiredPrivileges | Sort-Object)
    Add-Check 'Servis: ayrıcalık budaması' (($expected -join ',') -eq ($privs -join ',')) ($privs -join ',')
    $failure = & sc.exe qfailure $service | Out-String
    Add-Check 'Servis: hata sonrası yeniden başlatma' (([regex]::Matches($failure, 'RESTART')).Count -ge 3)

    $weak = (Get-Acl -LiteralPath $install).Access | Where-Object {
        $_.AccessControlType -eq 'Allow' -and
        $_.IdentityReference.Value -match 'Users|Everyone|Authenticated Users|INTERACTIVE' -and
        ($_.FileSystemRights.ToString() -match 'Write|Modify|FullControl|CreateFiles|AppendData')
    }
    Add-Check 'Kurulum dizini: standart kullanıcı yazamaz' ($null -eq $weak) (($weak | ForEach-Object { "$($_.IdentityReference):$($_.FileSystemRights)" }) -join '; ')
    Add-Check 'Başlat menüsü kısayolu' (Test-Path (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\SSAY Care.lnk'))

    # --- 2. Engine ve istemci doğrulaması -------------------------------------------------------------------------------
    $status = Wait-Engine
    Add-Check 'CLI: scc status (kurulu istemci kabul edilir)' ($status.Code -eq 0) "exit=$($status.Code)"
    $status.Output | Set-Content -Encoding utf8 (Join-Path $Results 'status.txt')

    $copy = 'C:\SsayCareCopy'
    Copy-Item -LiteralPath $install -Destination $copy -Recurse -Force
    $foreign = Invoke-Scc @('status') (Join-Path $copy 'scc.exe')
    Add-Check 'CLI: kurulum dizini dışındaki kopya reddedilir' ($foreign.Code -ne 0) "exit=$($foreign.Code)"
    Remove-Item -LiteralPath $copy -Recurse -Force
    $engineLog = Get-ChildItem (Join-Path $data 'Logs') -Filter 'engine-*.log' -ErrorAction SilentlyContinue | Get-Content -Raw
    Add-Check 'Engine günlüğü: ret nedeni yazıldı' ($engineLog -match 'not an installed SSAY Care application')

    # --- 3. Salt okuma raporlar --------------------------------------------------------------------------------------
    $health = Invoke-Scc @('health', '--format', 'json', '--output', (Join-Path $Results 'health.json'))
    Add-Check 'CLI: health (json)' ($health.Code -eq 0) "exit=$($health.Code)"
    $inventory = Invoke-Scc @('report', 'monitoring.inventory', '--format', 'json', '--output', (Join-Path $Results 'inventory.json'))
    Add-Check 'CLI: monitoring.inventory raporu' ($inventory.Code -eq 0) "exit=$($inventory.Code)"
    $security = Invoke-Scc @('report', 'security.status', '--format', 'html', '--output', (Join-Path $Results 'security.html'))
    Add-Check 'CLI: security.status raporu (html)' ($security.Code -eq 0) "exit=$($security.Code)"

    # --- 4. Kullanıcı kapsamı: uygula -> geri al -> durum aynı -----------------------------------------------------------
    $runMru = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\RunMRU'
    New-Item -Path $runMru -Force | Out-Null
    Set-ItemProperty -Path $runMru -Name 'a' -Value 'notepad\1'
    Set-ItemProperty -Path $runMru -Name 'MRUList' -Value 'a'
    $clean = Invoke-Scc @('clean', 'privacy.traces.registry', '--yes')
    $after = Get-ItemProperty -Path $runMru -ErrorAction SilentlyContinue
    Add-Check 'Kullanıcı: iz silme uygulandı' ($clean.Code -eq 0 -and $null -eq $after.a) "exit=$($clean.Code)"
    $id = Get-LatestChangeset 'privacy.traces.registry'
    $rollback = if ($id) { Invoke-Scc @('rollback', $id) } else { [pscustomobject]@{ Code = -1; Output = 'changeset bulunamadı' } }
    $restored = Get-ItemProperty -Path $runMru -ErrorAction SilentlyContinue
    Add-Check 'Kullanıcı: geri alma önceki değerleri getirdi' ($rollback.Code -eq 0 -and $restored.a -eq 'notepad\1' -and $restored.MRUList -eq 'a') "changeset=$id exit=$($rollback.Code)"

    # --- 5. Makine kapsamı: uygula -> geri al -> HKLM\SOFTWARE\Policies değerleri aynı ----------------------------------
    $before = Get-PolicyValues
    $apply = Invoke-Scc @('clean', 'privacy.policies.machine', '--yes')
    $changed = Get-PolicyValues
    Add-Check 'Makine: politikalar uygulandı' ($apply.Code -in 0, 4 -and $before -ne $changed) "exit=$($apply.Code)"
    $id = Get-LatestChangeset 'privacy.policies.machine'
    $rollback = if ($id) { Invoke-Scc @('rollback', $id) } else { [pscustomobject]@{ Code = -1; Output = 'changeset bulunamadı' } }
    $final = Get-PolicyValues
    if ($before -ne $final) {
        $before | Set-Content -Encoding utf8 (Join-Path $Results 'policies-before.txt')
        $final | Set-Content -Encoding utf8 (Join-Path $Results 'policies-after-rollback.txt')
    }
    Add-Check 'Makine: geri alma sonrası değerler uygulamadan önceki ile aynı' ($rollback.Code -eq 0 -and $before -eq $final) "changeset=$id exit=$($rollback.Code)"

    # --- 6. Hızlı temizlik -------------------------------------------------------------------------------------------
    $quick = Invoke-Scc @('quick-clean')
    Add-Check 'CLI: quick-clean' ($quick.Code -in 0, 4) "exit=$($quick.Code)"
    (Invoke-Scc @('history')).Output | Set-Content -Encoding utf8 (Join-Path $Results 'history.txt')

    # --- 7. Boşta performans bütçesi (temiz ortam) ---------------------------------------------------------------------
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Payload 'measure-idle.ps1') -TrayPath (Join-Path $install 'SsayCare.Tray.exe') -Seconds 60 *>&1 |
        Set-Content -Encoding utf8 (Join-Path $Results 'idle.txt')
    $idleCode = $LASTEXITCODE
    Add-Check 'Performans: tray boşta < %0,5 CPU ve < 60 MB' ($idleCode -eq 0) "exit=$idleCode (ayrıntı: idle.txt)"
    Get-Process -Name 'SsayCare.Tray', 'SsayCare' -ErrorAction SilentlyContinue | Stop-Process -Force

    # --- 8. Kaldırma (veri korunur) ----------------------------------------------------------------------------------
    & schtasks.exe /Create /TN $taskName /TR "`"$scc`" quick-clean --scheduled" /SC WEEKLY /D MON /ST 09:00 /F | Out-Null
    Add-Check 'Hazırlık: zamanlanmış görev oluşturuldu' ($LASTEXITCODE -eq 0)
    Copy-Item -LiteralPath (Join-Path $data 'Logs') -Destination (Join-Path $Results 'engine-logs-1') -Recurse -ErrorAction SilentlyContinue

    $code = Invoke-Msi "/x `"$($msi.FullName)`"" 'uninstall-1.log'
    Add-Check 'Kaldırma 1: msiexec /x' ($code -eq 0) "exit=$code"
    Add-Check 'Kaldırma 1: servis silindi' ($null -eq (Get-Service -Name $service -ErrorAction SilentlyContinue))
    & schtasks.exe /Query /TN $taskName 2>$null | Out-Null
    Add-Check 'Kaldırma 1: zamanlanmış görev silindi' ($LASTEXITCODE -ne 0)
    Add-Check 'Kaldırma 1: uygulama dosyaları silindi' (-not (Test-Path (Join-Path $install 'SsayCare.exe')))
    Add-Check 'Kaldırma 1: veri korundu (REMOVEDATA yok)' (Test-Path (Join-Path $data 'journal.db'))

    # --- 9. Yeniden kurulum: geçmiş korunmuş olmalı ---------------------------------------------------------------------
    $code = Invoke-Msi "/i `"$($msi.FullName)`"" 'install-2.log'
    Add-Check 'Yeniden kurulum' ($code -eq 0) "exit=$code"
    $status = Wait-Engine
    Add-Check 'Yeniden kurulum: geçmiş korundu' ($status.Code -eq 0 -and $null -ne (Get-LatestChangeset 'privacy.traces.registry'))

    # --- 10. REMOVEDATA=1 ve bağlantı noktası izlenmez ----------------------------------------------------------------
    $canary = 'C:\SsayCareCanary'
    New-Item -ItemType Directory -Force -Path $canary | Out-Null
    Set-Content -LiteralPath (Join-Path $canary 'keep.txt') -Value 'silinmemeli'
    New-Item -ItemType Directory -Force -Path (Join-Path $data 'Quarantine') | Out-Null
    & cmd.exe /d /c mklink /J "$data\Quarantine\junction-test" $canary | Out-Null
    & cmd.exe /d /c mklink "$data\link-test.txt" "$canary\keep.txt" | Out-Null
    Add-Check 'Hazırlık: veri klasöründe junction ve symlink' ((Test-Path "$data\Quarantine\junction-test\keep.txt") -and (Test-Path "$data\link-test.txt"))
    Copy-Item -LiteralPath (Join-Path $data 'Logs') -Destination (Join-Path $Results 'engine-logs-2') -Recurse -ErrorAction SilentlyContinue

    $code = Invoke-Msi "/x `"$($msi.FullName)`" REMOVEDATA=1" 'uninstall-2.log'
    Add-Check 'Kaldırma 2: msiexec /x REMOVEDATA=1' ($code -eq 0) "exit=$code"
    Add-Check 'Kaldırma 2: veri klasörü silindi' (-not (Test-Path $data))
    Add-Check 'Kaldırma 2: junction/symlink hedefi korundu' ((Get-Content -LiteralPath (Join-Path $canary 'keep.txt') -ErrorAction SilentlyContinue) -eq 'silinmemeli')
}
catch {
    Add-Check 'Beklenmeyen hata' $false $_.ToString()
}
finally {
    $failed = @($script:checks | Where-Object { -not $_.Passed }).Count
    $lines = @('# SSAY Care Sandbox doğrulaması', '', "Tarih: $(Get-Date -Format s)", "Windows: $([Environment]::OSVersion.VersionString)", "MSI: $($msi.Name)", '',
        "Sonuç: $($script:checks.Count - $failed) / $($script:checks.Count) geçti", '', '| Sonuç | Denetim | Ayrıntı |', '|---|---|---|')
    $lines += $script:checks | ForEach-Object { '| {0} | {1} | {2} |' -f ($(if ($_.Passed) { 'PASS' } else { 'FAIL' })), $_.Name, ($_.Detail -replace '\|', '/' -replace "`r?`n", ' ') }
    $lines | Set-Content -Encoding utf8 (Join-Path $Results 'results.md')
    $script:checks | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Results 'results.json')
    Set-Content -Encoding ascii (Join-Path $Results 'DONE') -Value $failed
    Stop-Transcript | Out-Null
}
exit $failed
