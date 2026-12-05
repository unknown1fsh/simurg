# ADR-0021: Otomasyon, kural motoru, sağlık skoru ve paketleme (Faz 5)

- Durum: Kabul edildi
- Tarih: 2026-12-05
- İlgili: ADR-0005 (komut whitelist), ADR-0012 (paketleme), ADR-0013 (taklit modeli), ADR-0020

## Bağlam

Faz 5 kapsamı (CLAUDE.md §11):
- zamanlayıcı, profiller, CLI raporları;
- kural motoru ve winapp2.ini içe aktarıcı;
- sağlık skoru ve trendler;
- MSIX paketleme, imzalama pipeline'ı, performans bütçesi doğrulaması.

Faz 4'ten devredilenler: İzleme sayfası, süreç listesi, dosya kilit çözücü, Windows Sandbox başlatıcı, kaldırıcıda Store
uygulamaları.

Bu fazın en riskli kısmı kural motorudur: kural, "şu klasörü sil" demektir. Kural dosyasını kullanıcı
değiştirebiliyorsa ve SYSTEM olarak çalışan Engine onu uyguluyorsa, bu doğrudan yerel yetki yükseltmedir (LPE).

## Karar

### 1. Kural motoru (`SsayCare.Rules`)

- Yeni proje `SsayCare.Rules` yalnızca Core'a bağlıdır: kural modeli, katı JSON okuyucu, yerleşik kural paketi ve
  winapp2.ini dönüştürücü.
- Kural: kimlik, başlık/neden anahtarı, risk, mod (sil/karantina), kökler, desenler, alt klasör, asgari yaş, engelleyen
  süreçler.
- **Kök mutlak yol değildir:** `{ "base": "LocalAppData" | "RoamingAppData", "path": "göreli\\yol" }`. Göreli yol
  `..` içeremez, köklü olamaz; desen yol ayırıcı içeremez. Böylece bir kural çağıranın `AppData` klasörü dışına
  çıkamaz. Bu, ADR-0013'ün `CurrentUser` kök kuralıyla aynıdır ve Engine bunu yeniden denetler (`IPathPolicy`).
- **Yerleşik paket, derlemeye gömülü kaynaktır** (`Rules/apps.json`). Diskte değiştirilebilir bir dosya yoktur;
  imzalı ikilinin parçasıdır. İlk paket: Discord, Teams (yeni/klasik), Slack, Spotify, Steam (kullanıcı web önbelleği),
  VS Code önbellekleri. Office belge önbelleği bilinçli olarak yoktur: senkronlanmamış belge içerebilir.
- Eylem `cleaning.apps`: Safe, kullanıcı kapsamı, doğrudan silme, Hızlı Temizlik'e dâhil değil (ilk sürüm).
- Trade-off: mevcut kod içi hedefler (Temp, tarayıcı, geliştirici) JSON'a taşınmadı. Taşıma, testli çalışan kodu
  yeniden yazmak demektir (CLAUDE.md §12.6); yeni hedefler JSON ile gelir, taşıma ayrı bir iş olarak bırakılır.

### 2. winapp2.ini içe aktarıcı

- Dönüştürme **istemcide** (kullanıcı süreci) yapılır; kullanıcı dosyayı kendisi seçer. Sonuç
  `%LOCALAPPDATA%\SsayCare\rules\imported.json` dosyasına yazılır. IPC'ye yol ya da kural gönderilmez.
- Yalnızca güvenle çevrilebilen girdiler alınır, gerisi gerekçesiyle raporlanır:
  - `FileKeyN` kökü `%LocalAppData%`, `%AppData%` ya da `%UserProfile%\AppData\Local|Roaming` olmalı. Program Files,
    Windows, ProgramData ve sürücü kökleri alınmaz (Engine bunları SYSTEM olarak taşırdı).
  - `RegKeyN` hiç alınmaz (registry modülü yalnızca doğrulanabilir kategorilerdir, §6.3).
  - `ExcludeKeyN` içeren girdi bütünüyle alınmaz: dışlamayı yok saymak, kuralın niyetinden fazlasını siler.
  - `RECURSE` / `REMOVESELF` desteklenir; `REMOVESELF` klasörü silmek yerine içeriğini temizler.
- Eylem `cleaning.imported`: kullanıcı kapsamı, **Moderate**, karantina, önizleme zorunlu, hiçbir bulgu varsayılan
  seçili değil (Core kuralı). Moderate olduğu için geri yükleme noktası istenir (Core değişmezi).
