# Tray sürecinin (yüzen buton + bildirim alanı) boşta maliyetini ölçer (CLAUDE.md §7 performans bütçesi, ADR-0021 §10).
# Bütçe: < %0,5 CPU (tüm çekirdeklere göre) ve < 60 MB private bytes. Sistemde hiçbir şey değiştirmez; tray çalışmıyorsa
# derleme çıktısından başlatır ve ölçümden sonra yalnızca kendi başlattığı süreci kapatır.
# Çıkış kodu: 0 bütçe içinde, 1 bütçe aşıldı, 2 tray bulunamadı/başlatılamadı.
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateRange(10, 3600)]
    [int]$Seconds = 60,
    [ValidateRange(0, 300)]
    [int]$WarmupSeconds = 15,
    [double]$CpuBudgetPercent = 0.5,
    [double]$PrivateBudgetMB = 60,
    # Kurulu bir tray'i ölçmek için (ör. Sandbox doğrulaması); verilmezse derleme çıktısı kullanılır.
    [string]$TrayPath
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$started = $false

$tray = Get-Process -Name 'SsayCare.Tray' -ErrorAction SilentlyContinue | Where-Object { $_.SessionId -eq (Get-Process -Id $PID).SessionId } | Select-Object -First 1
if ($null -eq $tray) {
    $exe = if ($TrayPath) { $TrayPath } else { Join-Path $root "src\SsayCare.Tray\bin\$Configuration\net10.0-windows10.0.19041.0\SsayCare.Tray.exe" }
    if (-not (Test-Path -LiteralPath $exe)) {
        Write-Error "Tray bulunamadı: $exe. Önce 'dotnet build -c $Configuration' çalıştırın."
        exit 2
    }

    $tray = Start-Process -FilePath $exe -PassThru
    $started = $true
}

try {
    Write-Host "Ölçülen süreç: $($tray.ProcessName) (PID $($tray.Id)); ısınma $WarmupSeconds sn, ölçüm $Seconds sn."
    Start-Sleep -Seconds $WarmupSeconds
    $tray.Refresh()
    if ($tray.HasExited) {
        Write-Error 'Tray süreci ölçüm başlamadan çıktı.'
        exit 2
    }

    $cpuStart = $tray.TotalProcessorTime
    $wall = [Diagnostics.Stopwatch]::StartNew()
    $peakPrivate = 0L
    while ($wall.Elapsed.TotalSeconds -lt $Seconds) {
        Start-Sleep -Seconds 1
        $tray.Refresh()
        $peakPrivate = [Math]::Max($peakPrivate, $tray.PrivateMemorySize64)
    }

    $tray.Refresh()
    $cpuPercent = ($tray.TotalProcessorTime - $cpuStart).TotalMilliseconds / ($wall.Elapsed.TotalMilliseconds * [Environment]::ProcessorCount) * 100
    $privateMB = $peakPrivate / 1MB
    $result = [pscustomobject]@{
        CpuPercent       = [Math]::Round($cpuPercent, 3)
        CpuBudget        = $CpuBudgetPercent
        PeakPrivateMB    = [Math]::Round($privateMB, 1)
        PrivateBudgetMB  = $PrivateBudgetMB
        WorkingSetMB     = [Math]::Round($tray.WorkingSet64 / 1MB, 1)
        Seconds          = $Seconds
    }
    $result | Format-List | Out-String | Write-Host

    # Pencere açan her sürece enjekte edilen üçüncü taraf kancalar (ör. ekran kaplaması, kayıt yazılımı) bütçeyi bizim
    # kodumuzdan bağımsız şişirir (ADR-0017). Sonucu yorumlayabilmek için Windows, .NET ve uygulama dizini dışındaki
    # modüller listelenir. Bütçe temiz ortamda (Windows Sandbox / temiz VM) doğrulanır.
    $trusted = @($env:SystemRoot, (Split-Path -Parent $tray.Path), (Join-Path $env:ProgramFiles 'dotnet'))
    $foreign = $tray.Modules | Where-Object {
        $path = $_.FileName
        -not ($trusted | Where-Object { $path.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) })
    }
    if ($foreign) {
        Write-Host 'Uyarı: süreçte uygulamaya ait olmayan modüller var; ölçüm bu ortamda bütçeyi aşabilir:' -ForegroundColor Yellow
        $foreign | ForEach-Object { Write-Host ('  {0} ({1:N1} MB)' -f $_.FileName, ($_.ModuleMemorySize / 1MB)) }
    }

    if ($cpuPercent -ge $CpuBudgetPercent -or $privateMB -ge $PrivateBudgetMB) {
        Write-Host 'BÜTÇE AŞILDI' -ForegroundColor Red
        exit 1
    }

    Write-Host 'Bütçe içinde.' -ForegroundColor Green
    exit 0
}
finally {
    if ($started -and -not $tray.HasExited) {
        # Yalnızca bu betiğin başlattığı tray kapatılır.
        $tray.CloseMainWindow() | Out-Null
        if (-not $tray.WaitForExit(3000)) {
            Stop-Process -Id $tray.Id
        }
    }
}
