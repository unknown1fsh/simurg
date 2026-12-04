# ADR-0018: Optimizasyon modülü (Faz 2) — tanımlı kataloglar, Windows'un kendi mekanizmaları

- Durum: Kabul edildi — 2026-12-04
- İlgili: ADR-0005 (whitelist), ADR-0006 (journal), ADR-0011 (kapsam), ADR-0013 (yürütme), CLAUDE.md §6.4

## Bağlam
Faz 2 eylemleri dosya değil sistem yapılandırması değiştirir: registry değerleri, servis başlangıç tipleri, disk bakımı.
Rakiplerin bu alandaki asıl riski serbest biçimli "tweak" listeleridir: belgelenmemiş anahtarlar, sürüm kontrolü olmadan
uygulanan değerler, geri alınamayan servis kapatmaları. Engine istemciden yol, değer ya da komut kabul etmez (ADR-0005).

## Karar

### Genel
- Yeni modül **`SsayCare.Modules.Optimization`** (yalnızca `Core`'a bağlı). Her özellik ayrı `ActionId` ve sağlayıcıdır.
- Her registry/servis değişikliği yazılmadan önce journal'a önce-durumuyla girer (`RegistryValueSet`,
  `ServiceStartTypeChanged`). Geri alma, Faz 1'deki genel `RollbackService` ile yapılır; eyleme özel geri alma kodu yoktur.
- `ActionEnvironment` bir **`SystemControls`** kaydıyla genişler: yazma yetenekli registry (çağıran SID'ine çözülür),
  registry yazma politikası, servis yöneticisi, imza denetçisi, depolama bilgisi ve **kapalı** sistem araçları.
  Analiz yine yalnızca salt okuma bağlamını kullanır. Yazma bağımlılıklarının analizde çağrılmadığı sözleşme testleriyle
  kanıtlanır.
- Hedefler (yol, değer, servis adı) **kodda tanımlı kataloglardır**. Engine'e gelen tek girdi analizin bulgu kimlikleridir.

### Başlangıç Yöneticisi (`optimization.startup.user` / `.machine`)
- Kaynaklar: `Run` (HKCU, HKLM, HKLM\WOW6432Node) ve Başlangıç klasörleri (kullanıcı + ortak).
- Devre dışı bırakma = Windows'un **`StartupApproved`** değeri (12 bayt; ilk bayt 0x03 kapalı, 0x02 açık; ardından
  FILETIME). Görev Yöneticisi'nin Başlangıç sekmesiyle aynı mekanizmadır. Girdi silinmez; değer önce-durumuyla journal'a
  girer.
- Her öğenin kanıtı: komut, dosya yolu, dosya var/yok, **Authenticode imza durumu**. Hiçbir öğe varsayılan seçili değildir.
  Öneri yalnızca yerel ve açıklanabilir: imzasız ya da dosyası olmayan öğe işaretlenir.
- Zamanlanmış görevler, servisler, Explorer eklentileri bu eylemde **salt okunur da listelenmez** (VARSAYIM: Faz 3'te
  güvenlik denetimiyle birlikte gelir; servisler kendi eylemindedir).
- Ölçülen açılış etkisi: Diagnostics-Performance olay günlüğü (Event ID 101/102/103) okuma **bu fazda yok**. Etki
  ölçülemiyorsa sayı gösterilmez (CLAUDE.md §1.3). DOĞRULA: olay şemasının uygulama yolu ile eşleştirilmesi (Faz 5, sağlık
  skoru ile).

### Sistem ayarları (`optimization.tweaks.user` / `.machine`)
- Her ayar bir **katalog girdisidir**: kimlik, başlık/neden metni, risk, OS aralığı, kapsam ve uygulanacak değerler
  (yol → değer). Analiz yalnızca **henüz uygulanmamış** ayarları bulgu yapar. Geri alma = önce-değerler (yoksa silme).
- Tercih sırası: **belgelenmiş Group Policy anahtarı**, yoksa Windows ayarlar uygulamasının kendi yazdığı kullanıcı değeri.
- Katalog dışı bırakılanlar ve nedenleri:
  - "Görsel efektler: en iyi performans": `VisualFXSetting` tek başına uygulanmaz,
    `UserPreferencesMask` + `SystemParametersInfo` gerekir. Yarım uygulama placebo olur.
  - Widgets `TaskbarDa`: 24H2'de UCPD sürücüsü kullanıcı dışı yazmayı engeller. Yerine `Dsh\AllowNewsAndInterests`
    politikası kullanılır.
  - TCP "optimizer" değerleri ve `SystemResponsiveness` / `NetworkThrottlingIndex`: placebo.
  - Arka plan uygulama politikası (`LetAppsRunInBackground`): mağaza uygulamalarının bildirimlerini de keser.
    Bu fazda yok.
- Windows 11 klasik bağlam menüsü, belirli bir CLSID'nin **kullanıcı başına** geçersiz kılınmasıdır
  (`HKCU\Software\Classes\CLSID\{86ca1aa0-…}\InprocServer32`). Registry yazma politikası COM anahtarlarını kapatır. Bu tek
  anahtar için politikaya **dar bir istisna** eklenir: yalnızca HKCU, yalnızca bu CLSID. Testle sabitlenir.
  DOĞRULA: `HKU\{SID}\Software\Classes` bağlantısının `HKU\{SID}_Classes`'a yazdığı (Sandbox).
- Anahtar varlığına bağlı ayarlar (klasik menü) için yeni kayıt `RegistryKeyCreated`: uygulama sırasında oluşturulan
  en üst anahtar journal'a girer; geri almada altında hiç değer kalmamışsa silinir, değer varsa dokunulmaz.