- Engine dosyayı çağıranın kimliğiyle (taklitli analiz) ve çağıranın `LocalAppData`'sından okur, 4 MB ve 2000 kural
  sınırıyla, aynı katı okuyucuyla yeniden doğrular. Dosyaya güvenilmez.

### 3. Sağlık skoru (`docs/SCORING.md`)

- Core'da saf fonksiyon `HealthScoring.Score(inputs)`: 100'den başlar, her kesinti kaynağıyla listelenir
  ("-15: Gerçek zamanlı koruma kapalı").
- Girdiler: güvenlik durumu raporu, güncelleme durumu raporu, geri yükleme koruması, yarım kalmış changeset'ler,
  güvenli temizlenebilir alan.
- **Bilinmeyen bir öğe puan düşürmez**, ama "bilinmiyor" olarak listelenir. Ölçülmeyeni cezalandırmak da, ödüllendirmek de
  uydurmadır.
- Ağırlıklar `docs/SCORING.md` dosyasında belgelenir ve bir test, belgedeki tabloyla koddaki tablonun aynı olduğunu
  denetler.
- IPC v4: `health.get`.

### 4. Metrik geçmişi

- Engine, ayrı SQLite veritabanında (`%ProgramData%\SsayCare\metrics.db`) saatte en fazla bir kez örnek kaydeder:
  - sistem sürücüsü boş alanı;
  - başlangıç öğesi sayısı;
  - son açılış süresi (Event ID 100, `Microsoft-Windows-Diagnostics-Performance/Operational`);
  - süreç sayısı;
  - commit edilmiş bellek.
- 90 günden eski örnekler silinir. IPC v4: `metrics.history` (gün: 1–90).
- Ölçülemeyen alan `null` olarak kaydedilir; uydurma değer yazılmaz.

### 5. Profiller

- Profil, eylem kimlikleri listesidir. Yerleşik profiller Engine'de sabittir: Güvenli (Hızlı Temizlik listesi),
  Dengeli, Oyuncu, Geliştirici.
- Özel profiller istemcide JSON olarak içe/dışa aktarılır. İçe aktarılan her kimlik katalogda olmalıdır; olmayanlar
  düşürülür.
- Profil çalıştırmak, normal Analiz → Önizle → Uygula akışıdır ve **yalnızca varsayılan seçimleri** uygular. Varsayılan
  seçim zaten Low ve altıyla sınırlıdır (Core kuralı); profil bu sınırı aşamaz.

### 6. Zamanlanmış bakım

- İstemci, **kullanıcı adına** bir Görev Zamanlayıcı görevi oluşturur (`schtasks /Create /XML`); yönetici gerekmez.
- Görev `scc.exe quick-clean --scheduled` çalıştırır. Engine `maintenance.quick-clean` listesi zaten yalnızca Safe ve
  kullanıcı kapsamlıdır (Faz 1). Zamanlanmış çalıştırma bundan fazlasını yapamaz.
- Tetikleyiciler: haftalık, oturum açılışı ya da boşta kalma. XML sabit bir şablondur; değişken olan yalnızca
  tetikleyici türü ve saattir.
- Safe dışı öneriler otomatik çalışmaz. Zamanlanmış çalıştırma, yalnızca sonucu bir kayıt dosyasına yazar.

### 7. CLI

- Yeni komutlar:
  - `scc quick-clean`;
  - `scc clean --profile <id>`;
  - `scc health [--json]`;
  - `scc report <id> --format text|json|html [--output dosya]`.
- HTML raporu dış kaynak (script, font, görsel) içermez ve tüm metni HTML-kaçışlı yazar.
- Çıkış kodları `docs/CLI.md` dosyasında belgelenir: 0 başarı, 1 kullanım, 2 Engine yok, 3 komut reddedildi,
  4 kısmen başarılı.

### 8. İzleme

- **Gerçek zamanlı:** CPU, bellek, disk ve ağ kullanımı istemcide ölçülür (`GetSystemTimes`, `GlobalMemoryStatusEx`,
  PDH). Örnekleme 2 saniyede birdir ve sayfa görünmezken durur.
- **Sıcaklık, fan ve saat hızları bu fazda yok.** LibreHardwareMonitor'ün güncel sürümü PawnIO sürücüsünün kurulmasını
  ister. Bu, yönetici gerektiren ayrı bir kurulum adımıdır ve opsiyonel modül olarak sonraya bırakılır. WinRing0
  hiçbir koşulda kullanılmaz.
