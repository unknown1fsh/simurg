# Simurg (eski adıyla SSAY Care) — Mimari Dokümanı (Faz 0 Taslağı, v0.1)

> Durum: **ONAYLANDI (2026-12-04).** Açık sorular önerilen seçeneklerle kapatıldı:
> 1. Makine kapsamlı eylemler yalnızca `BUILTIN\Administrators` üyesi çağıranlar için (ADR-0011).
> 2. Farklı birimlerde karantina: birim başına ACL'li gizli `X:\.SsayCareQuarantine` (ADR-0008).
> 3. Restore point sıklık sınırı değiştirilmez; sıra numarasıyla doğrulanır, kullanıcıya sorulur (ADR-0010).
>
> **Faz 0 uygulama notları (taslaktan sapmalar — kod esastır):**
> - Port arayüzleri `SsayCare.Core.Ports` altında (Platform'da değil); **System.IO.Abstractions kullanılmıyor** — kendi dar `IReadOnlyFileSystem`/`ISecureFileOps` portlarımız yeterli, ek bağımlılık yok.
> - TFM `net10.0-windows10.0.19041.0` (CA1416 platform analizi için sürümlü TFM).
> - Pipe sunucusu ve çağıran doğrulaması `SsayCare.Engine/Ipc` içinde; `SsayCare.Ipc` yalnızca protokol + istemci (UI sürecine yüklenir, üçüncü parti bağımlılığı yok — test ile kanıtlı).
> - Karantinadan geri yükleme: hedef dizin `FILE_SHARE_DELETE` olmadan açılıp "sabitlenir", sonra tam yolla rename (RootDirectory'li rename hata 87 döndüğü için). Sabitlemenin yeniden adlandırmayı engellediği testle kanıtlı.
> - `FileQuarantined` kaydı hash taşımaz (write-ahead: kayıt taşımadan önce yazılır); SHA-256 taşıma sonrası manifest'e yazılır.
> - `IServiceManager` Faz 2'de SCM ile uygulandı (`WindowsServiceManager`). `IScheduledTaskManager` Faz 3'e ertelendi (Engine'de `NotSupported`).
> - IPC protokolü ayrıntıları: `docs/IPC-PROTOCOL.md`.
>
> Etiketler: **VARSAYIM:** doğrulanmamış kabul · **DOĞRULA:** Faz 0'da küçük deneyle/Microsoft Learn ile teyit edilecek davranış · **AÇIK SORU:** senin kararın gerekiyor.

---

## 1. Hedef ve kapsam (Faz 0)

Faz 0 kullanıcıya görünen hiçbir özellik üretmez. Ürettiği şey, sonraki her fazın üzerine oturacağı **güvenlik ağı ve sözleşmelerdir**:

- Solution iskeleti, build/analyzer/test altyapısı, CI.
- `Core` sözleşmeleri (eylem yaşam döngüsü, bulgu, risk, changeset).
- `Platform` soyutlamaları (dosya sistemi, registry, servis, görev, WMI, restore point) + gerçek implementasyonların ilk dilimi.
- `Safety` katmanı: Journal, Karantina, Registry yedeği, Restore Point, Deny-list/Yol doğrulayıcı — **testleriyle**.
- `Ipc` iskeleti: çerçeveleme, sözleşmeler, ACL'li pipe sunucusu/istemcisi, çağıran doğrulaması.

---

## 2. Tehdit modeli (mimarinin neden böyle olduğu)

Bir "bakım aracı" iki yönden tehlikelidir: **(a)** kullanıcının sistemine kendi hatasıyla zarar vermesi, **(b)** SYSTEM yetkili servisinin saldırganlar için yetki yükseltme (LPE) kapısı olması. Rakip ürünlerin geçmişinde (b) tipinde çok sayıda CVE var; tasarım buna göre yapılıyor.

| # | Tehdit | Karşı önlem |
|---|---|---|
| T1 | Düşük yetkili süreç pipe üzerinden servise keyfi işlem yaptırır | Serbest girdi yok: sadece `ActionId` + tipli parametre; uygulama planı **Engine'in kendi ürettiği** analiz kimliklerine atıfla çalışır (bkz. §5.3). |
| T2 | Junction/symlink takası ile SYSTEM servisine korumalı dosya sildirme (klasik "temp klasörü" LPE'si) | Kullanıcıya ait yollarda işlemler **kullanıcıyı taklit ederek** (impersonation) yapılır; tüm silmeler **handle tabanlı** ve `FILE_FLAG_OPEN_REPARSE_POINT` ile; silmeden önce handle üzerinden nihai yol tekrar doğrulanır (TOCTOU). Bkz. §6.4. |
| T3 | Pipe squatting (saldırgan aynı adla pipe'ı önce açar) | Sunucu `FILE_FLAG_FIRST_PIPE_INSTANCE`; istemci `GetNamedPipeServerProcessId` ile sunucunun bizim servis süreci olduğunu doğrular. |
| T4 | Standart kullanıcı, paylaşılan PC'de makine geneli ayarları değiştirir | **Yetki kapsamı modeli** (§5.4): makine kapsamlı eylemler çağıranın Administrators üyesi olmasını ister. |
| T5 | Yarım kalan işlem (çökme/elektrik) sistemi tutarsız bırakır | Write-ahead journal + açılışta kurtarma (§6.1). |
| T6 | Kural verisi (JSON / winapp2.ini) ile kötü niyetli yol enjeksiyonu | Kurallar da aynı yol doğrulayıcıdan ve deny-list'ten geçer; içe aktarılan kurallar varsayılan `Moderate` + önizleme zorunlu. |
| T7 | Karantinadaki dosyalar başka kullanıcılarca okunur (gizlilik) | Karantina kökü ACL: yalnızca SYSTEM + Administrators; kullanıcı bazlı alt klasörde sahibi kullanıcıya salt okuma yok — geri yükleme Engine üzerinden. |

---

## 3. Süreç modeli

```
 Kullanıcı oturumu (Medium IL, yetkisiz)                       Session 0 (LocalSystem)
┌─────────────────────────────┐                             ┌──────────────────────────────────────┐
│ Simurg.Tray.exe (WinForms)   │   \\.\pipe\SsayCare.Engine.v1 │ Simurg.Engine.exe (Windows Service)   │
│  Tray + yüzen buton (GDI)    │──── ACL'li, çerçeveli JSON ──►│  PipeServer → CallerVerifier          │
│  sürekli, hafif              │◄─── olay akışı (ilerleme) ────┤  → CommandDispatcher (whitelist)      │
└──────────┬──────────────────┘                             │  → ActionHost (Analyze/Preview/Apply) │
   adlandırılmış olaylar                                    │  → Safety (Journal, Quarantine, RP)   │
   (göster/ayarlar/çıkış)                                   │  → Modules → Platform (Win32/WMI)     │
┌──────────┴──────────────────┐                             │                                      │
│ Simurg.exe (WPF)             │──── aynı sözleşme ──────────►│                                      │
│  ana pencere, isteğe bağlı   │                             │                                      │
└─────────────────────────────┘                             │                                      │
┌─────────────────────────────┐                             │                                      │
│ scc.exe (CLI)                │──── aynı sözleşme ──────────►│                                      │
└─────────────────────────────┘                             └──────────────────────────────────────┘
```

UI iki süreçtir (ADR-0017): WPF her süreçte Direct3D cihazı açıp GPU sürücülerini yüklediği için, sürekli açık yüzen buton
ayrı ve GDI ile çizilen bir süreçtedir. Ana pencere yalnızca açıkken bellekte durur.

**Kararlar**

- **UI asla yükseltilmez.** `app.manifest`: `asInvoker`, PerMonitorV2 DPI.
- **Engine tek süreç**, servis olarak `LocalSystem`. VARSAYIM: `LocalService` + gerekli ayrıcalıklar ile çalıştırmak (en az yetki) VSS/Restore Point, servis yapılandırması, HKLM politika yazımı ve diğer kullanıcıların profillerine erişim nedeniyle pratik değil. Bunun yerine: servis SID'i ile **ayrıcalık budama** (`RequiredPrivileges` — sadece ihtiyaç duyulan `SeBackup/SeRestore/SeTakeOwnership/SeShutdown...`). DOĞRULA: Restore point oluşturma için gereken tam ayrıcalık seti.
- **Engine kapalıyken** UI salt okuma modunda açılır (izleme, rapor), değişiklik butonları devre dışı ve sebebi yazılır.
- **Sensör modülü (LibreHardwareMonitor) Engine'e gömülmez**, ayrı bir opsiyonel yardımcı süreç olarak Faz 4/5'te ele alınır — çekirdek sürücü yüklemesi ana servisin güvenlik yüzeyine girmemeli. VARSAYIM: PawnIO'nun ARM64 desteği yok/sınırlı; ARM64'te sensörler "desteklenmiyor".

---

## 4. Solution ve dosya ağacı

```
SsayCare/
├─ SsayCare.slnx                       # .NET 10 varsayılan XML solution formatı
├─ global.json                         # SDK sabitleme (10.0.x, rollForward: latestFeature)
├─ Directory.Build.props               # net10.0-windows, Nullable, TreatWarningsAsErrors, LangVersion 14, AnalysisLevel latest-all
├─ Directory.Packages.props            # Central Package Management — tüm sürümler tek yerde
├─ .editorconfig  .gitattributes  .gitignore
├─ CLAUDE.md                           # master prompt (çalışma kuralları)
├─ CHANGELOG.md
├─ .github/workflows/ci.yml            # windows-latest: restore, build (x64+arm64), test, format --verify-no-changes
├─ sandbox/
│  └─ SsayCare.Integration.wsb         # Windows Sandbox: build çıktısı salt okuma map + test runner
├─ docs/
│  ├─ ARCHITECTURE.md  SAFETY.md  RULES-SPEC.md  SCORING.md (Faz 5)  IPC-PROTOCOL.md
│  └─ ADR/0001-....md … (bkz. §9)
├─ src/
│  ├─ SsayCare.Core/                   # bağımlılıksız domain
│  │  ├─ Actions/        IMaintenanceAction, ActionDescriptor, ActionId, ActionScope, lifecycle result tipleri
│  │  ├─ Findings/       Finding, FindingId, Evidence, Gain (Measured/Estimated)
│  │  ├─ Changes/        ChangesetId, ChangeRecord (+ alt tipler), ChangeState
│  │  ├─ Compatibility/  OsRequirement, OsInfo, Edition, Architecture
│  │  ├─ Safety/         IChangeJournal, IQuarantine, IRestorePointService, IPathPolicy (sözleşmeler)
│  │  ├─ Exceptions/     SsayCareException, PathDeniedException, ReparsePointException, JournalCorruptException …
│  │  └─ AppInfo.cs      ProductName, sürüm, pipe adı
│  ├─ SsayCare.Platform/               # soyutlamalar + Win32 implementasyonları (CsWin32)
│  │  ├─ Abstractions/   IFileSystem (System.IO.Abstractions), ISecureFileOps, IRegistry, IServiceManager,
│  │  │                  ITaskSchedulerService, IWmiClient, IProcessInfo, IOsInfoProvider, IClock, IImpersonation
│  │  ├─ Windows/        gerçek implementasyonlar
│  │  ├─ KnownPaths.cs  KnownRegistryKeys.cs
│  │  └─ NativeMethods.txt               # CsWin32 girdi listesi
│  ├─ SsayCare.Safety/                 # Journal (SQLite), Quarantine, RegistryBackup, RestorePoint, PathPolicy, RecoveryService
│  ├─ SsayCare.Ipc/                    # DTO'lar, JSON source-gen context, framing, PipeServer, PipeClient, CallerVerifier
│  ├─ SsayCare.Engine/                 # Worker Service host + CommandDispatcher + ActionHost  (Faz 0: iskelet)
│  ├─ SsayCare.Modules.*/              # Faz 1+ (Faz 0'da oluşturulmaz — boş proje tutmayacağız)
│  ├─ SsayCare.Rules/                  # Faz 1+
│  ├─ SsayCare.Client/                 # Faz 1: UI teknolojisinden bağımsız istemci kodu (ayarlar, Engine geçidi, geometri)
│  ├─ SsayCare.Tray/                   # Faz 1: hafif sürekli süreç — tray + yüzen buton (WinForms/GDI, ADR-0017)
│  ├─ SsayCare.App/                    # Faz 1: WPF ana pencere, yalnızca açıkken çalışır
│  └─ SsayCare.Cli/                    # Faz 1 (iskelet) / Faz 5 (tam)
└─ tests/
   ├─ SsayCare.Testing/                # paylaşılan fake'ler: RecordingFileSystem, InMemoryRegistry, FakeClock, "WriteForbidden" sarmalayıcıları
   ├─ SsayCare.Core.Tests/
   ├─ SsayCare.Platform.Tests/         # sadece yan etkisiz/okuma testleri + temp dizinde güvenli FS testleri
   ├─ SsayCare.Safety.Tests/           # journal, karantina, yol politikası, reparse testleri
   ├─ SsayCare.Ipc.Tests/              # framing, serileştirme, ACL kurulumu, reddedilen komutlar
   └─ SsayCare.IntegrationTests/       # [Trait("Category","Destructive")] — sadece Sandbox/VM'de, CI'da ve dev makinede atlanır
```

**Bağımlılık yönü (analyzer ile zorlanır — NetArchTest veya basit reflection testi):**

```
App, Cli ─► Ipc ─► Core
Engine ─► Ipc, Modules.*, Safety, Platform, Core
Modules.* ─► Core, Platform(Abstractions), Safety(sözleşmeler Core'da)
Safety ─► Core, Platform
Platform ─► Core
Core ─► (hiçbiri)
```

App **Modules/Safety/Platform'a referans veremez** — bu bir test ile kırmızıya düşer.

---

## 5. Engine ve IPC

### 5.1 Protokol

- Pipe: `\\.\pipe\SsayCare.Engine.v1`, `PipeTransmissionMode.Byte`, `PipeOptions.Asynchronous | FirstPipeInstance`, `NamedPipeServerStreamAcl.Create` ile güvenlik tanımlayıcısı.
- Çerçeve: `[uint32 LE uzunluk][UTF-8 JSON]`, maksimum çerçeve 4 MiB (aşan = bağlantı kesilir).
- Serileştirme: **System.Text.Json source generator** (polimorfik tipler `[JsonDerivedType]` ile, kapalı liste). MessagePack yerine STJ: ek bağımlılık yok, trimming/AOT uyumlu, "typeless" deserileştirme riski yok. Trade-off: ~2–3x daha büyük payload — yerel pipe için önemsiz.
- Mesaj tipleri: `Request{CorrelationId, Command}` → `Response{CorrelationId, Result|Error}` ve sunucudan `Event{CorrelationId, Progress|Log}`.
- Sürümleme: el sıkışmada `ProtocolVersion`; uyumsuzsa UI "Engine güncel değil" der.

### 5.2 ACL ve çağıran doğrulaması

- DACL: `SYSTEM: Full`, `Administrators: Full`, `INTERACTIVE: ReadWrite` — `NETWORK` açıkça **reddedilir** (yerel pipe'lar SMB üzerinden de erişilebilir olabilir). Ayrıca `PipeOptions.CurrentUserOnly` sunucuda kullanılmaz (servis SYSTEM), istemcide kullanılmaz (sunucu kullanıcısı farklı).
- Her bağlantıda: `GetNamedPipeClientProcessId` → `QueryFullProcessImageName` → **Authenticode doğrulaması** (`WinVerifyTrust`) + yayıncı sertifika parmak izi sabit listesi. Geliştirme derlemesinde imzasız istemci yalnızca `DEBUG` + yerel geliştirici bayrağıyla kabul edilir.
- **Dürüst sınır:** Süreç kimliği/imza kontrolü bir derinlik savunmasıdır, kesin değil (aynı kullanıcı imzalı süreci başlatıp içine kod enjekte edebilir). Asıl güvenlik garantisi T1'deki **komut whitelist'i** ve T4'teki **yetki kapsamı** — imza kontrolü bunların yerine geçmez.

### 5.3 Komut modeli — "Engine kendi analizine güvenir"

Kritik kural: istemci **yol, registry anahtarı, servis adı, komut satırı göndermez.**

```
1. Analyze(ActionId, AnalyzeOptions)    → Engine analiz eder, sonucu bellekte+journal'da tutar → AnalysisId + Finding[] döner
2. Preview(AnalysisId, FindingId[])     → tam değişiklik listesi
3. Apply(AnalysisId, FindingId[], ApplyOptions) → sadece Engine'in kendisinin ürettiği bulgular uygulanır
4. Verify / Rollback(ChangesetId)
```

- `AnalyzeOptions`/`ApplyOptions` alanları: enum, bool, sınırlı sayılar, ve **kapalı listeden** seçimler (örn. tarayıcı profil kimliği — o da Engine'in keşfettiği listeden).
- Kullanıcı tanımlı yollar (Gelişmiş Temizleyici, Faz 4+) istisnadır: o yol da `IPathPolicy`'den geçer ve işlemler **çağıranı taklit ederek** yapılır — yani kullanıcı kendi yetkisinin ötesine hiçbir şey sildiremez.
- Analizlerin TTL'i var (varsayılan 15 dk); süresi geçmiş analizle Apply reddedilir (sistem durumu değişmiş olabilir).

### 5.4 Yetki kapsamı (ActionScope)

| Scope | Örnek | Kim çağırabilir | Nasıl yürütülür |
|---|---|---|---|
| `CurrentUser` | Kullanıcı Temp, tarayıcı önbelleği, HKCU tweak'leri | Pipe'a bağlanabilen her interaktif kullanıcı | **Çağıranı taklit ederek** (`ImpersonateNamedPipeClient`) |
| `Machine` | Servis başlangıç tipi, HKLM politikaları, Windows Update önbelleği, DISM | Çağıranın token'ı `BUILTIN\Administrators` üyesi (UAC filtreli token'da "deny-only" grup olarak bile görünür — DOĞRULA) | SYSTEM bağlamında |

AÇIK SORU 1'e bakın (standart kullanıcının makine kapsamlı işlemleri).

---

## 6. Güvenlik katmanı (Safety)

### 6.1 Changeset Journal

- **SQLite**, `journal_mode=WAL`, `synchronous=FULL` (journal için hız değil dayanıklılık önemli).
- Konum: `%ProgramData%\SsayCare\journal.db`, ACL: SYSTEM + Administrators.
- Durum makinesi (her `ChangeRecord` için):

```
Planned ──(önce-durum yakalandı, fsync)──► Prepared ──(değişiklik yapıldı)──► Applied ──► Verified
   │                                         │                                 │
   └──────────── iptal ──────────────────────┴──► RolledBack / RollbackFailed ◄┘
```

- **Write-ahead kuralı:** Bir değişiklik, `Prepared` kaydı (önce-durum + yedek referansı) diske yazılmadan uygulanamaz. `ChangeRecord` uygulayıcısı bu sırayı API düzeyinde zorlar (`journal.BeginChange(...)` bir `IPreparedChange` döner; `Commit()` çağrılmadan durum `Applied` olmaz).
- **Açılış kurtarması:** Engine başlarken `Prepared` durumda kalan kayıtları tespit eder; her biri için gerçek sistem durumunu okuyup "uygulanmış mı / uygulanmamış mı" sınıflandırır, changeset'i `Interrupted` olarak işaretler ve UI'a geri alma önerisi gönderir. **Otomatik geri alma yapılmaz** (kullanıcı onayı).
- Şema migration: basit sürüm tablosu + sıralı SQL betikleri (EF Core yok — ADR-0006).

### 6.2 Kayıt tipleri (ChangeRecord alt tipleri, Faz 0'da tanımlanan)

`FileDeleted` (doğrudan, sadece `Safe`), `FileQuarantined`, `RegistryValueChanged`, `RegistryValueDeleted`, `RegistryKeyDeleted`, `ServiceStartTypeChanged`, `ScheduledTaskStateChanged`, `RestorePointCreated` (bilgi kaydı). Diğerleri (AppX, StartupApproved, DNS…) ilgili fazda eklenir.

Faz 2 (ADR-0018): `RegistryKeyCreated` (Apply sırasında oluşturulan en üst anahtar; geri almada altında değer kalmadıysa silinir) ve `MaintenanceRun` (bilgi kaydı: Windows bakım aracı çalıştı, ör. `defrag /O`). StartupApproved ayrı bir tip değildir: `RegistryValueSet` ile kaydedilir.

### 6.3 Registry yedeği

- **Otorite yapılandırılmış veridir:** journal'da önce-durum (tip + ham bayt) tutulur; geri alma bundan yapılır, `.reg` dosyasından değil.
- **İnsan okunur `.reg` dosyası** (`Windows Registry Editor Version 5.00`, UTF-16 LE BOM) ayrıca `Changesets\{id}\registry\*.reg` altına yazılır — denetim ve son çare manuel geri yükleme için. Kendi exporter'ımız (reg.exe süreci başlatmıyoruz); round-trip testi: export → parse → aynı bayt.
- Silinen anahtar ağaçları için boyut sınırı (varsayılan 10.000 değer); aşılırsa işlem reddedilir.

### 6.4 Dosya işlemleri ve yol politikası (`IPathPolicy` + `ISecureFileOps`)

Her dosya işlemi şu sırayla:

1. **Kanonikleştir:** `\\?\` önekli tam yol, `.`/`..` çözülmüş, 8.3 kısa adlar uzun ada genişletilmiş, ADS (`:stream`) reddedilir.
2. **İzinli kök kontrolü:** yol, eylemin bildirdiği izinli köklerden birinin altında olmalı.
3. **Deny-list kontrolü:** (bkz. SAFETY.md) `%SystemRoot%\System32` (+ SysWOW64, WinSxS — yalnızca DISM üzerinden), kullanıcı bilinen klasörleri (`SHGetKnownFolderPath`: Desktop, Documents, Pictures, Music, Videos, Downloads*), OneDrive kökleri (registry'deki tüm hesaplar), `%ProgramFiles%` (kaldırıcı hariç), sürücü kökleri, BitLocker meta dosyaları vb. *Downloads: Faz 4 büyük dosya yöneticisinde salt rapor.
4. **Handle aç:** `CreateFile(FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS, DELETE | FILE_READ_ATTRIBUTES)`.
5. **Handle üzerinden doğrula:** öznitelik reparse point ise → atla (junction/symlink izlenmez, kendisi de silinmez — raporlanır). Bulut yer tutucusu (`FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` / `RECALL_ON_OPEN`) → atla. `GetFinalPathNameByHandle` sonucu tekrar 2–3. adımdan geçirilir (TOCTOU kapanır).
6. **Sil/taşı handle ile:** `SetFileInformationByHandle(FileDispositionInfoEx, POSIX_SEMANTICS | IGNORE_READONLY_ATTRIBUTE?)` veya karantina için `FileRenameInfoEx`. Kilitliyse (`ERROR_SHARING_VIOLATION`) → atla, raporla, çökme yok.
7. Dizin gezintisi de aynı kurallarla: reparse point'e inilmez.

DOĞRULA: `FileDispositionInfoEx`/`FileRenameInfoEx` Windows 10 22H2'de mevcut (1709+ / 1809+); POSIX semantiği NTFS dışı dosya sistemlerinde (FAT/exFAT USB) desteklenmez → klasik disposition'a düşülür.

### 6.5 Karantina

- Kök: `%ProgramData%\SsayCare\Quarantine\{changesetId}\` — **aynı birimdeki** dosyalar için rename (anında, ACL/zaman damgası/ADS korunur).
- **Farklı birimdeki dosyalar:** AÇIK SORU 2.
- Her öğe için manifest: orijinal tam yol, boyut, SHA-256, öznitelikler, zaman damgaları, sahip SID.
- Geri yükleme: orijinal yolda dosya varsa → çakışma, kullanıcıya sorulur (üzerine yazma varsayılan değil).
- TTL: varsayılan 7 gün; temizlik Engine içindeki zamanlayıcıyla, journal'a `QuarantinePurged` kaydıyla. Disk doluluğu > %95 ise kullanıcıya erken boşaltma önerilir (otomatik değil).

### 6.6 Sistem Geri Yükleme Noktası

- `SRSetRestorePointW` (srclient.dll) birincil, WMI `SystemRestore.CreateRestorePoint` yedek. Gerekçe: Win32 API, durum kodunu ve sıra numarasını doğrudan döner.
- **DOĞRULA (önemli):** 24 saatlik `SystemRestorePointCreationFrequency` penceresinde API'nin "başarılı" dönüp nokta oluşturmadığı biliniyor. Bu yüzden: oluşturmadan önce/sonra `SystemRestore` WMI sınıfından en son sıra numarası okunur; artmadıysa sonuç `Skipped(FrequencyLimit)`. Kullanıcıya açıkça sorulur: "Son 24 saatte nokta var (tarih X) — onunla devam / iptal". **Registry değeri değiştirilerek limit aşılmaz** (Windows ayarını kullanıcıdan gizlice değiştirmek ilkeye aykırı) — AÇIK SORU 3.
- System Protection kapalı → `Moderate+` işlemler bloklanır, "Sistem korumasını aç" önerisi (bu Faz 0'da sadece tespit).

---

## 7. Core sözleşmeleri (ilk taslak)

Master prompt'taki imza korunarak iyileştirmeler: ilerleme raporlama, kapsam (scope), ölçülen/tahmini kazanç ayrımı, Analyze'ın yalnızca okuma bağlamı alması.

```csharp
namespace SsayCare.Core.Actions;

public interface IMaintenanceAction
{
    ActionDescriptor Descriptor { get; }

    // Yan etkisiz. ctx yalnızca okuma soyutlamaları verir (IReadOnlyFileSystem, IReadOnlyRegistry);
    // yazma arayüzleri bu katmana tip düzeyinde hiç ulaşmaz.
    Task<AnalysisResult> AnalyzeAsync(AnalysisContext ctx, IProgress<ActionProgress> progress, CancellationToken ct);

    Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct);

    // Her atomik değişiklik journal.BeginChange(...) ile öncelenir (write-ahead zorunlu).
    Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct);

    Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct);

    // Varsayılan implementasyon: journal'daki önce-durumlardan geri al. Eylemler özel davranış için override eder.
    Task<RollbackResult> RollbackAsync(ChangesetId id, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct);
}

public sealed record ActionDescriptor(
    ActionId Id,                       // "cleaning.system.user-temp" — kararlı, sürümlenmez
    ActionCategory Category,
    LocalizedText Title,               // resx anahtarı, metin değil
    LocalizedText Description,
    RiskLevel Risk,
    Reversibility Reversibility,
    ActionScope Scope,                 // CurrentUser | Machine
    bool RequiresReboot,
    bool RequiresRestorePoint,         // Risk >= Moderate ise analyzer bunu zorunlu kılar
    OsRequirement Compatibility);

public enum RiskLevel { Safe, Low, Moderate, High, Expert }
public enum Reversibility { FullyReversible, ReversibleViaQuarantine, ReversibleViaRestorePoint, Irreversible }
public enum ActionScope { CurrentUser, Machine }

public sealed record OsRequirement(
    int MinBuild, int? MaxBuild,
    EditionSet Editions,               // [Flags] Home | Pro | Enterprise | Education | Server(desteklenmez)
    ArchitectureSet Architectures);    // [Flags] X64 | Arm64

namespace SsayCare.Core.Findings;

public sealed record Finding(
    FindingId Id,
    LocalizedText Title,
    LocalizedText Why,                 // "Neden?" kartı
    RiskLevel Risk,
    Gain Gain,
    IReadOnlyList<Evidence> Evidence,  // hangi dosya eksik, hangi yol, hangi değer…
    bool SelectedByDefault);           // Risk > Low ise analyzer false zorlar

// Sahte metrik yasağının tip düzeyinde karşılığı: her sayı ölçülmüş ya da açıkça tahmini.
public abstract record Gain
{
    public sealed record Bytes(long Value, Certainty Certainty) : Gain;
    public sealed record Duration(TimeSpan Value, Certainty Certainty) : Gain;
    public sealed record RiskReduction(LocalizedText Description) : Gain;
    public sealed record None : Gain;
}
public enum Certainty { Measured, Estimated }

namespace SsayCare.Core.Changes;

public interface IChangeJournal
{
    Task<ChangesetId> BeginChangesetAsync(ActionId action, AnalysisId analysis, CancellationToken ct);
    Task<IPreparedChange> PrepareAsync(ChangesetId id, ChangeRecord record, CancellationToken ct); // önce-durum diske yazılır
    Task CompleteChangesetAsync(ChangesetId id, ChangesetOutcome outcome, CancellationToken ct);
    IAsyncEnumerable<ChangeRecordEntry> ReadAsync(ChangesetId id, CancellationToken ct);
    IAsyncEnumerable<ChangesetSummary> FindInterruptedAsync(CancellationToken ct);
}

public interface IPreparedChange : IAsyncDisposable   // Commit edilmeden dispose = "Uygulanmadı" olarak işaretlenir
{
    Task CommitAsync(CancellationToken ct);           // Prepared → Applied
    Task FailAsync(Exception error, CancellationToken ct);
}

[JsonPolymorphic] // IPC ve journal'da aynı kapalı tip listesi
public abstract record ChangeRecord(Reversibility Reversibility);
// FileDeleted, FileQuarantined, RegistryValueChanged, RegistryValueDeleted, RegistryKeyDeleted,
// ServiceStartTypeChanged, ScheduledTaskStateChanged, RestorePointCreated …
```

**Sözleşmeyle zorlanan testler (Faz 0'da yazılır, Faz 1+ her eylem otomatik dâhil olur):**

- `AnalyzeAsync_PerformsNoWrites` — `WriteForbiddenFileSystem`/`WriteForbiddenRegistry` ile; tüm `IMaintenanceAction` implementasyonları reflection ile bulunup parametrik test edilir.
- `Apply_ThenRollback_RestoresInitialState` — bellek içi FS/registry anlık görüntüsü karşılaştırması.
- `Descriptor_RiskAtLeastModerate_RequiresRestorePoint`, `Finding_RiskAboveLow_NotSelectedByDefault`.
- `PathPolicy_DeniesEveryDenyListEntry`, `PathPolicy_NeverFollowsReparsePoints` (gerçek junction temp dizinde oluşturulur — yıkıcı değil).

---

## 8. Çapraz kesen konular

- **Log:** Serilog → `%ProgramData%\SsayCare\Logs` (Engine) ve `%LocalAppData%\SsayCare\Logs` (App). Yapılandırılmış, günlük rolling, 14 gün. Kişisel veri (dosya içeriği) asla loglanmaz; yollar loglanır.
- **Yapılandırma:** `IOptions<T>` + JSON; kullanıcı ayarları App tarafında, makine politikaları Engine tarafında.
- **Lokalizasyon:** Core'daki metinler `LocalizedText(resourceKey)`; çeviri sunum katmanında `.resx` (tr-TR, en-US). Engine dil bağımsız kod/anahtar döner.
- **Hata modeli:** Domain exception'lar Engine sınırında `ErrorDto{Code, ResourceKey, Args, CorrelationId}`'ye çevrilir; stack trace pipe'tan dışarı çıkmaz.
- **Ağ:** Faz 0'da hiçbir bileşen ağa çıkmaz. Ağ kullanacak tüm kod ileride tek bir `INetworkGate` arkasından geçecek; kullanıcı tetiklemesi olmadan çağrı = exception (kabul kriteri testi).

---

## 9. ADR listesi

| No | Başlık | Önerilen karar (özet) |
|---|---|---|
| 0001 | ADR kullanımı ve şablon | MADR formatı |
| 0002 | Runtime ve UI: .NET 10 + WPF (WPF-UI) | WinUI 3 (şeffaf topmost pencere/AllowsTransparency zayıf, paketleme karmaşık), Avalonia (Win32 derin entegrasyonu az), Electron/Java (prompt'ta kapatıldı) karşısında |
| 0003 | Yetki ayrımı: Windows Service + Named Pipe | alternatif: her işlemde UAC ile yükseltilmiş yardımcı süreç (basit ama kullanıcıyı UAC'ye alıştırır), COM elevation moniker |
| 0004 | IPC: çerçeveli JSON, STJ source-gen | MessagePack (hızlı, ek bağımlılık, typeless riski), gRPC over pipes (ağır) |
| 0005 | Komut whitelist + "analiz bağlı uygulama" | istemci yol göndermez (§5.3) |
| 0006 | Journal: SQLite WAL + write-ahead durum makinesi, EF Core yok | alternatif: append-only JSONL (sorgu zor), ESENT (API zor) |
| 0007 | Güvenli dosya işlemleri: handle tabanlı, reparse izlenmez, impersonation | §6.4 |
| 0008 | Karantina tasarımı ve birimler arası taşıma | AÇIK SORU 2'ye bağlı |
| 0009 | Registry yedeği: yapılandırılmış otorite + .reg denetim kopyası | |
| 0010 | Restore point stratejisi ve sıklık sınırı | Limit değiştirilmez, doğrulama sıra numarasıyla |
| 0011 | Çağıran yetkilendirme ve ActionScope | AÇIK SORU 1'e bağlı |
| 0012 | Paketleme: MSI (WiX) birincil, MSIX ikincil | aşağıda |
| 0013 | Yürütme ve taklit (impersonation) modeli | Faz 1'de yazıldı (`docs/ADR/0013-yurutme-ve-taklit-modeli.md`) |
| 0016 | Kurallar veri olarak (JSON Schema) + winapp2.ini içe aktarma | Ayrı yazılmadı: ADR-0021 §1–2'ye katıldı (önceki 0013 numarası yürütme modeline verildi) |
| 0017 | UI süreç ayrımı: hafif tray/yüzen buton süreci + isteğe bağlı WPF ana pencere | Faz 1'de yazıldı (`docs/ADR/0017-ui-surec-ayrimi.md`) |
| 0018 | Optimizasyon modülü: kodda tanımlı kataloglar, Windows'un kendi mekanizmaları | Faz 2'de yazıldı (`docs/ADR/0018-optimizasyon-modulu.md`) |
| 0014 | Donanım sensörleri ayrı süreçte, WinRing0 yasak | Ayrı yazılmadı: ADR-0021 §8 — sensörler ertelendi (PawnIO sürücü kurulumu ister), WinRing0 yasak |
| 0019 | Gizlilik ve güvenlik modülleri, salt okuma raporlar | Faz 3'te yazıldı (`docs/ADR/0019-gizlilik-ve-guvenlik.md`) |
| 0020 | Güncellemeler ve araçlar | Faz 4'te yazıldı (`docs/ADR/0020-guncellemeler-ve-araclar.md`) |
| 0021 | Otomasyon, kural motoru, sağlık skoru, izleme ve paketleme | Faz 5'te yazıldı (`docs/ADR/0021-otomasyon-ve-cila.md`) |
| 0015 | Test stratejisi: okuma/yazma ayrılmış soyutlamalar, Sandbox entegrasyonu | |

**ADR-0012 ön notu (prompt'tan sapma önerisi):** MSIX'te Windows servisi (`desktop6:Service`) mümkün ama `packagedServices` + `localSystemServices` **kısıtlı yetenekleri** ve yönetici kurulumu gerektirir; Store dağıtımı pratikte kapanır, servis ACL/ayrıcalık budama ve kurtarma seçeneklerinde kontrol azalır. VARSAYIM: Bu yüzden **WiX (v6) MSI birincil** paketleme, MSIX sadece servis olmadan "salt okuma/rapor" sürümü için ikincil olsun. DOĞRULA: Faz 5 öncesi küçük bir MSIX servis prototipi.

---

## 10. Faz 0 kapsam dışı / bilinçli ertelemeler

- Hiçbir temizlik/optimizasyon eylemi (Faz 1+).
- UI (yalnızca IPC test istemcisi — konsol).
- Kod imzalama pipeline'ı (Faz 5), ancak `CallerVerifier` imza kontrol noktası şimdiden var.

## 11. Ortam ön koşulları

- .NET 10 SDK (bu makinede **şu an kurulu değil** — `dotnet --list-sdks` boş).
- Windows Sandbox özelliği (entegrasyon testleri için; Pro sürümde mevcut).
- Git deposu Faz 0'ın ilk adımında `git init` ile oluşturulur.

---

## 12. Faz 1 — UI süreçleri (ADR-0017)

- **Projeler:** `SsayCare.Client` (UI teknolojisinden bağımsız: ayarlar, `EngineGateway`, hızlı temizlik, `EdgeSnapper`,
  `MenuPlacement`, `HealthProbe`, `UiProcesses`), `SsayCare.Tray` (WinForms, WPF yok), `SsayCare.App` (WPF). İkisi de
  yalnızca `Core`, `Ipc`, `Localization`, `Client` kullanır. App, Tray'e yalnızca birlikte dağıtım için başvurur. Kurallar
  `ProjectReferenceRulesTests` ile zorlanır: Tray'de WPF ve paket yok, Tray türleri internal.
- **Yaşam döngüsü:**
  - Tray süreci sürekli çalışır. "Windows ile başlat" onu kaydeder (HKCU Run).
  - Ana pencere tray'den açılır: `Local\SsayCare.App.Show` olayı varsa tetiklenir, yoksa `Simurg.exe` başlatılır.
  - Ana pencere kapanınca süreç biter. Ana pencere açılırken tray çalışmıyorsa onu başlatır.
  - Tray'den Çıkış `Local\SsayCare.App.Exit` ile ana pencereyi de kapatır.
  - Eski `--background` girdisi yalnızca tray'i başlatır.
- **Kompozisyon:** DI kapsayıcısı yok; `App.xaml.cs` ve `TrayContext` elle kurar (VARSAYIM: az sayıda servis). Her süreç için
  oturum başına tek örnek (`Local\SsayCare.App`, `Local\SsayCare.Tray` mutex'leri).
- **Bağlantı:** Her süreç kendi `EngineGateway`'ini tutar. Gateway bağlantıyı tembel kurar, kopunca durumu `Unavailable`
  yapar ve sonraki çağrıda yeniden bağlanır. Komutları kendiliğinden tekrar etmez.
- **Hızlı Temizlik:** UI eylem seçmez; `maintenance.quick-clean` gönderir, listeyi Engine belirler.
- **Yüzen buton (Tray):**
  - Katmanlı pencere, `UpdateLayeredWindow` + GDI+ bitmap (piksel başı alfa). Saydam köşeler tıklamayı alttaki uygulamaya bırakır.
  - `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` + `MA_NOACTIVATE`. Fiziksel piksel geometrisi: boyut = ayar × monitör DPI'ı.
  - Konum, monitör aygıt adı + göreli koordinat olarak saklanır.
  - `RegisterHotKey` (Ctrl+Alt+S); `SHQueryUserNotificationState` 2 sn'de bir sorgulanır.
  - Çizim yalnızca durum değişince yapılır. Dönen yay için zamanlayıcı yalnızca iş sürerken çalışır.
  - Hızlı menü standart WinForms denetimleridir (klavye/Ekran Okuyucu). Menü açılınca odak alır, odak kaybında kapanır.
- **Ayarlar:** `%LocalAppData%\SsayCare\settings.json`, iki yazar. Her yazma `Local\SsayCare.Settings` mutex'i altında
  oku-değiştir-yazdır; yazma atomiktir. Diğer süreç değişikliği `FileSystemWatcher` ile alır. Bozuk dosya `.corrupt`
  olarak kenara alınır, varsayılanlarla devam edilir.
- **Performans bütçesi (ölçüm, Release, bu geliştirme makinesi):**

  | Ölçüt | Değer |
  |---|---|
  | Tray boşta CPU | %0,002 |
  | Private bytes | 63,4 MB |
  | GPU sürücüsü | yüklenmiyor |

  Private bytes'ın ~53 MB'ı (tahmini) pencere açan her sürece enjekte edilen üçüncü taraf kancadan gelir (RivaTuner,
  `RTSSHooks64.dll`). Kancasız süreç payı tahminen ~10 MB. DOĞRULA: temiz ortamda (Windows Sandbox / VM) ölçüm.

## 13. Faz 2 — Optimizasyon (ADR-0018)

- **Modül:** `SsayCare.Modules.Optimization` (yalnızca Core). Eylemler:

  | ActionId | Kapsam | Risk | Mekanizma |
  |---|---|---|---|
  | `optimization.startup.user` / `.machine` | Kullanıcı / Makine | Low | `StartupApproved` (Görev Yöneticisi ile aynı) |
  | `optimization.tweaks.user` / `.machine` | Kullanıcı / Makine | Low | Belgelenmiş politika ya da Ayarlar değeri |
  | `optimization.tweaks.gpu-scheduling` | Makine | Low | `HwSchMode`; yeniden başlatma gerekir |
  | `optimization.context-menu.user` / `.machine` | Kullanıcı / Makine | Low | `LegacyDisable` |
  | `optimization.services.safe` / `.balanced` | Makine | Moderate | SCM; restore point zorunlu |
  | `optimization.disk.optimize` | Makine | Safe | `defrag X: /O` (HDD birleştirme, SSD TRIM) |

- **Ortak registry eylemi:** `RegistryChangeAction` her bulgunun değişikliklerini önce politikadan ve "analizden beri
  değişmedi" denetiminden geçirir. Biri tutmazsa bulgunun hiçbir değişikliği yazılmaz. Kullanıcı kapsamlı eylem yalnızca
  çağıranın hive'ına, makine eylemi yalnızca HKLM'ye yazabilir (analizde zorlanır).
- **Bağımlılıklar:** `ActionEnvironment.Controls` (`SystemControls`): yazma yetenekli registry (çağıran SID'i), yazma
  politikası, servis yöneticisi, imza doğrulayıcı, depolama bilgisi, kapalı sistem araçları.
- **Oyun Modu (tray):** `SsayCare.Client/GameMode`. Yalnızca güç planı; önceki plan ayarlarda tutulur ve kapatma, tray
  çıkışı ya da çökme sonrası açılışta geri yüklenir.
- **UI:** Temizlik ve Optimizasyon aynı sayfa modelini (`MaintenancePageViewModel` + `MaintenancePage` tanımı) kullanır.
  Optimizasyonda bayt yerine değişiklik sayısı gösterilir, hızlanma yüzdesi gösterilmez.
- **Gerçek sistemde salt okuma doğrulaması (bu makine):** analiz 5 başlangıç öğesi, 3 ayar, 4 bağlam menüsü girdisi ve
  C: (SSD) / D: (HDD) birimlerini buldu. Medya tipi bilinmeyen G: uyarıyla atlandı. Apply bu makinede çalıştırılmadı
  (CLAUDE.md §10.2).

## 14. Faz 3 — Gizlilik ve Güvenlik (ADR-0019)

- **Modüller:** `SsayCare.Modules.Privacy` ve `SsayCare.Modules.Security` (yalnızca Core).

  | Kimlik | Tür | Kapsam | Risk | Mekanizma |
  |---|---|---|---|---|
  | `privacy.traces.registry` | Eylem | Kullanıcı | Low | MRU değerleri silinir, tam `.reg` yedekli |
  | `privacy.traces.recent-items` / `.jump-lists` | Eylem | Kullanıcı | Safe / Low | Dosya silme / karantina |
  | `privacy.policies.user` / `.machine` / `.restrictive` | Eylem | Kullanıcı / Makine | Low / Moderate | Belgelenmiş politika anahtarları |
  | `privacy.permissions` | Rapor | Kullanıcı | — | `CapabilityAccessManager\ConsentStore` |
  | `privacy.browser-protection` | Rapor | Kullanıcı | — | Tarayıcı politika anahtarları |
  | `security.status` | Rapor | Kullanıcı | — | WMI, registry, iphlpapi, netapi32 (`ISecurityProbe`) |

- **Raporlar eylem değildir:** Analiz/Uygula yaşam döngüsü yok, changeset açmaz. Engine `ScopeExecutor` ile çağıranın
  kimliğinde üretir; okunamayan alan `Unknown` olur, rapor yine döner. Çözüm bağlantıları Core'da ve istemcide
  `RemedyLinks` izin listesiyle iki kez denetlenir.
- **Sapma algılama:** `SettingsDriftDetector` (Engine) + `SettingsDriftWatcher` (tray, 3 dk sonra ve 6 saatte bir).
- **Parçalayıcı / boş alan / pano:** `SsayCare.Client/Shredding`, kullanıcı sürecinde. Engine'e yol gönderilmez (LPE
  kapısı olurdu). Ayrıntı: ADR-0019 §8.
- **UI:** Gizlilik sayfası `TabbedPageViewModel` (izler ve ayarlar = `MaintenancePage.Privacy`, iki rapor, araçlar);
  Güvenlik sayfası `ReportPageViewModel`. Kalan bölümler (Güncellemeler, Araç Kutusu) Faz 4'te geldi; İzleme Faz 5'te.

## 15. Faz 4 — Güncellemeler ve Araçlar (ADR-0020)

- **Yeni modül:** `SsayCare.Modules.Updates` (yalnızca Core). Araç Kutusu eylemleri `SsayCare.Modules.Toolbox`'ta.

  | Kimlik | Tür | Kapsam | Risk | Mekanizma |
  |---|---|---|---|---|
  | `updates.drivers` | Eylem | Makine | Moderate (firmware: High) | Windows Update Agent API, `Type='Driver'`; geri yükleme noktası |
  | `updates.status` | Rapor | Kullanıcı | — | WUA çevrimdışı arama, geçmiş, `RebootRequired`, `Win32_VideoController` |
  | `toolbox.repair.*` | Eylem | Makine | — | Kapalı liste: SFC, DISM, chkdsk, WU bileşen sıfırlama, ağ yığını, yazdırma kuyruğu |
  | `toolbox.leftovers.user` / `.machine` | Eylem | Kullanıcı / Makine | Moderate (tam eşleşme bulgusu Low) | Yalnızca ipucuyla; dosyalar karantinaya, anahtarlar yedekli |
  | `cleaning.developer.caches` / `.artifacts` | Eylem | Kullanıcı | Safe / Low | Paket önbellekleri; 90 gün dokunulmamış derleme çıktıları karantinaya |

- **İpucu (IPC v3):** `AnalyzeOptions.Hint` yalnızca harf, rakam, boşluk, `.`, `_`, `-` (1–128). Engine `AnalysisHint` ile
  doğrular; serbest yol ya da desen değildir. Artık taraması ipucu yoksa hiçbir bulgu üretmez.
- **İstemci tarafı (kullanıcı yetkisi, Engine'e yol gönderilmez):**
  - `Client/Updates`: winget (`upgrade` çıktısı sütun konumlarıyla ayrıştırılır; kimlik doğrulanır, kabuk yok).
  - `Client/Uninstall`: programın kendi kaldırıcısı; MSI için `msiexec /x {kod}`; kaldırma, kaydın listeden çıkmasıyla doğrulanır.
  - `Client/Repair`: kullanıcı oturumuna ait onarımlar (DNS, simge önbelleği, Store).
  - `Client/DiskMap`: paralel salt okuma taraması + kareleştirilmiş treemap; reparse point izlenmez.
  - `Client/Duplicates`: boyut → kenar karması → tam XxHash3; sabit bağlantılar tek dosya; Geri Dönüşüm Kutusu.
  - `Client/VirusTotal`: yalnızca SHA-256, kullanıcı tıklamasıyla, dakikada 4 istek; anahtar DPAPI ile şifreli.
- **UI:** Güncellemeler sekmeli sayfa (durum raporu, uygulamalar = `WingetViewModel`, sürücüler = `MaintenancePage.Drivers`);
  Araç Kutusu sekmeli sayfa (onarım merkezi = `MaintenancePage.Repairs`, hızlı onarımlar, kaldırıcı + artıklar
  = `MaintenancePage.Leftovers`, disk haritası, kopya dosyalar, dosya denetimi). Araç sekmeleri `ToolViewModel` tabanını
  paylaşır (tek iş, iptal, geç gelen ilerleme iletisini bırakan `GuardedProgress<T>`).
- **Ertelenenler:** MFT doğrudan okuma, süreç yöneticisi, dosya kilit çözücü, Sandbox başlatıcı, hosts düzenleyici,
  kaldırıcıda Store (AppX) paketleri listesi (istemci kodu hazır, UI'da yok).

## 16. Faz 5 — Otomasyon ve Cila (ADR-0021)

- **Yeni projeler:** `SsayCare.Rules` (yalnızca Core: kural paketleri, winapp2.ini dönüştürücü, bakım profilleri) ve
  `SsayCare.Modules.Monitoring` (yalnızca Core: donanım envanteri raporu). Katman testi: CLI artık `Client`'a bağlanabilir
  (WPF yok); `Modules.*` → Core, Rules.

  | Kimlik | Tür | Kapsam | Risk | Mekanizma |
  |---|---|---|---|---|
  | `cleaning.apps` | Eylem | Kullanıcı | Safe | Gömülü JSON kural paketi (Discord, Teams, Slack, Spotify, Steam, VS Code) |
  | `cleaning.imported` | Eylem | Kullanıcı | Moderate, karantina | Kullanıcının içe aktardığı winapp2.ini; yalnızca kendi `AppData` kökleri, Engine yeniden doğrular |
  | `monitoring.inventory` | Rapor | Makine | — | WMI: işlemci, ekran kartı, bellek modülleri, anakart/BIOS, diskler, pil yıpranması |

- **Kural kökleri mutlak yol değildir:** `LocalAppData`/`RoamingAppData` + göreli yol (`..` yok, joker yok). Kural en
  kötü durumda çağıranın kendi `AppData` dosyalarını karantinaya taşır.
- **IPC v4:** `health.get` (açıklanabilir skor + anlık metrik) ve `metrics.history` (1–90 gün). Skor ağırlıkları
  `docs/SCORING.md`'dedir ve testle koda eşitlenir; okunamayan bilgi puan düşürmez, "ölçülemedi" listesine girer.
  Metrikler `metrics.db`'de SID başına, en sık saatte bir, 90 gün saklanır.
- **Profiller ve zamanlayıcı (istemci):** yerleşik profiller (güvenli, dengeli, oyuncu, geliştirici) + JSON içe/dışa
  aktarma. Gözetimsiz çalışma yalnızca Risk ≤ Low, geri yükleme noktası/yeniden başlatma/geri alınamaz onay istemeyen
  eylemlerin varsayılan bulgularını uygular; gerisi "gözden geçirilmeli" olarak raporlanır. Görev Zamanlayıcı görevi
  kullanıcının SID'iyle, en az yetkiyle, pilde başlamadan `scc quick-clean --scheduled` çalıştırır.
- **CLI:** `quick-clean`, `clean --profile`, `health`, `report --format text|json|html --output`. Çıkış kodları
  `docs/CLI.md`'de. HTML raporu tek dosyadır, CSP `default-src 'none'`, her metin kodlanır.
- **İzleme (istemci, kullanıcı yetkisi):** canlı sekme CPU (`GetSystemTimes`), bellek (`GlobalMemoryStatusEx`), disk
  etkinliği (PDH `% Idle Time`), ağ hızı ve en yoğun süreçleri 2 sn'de bir ölçer; sayfa, sekme ya da pencere gizlenince
  örnekleme durur (`PageViewModel.OnHidden`). Kaynak uyarısı tray'dedir, varsayılan kapalıdır, yalnızca bildirir.
  Sıcaklık/fan yoktur (çekirdek sürücüsü ister).
- **Araç Kutusu:** Store uygulamaları (yalnızca geçerli kullanıcı, sistem uygulamaları kilitli), dosya kilit bulucu
  (Restart Manager; handle kapatılmaz), Windows Sandbox başlatıcı.
- **Paketleme (`installer/`, `scripts/build-installer.ps1`):** WiX v6 makine geneli MSI, kendi kendine yeten yayım
  (x64, arm64). Engine servisi LocalSystem, gecikmeli otomatik başlatma; ayrıcalık budaması ve gecikme `sc.exe` ile
  servis başlamadan önce uygulanır (MSI `ServiceConfig` güvenilmez, WIX1149). Kaldırma servisi ve zamanlanmış görevi
  siler; `%ProgramData%\SsayCare` yalnızca `REMOVEDATA=1` ile silinir.
- **İmzalama (`.github/workflows/release.yml`):** Azure Trusted Signing, OIDC ile; yalnızca depo değişkenleri tanımlıysa.
  Önce ikililer, sonra MSI imzalanır; SHA-256 özetleri ve taslak sürüm üretilir.
- **Performans bütçesi:** `scripts/measure-idle.ps1` tray'in boşta CPU ve private bytes değerini ölçer ve sürece
  enjekte edilmiş üçüncü taraf modülleri listeler. 1M girdili sentetik disk taraması bir birim testidir.
