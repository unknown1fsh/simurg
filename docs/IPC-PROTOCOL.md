# SSAY Care — IPC Protokolü (v4)

UI/CLI (kullanıcı, yetkisiz) ↔ Engine (servis, LocalSystem) arasındaki tek iletişim kanalı.

## Taşıma

- Pipe: `\\.\pipe\SsayCare.Engine.v1` (`AppInfo.EnginePipeName`), byte modu, asenkron.
- Sunucu ilk örneği `FirstPipeInstance` ile açar: aynı adda önceden açılmış pipe (squatting) varsa Engine **başlamaz** (çıkış kodu 1).
- DACL: SYSTEM + Administrators tam, INTERACTIVE okuma/yazma, NETWORK **reddedilir**.
- İstemci, sunucunun süreç kimliğini (`GetNamedPipeServerProcessId`) ve imzasını doğrulamadan el sıkışma göndermez (`ServerVerifier`).
- İstemci `TokenImpersonationLevel.Impersonation` ile bağlanır; daha düşük seviye reddedilir (CurrentUser eylemleri çağıran taklit edilerek yürütülür).

## Çerçeve

`[uint32 little-endian uzunluk][UTF-8 JSON]`, en fazla 4 MiB. Aşan veya kesik çerçeve → bağlantı kapatılır, yanıt verilmez.

## JSON

- System.Text.Json source-gen, `UnmappedMemberHandling.Disallow` (bilinmeyen alan = protokol hatası), `MaxDepth = 32`.
- Polimorfizm kapalı listeyle: zarf `$type` (`request` / `response` / `event`), komut `$command`, sonuç `$result`. Listede olmayan ayırıcı = protokol hatası → bağlantı kapatılır.
- Kimlikler doğrulanmış tiplerdir: `ActionId` (regex `^[a-z0-9]+(\.[a-z0-9-]+)+$` benzeri), `FindingId`, `AnalysisId`, `ChangesetId`. Yol, registry anahtarı veya komut satırı taşıyan **hiçbir alan yoktur**.

## Akış

1. İlk mesaj `hello {ProtocolVersion, ClientVersion}` olmalı; değilse `ipc.hello-required` hatası ve bağlantı kapanır. Sürüm uyumsuzsa `ipc.version-mismatch`. `hello` 10 sn içinde gelmezse bağlantı kapatılır (bağlantı yuvası tüketmeye karşı; en fazla 8 eşzamanlı bağlantı).
2. Sonraki her `request` bir `response {Result | Error{Code, Message}}` alır; uzun işlemler aynı `CorrelationId` ile `event {progress}` yayar.

## Komutlar

| `$command` | Parametreler | Yetki |
|---|---|---|
| `hello` | ProtocolVersion, ClientVersion | herkes |
| `engine.status` | — | herkes |
| `restore-point.status` | — | herkes |
| `changesets.list` | Limit (1–500) | standart kullanıcı yalnızca kendininkileri görür |
| `changesets.interrupted` | — | aynı filtre |
| `action.analyze` | ActionId, Options (`IncludeModerateAndAbove`, `Hint`) | Machine kapsamı → Administrators; OS uyumluluğu kontrol edilir. `Hint` yalnızca harf/rakam/boşluk/`.`/`_`/`-`, 1–128; aksi `command.option-invalid` (v3) |
| `action.preview` | AnalysisId, Selection | yalnızca analizin sahibi |
| `action.apply` | AnalysisId, Selection, Options | sahibi; analiz bir kez uygulanır; seçim analizdeki bulgularla sınırlı; Moderate+ → restore point |
| `changeset.rollback` | ChangesetId | sahibi veya admin; Machine kapsamı → admin |
| `catalog.list` | — | herkes; çağıranın OS'una uyan eylem tanımları (başlık/açıklama anahtarları, risk, geri alınabilirlik) |
| `maintenance.quick-clean` | — | herkes; eylem listesi **Engine'de** sabit (`QuickCleanPolicy`). Her eylem yeniden denetlenir: `Safe`, restore point/yeniden başlatma gerektirmez, çağıran yetkili, OS uyumlu. Her eylem ayrı changeset açar |
| `report.list` | — | herkes; çağıranın görebileceği salt okuma raporların tanımları (v2) |
| `report.get` | Report (ActionId) | herkes; rapor çağıranın kimliğiyle üretilir, okunamayan alanlar `Unknown` döner; hiçbir şey değiştirmez. Çözüm bağlantıları yalnızca `ms-settings:` / `windowsdefender:` (`RemedyLinks`) (v2) |
| `settings.drift` | — | çağıranın görebildiği, geri alınmamış gizlilik/optimizasyon changeset'lerinde uygulanan değer bugün farklı mı; yalnızca bildirir (v2) |
| `health.get` | — | açıklanabilir sağlık skoru (docs/SCORING.md): `security.status` + `updates.status` raporları, geri yükleme koruması, çağıranın yarım changeset'leri, Hızlı Temizlik'e uygun eylemlerin **yalnızca analizi** (önbellekten hemen çıkarılır, Apply edilemez). Çağıran için en fazla saatte bir ölçüm örneği kaydedilir (v4) |
| `metrics.history` | Days | çağıranın (SID) ölçüm geçmişi; `Days` 1–90 aralığına sıkıştırılır; başka kullanıcının geçmişi görünmez (v4) |

Sürüm geçmişi: v4 (Faz 5) `health.get` ve `metrics.history` ekledi; v3 (Faz 4) `AnalyzeOptions.Hint` ekledi (artık taraması); v2 (Faz 3) rapor ve sapma komutlarını ekledi. Eski sürüm istemcisi `ipc.version-mismatch` alır.

Analizler Engine belleğinde, sahip SID başına tutulur (TTL 15 dk). İstemci bulgu içeriğini geri göndermez — Engine kendi analizine güvenir.

## Hata kodları

`SsayCareException.ErrorCode` aynen iletilir (örn. `action.not-found`, `action.unauthorized`, `analysis.expired`, `apply.plan-invalid`, `restore-point.skipped`, `restore-point.error`). İstemci tarafı: `ipc.untrusted-server`, `ipc.disconnected` (bağlantı koptuktan sonraki her çağrı beklemeden bu hatayla döner; istemci komutu **kendiliğinden yeniden denemez** — `action.apply` idempotent değildir). Beklenmeyen hatalar `engine.internal` olarak döner; ayrıntı yalnızca Engine log'unda.
