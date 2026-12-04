# ADR-0020: Güncellemeler ve araçlar (Faz 4)

- Durum: Kabul edildi
- Tarih: 2026-12-04

## Bağlam

Faz 4 kapsamı (CLAUDE.md §11):
- winget ile yazılım güncelleme ve Windows Update Agent (WUA) ile sürücü güncelleme;
- kaldırıcı ve artık tarama;
- onarım merkezi;
- disk haritası ve kopya dosya bulucu;
- geliştirici temizliği.

Faz 3'ten devredilenler: VirusTotal hash sorgusu ve bekleyen Windows güncellemeleri.

Bu özelliklerin çoğu ya dışarıdan gelen bir metni çalıştırır (kaldırma komutu, paket kimliği) ya da kullanıcının
dosyalarına dokunur. Bu yüzden her biri için ayrıca şu iki soru yanıtlanır:
- **Nerede çalışır?** Yetkili Engine'de mi, kullanıcı sürecinde mi?
- **Girdiyi kim belirler?**

İlke değişmez (ADR-0005):
- Engine serbest komut, yol ya da paket adı kabul etmez.
- Kullanıcının zaten yapabildiği iş kullanıcı sürecinde, kullanıcının yetkisiyle yapılır.

## Karar

### 1. Onarım merkezi: Engine, kapalı araç listesi (`SsayCare.Modules.Toolbox`)

- Yeni port `IRepairTools.RunAsync(RepairTool tool, char? drive, IProgress<string>? output, ct)`.
  - `RepairTool` bir enum'dur. Her değeri Platform'da sabit bir komut dizisine karşılık gelir; araç yolu System32'den
    mutlaktır.
  - Dışarıdan gelen tek girdi sürücü harfidir (A–Z).
  - Araç çıktısı satır satır ilerleme olarak yayınlanır ("canlı log").

