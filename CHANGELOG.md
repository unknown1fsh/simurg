# Changelog

Biçim: [Keep a Changelog](https://keepachangelog.com/tr/1.1.0/), sürümleme: SemVer.

## [Unreleased]

### Wise Care 365 Pro paritesi (ADR-0024, docs/PARITY.md)
- **Temizlik:** Sistem zayıflatma (güncelleme indirmeleri, Delivery Optimization, bileşen deposu, hazırda bekletme),
  Dosya bulucu (büyük/geçici dosya, boş klasör, bozuk kısayol, ada göre arama), yetim Registry kayıtları, Hariç
  tutulanlar; Cursor, Claude, LM Studio, Notion, Obsidian ve Signal önbellekleri.
- **Optimizasyon:** başlangıçtaki zamanlanmış görevler, üçüncü taraf servisler, 8 yeni ayar.
- **Gizlilik:** Parola üretici, Site bildirimleri (Chromium tarayıcılar).
- **İzleme:** süreç kapatma, İşletim sistemi bilgileri, Etkinlik zaman çizelgesi.
- **Araç Kutusu:** kapatma zamanlayıcısı, Geri Dönüşüm Kutusu, sistem geri yükleme kısayolları.
- **Otomasyon:** günlük ve aylık zamanlama, temizlikten sonra kapatma (`scc quick-clean --scheduled --shutdown`).
- **Değişiklik koruması** (Ayarlar, varsayılan kapalı): başlangıç, tarayıcı ve sağ tık menüsü değişince bildirir.
- Engine servisine hazırda bekletme için `SeCreatePagefilePrivilege` eklendi.

## [0.1.2] - 2026-12-05

### İlk açılış kurulum sihirbazı
- Simurg ilk kez açıldığında ana pencereden önce üç adımlı bir sihirbaz gelir: **dil** (English / Türkçe) →
  **tercihler** (masaüstünde yüzen buton, Windows ile başlat, kaynak uyarıları, uzman modu) → **"Uygulamanızı hazır
  hale getiriyoruz"**: tercihler kaydedilir, motora bağlanılır, Sistem Koruması denetlenir, ilk PC kontrolü yapılır,
  tray ve yüzen buton başlatılır. Her adım canlı işaretlenir; sonra "Simurg'u başlat".
- Hazırlık yalnızca okur; temizlik ya da sistem değişikliği yapılmaz. Bir adım başarısız olursa (ör. motor yok)
  uyarı olarak gösterilir ve kurulum yine biter.
- Sihirbaz yarıda kapatılırsa hiçbir şey kaydedilmez, uygulama açılmaz ve bir sonraki açılışta yeniden sorulur.
  Önceki sürümlerden yükseltenler de sihirbazı bir kez görür; mevcut tercihleri varsayılan olarak gelir.
- 0.1.1'deki yalnızca dil soran pencere bu sihirbazın ilk adımı oldu.

### Düzeltildi
- Bölge ayarı Türkçe iken İngilizce arayüzde küçük başlıklar "ENGİNE", "SYSTEM PROTECTİON" diye noktalı İ ile
  yazılıyordu. XAML metin dili artık arayüz dilidir; tarih ve sayı biçimi bölge ayarında kalır.
- README: Kontrol Paneli görüntüsü İngilizce ve Türkçe yan yana, daha küçük.

## [0.1.1] - 2026-12-05

### İlk açılışta dil seçimi
- Simurg ilk kez açıldığında ana pencereden önce "Choose your language · Dilinizi seçin" penceresi gelir: English ya
  da Türkçe. Windows diline uyan seçenek klavye odağındadır. Seçim ayarlara yazılır (`LanguageChosen`) ve bir daha
  sorulmaz; Ayarlar'dan değiştirilebilir. Pencere seçim yapılmadan kapatılırsa uygulama açılmaz.
- Daha önce Ayarlar'dan dili elle seçmiş kullanıcılara sorulmaz.
- README artık önce İngilizce (`README.md`), sonra Türkçe (`README.tr.md`); ikisinin başında dil geçişi var.

## [0.1.0] - 2026-12-05

### Simurg kimliği (ADR-0023)
- Ürünün adı **Simurg** oldu: pencere, menüler, kurulum sihirbazı, kısayollar, Uygulamalar listesi, kurulum klasörü
  (`%ProgramFiles%\Simurg`) ve dosya adları (`Simurg.exe`, `Simurg.Tray.exe`, `Simurg.Engine.exe`). Veri klasörleri,
  servis adı ve kod ad alanları değişmedi.
- Baştan yenilenen arayüz: siyah yüzeyler + turuncu ateş gradyanı, yeni yan menü (seçili öğede ateş şeridi),
  hap biçimli sekmeler, kartlar, simgeli düğmeler. Yalnızca koyu tema; tema seçimi Ayarlar'dan kaldırıldı.
- Grafikler: sağlık skoru halka göstergesi, dolgulu skor trendi; İzleme'de CPU/bellek/disk halkaları ve son
  ~2 dakikanın canlı grafikleri; Bakım kartlarında risk rengi şeridi; raporlarda durum simgeleri.
- Yeni vektör logo (alevden kanatlı Simurg); `.ico`, tray simgesi, Uygulamalar listesi simgesi ve kurulum sihirbazı
  görselleri `scripts/build-brand-assets.ps1` ile aynı çizimden üretilir.
- Temiz yükseltme: yeni sürüm kurulurken açık Simurg pencereleri ve tray kapatılır, kurulu sürümün kendi tam
  kaldırıcısı çalışır, ardından yenisi kurulur. Yükseltmeden kalan boş `SSAY Care` klasörü silinir.
- Kurulum klasöründe `Uninstall.exe`: onay alır ve Uygulamalar listesindeki kaldırıcının aynısını başlatır.
- Yükseltme: "Windows ile başlat" girdisi yeni yola taşınır; eski `\SSAY Care\Quick Clean` görevi silinir
  (zamanlanmış bakımı Otomasyon sayfasından yeniden kurun).

### Faz 5 — Otomasyon ve Cila
- Kural motoru (`SsayCare.Rules`, ADR-0021): katı JSON kural paketleri; kökler yalnızca çağıranın `AppData`'sı.
  - `cleaning.apps` (Safe): Discord, Teams, Slack, Spotify, Steam, VS Code önbellekleri (gömülü paket).
  - winapp2.ini içe aktarıcı → `cleaning.imported` (Moderate, karantina, önizleme zorunlu); registry, dışlamalı ve
    profil dışı girdiler gerekçesiyle atlanır.
- Sağlık skoru (`docs/SCORING.md`): her puan kesintisinin kaynağı gösterilir; okunamayan bilgi puan düşürmez.
  Önce/sonra metrikleri (boş alan, başlangıç öğeleri, açılış süresi, süreç sayısı, commit) ve 30/90 günlük trend.
- Bakım profilleri (güvenli, dengeli, oyuncu, geliştirici + özel, içe/dışa aktarma) ve zamanlanmış hızlı temizlik
  (Görev Zamanlayıcı; en az yetki, pilde başlamaz).
- CLI: `quick-clean`, `clean --profile`, `health`, `report --format text|json|html`; belgelenmiş çıkış kodları.
- İzleme: canlı CPU/bellek/disk/ağ ve en yoğun süreçler (yalnızca sayfa görünürken), donanım envanteri raporu
  (`monitoring.inventory`, pil yıpranması dâhil), isteğe bağlı kaynak uyarıları (varsayılan kapalı, yalnızca bildirim).
- Araç Kutusu: Store uygulamaları, dosya kilit bulucu (Restart Manager), Windows Sandbox başlatıcı.
- Paketleme: WiX v6 MSI (x64/arm64), servis ayrıcalık budaması ve kurtarma; temiz kaldırma, veriler yalnızca
  `REMOVEDATA=1` ile silinir. `release.yml`: isteğe bağlı Azure Trusted Signing, SHA-256 özetleri, taslak sürüm.
  Ortak masaüstüne kısayol varsayılan olarak eklenir; `DESKTOPSHORTCUT=0` ile kapatılır, kaldırmada silinir.
- Kurulum ürünü (ADR-0022): `SsayCare-Setup-<sürüm>-<platform>.exe` (WiX Burn) Türkçe kurulum sihirbazını gösterir:
  Hoş geldiniz → Kurulum seçenekleri ("Masaüstüne simge ekle") → Kurulmaya hazır → İlerleme → Bitti. Kurulum klasörü
  güvenlik nedeniyle değiştirilemez. Aynı sürümün yeniden kurulumu eskisinin yerine geçer. MSI `<kültür>\` alt
  klasörüne taşındı; sürüm iş akışı Setup.exe'yi (gömülü motoru dahil) imzalar.
- Performans: `scripts/measure-idle.ps1`; 1M girdili sentetik disk taraması testi.
- IPC protokolü v4: `health.get`, `metrics.history`.
- Lokalizasyon: 896 metin (TR/EN).

### Faz 4 — Güncellemeler ve Araçlar
- Yeni modül `SsayCare.Modules.Updates` (ADR-0020):
  - Sürücü güncellemeleri yalnızca Windows Update Agent API'den (`updates.drivers`, Moderate, geri yükleme noktası;
    firmware High). Üçüncü taraf sürücü sitesi yok.
  - Güncelleme durumu raporu: bekleyenler, yeniden başlatma, son başarısızlar, ekran kartı sürücüsü sürümü.
- Araç Kutusu:
  - Onarım merkezi: SFC, DISM, chkdsk, Windows Update bileşen sıfırlama, ağ yığını, yazdırma kuyruğu (kapalı liste).
  - Hızlı onarımlar (kullanıcı oturumu): DNS önbelleği, simge önbelleği, Microsoft Store.
  - Kaldırıcı + artık taraması: programın kendi kaldırıcısı; artıklar yalnızca program adıyla aranır, kullanılan hiçbir
    şey önerilmez; dosyalar karantinaya, anahtarlar yedekli.
  - Disk haritası (treemap, en büyük dosyalar; salt okuma).
  - Kopya dosya bulucu (boyut → kenar karması → tam XxHash3; sabit bağlantı farkındalığı; Geri Dönüşüm Kutusu; en az bir
    kopya hep kalır).
  - Dosya denetimi: yerel SHA-256 + isteğe bağlı VirusTotal karma sorgusu (kendi anahtarınız, DPAPI ile şifreli; dosya
    yüklenmez; dakikada 4 istek).
- Temizlik: geliştirici önbellekleri (Safe) ve eski derleme çıktıları (Low, karantina).
- Uygulama güncellemeleri: winget (seçimli, sessiz, hariç tutma listesi).
- IPC protokolü v3: `AnalyzeOptions.Hint`, `command.option-invalid`.
- UI: Güncellemeler ve Araç Kutusu sayfaları. CLI: `scan`/`clean` için `--hint`.
- Yeni bağımlılık: `System.IO.Hashing` (Microsoft; XxHash3).
- Lokalizasyon: 711 metin (TR/EN).

### Faz 3 — Gizlilik ve Güvenlik
- Core: ortak registry eylemi (`Actions.Registry`, değer silme dâhil), salt okuma rapor sözleşmesi (`Reports`,
  `RemedyLinks` izin listesi), `ISecurityProbe`, başlangıç envanteri Core'a taşındı (ADR-0019).
- Yeni modül `SsayCare.Modules.Privacy`:
  - İz silici: Çalıştır geçmişi, yazılan yollar, Explorer arama geçmişi, Office MRU (registry, tam yedekli) ve son
    öğeler / jump list'ler (dosya; jump list karantinaya).
  - Gizlilik politikaları (kullanıcı / makine / kısıtlayıcı): yalnızca belgelenmiş politika anahtarları; Önerilen /
    Kısmen / Önerilmez rozetleri.
  - Raporlar: uygulama izinleri (kamera, mikrofon, konum kullanım zaman çizelgesi) ve tarayıcı koruması (politika ile
    zorlanan ana sayfa, arama motoru, uzantılar).
- Yeni modül `SsayCare.Modules.Security`: güvenlik durumu raporu (antivirüs/Defender, Güvenlik Duvarı, UAC, SmartScreen,
  yerel yöneticiler, Secure Boot, TPM, bellek bütünlüğü, sürücü şifreleme, imzasız başlangıç öğeleri, ağdan erişilebilir
  portlar). Salt okuma; düzeltmeler Windows'un kendi ayar sayfasını açar.
- Ayar sapması algılama (`settings.drift`): uygulanan gizlilik ve optimizasyon ayarlarını Windows geri çevirdiyse tray
  bildirir; yeniden zorla uygulanmaz.
- İstemci: dosya parçalayıcı, boş alan silme (`cipher /w`, SSD'de kapalı) ve pano temizliği; kullanıcı yetkisiyle,
  Engine dışında.
- IPC protokolü v2: `report.list`, `report.get`, `settings.drift`.
- UI: Gizlilik (sekmeli: izler ve ayarlar, izinler, tarayıcı, araçlar) ve Güvenlik sayfaları.
- CLI: `scc reports`, `scc report <id> [--json]`, `scc drift`.
- Lokalizasyon: 515 metin (TR/EN); raporların her senaryosu ve XAML anahtarları testle denetlenir.

### Faz 2 — Optimizasyon
- Yeni modül `SsayCare.Modules.Optimization` (ADR-0018). 10 eylem; hedefler kodda tanımlı kataloglardır.
  - Başlangıç Yöneticisi (kullanıcı/makine): Run, Run32, Başlangıç klasörleri. Devre dışı bırakma `StartupApproved` ile;
    girdi silinmez. Kanıt: komut, dosya, Authenticode durumu. Oturum açma etkisi henüz ölçülmüyor ve bu açıkça yazılıyor.
  - Windows ayarları: web araması, öneriler, Copilot (22H2/23H2), Oyun Modu, klasik bağlam menüsü, Recall, pencere öğeleri,
    tüketici deneyimleri (Ent/Edu). HAGS ayrı eylem (yeniden başlatma; yalnızca Windows destek bildiriyorsa).
  - Bağlam menüsü: üçüncü taraf statik girdiler `LegacyDisable` ile gizlenir.
  - Servis profilleri Güvenli / Dengeli (SCM, kilitli kritik servisler, hiçbir servis açılmaz). "Oyun" profili placebo
    olduğu için yok.
  - Sürücü iyileştirme: `defrag /O` (HDD birleştirme, SSD TRIM). Bilinmeyen medya ve sağlıksız disk atlanır; sağlık
    `MSFT_StorageReliabilityCounter`'dan.
- Oyun Modu (tray ve yüzen buton): performans güç planı; önceki plan kapatınca, çıkışta ve çökme sonrasında geri gelir.
- Core: `SystemControls`, imza/depolama/araç portları, `RegistryKeyCreated` ve `MaintenanceRun` kayıtları, çevrilecek
  argümanlar (`LocalizedText.ResourceArg`).
- Güvenlik: registry yazma politikasına tek COM istisnası (yalnızca HKCU, yalnızca klasik menü CLSID'i), testle sınırlı.
- UI: Optimizasyon sayfası; Temizlik ile aynı Analiz → Önizle → Uygula modeli (`MaintenancePageViewModel`).
- Lokalizasyon: 278 metin (TR/EN).

### Faz 1 — MVP
- Engine: Windows servisi + geliştirme konsol modu, ADR-0013 yürütme/taklit modeli, `catalog.list` ve Engine tarafından belirlenen `maintenance.quick-clean` komutları.
- Temizlik (10 eylem): kullanıcı/Windows Temp, thumbnail ve shader önbelleği, kullanıcı/sistem WER raporları, bellek dökümleri; tarayıcı önbelleği, geçmişi, çerezleri (çoklu profil). Önizleme → Uygula → Geri Al uçtan uca.
- CLI: `scc` (status, list, scan, clean `--dry-run`/`--yes`/`--include`, history, rollback).
- Lokalizasyon: TR/EN kaynak projesi (184 metin).
- IPC: bağlantı kopunca istemci asılmaz/çökmez (`ipc.disconnected`); `LocalizedText` serileştirme düzeltmesi; restore point listesi okunamazsa durum "bilinmiyor".
- App (WPF + WPF-UI): kabuk, Kontrol Paneli, Temizlik, Geçmiş (Undo), Ayarlar; tray; yüzen buton (kenara yapışma, peek, çoklu monitör/DPI, tam ekranda gizlenme, kısayol, hızlı menü); "Windows ile başlat" arka plan modu.
- UI iki sürece ayrıldı (ADR-0017): yüzen buton + tray hafif `SsayCare.Tray.exe` (WinForms/GDI, GPU sürücüsü yüklemez).
  WPF ana pencere yalnızca açıkken çalışır. Ortak kod `SsayCare.Client`'ta. Ayarlar süreçler arası kilitli
  oku-değiştir-yaz ile tutulur ve dosya izleme ile eşitlenir.
- Düzeltme: Ayarlar sayfası açılırken çöküyordu (kaydırıcı sınırına int `x:Static`).
- Testler: `SsayCare.App.Tests` (sayfa XAML yükleme, temizlik akışı, simge adları) ve `SsayCare.Client.Tests`
  (geometri, menü yerleşimi, süreçler arası ayarlar, sağlık halkası); katman kuralları Tray'i kapsar. Toplam 321 test
  (1 Sandbox-only atlanır).

### Faz 0 — Temel
- Mimari doküman, SAFETY.md ve ADR 0001–0012, 0015 eklendi.
- Core sözleşmeleri: `IMaintenanceAction` yaşam döngüsü, bulgular, değişiklik kayıtları, portlar, OS uyumluluğu.
- Platform: handle tabanlı güvenli dosya işlemleri (reparse point izlenmez, TOCTOU yeniden doğrulama), kayıpsız registry, OS bilgisi, token/Authenticode denetimi, restore point servisi.
- Safety: yol politikası + deny-list, SQLite write-ahead journal, registry yedeği (.reg + yapılandırılmış anlık görüntü), birim başına karantina, rollback servisi.
- IPC: uzunluk önekli STJ protokolü, kapalı komut whitelist'i, istemci (`docs/IPC-PROTOCOL.md`).
- Engine: ACL'li pipe sunucusu, çağıran doğrulaması, komut dağıtıcı (yetki, analiz önbelleği, restore point kapısı), barındırılan servis.
- Test kiti: eylem sözleşme harness'ı (Analyze yan etkisizlik), sandbox-kapılı entegrasyon testleri, `sandbox/SsayCare.Integration.wsb`.
- CI: GitHub Actions (build, test, `dotnet format --verify-no-changes`).