- **Donanım envanteri** Engine raporudur (`monitoring.inventory`, yeni `SsayCare.Modules.Monitoring`): WMI ile
  işlemci, ekran kartı, bellek modülleri, anakart, BIOS, diskler ve pil. Her bölüm ayrı okunur; okunamayan bölüm
  "bilinmiyor" olur. Tek uyarı pil yıpranmasıdır (VARSAYIM: tam şarj kapasitesi tasarımın %60'ının altında).
- **Süreç listesi:** ad, PID, üst süreç, yol, bellek ve CPU; kullanıcı yetkisiyle.
- **Kaynak sömüren süreç uyarısı** tray sürecindedir ve **varsayılan kapalıdır** (tray'in boşta bütçesi kullanıcı
  istemeden harcanmaz). Açıksa 30 saniyede bir örnekler; CPU eşiği kesintisiz N dakika aşılmalıdır, bellek için tek örnek
  yeter. Aynı süreç aynı nedenle saatte en fazla bir kez bildirilir. Hiçbir süreç kapatılmaz.

### 9. Faz 4'ten devredilen araçlar

- **Dosya kilit çözücü:** Restart Manager API (`RmGetList`) ile kilitleyen süreç gösterilir. Handle zorla kapatılmaz.
- **Windows Sandbox başlatıcı:** `WindowsSandbox.exe` varsa başlatır, yoksa nasıl açılacağını söyler.
- **Kaldırıcı:** Store uygulamaları listelenir. Kaldırma yalnızca geçerli kullanıcı içindir.
- **Hosts düzenleyici yine ertelendi.** Yönetici yazımı gerektirir; Engine'e serbest metin taşır. Kazancı, saldırı
  yüzeyini karşılamıyor.

### 10. Paketleme ve imzalama

- **MSIX kanalı açılmıyor** (ADR-0012 prototip kararı). Paketli servis `localSystemServices` kısıtlı yeteneğini ve
  Store dışı dağıtımda kurumsal yan yükleme ayarlarını ister. Servis ACL'i ve kurtarma ayarları da üzerinde kontrol
  azalır.
- **WiX v6 MSI** (`installer/`, NuGet SDK ile `dotnet build`):
  - App, Tray, CLI ve Engine servisi;
  - Başlat menüsü kısayolu;
  - temiz kaldırma: servis ve görevler. ProgramData ile karantina kullanıcı onayıyla silinir; varsayılan olarak
    tutulur.
- **Portable ZIP bu fazda üretilmedi.** Servis olmadan raporların ve temizliğin hiçbiri çalışmaz; yarım çalışan bir
  paket yerine yalnızca MSI dağıtılır.
- Servis ayrıcalık budaması ve gecikmeli başlatma MSI'ın `ServiceConfig` tablosuyla değil, servis başlamadan önce
  `sc.exe` ile uygulanır: WiX, MsiServiceConfig'in Windows Installer SDK'da "beklendiği gibi çalışmayabilir" diye
  belgelendiğini bildirir (WIX1149). Budama başarısız olursa kurulum geri alınır.
- Kaldırmada veri klasörü yalnızca `REMOVEDATA=1` ile silinir (ADR-0012).
- **İmzalama:** GitHub Actions `release.yml`, Azure Trusted Signing adımı. Adım yalnızca sırlar tanımlıysa çalışır;
  sırlar repoda yoktur.
- **Performans bütçesi:** `scripts/measure-idle.ps1` tray sürecinin 60 saniyelik boşta CPU'sunu ve private bytes
  değerini ölçer. Bütçe: < %0,5 CPU, < 60 MB. 1 milyon girdili sentetik ağaçta disk taraması bir testtir (gerçek disk
  yok; bütçe 30 sn ve tutulan bellek < 32 MB).
  - Geliştirme makinesinde ölçüm (2026-12-05, Release): CPU %0,002, private bytes 63,2 MB. Bunun 52,7 MB'ı her pencereli
    sürece enjekte edilen üçüncü taraf kancadır (`RTSSHooks64.dll`, ADR-0017); betik bu modülleri listeler. Bütçe temiz
    ortamda (Windows Sandbox) doğrulanmalıdır.

## Sonuçlar

- Bir kural en kötü durumda çağıranın kendi `AppData` dosyalarını karantinaya taşır. Başka kullanıcıya ya da sisteme
  erişemez.
- İçe aktarılan kurallar CCleaner/BleachBit topluluk kapsamının yalnızca kullanıcı profilindeki kısmını taşır; dönüşüm
  raporu kaç girdinin neden alınmadığını söyler.
- IPC protokolü v4 olur.
