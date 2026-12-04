# ADR-0019: Gizlilik ve güvenlik (Faz 3) — iz silici, politika kataloğu, salt okuma raporlar, sapma algılama

- Durum: Kabul edildi — 2026-12-04
- İlgili: ADR-0005 (whitelist), ADR-0006 (journal), ADR-0011 (kapsam), ADR-0017 (UI süreçleri), ADR-0018 (registry eylemi), CLAUDE.md §6.5–6.6

## Bağlam
Faz 3 iki farklı türde iş getirir:
1. **Değişiklik yapan** işler: iz silme, gizlilik politikaları. Bunlar mevcut Analiz → Önizle → Uygula → Geri Al modeline
   uyar.
2. **Salt okuma** işler: izin denetimi, güvenlik durumu, tarayıcı koruması. Bunlarda değişiklik, changeset ya da geri alma
   yoktur. Bunları "bulgusu olan eylem" gibi göstermek yanlıştır, çünkü kullanıcıya uygulanacak bir şey varmış gibi görünür.

Ek kısıt: Engine istemciden yol, değer ya da komut kabul etmez. Güvenlik ayarlarını zayıflatan hiçbir şey yapılmaz.

## Karar

### 1. Ortak registry eylemi Core'a taşınır
- `RegistryChangeAction`, `IRegistryPlanner`, `RegistryEdit` ve `RegistryActionProvider` artık
  `SsayCare.Core.Actions.Registry` içinde. Hepsi yalnızca Core tiplerine bağlı.
- Gerekçe: Modüller yalnızca Core'a bağlanabilir (katman testi). Gizlilik modülü de aynı güvenli yazma yolunu (politika
  denetimi → "analizden beri değişmedi" denetimi → write-ahead journal) kullanmalı.
- Alternatif: kopyalamak. Reddedildi: iki ayrı güvenlik yolu zamanla ayrışır.
- Alternatif: ortak bir `Modules.Common` projesi. Reddedildi: katman kuralına yeni bir istisna eklerdi, kazancı yok.
- `RegistryEdit.After == null` artık **değer silme** demektir. Silme journal'a `RegistryValueDeleted` olarak girer ve
  önce-değerle geri alınır. Faz 0'daki geri alıcı bunu zaten destekliyordu.
- Sağlayıcı, kategoriyi ve metin anahtarlarını parametre olarak alır. Optimizasyon modülünün davranışı değişmez.

