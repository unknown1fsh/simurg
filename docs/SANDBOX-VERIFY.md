# Sandbox doğrulaması (uçtan uca kurulum)

Kurulum, servis yapılandırması, uygula/geri al döngüsü, boşta performans bütçesi ve temiz kaldırma **yalnızca Windows
Sandbox içinde** doğrulanır (CLAUDE.md §10.2: geliştirme makinesinde yıkıcı entegrasyon testi çalıştırılmaz).

## Gereksinimler

- Windows 11 Pro / Enterprise, "Windows Korumalı Alanı" (Windows Sandbox) özelliği açık.
- .NET 10 SDK (MSI derlemesi için; ilk derlemede WiX paketleri NuGet'ten indirilir).

## Çalıştırma

```powershell
powershell -ExecutionPolicy Bypass -File sandbox\verify\prepare.ps1 -Launch
```

`prepare.ps1` ana makinede hiçbir şeyi değiştirmez:

1. `scripts\build-installer.ps1` ile MSI'ı üretir.
2. `sandbox\verify-out\payload` klasörünü hazırlar: MSI, `verify.ps1` ve `measure-idle.ps1`. Bu klasör Sandbox'a salt
   okunur bağlanır.
3. `sandbox\verify-out\results` klasörünü hazırlar. Sandbox buraya yazar.
4. Mutlak yollarla `sandbox\verify-out\SsayCare.Verify.wsb` yazar. Sandbox'ın ağı kapalıdır.

Sandbox açılınca `verify.ps1` kendiliğinden başlar ve yaklaşık 10-35 dakika sürer (çoğu DISM). Bittiğinde `results\DONE` dosyası
oluşur; içinde başarısız denetim sayısı yazar. Sandbox kapatılınca içindeki her şey silinir.

## Sandbox olmadan: GitHub Actions

Sandbox açılamıyorsa aynı betik `.github/workflows/verify-install.yml` ile tek kullanımlık bir Windows 11 (ARM64)
makinesinde çalışır. Bir `verify/**` dalına gönderince başlar (ana dala girdikten sonra elle de başlatılabilir):

```powershell
git push origin HEAD:refs/heads/verify/deneme
```

Sonuç tablosu çalıştırmanın özetinde, günlükler `results` çıktısındadır. Boşta performans ölçümü burada atlanır.

## Denetimler

| Bölüm | Denetim |
|---|---|
| Kurulum | `msiexec /i` başarılı; servis LocalSystem, Program Files altında, gecikmeli otomatik başlatma; yalnızca 5 ayrıcalık; hata sonrası yeniden başlatma; kurulum dizinine standart kullanıcı yazamaz; Başlat menüsü kısayolu |
| İstemci doğrulaması | Kurulu `scc.exe` kabul edilir. Kurulum dizini dışına kopyalanan `scc.exe` reddedilir ve ret nedeni Engine günlüğüne yazılır (ADR-0011) |
| Raporlar | `health` (json), `monitoring.inventory` (json), `security.status` (html) |
| Kullanıcı kapsamı | `RunMRU` değerleri eklenir → `privacy.traces.registry` uygulanır → silindiği görülür → `rollback` → değerler aynen geri gelir |
| Makine kapsamı | `HKLM\SOFTWARE\Policies` değerleri kaydedilir → `privacy.policies.machine` → değişti → `rollback` → değerler uygulama öncesiyle aynı |
| Hızlı temizlik | `scc quick-clean` |
| Sistem zayıflatma | Safe araçlar gerçek Engine ile çalışır. Low araçlar geri yükleme noktası olmadığından reddedilir; DISM ve `powercfg` ayrıca Engine ile aynı ayrıcalık listesine sahip geçici bir servisten denenir. Yönetici olarak da başarısızsa `SKIP` (ortam desteklemiyor) |
| Performans | Tray boşta 60 sn: < %0,5 CPU, < 60 MB private bytes (temiz ortam, ADR-0017) |
| Kaldırma 1 | Servis, zamanlanmış görev, uygulama dosyaları silinir; `%ProgramData%\SsayCare` korunur |
| Yeniden kurulum | Önceki geçmiş (journal) korunmuştur |
| Kaldırma 2 | `REMOVEDATA=1` ile veri klasörü silinir; içine konan junction ve symlink'in hedefindeki dosya silinmez |

## Sonuçlar

- `results.md`: denetim tablosu (PASS/FAIL/SKIP ve ayrıntı). `results.json` aynı veriyi makine için tutar.
- `console.log`: tam konsol çıktısı.
- `install-*.log`, `uninstall-*.log`: ayrıntılı MSI günlükleri.
- `engine-logs-*`: Engine günlükleri.
- `idle.txt`: performans ölçümü.
- `health.json`, `inventory.json`, `security.html`, `history.txt`: CLI çıktıları.

## Bilinen sınırlar

- Sandbox'ta GPU ve pil yoktur. Envanter bu bölümleri boş ya da "bilinmiyor" gösterebilir.
- Sistem Koruması Sandbox'ta kapalıdır. Geri yükleme noktası isteyen (makine kapsamlı Low+ araçlar, Moderate+) eylemler burada uygulanamaz.
- Sandbox'ta hazırda bekletme donanım desteği olmayabilir; o zaman `SKIP` görünür ve gerçek makinede elle denenmelidir.
- MSI imzasızsa Engine yalnızca dizin denetimi yapar. İmzalı derlemede istemcinin Engine ile aynı imzacıya sahip olması
  ayrıca denetlenir. Bunu doğrulamak için imzalı bir sürüm MSI'ı gerekir.