| Eylem | Komut | Kapsam | Risk | Not |
|---|---|---|---|---|
| `toolbox.repair.sfc` | `sfc /scannow` | Makine | Safe | Windows'un kendi bileşen deposundan onarır |
| `toolbox.repair.dism` | `DISM /Online /Cleanup-Image /RestoreHealth` | Makine | Safe | Windows Update'e çıkar (kullanıcı tetikler) |
| `toolbox.repair.chkdsk-scan` | `chkdsk X: /scan` | Makine | Safe | Çevrimiçi tarama; birimi kilitlemez |
| `toolbox.repair.chkdsk-schedule` | `fsutil dirty set X:` | Makine | Low | Sonraki açılışta autochk; yeniden başlatma gerekir |
| `toolbox.repair.windows-update` | wuauserv/bits/cryptsvc durdur, `SoftwareDistribution` ve `catroot2` → `.bak-<zaman>`, başlat | Makine | Moderate | Silinmez, yeniden adlandırılır (Microsoft'un belgelenmiş yordamı) |
| `toolbox.repair.network` | `netsh winsock reset`, `netsh int ip reset` | Makine | Moderate | Yeniden başlatma gerekir |
| `toolbox.repair.print-queue` | spooler durdur, `spool\PRINTERS` içeriğini sil, başlat | Makine | Low | Bekleyen yazdırma işleri kaybolur |

- Kullanıcıya özgü onarımlar Engine'de **yapılmaz**: Engine'in başlattığı süreç, taklit (impersonation) sürerken bile
  servisin birincil token'ıyla (SYSTEM) çalışır, yani yanlış profili onarır. Bu yüzden şunlar istemcide, kullanıcının
  kendi yetkisiyle, aynı sabit komut ilkesiyle çalışır (`SsayCare.Client/Repair`):
  - `ipconfig /flushdns`
  - `ie4uinit.exe -show` (simge önbelleği)
  - `wsreset.exe -i` (Mağaza önbelleği)
- Engine'deki eylemlerin hepsinin `AnalyzeAsync`'i yan etkisizdir: yalnızca tek bir "çalıştır" bulgusu üretir, kendiliğinden seçilmez.
- Geri alınamayan ve Safe'ten yüksek riskli eylemler (ADR değişmezi) geri yükleme noktası ister.
- **chkdsk:** `/f` ve `/spotfix` kullanılmaz. Bu seçenekler kullanımdaki birimde Y/N sorar ve cevap harfi dile göre
  değişir (Türkçe "E"). Bunun yerine Windows'un belgelenmiş "kirli bit" mekanizması kullanılır.

### 2. Geliştirici temizliği: Temizlik modülü, kullanıcı kapsamı, isteğe bağlı

- **Paket yöneticisi önbellekleri** (npm, pnpm, yarn, NuGet `http-cache`/`plugins-cache`, pip, Gradle `caches`):
  - Yeniden indirilebilen önbellekler. Safe, silme, varsayılan seçili değil. Son bir saatte değişen dosyalar atlanır.
- **Maven `~/.m2/repository`:** Low, karantina. Yerelde `mvn install` ile kurulmuş kendi modülleri yeniden
  indirilemez.
  - NuGet `packages` klasörü önbellek değildir; derleme onu doğrudan kullanır. Dokunulmaz.
- **Eski `node_modules` ve derleme çıktıları:**
  - Klasörün son yazma zamanı 90 günden eskiyse listelenir.
  - Derleme çıktıları: `bin`/`obj` bir `.csproj`'un yanındaysa, `target` bir `pom.xml`'in, `build` bir
    `build.gradle(.kts)`'nin yanındaysa.
  - Low, karantina. Kullanıcı profili altında en fazla 6 düzey derinliğe ve 50.000 klasöre inilir. `AppData`, OneDrive ve reparse
    point'ler atlanır.
- **JetBrains:** Aynı ürünün daha yeni sürümü varsa eski sürüm klasörleri listelenir. Low, karantina.
- **Docker:** Ürün Docker'a dokunmaz ve `docker` çalıştırmaz. Açıklama metni kullanıcıya `docker system df` ve
  `docker system prune` komutlarını önerir. Trade-off: boyut raporu yok; karşılığında Docker CLI'ye ve WSL disk
  imajına bağımlılık da yok.

### 3. Güncellemeler

**a. winget (istemci, kullanıcı yetkisi)**
- winget kullanıcıya özgü bir paket uygulamasıdır ve SYSTEM bağlamında güvenilir çalışmaz. Yükleyiciler gerekirse kendi
  UAC onaylarını ister. Bu yüzden `SsayCare.Client/Updates` içinde çalışır.
- COM API (`Microsoft.Management.Deployment`) paketlenmemiş süreçten etkinleştirme ve sürüm bağımlılığı getirir.
  VARSAYIM: Faz 4'te CLI kullanılır: `winget upgrade --include-unknown --disable-interactivity`.
  - Tablo sütunları başlık metniyle değil, başlığın altındaki çizgi satırına göre konumdan çözülür (başlıklar
    yerelleştirilmiştir).
  - Kimliği kısaltılmış (`…`) satırlar güncellenemez olarak işaretlenir. DOĞRULA: COM API'ye geçiş (Faz 5).
- Güncelleme sabit argümanlarla yapılır:
  `winget upgrade --id <id> --exact --silent --accept-source-agreements --accept-package-agreements --disable-interactivity`.
  - Kimlik yalnızca analiz listesinden seçilebilir ve `^[A-Za-z0-9][A-Za-z0-9.\-_+]*$` ile doğrulanır.
  - Sözleşmelerin kullanıcı adına kabul edildiği onay penceresinde açıkça yazılır.
- Geri alınamaz; geçmişi winget'in kendi günlüğüdür. Hariç tutma listesi ayarlarda tutulur.

**b. Sürücüler (`updates.drivers`, Engine, Makine, Moderate, geri yükleme noktasıyla)**
- WUA COM: `IUpdateSearcher.Search("IsInstalled=0 and Type='Driver'")`. Yalnızca Microsoft'un dağıttığı sürücüler.
- Kurulum yalnızca analizde bulunan güncelleme kimlikleriyle yapılır (`IUpdateDownloader` + `IUpdateInstaller`).
- Port: `IWindowsUpdateAgent`. Testte sahte uygulanır. Platform: geç bağlanan COM (`Microsoft.Update.Session`).
- Lisans onayı isteyen güncelleme kurulmaz, "atlandı" olarak raporlanır. Kullanıcı onayı Windows Update ayarlarında verir.
- `DriverClass = Firmware` olan bulgular **High** risktir ve ayrı bir açıklamayla gelir. Bellenimi geri yükleme noktası
  geri alamaz; elektrik kesintisi cihazı açılmaz hâle getirebilir. (Gerçek makinede Lenovo bellenimi böyle sunuldu.)
- WUA'nın eşzamanlı Search/Download/Install çağrıları kesilemez. İptal yalnızca adımlar arasında denetlenir.

**c. Rapor `updates.status` (salt okuma)**
- Bekleyen yazılım güncellemeleri: WUA önbelleği, `Online = false`; ağa çıkmaz.
- Son başarısız kurulumlar: `QueryHistory`.
- Yeniden başlatma bekleniyor mu.
- GPU sürücü sürümü ve tarihi (`Win32_VideoController`), "üreticinin resmi sitesinden denetleyin" notuyla. Üçüncü taraf
  sürücü deposu yoktur.

### 4. Kaldırıcı ve artık tarama

- **Envanter (Core, salt okuma):** HKLM/HKCU/WOW6432Node `Uninstall` girdileri (sistem bileşenleri ve güncellemeler
  hariç), AppX paketleri ve winget kimliği eşlemesi (varsa).
- **Kaldırma istemcide, kullanıcı yetkisiyle yapılır.**
  - Registry'den okunan kaldırma komutu SYSTEM yetkisiyle çalıştırılırsa yerel yetki yükseltmesi (LPE) olur.
  - MSI ürünlerinde registry'deki metin yerine `msiexec.exe /x {ProductCode}` kurulur.
  - Diğerlerinde çalıştırılabilir dosya ayrıştırılır, argümanlar programın kendi tırnaklamasıyla geçer. `cmd.exe` yoktur;
    `.exe` dışı hedef ve System32 dışına çözülen göreli yol reddedilir ("Windows Ayarlar'dan kaldırın").
  - Önce `UseShellExecute=false` denenir. Kaldırıcı yönetici istiyorsa (ERROR_ELEVATION_REQUIRED) aynı dosya
    ShellExecute ile açılır ve UAC'yi Windows sorar; reddedilirse sonuç "vazgeçildi" olur. Trade-off: ShellExecute de bir
    komut yorumlayıcısı değildir, yalnızca bildirimdeki yükseltmeyi uygular.
  - Kaldırıcılar kendini geçici klasöre kopyalayıp ilk süreci kapatabilir. Bu yüzden süreç bitince programın listeden
    çıkması 2 dakikaya kadar beklenir. İptal yalnızca beklemeyi bırakır; kaldırıcı öldürülmez.
  - AppX: `PackageManager.RemovePackageAsync` (kullanıcı). Provisioned paketlere dokunulmaz.
- **Artık tarama (`toolbox.leftovers.user` / `.machine`, Moderate, karantina + `.reg` yedeği):**
  - Engine adayları kendisi bulur: Program Files, ProgramData, AppData ve `Software\<Yayıncı>\<Ürün>` altında hiçbir
    kurulu programın, servisin ya da başlangıç girdisinin başvurmadığı girdiler.
  - Kesin yasak: Windows, Microsoft, Common Files, WindowsApps, paylaşılan çalışma zamanları, sürücü ve servis
    yolları.
  - İstemci kaldırılan uygulamanın adını ve yayıncısını `AnalyzeOptions.Hint` olarak gönderebilir. İpucu en fazla 128
    karakterdir ve harf/rakam/boşluk/`.-_` ile sınırlıdır. Yalnızca **sıralama ve ön seçim** için kullanılır: Engine'in
    kendi bulmadığı bir girdiyi aday yapamaz.
  - **Yalnızca ipucuyla eşleşen adaylar listelenir; ipucu yoksa bulgu yoktur.** Gerçek makinede hedefsiz "sahipsiz
    klasör" taraması AppData'da onlarca aday getirdi: oyun kayıtları (ör. bir başlatıcının kurduğu oyunun verisi),
    taşınabilir programlar, geliştirici önbellekleri, Store uygulamalarının verisi. Kurulu programlar listesiyle bunlar
    güvenle ayırt edilemez; bu yüzden hedefsiz tarama yapılmaz (Revo'nun yaklaşımı: artık, az önce kaldırılan program için
    aranır).
  - Tam ad eşleşmesi Low risktir ve ön seçilir (Low üstü bulgu kendiliğinden seçilemez, Core kuralı). İçerme eşleşmesi
    Moderate'tir; gösterilir ama seçilmez.
  - "Kullanımda" kanıtı: kurulu programın adı/yayıncısı/kurulum yolu/kaldırıcı yolu, servis ImagePath'leri, başlangıç
    girdileri ve çalışan süreçlerin yolları. 4 karakterden kısa adlar güvenilir eşleşmez ve "kullanımda" sayılır.
  - Registry adayı ürün düzeyindedir (`SOFTWARE\Yayıncı\Ürün`); yayıncı anahtarı birden çok ürünü taşıyabilir.
  - Klasördeki dosyalar tek tek karantinaya taşınır; boş klasör iskeleti yerinde kalır. Anahtar silinmeden önce
    `IRegistryKeyBackup` (Safety) ile anlık görüntü ve `.reg` alınır. Geri alma, journal'dan RollbackService ile yapılır.
  - IPC protokolü v3: `AnalyzeOptions.Hint`. Engine ipucunu `AnalysisHint` ile doğrular, geçersizse reddeder.

### 5. Disk haritası ve kopya dosya bulucu (istemci)

- **Disk haritası:**
  - Kullanıcı yetkisiyle klasik tarama: .NET `FileSystemEnumerable` (altta `NtQueryDirectoryFile`, büyük tamponla);
    üst düzey klasörler paralel taranır. Reparse point izlenmez, sayısı raporlanır; okunamayan klasörler sayılır.
  - Boyut olarak **mantıksal boyut** kullanılır. Trade-off: ayrılan boyut (sıkıştırma/seyrek dosya) her dosya için ek
    `GetCompressedFileSizeW` çağrısı ister ve taramayı belirgin yavaşlatır; fark çoğu sistemde küçüktür. UI "boyut"
    değerinin mantıksal olduğunu söyler.
  - Treemap görünümü, en büyük 1000 dosya.
  - **MFT doğrudan okuma bu fazda yapılmaz.** Ham birim erişimi yönetici ister. Engine'de yapılırsa tüm kullanıcıların
    dosya adları IPC'ye taşınır ve elle NTFS kayıt ayrıştırma (fixup, `$ATTRIBUTE_LIST`) eklenir; bu, saldırı yüzeyi
    ve bakım maliyetidir. Klasik taramanın süresi ölçülüp rapora yazılır. MFT okuyucu, ölçüm yetersiz kalırsa Faz 5
    adayıdır.
- **Kopya bulucu:**
  - Kademeli eşleştirme: boyut → ilk/son 64 KB karması → tam XxHash3. `System.IO.Hashing` Microsoft paketidir; tek yeni
    bağımlılıktır.
  - Aynı dosyanın sabit bağlantıları (birim seri no + dosya kimliği aynı) kopya sayılmaz.
  - Kaldırma Windows'un **Geri Dönüşüm Kutusu**'na yapılır: `SHFileOperationW` + `FOF_ALLOWUNDO` +
    `FOF_WANTNUKEWARNING` (dosya kutuya sığmazsa Windows kalıcı silmeden önce sorar). Trade-off: `IFileOperation`
    daha yeni API'dir ama COM arayüz tanımları ister; tek dosyalık bu çağrı aynı davranışı verir. Geri alma
    Windows'un kendi "Geri yükle" komutudur.
  - Kaldırmadan hemen önce hem kalacak dosya hem kaldırılacak dosya tam karmayla yeniden doğrulanır; tarama sonrası
    değişen dosyaya dokunulmaz.
  - Bulut yer tutucuları (`RECALL_ON_DATA_ACCESS`, `OFFLINE`) ve sistem dosyaları taranmaz: okumak indirmeyi tetikler.
  - Her grupta en az bir kopya kalır. Bu UI'da ve testte zorlanır.
  - Kopyayı sabit bağlantıya dönüştürme **sunulmaz**: birine yapılan düzenleme ötekini de değiştirir ve kullanıcı
    bunu beklemez.

### 6. VirusTotal hash sorgusu (istemci)

- Yalnızca kullanıcı kendi API anahtarını girdiyse ve her dosya için ayrı tıkladığında çalışır.
- Yalnızca SHA-256 gönderilir; dosya yüklenmez: `GET https://www.virustotal.com/api/v3/files/{sha256}`.
- Anahtar `%LOCALAPPDATA%\SsayCare\virustotal.key` dosyasında DPAPI (CurrentUser, ek entropi) ile şifreli saklanır;
  `settings.json`'a ve log'a yazılmaz. `CryptProtectData` doğrudan çağrılır. Trade-off: `ProtectedData` paketi tek
  çağrı için yeni bağımlılık olurdu.
- Ücretsiz anahtarın dakikada 4 istek sınırı yerelde de uygulanır: sınır doluysa ağa çıkılmaz, bekleme süresi gösterilir.
- "Bulunamadı" sonucu "temiz" diye sunulmaz; VirusTotal dosyayı hiç görmemiş demektir.

### 7. Bu fazda olmayanlar

CLAUDE.md §6.9'daki süreç yöneticisi, dosya kilit çözücü, Windows Sandbox başlatıcı ve hosts düzenleyici Faz 4
listesinde yoktur; Faz 5'e bırakılır.

## Sonuçlar

- Yeni projeler: `SsayCare.Modules.Toolbox` (onarım, artık tarama), `SsayCare.Modules.Updates` (sürücüler, güncelleme
  durumu raporu) ve test projeleri.
- Yeni bağımlılık: `System.IO.Hashing`.
- Riskler:
  - winget CLI çıktısı sürümler arasında değişebilir; ayrıştırıcı testlerle sabitlenir.
  - WUA aramaları uzun sürebilir; iptal edilebilir ve ilerleme raporlanır.
  - Artık tarama sezgiseldir; ön seçim dar tutulur ve her şey karantinaya gider.