### 2. İz silici
- **Dosya izleri** Temizlik modülünün dosya altyapısıyla yapılır (`FileCleaningProvider` artık kategori de alır):

  | Eylem | Hedef | Kapsam ve risk | Yöntem |
  |---|---|---|---|
  | `privacy.traces.recent-items` | `Recent\*.lnk` | kullanıcı, Safe | doğrudan silme; Windows yeniden üretir |
  | `privacy.traces.jump-lists` | `AutomaticDestinations` ve `CustomDestinations` | kullanıcı, Low | karantina |

  Atlama listeleri **sabitlenmiş öğeleri** de taşır. Bu yüzden karantinaya alınırlar.
  Trade-off: dosyalar 7 gün karantinada (ACL'li ProgramData) kalır. Gizlilik kazancı ancak TTL sonunda tamamlanır ve UI
  bunu söyler. Sabitlenen öğelerin geri dönmeyecek biçimde kaybı daha kötü bir sonuçtur.
- **Registry izleri** (`privacy.traces.registry`, kullanıcı, Low) değer silmedir; anahtar silinmez:
  - Çalıştır kutusu geçmişi (`RunMRU`)
  - Adres çubuğu geçmişi (`TypedPaths`)
  - Explorer arama geçmişi (`WordWheelQuery`)
  - Office 16.0 son kullanılan dosya ve yer listeleri (Word, Excel, PowerPoint `User MRU\*\File MRU|Place MRU`)
  - Her değer `RegistryValueDeleted` ile geri alınabilir.
- **Pano** Engine'de yapılamaz: servis, kullanıcının oturum masaüstüne ve panosuna erişemez. Pano ve pano geçmişi
  (Win+V), ana pencere sürecinde kullanıcının açık tıklamasıyla temizlenir. Bu işlem geri alınamaz ve UI bunu söyler.
  Journal'a girmez, çünkü sistem yapılandırması değil, oturum verisidir.

### 3. Gizlilik politikaları kataloğu (`privacy.policies.user` / `.machine` / `.restrictive`)
- Yalnızca **belgelenmiş ADMX politika anahtarları** kullanılır (`Software\Policies\...`). Ayarlar uygulamasının iç
  değerleri kullanılmaz.
- Her girdi bir rozet taşır: **Önerilen**, **Kısmen önerilen** ya da **Önerilmez**.
  - Önerilen girdiler varsayılan seçilidir. Diğerleri seçili değildir.
  - Önerilmez girdiler ayrı bir eylemdedir (`privacy.policies.restrictive`, `Moderate`). Basit modda gizlidir ve
    geri yükleme noktası ister. Bugün tek girdi konum hizmetlerinin kapatılmasıdır: "Cihazımı bul", otomatik saat
    dilimi ve hava durumu gibi özellikleri de bozar.
- Katalogdaki politikalar ve nedenleri kod yorumlarındadır. Faz 2 ayar kataloğundakiler (web araması, öneriler, Copilot,
  Recall, tüketici deneyimleri) tekrar edilmez.
- `AllowTelemetry` için 1 yazılır ("Gerekli tanılama verileri"). 0 değeri yalnızca Enterprise/Education sürümlerinde
  geçerlidir; diğer sürümlerde 1 olarak uygulanır. Kullanıcıya etkisiz bir değer yazılmaz.
- DOĞRULA (Sandbox): her politikanın gpedit karşılığı ve `gpresult /h` çıktısında görünmesi.

### 4. Salt okuma raporlar (yeni sözleşme)
- Core'a `IReportProvider` eklenir. Sözleşme yalnızca okur:
  - `ReportDescriptor`: Id, Kategori, Başlık, Açıklama, Kapsam
  - `Report`: bölümler → `ReportItem` (Durum: `Good`/`Info`/`Warning`/`Bad`/`Unknown`, Ayrıntı, Çözüm metni, çözüm
    bağlantısı)
- Rapor sağlayıcısına `AnalysisContext` (salt okuma görünümü) ve salt okuma `SystemProbes` verilir. Yazma yetenekli
  bağımlılığa erişimi yoktur.
- IPC'ye kapalı tipli iki komut eklenir:
  - `report.get(ReportId)`: kimlik katalogdaki kayıtlı raporlardan biri olmalı, aksi hâlde reddedilir.
  - `report.list`
  Protokol sürümü 2'ye çıkar.
- Makine kapsamlı rapor yönetici yetkisi istemez: içerik `netstat`/`Get-MpComputerStatus` düzeyinde, standart
  kullanıcının da görebildiği bilgidir. VARSAYIM: BitLocker durumu SYSTEM olarak okunur ve standart kullanıcıya da
  gösterilir (Explorer da gösteriyor).

### 5. Güvenlik durumu (`security.status`)
- Kapsam:
  - Defender: gerçek zamanlı koruma, tanım yaşı, kurcalama koruması. Başka bir AV kayıtlıysa Defender'ın pasif olması
    `Info` sayılır.
  - Güvenlik Duvarı profilleri: politika değeri yerelin önüne geçer.
  - UAC, SmartScreen, Secure Boot
  - BitLocker (birim başına), TPM sürümü
  - VBS ve Bellek Bütünlüğü (HVCI)
  - Yerel Yöneticiler grubu üyeleri
  - **Dinleyen TCP/UDP portları ve sahibi süreçler**
  - **İmzasız ya da dosyası olmayan başlangıç öğeleri**
- Ham veriler `ISecurityProbe` portuyla toplanır: WMI, iphlpapi ve netapi32 Platform'dadır. Değerlendirme kuralları
  (ne `Bad`, ne `Warning`) modüldedir ve sahte port ile birim testlidir.
- Başlangıç öğesi okuma (`StartupInventory`) Optimizasyon modülünden Core'a taşınır. Başlangıç Yöneticisi ile güvenlik
  raporu aynı listeyi görür.
- **Tek tık düzeltme yerine derin bağlantı.** Her `Bad`/`Warning` öğesinin "nasıl düzeltilir" metni ve gerekirse Windows'un
  kendi sayfasına (`windowsdefender:`, `ms-settings:`) bir bağlantısı vardır. Bağlantı şeması Core'da izin listesiyle
  doğrulanır ve UI'da yeniden denetlenir.
  - Gerekçe: Defender/Firewall/UAC ayarları kurcalama koruması, MDM ve Group Policy ile çakışır. Engine'in bu alanlara
    yazması yazma politikasıyla kapalıdır (SAFETY.md §5). Windows Güvenliği arayüzü yetkili kaynaktır.
  - Trade-off: kullanıcı için bir tık fazlası. Buna karşılık zayıflatma yönünde hata yapma ihtimali sıfırdır.
- **Bu fazda yok:**
  - Bekleyen Windows güncellemeleri: Faz 4'te WUA ile gelir.
  - VirusTotal hash sorgusu: ağ, API anahtarının DPAPI ile saklanması ve oran sınırı gerektirir. Faz 4'te güncelleyici
    ile birlikte, kullanıcı tetiklemeli olarak gelir.
  - Engine her iki konu için de ağa çıkmaz.

### 6. İzin denetimi (`privacy.permissions`) ve tarayıcı koruması (`privacy.browser-protection`)
- İzin denetimi kullanıcı kapsamlıdır:
  - Kaynak: `HKCU\...\CapabilityAccessManager\ConsentStore\{webcam,microphone,location}`; paketli uygulamalar ve
    `NonPackaged`.
  - Her uygulama için `LastUsedTimeStart` ve `LastUsedTimeStop` değerleri (FILETIME) okunur; son kullanıma göre
    sıralanır.
  - Şu anda kullanan uygulama (`Stop = 0`) `Warning` olarak gösterilir.
- Tarayıcı koruması: Chrome, Edge, Brave ve Firefox'un makine ve kullanıcı **politika** anahtarlarında ana sayfa,
  başlangıç sayfası, varsayılan arama sağlayıcısı ve uzantı zorla kurma politikaları salt okunur listelenir.
  - Politika tarafından yönetilen ana sayfa ya da arama motoru, ev bilgisayarında tipik bir "hijack" işaretidir ve
    `Warning` olur.
  - Değiştirme yapılmaz: kurumsal yönetimi bozmamak için kullanıcıya nasıl kaldıracağı anlatılır.

### 7. Ayar sapması algılama (`settings.drift`)
- Engine komutu, çağıranın görebildiği ve geri alınmamış changeset'leri tarar: `privacy.policies.*` ve
  `optimization.tweaks.*`.
- Uygulanmış (Applied/Verified) `RegistryValueSet` kayıtlarının hedef değerini, bugünkü değerle karşılaştırır. Aynı yol
  için en yeni kayıt geçerlidir.
- Sonuç yalnızca bildirilir: **sessizce yeniden uygulanmaz** (CLAUDE.md §6.5). Kullanıcı ilgili sayfada analizi yeniden
  çalıştırır; sapan ayar yine bulgu olarak görünür.
- Tray, açılıştan birkaç dakika sonra ve 6 saatte bir sorar. Yalnızca sapma kümesi değiştiğinde bildirim gösterir.

### 8. Dosya parçalayıcı ve boş alan silme
- Bu işler **kullanıcı sürecinde** (`SsayCare.Client`) ve kullanıcının kendi yetkisiyle çalışır. Engine'e dosya yolu
  göndermek ADR-0005'i deler ve SYSTEM yetkisiyle rastgele dosya ezmeyi mümkün kılar (LPE). Bu yüzden kesinlikle
  Engine'de değildir.
- Parçalayıcı (`FileShredder`):
  - Denetim ve yazma **aynı, paylaşımsız tanıtıcı** üzerinden yapılır: dosya `FILE_FLAG_OPEN_REPARSE_POINT` ile açılır;
    gerçek yol (`GetFinalPathNameByHandle`), öznitelikler ve sabit bağlantı sayısı yazmadan önce tanıtıcıdan yeniden
    okunur. Yol denetimden sonra bir bağlantıyla değiştirilse bile başka dosya ezilmez.
  - Reddedilenler: ağ ve aygıt yolları (`\\`), klasörler, reparse point'ler, bulut dosyaları (`OFFLINE`,
    `RECALL_ON_OPEN`, `RECALL_ON_DATA_ACCESS`, `PINNED`, `UNPINNED`; yer tutucu indirilmeden önce `GetFileAttributes` ile
    bakılır), Windows / Program Files / ProgramData altı ve `System` öznitelikli dosyalar, birden çok sabit bağlantısı
    olanlar (veri öteki adlarla paylaşılır), sıkıştırılmış ve seyrek dosyalar (üzerine yazma yerinde olmaz), salt okunur
    dosyalar.
  - 1 geçiş rastgele (önerilen) ya da 3 geçiş (0x00, 0xFF, rastgele); `FILE_FLAG_WRITE_THROUGH` + her geçişten sonra
    `FlushFileBuffers`. Ardından sıfır boyuta kesilir, rastgele adla yeniden adlandırılır ve tanıtıcı kapanırken silinir
    (`FileDispositionInfo`).
  - İptal dosya ortasında olursa dosya kısmen ezilmiş kalır ve "iptal" olarak raporlanır; kalan dosyalara dokunulmaz.