### Bağlam menüsü (`optimization.context-menu.user` / `.machine`)
- Yalnızca statik fiil (`shell\<verb>`) girdileri listelenir. Devre dışı bırakma = Windows'un `LegacyDisable` değeri.
- Windows'un kendi fiilleri listelenmez: komutu `%windir%` altında olan ya da bilinen sistem fiilleri.
- `shellex` (COM eklentisi) işleyicileri listelenmez; bunları kapatmak CLSID düzenlemesi gerektirir.

### Servisler (`optimization.services.safe` / `.balanced`)
- Profil başına **kısa ve savunulabilir** bir liste vardır; her servis için hedef başlangıç tipi ve neden metni tanımlıdır.
- Değişiklik yalnızca **SCM API** ile yapılır (`ChangeServiceConfig` / `ChangeServiceConfig2` gecikmeli başlatma).
  Registry'deki `Services` ağacı yazma politikasında kapalı kalır.
- **Kilitli** servisler hiçbir profilde değişmez. Liste katalogda sabittir: RpcSs, DcomLaunch, RpcEptMapper,
  WinDefend, WdNisSvc, SecurityHealthService, mpssvc, BFE, wuauserv, UsoSvc, WaaSMedicSvc, BITS, TrustedInstaller,
  Winmgmt, EventLog, CryptSvc, Dhcp, Dnscache, LSM, SamSs, ProfSvc, Schedule, Power, PlugPlay, AudioSrv,
  AudioEndpointBuilder, Themes, ShellHWDetection, wscsvc, VaultSvc, gpsvc.
- Bağımlılık denetimi: hedef servise bağımlı, devre dışı olmayan bir servis varsa bulgu üretilir ama **uyarıyla** ve
  seçilemez değil, seçili gelmez.
- Risk `Moderate` → restore point zorunlu (ADR-0010). Erişim reddedilen (TrustedInstaller korumalı) servisler atlanır ve
  raporlanır.
- SysMain, WSearch gibi tartışmalı servisler **hiçbir profilde yok**: kapatmanın etkisi donanıma göre olumsuz olabilir.
- Profil yalnızca servisi "daha az otomatik" yöne taşır (Otomatik → El ile → Devre dışı); hiçbir servisi açmaz.
- **"Oyun" servis profili yok.** Windows 11 varsayılanları çoğu servisi zaten tetikleyiciyle başlatır. Oyunda ölçülebilir
  etkisi olan bir servis kapatma bulunmadı; oyuncuların ihtiyaç duyduğu servisler (Xbox, IP Helper/Teredo) bu tür
  profillerde yanlışlıkla kapanır. Oyun ihtiyacı Oyun Modu ile karşılanır (CLAUDE.md §1.4: placebo yok).
- Okuma: `System.ServiceProcess.ServiceController` (Engine'in hosting paketiyle zaten bağımlılık grafiğinde; yeni indirme
  yok). Yazma ve gecikmeli başlatma: CsWin32 ile `ChangeServiceConfig` / `ChangeServiceConfig2W`.

### Disk (`optimization.disk.optimize`)
- Medya tipi ve sağlık: `root\Microsoft\Windows\Storage` WMI (`MSFT_Partition` → `MSFT_PhysicalDisk.MediaType`,
  `MSFT_StorageReliabilityCounter`). Yeni bağımlılık yok (System.Management zaten Platform'da).
- Optimizasyon = `defrag.exe <sürücü>: /O`: Windows medya tipine göre doğru işlemi seçer (HDD birleştirme, SSD ReTrim).
  SSD'ye birleştirme **asla** istenmez. Medya tipi bilinmeyen birim bulgu olmaz.
- Komut satırı kapalı bir `SystemToolCommand` türünden Platform'da üretilir. Engine'e gelen hiçbir metin araca geçmez.
- Değişiklik değil bakım işi olduğu için journal'a bilgi kaydı (`MaintenanceRun`) olarak girer. Geri alma gerekmez.

### Oyun Modu (tray süreci)
- Bu fazda: **güç planı** yüksek performansa alınır (`PowerSetActiveScheme`; Ultimate Performance varsa o, yoksa High
  Performance). Önceki plan ayarlara yazılır; kapatınca, tray çıkınca ya da çökme sonrası açılışta geri yüklenir.
  Pilde çalışırken uyarı verilir.
- VARSAYIM: Güç planı kullanıcının kendi oturum ayarıdır ve standart kullanıcı değiştirebilir. Engine journal'ına değil,
  tray ayarlarına (çökme kurtarma) kaydedilir.
- Bu fazda **yok**:
  - Odak Yardımı: belgelenmiş API yok, WNF hilesi kullanılmaz.
  - Oturum boyu Windows Update duraklatma: Engine komutu gerekir, Faz 4'te güncellemelerle birlikte gelir.
  - Oyun algılama (Steam/Epic/GOG) ve otomatik kapat-geri al.
  - Arka plan uygulamalarını kapatma.

## Sonuçlar
- (+) Her değişiklik journal'da ve genel geri alma ile tek tıkla geri alınır; yeni geri alma kodu yazılmaz.
- (+) Katalog dışı hiçbir değer yazılamaz; liste kod incelemesiyle denetlenir.
- (+) Bulgu metinlerindeki çevrilecek argümanlar `res:` önekiyle taşınır (`LocalizedText.ResourceArg`); Engine dil
  bağımsız kalır.
- (−) Katalog dar: rakiplerdeki birçok "tweak" bilinçli olarak yok (yukarıda gerekçeli).
- (−) Oyun Modu bu fazda yalnızca güç planıdır.
