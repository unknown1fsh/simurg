# Simurg uçtan uca kurulum doğrulaması. YALNIZCA Windows Sandbox / tek kullanımlık VM içinde çalışır: servis kurar,
# HKLM politikalarını değiştirip geri alır, kaldırır. Ana makinede çalıştırılmaz (CLAUDE.md §10.2).
# Sonuçlar C:\SsayCareResults altına yazılır (ana makinede sandbox\verify-out\results). Bkz. docs/SANDBOX-VERIFY.md.
param(
    [string]$Payload = 'C:\SsayCareVerify',
    [string]$Results = 'C:\SsayCareResults',
    # Paylaşılan CI makinesinde boşta CPU ölçümü anlamlı değildir.
    [switch]$SkipIdle
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force -Path $Results | Out-Null
Start-Transcript -Path (Join-Path $Results 'console.log') -Force | Out-Null

$script:checks = [System.Collections.Generic.List[object]]::new()
$install = Join-Path $env:ProgramFiles 'Simurg'
$scc = Join-Path $install 'scc.exe'
$data = Join-Path $env:ProgramData 'SsayCare'
$service = 'SsayCareEngine'
$taskName = '\Simurg\Quick Clean'

function Add-Check([string]$Name, [bool]$Passed, [string]$Detail = '') {
    $script:checks.Add([pscustomobject]@{ Name = $Name; Passed = $Passed; Skipped = $false; Detail = $Detail })
    $mark = if ($Passed) { 'PASS' } else { 'FAIL' }
    Write-Host ("[{0}] {1} {2}" -f $mark, $Name, $Detail)
}

# Ortam aracı desteklemiyor: ne başarı ne hata. Sonuçta ayrı sayılır.
function Add-Skip([string]$Name, [string]$Detail) {
    $script:checks.Add([pscustomobject]@{ Name = $Name; Passed = $false; Skipped = $true; Detail = $Detail })
    Write-Host ("[SKIP] {0} {1}" -f $Name, $Detail)
}

# Komutu geçici bir LocalSystem servisinden, verilen ayrıcalık listesiyle çalıştırır: Engine'in alt süreçleriyle aynı jeton.
# cmd.exe servis olmadığından SCM onu sonlandırır; asıl iş "start" ile ayrılan ve jetonu devralan alt süreçtedir.
function Invoke-AsEngineToken([string]$Name, [string]$Command, [string[]]$Privileges, [int]$TimeoutSeconds) {
    $probe = 'SimurgPrivilegeProbe'
    $dir = 'C:\SimurgProbe'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $script = Join-Path $dir "$Name.cmd"
    $exitFile = Join-Path $dir "$Name.exit"
    $log = Join-Path $dir "$Name.log"
    Remove-Item -LiteralPath $exitFile -ErrorAction SilentlyContinue
    @(
        '@echo off'
        "whoami /priv > `"$log`""
        "$Command >> `"$log`" 2>&1"
        "> `"$exitFile.tmp`" echo %errorlevel%"
        "move /y `"$exitFile.tmp`" `"$exitFile`" > nul"
    ) | Set-Content -Encoding ascii -LiteralPath $script
    New-Service -Name $probe -BinaryPathName "$env:SystemRoot\System32\cmd.exe /d /c start /b cmd.exe /d /c $script" -StartupType Manual | Out-Null
    try {
        & sc.exe privs $probe ($Privileges -join '/') | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc privs: $LASTEXITCODE" }
        & sc.exe start $probe | Out-Null
        $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
        while (-not (Test-Path -LiteralPath $exitFile) -and (Get-Date) -lt $deadline) { Start-Sleep -Seconds 2 }
        if (-not (Test-Path -LiteralPath $exitFile)) { return $null }
        return [int](Get-Content -LiteralPath $exitFile -TotalCount 1)
    }
    finally {
        & sc.exe delete $probe | Out-Null
        for ($i = 0; $i -lt 30 -and (Get-Service -Name $probe -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Seconds 1 }
        Copy-Item -LiteralPath $log -Destination (Join-Path $Results "probe-$Name.log") -ErrorAction SilentlyContinue
    }
}

# Engine jetonuyla başarısızsa aynı komut tam yetkili yönetici olarak denenir: o da başarısızsa neden ayrıcalık değil ortamdır.
function Test-SlimTool([string]$Name, [string]$Title, [string]$Command, [string[]]$Privileges, [int]$TimeoutSeconds = 120) {
    $code = Invoke-AsEngineToken $Name $Command $Privileges $TimeoutSeconds
    if ($code -eq 0) { Add-Check $Title $true 'exit=0'; return }
    if ($null -eq $code) { Add-Check $Title $false "$TimeoutSeconds sn içinde bitmedi"; return }
    & cmd.exe /d /c "$Command > `"$(Join-Path $Results "control-$Name.log")`" 2>&1"
    $control = $LASTEXITCODE
    if ($control -eq 0) { Add-Check $Title $false "Engine jetonu exit=$code, yönetici exit=0: ayrıcalık eksik" }
    else { Add-Skip $Title "Sandbox desteklemiyor: Engine jetonu exit=$code, yönetici exit=$control" }
}

# PowerShell 5.1, 'Stop' altında yönlendirilen her stderr satırını istisnaya çevirir; araçlar bu kapsamda çağrılır.
function Invoke-Native([scriptblock]$Block) {
    $ErrorActionPreference = 'Continue'
    & $Block
}

function Invoke-Msi([string]$Arguments, [string]$Log) {
    $p = Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList "$Arguments /qn /norestart /l*v `"$(Join-Path $Results $Log)`"" -Wait -PassThru
    return $p.ExitCode
}

function Invoke-Scc([string[]]$Arguments, [string]$Exe = $scc) {
    $ErrorActionPreference = 'Continue'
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

$msi = Get-ChildItem -LiteralPath $Payload -Filter 'Simurg-*.msi' | Select-Object -First 1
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
    Add-Check 'Servis: Program Files altında' ($svc.PathName -like "*$install\Simurg.Engine.exe*") "$($svc.PathName)"
    $reg = Get-ItemProperty "HKLM:\SYSTEM\CurrentControlSet\Services\$service"
    Add-Check 'Servis: gecikmeli otomatik başlatma' ($reg.Start -eq 2 -and $reg.DelayedAutostart -eq 1) "Start=$($reg.Start) Delayed=$($reg.DelayedAutostart)"
    $expected = @('SeBackupPrivilege', 'SeChangeNotifyPrivilege', 'SeCreatePagefilePrivilege', 'SeImpersonatePrivilege', 'SeRestorePrivilege')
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
    Add-Check 'Başlat menüsü kısayolu' (Test-Path (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\Simurg.lnk'))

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
    Add-Check 'Engine günlüğü: ret nedeni yazıldı' ($engineLog -match 'not an installed Simurg application')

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

    # --- 6b. Sistem zayıflatma (ADR-0024 §1) ---------------------------------------------------------------------------
    # Safe araçlar gerçek Engine üzerinden. Low araçlar geri yükleme noktası ister ve Sandbox'ta Sistem Koruması yoktur:
    # Engine'in onları reddettiği, araçların da Engine ayrıcalıklarıyla çalıştığı ayrı ayrı denetlenir.
    $download = Join-Path $env:SystemRoot 'SoftwareDistribution\Download'
    $marker = Join-Path $download 'simurg-test\package.cab'
    if (Get-Service -Name 'wuauserv' -ErrorAction SilentlyContinue) {
        New-Item -ItemType Directory -Force -Path (Split-Path $marker) | Out-Null
        Set-Content -LiteralPath $marker -Value 'x'
        $r = Invoke-Scc @('clean', 'toolbox.slim.update-downloads', '--include', 'run', '--yes')
        $r.Output | Set-Content -Encoding utf8 (Join-Path $Results 'slim-update-downloads.txt')
        Add-Check 'Zayıflatma: güncelleme indirmeleri silindi' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $marker) -and (Test-Path -LiteralPath $download)) "exit=$($r.Code)"
    }
    else { Add-Skip 'Zayıflatma: güncelleme indirmeleri silindi' 'Windows Update servisi bu ortamda yok' }

    $r = Invoke-Scc @('clean', 'toolbox.slim.delivery-optimization', '--include', 'run', '--yes')
    $r.Output | Set-Content -Encoding utf8 (Join-Path $Results 'slim-delivery-optimization.txt')
    if ($r.Code -eq 0) { Add-Check 'Zayıflatma: Delivery Optimization önbelleği' $true 'exit=0' }
    else {
        Invoke-Native { & powershell.exe -NoProfile -NonInteractive -Command "`$ErrorActionPreference='Stop'; Delete-DeliveryOptimizationCache -Force" *> (Join-Path $Results 'control-delivery-optimization.log') }
        $control = $LASTEXITCODE
        if ($control -eq 0) { Add-Check 'Zayıflatma: Delivery Optimization önbelleği' $false "Engine exit=$($r.Code), yönetici exit=0" }
        else { Add-Skip 'Zayıflatma: Delivery Optimization önbelleği' "Sandbox desteklemiyor: Engine exit=$($r.Code), yönetici exit=$control" }
    }

    $r = Invoke-Scc @('clean', 'toolbox.slim.component-store', '--include', 'run', '--yes')
    $r.Output | Set-Content -Encoding utf8 (Join-Path $Results 'slim-component-store.txt')
    Add-Check 'Zayıflatma: Low araç geri yükleme noktası yoksa reddedilir (3), varsa çalışır (0)' ($r.Code -in 0, 3) "exit=$($r.Code)"

    Test-SlimTool 'dism' 'Zayıflatma: DISM Engine ayrıcalıklarıyla çalışır' "$env:SystemRoot\System32\dism.exe /Online /Cleanup-Image /StartComponentCleanup" $privs 1800
    Test-SlimTool 'hibernate-on' 'Zayıflatma: hazırda bekletme açılır' "$env:SystemRoot\System32\powercfg.exe /hibernate on" $privs
    Test-SlimTool 'hibernate-off' 'Zayıflatma: hazırda bekletme kapanır' "$env:SystemRoot\System32\powercfg.exe /hibernate off" $privs

    # --- 7. Boşta performans bütçesi (temiz ortam) ---------------------------------------------------------------------
    if ($SkipIdle) { Add-Skip 'Performans: tray boşta < %0,5 CPU ve < 60 MB' 'CI makinesinde ölçülmez' }
    else {
        Invoke-Native {
            & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Payload 'measure-idle.ps1') -TrayPath (Join-Path $install 'Simurg.Tray.exe') -Seconds 60 *>&1 |
                Set-Content -Encoding utf8 (Join-Path $Results 'idle.txt')
        }
        $idleCode = $LASTEXITCODE
        Add-Check 'Performans: tray boşta < %0,5 CPU ve < 60 MB' ($idleCode -eq 0) "exit=$idleCode (ayrıntı: idle.txt)"
    }
    Get-Process -Name 'Simurg.Tray', 'Simurg' -ErrorAction SilentlyContinue | Stop-Process -Force

    # --- 8. Kaldırma (veri korunur) ----------------------------------------------------------------------------------
    & schtasks.exe /Create /TN $taskName /TR "\`"$scc\`" quick-clean --scheduled" /SC WEEKLY /D MON /ST 09:00 /F | Out-Null
    $taskCreated = $LASTEXITCODE -eq 0
    Add-Check 'Hazırlık: zamanlanmış görev oluşturuldu' $taskCreated
    Copy-Item -LiteralPath (Join-Path $data 'Logs') -Destination (Join-Path $Results 'engine-logs-1') -Recurse -ErrorAction SilentlyContinue

    $code = Invoke-Msi "/x `"$($msi.FullName)`"" 'uninstall-1.log'
    Add-Check 'Kaldırma 1: msiexec /x' ($code -eq 0) "exit=$code"
    Add-Check 'Kaldırma 1: servis silindi' ($null -eq (Get-Service -Name $service -ErrorAction SilentlyContinue))
    Invoke-Native { & schtasks.exe /Query /TN $taskName 2>$null | Out-Null }
    Add-Check 'Kaldırma 1: zamanlanmış görev silindi' ($taskCreated -and $LASTEXITCODE -ne 0)
    Add-Check 'Kaldırma 1: uygulama dosyaları silindi' (-not (Test-Path (Join-Path $install 'Simurg.exe')))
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
    $failed = @($script:checks | Where-Object { -not $_.Passed -and -not $_.Skipped }).Count
    $skipped = @($script:checks | Where-Object { $_.Skipped }).Count
    $lines = @('# Simurg Sandbox doğrulaması', '', "Tarih: $(Get-Date -Format s)", "Windows: $([Environment]::OSVersion.VersionString)", "MSI: $($msi.Name)", '',
        "Sonuç: $($script:checks.Count - $failed - $skipped) geçti, $failed başarısız, $skipped atlandı (ortam desteklemiyor)", '', '| Sonuç | Denetim | Ayrıntı |', '|---|---|---|')
    $lines += $script:checks | ForEach-Object { '| {0} | {1} | {2} |' -f ($(if ($_.Skipped) { 'SKIP' } elseif ($_.Passed) { 'PASS' } else { 'FAIL' })), $_.Name, ($_.Detail -replace '\|', '/' -replace "`r?`n", ' ') }
    $lines | Set-Content -Encoding utf8 (Join-Path $Results 'results.md')
    $script:checks | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $Results 'results.json')
    Set-Content -Encoding ascii (Join-Path $Results 'DONE') -Value $failed
    Stop-Transcript | Out-Null
}
exit $failed