- Medya tipi `IOCTL_STORAGE_QUERY_PROPERTY(StorageDeviceSeekPenaltyProperty)` ile sorgulanır; yönetici yetkisi
  gerekmez.
  - **SSD ya da bilinmeyen medyada** parçalayıcı, onay penceresindeki açık uyarıdan sonra çalışır: wear leveling yüzünden
    üzerine yazma garanti değildir; doğru yöntem BitLocker ya da üreticinin Secure Erase aracıdır.
  - **Boş alan silme SSD'de kapalıdır**: etkisizdir ve gereksiz aşınma yaratır. Bilinmeyen medyada uyarıyla sunulur.
- Boş alan silme `cipher.exe /w:<klasör>` ile yapılır: Windows'un kendi aracı, mutlak System32 yolu, sabit argümanlar,
  yalnızca sabit NTFS birimleri. Standart kullanıcı C:\ köküne yazamadığı için sistem biriminde kullanıcının geçici
  klasörü verilir. İptalde cipher'ın bıraktığı `EFSTMPWP` klasörü, çalıştırmadan önce yoksa silinir.
  DOĞRULA (Sandbox): cipher'ın dolgu klasörünü verilen klasörde açtığı ve iptal sonrası artık.
- Pano: içerik ve Win+V geçmişi WinRT `Clipboard.Clear` / `ClearHistory` ile temizlenir; sabitlenmiş öğeleri Windows
  korur.
- Parçalama geri alınamaz. Journal'a girmez (Engine dışı) ve Geçmiş'te görünmez. Her çalıştırma, dosya sayısını ve
  geri alınamazlığı söyleyen açık onay ister; düğme tehlike görünümündedir.

## Sonuçlar
- Yeni projeler: `SsayCare.Modules.Privacy`, `SsayCare.Modules.Security` ve test projeleri.
- Core'a eklenenler: `Reports`, `Actions.Registry`, `Inventory.StartupInventory`, `ISecurityProbe`.
- Platform'a eklenenler: `WindowsSecurityProbe` (WMI + iphlpapi + netapi32).
- UI'a eklenenler: Gizlilik sayfası (eylemler, izinler, araçlar) ve Güvenlik sayfası (rapor). Tray'e sapma bildirimi.
- CLI'ya eklenenler: `scc report <id>`, `scc reports` ve `scc drift`.
- Riskler:
  - WMI sınıfları sürüme göre değişebilir. Her alan ayrı okunur; başarısız olan `Unknown` olur ve rapor yine üretilir.
  - ConsentStore biçimi belgelenmemiştir. VARSAYIM: Windows 10 1903+ biçimi. DOĞRULA: 24H2/25H2'de değer adları.
