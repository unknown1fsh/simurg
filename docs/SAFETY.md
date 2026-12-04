# SSAY Care — Güvenlik Ağı (SAFETY)

Bu doküman, kodun **asla** ihlal etmemesi gereken kuralları listeler. Her kural bir testle eşleşir; test adı parantez içinde.

## 1. Yaşam döngüsü

Her eylem: **Analiz → Önizleme → Uygula → Doğrula → Geri Al**.

| Kural | Test |
|---|---|
| `AnalyzeAsync` hiçbir yazma çağrısı yapamaz (yazma arayüzleri tip düzeyinde verilmez; ayrıca çalışma zamanı sarmalayıcısı yazmayı exception'a çevirir) | `ActionContractTests.Analyze_PerformsNoWrites` |
| `Risk >= Moderate` olan her eylem `RequiresRestorePoint = true` bildirir | `ActionContractTests.ModerateOrAbove_RequiresRestorePoint` |
| `Risk > Low` olan bulgu varsayılan seçili değildir | `FindingTests.RiskAboveLow_NotSelectedByDefault` |
| `Irreversible` eylemler açık onay bayrağı olmadan uygulanmaz | `ApplyPlanTests.Irreversible_RequiresExplicitConsent` |

## 2. Journal (write-ahead)

1. Bir değişiklik, önce-durumu ve yedek referansı journal'a `Prepared` olarak **fsync ile** yazılmadan uygulanamaz.
2. `IPreparedChange` commit edilmeden dispose edilirse kayıt `NotApplied` olur.
3. Engine açılışında `Prepared` kalan kayıtlar `Interrupted` changeset olarak raporlanır; **otomatik geri alma yapılmaz**.

## 3. Dosya işlemleri

Sıra zorunludur: kanonikleştir → izinli kök → deny-list → handle aç (`FILE_FLAG_OPEN_REPARSE_POINT`) → handle üzerinden yeniden doğrula → handle ile sil/taşı.

| Kural | Test |
|---|---|
| Reparse point (junction, symlink, mount point) izlenmez ve silinmez | `SecureFileOpsTests.Junction_IsNeverFollowed` |
| Bulut yer tutucusu (recall on access/open) atlanır | `PathPolicyTests.CloudPlaceholder_IsSkipped` (öznitelik bazlı) |
| ADS (`dosya:akış`) yolları reddedilir | `PathPolicyTests.AlternateDataStream_IsDenied` |
| `..` ile izinli kökten kaçış reddedilir | `PathPolicyTests.TraversalOutsideRoot_IsDenied` |
| Deny-list'teki her giriş reddedilir | `PathPolicyTests.DenyList_EveryEntryDenied` |
| Kilitli dosya: atla + raporla, exception yok | `SecureFileOpsTests.LockedFile_IsSkippedAndReported` |

### Deny-list (sabit, kural verisiyle genişletilemez)

- `%SystemRoot%` (izinli alt önbellekler eylem bazında **açıkça** beyan edilir: örn. `SoftwareDistribution\Download`, `Temp`, `Logs\CBS` arşivleri)
- `%SystemRoot%\System32`, `SysWOW64`, `WinSxS` — istisna yok (WinSxS yalnızca DISM ile)
- `%ProgramFiles%`, `%ProgramFiles(x86)%` (kaldırıcı artığı hariç — Faz 4, ayrı onay)
- Kullanıcı bilinen klasörleri: Desktop, Documents, Pictures, Music, Videos, Downloads, Favorites, SavedGames, Contacts
- Tüm OneDrive kökleri (`HKCU\Software\Microsoft\OneDrive\Accounts\*\UserFolder`)
- Sürücü kökleri, `System Volume Information`, `$Recycle.Bin` (Geri Dönüşüm Kutusu yalnızca Shell API ile), `pagefile.sys`, `hiberfil.sys`, `swapfile.sys` (hazırda bekletme yalnızca `powercfg` ile)
- `%ProgramData%\SsayCare` (kendi journal/karantinamız)

## 4. Karantina

- `Low` üstü riskteki dosya silmeleri karantinaya taşınır.
- Sistem birimi: `%ProgramData%\SsayCare\Quarantine\{changesetId}\`; diğer birimler: `X:\.SsayCareQuarantine\{changesetId}\` (gizli + sistem özniteliği, ACL: SYSTEM + Administrators). Taşıma her zaman **aynı birim içinde rename**'dir; ACL/zaman damgası/ADS korunur.
- Manifest: orijinal yol, boyut, SHA-256, öznitelikler, zaman damgaları, sahip SID.
- Geri yüklemede hedef doluysa üzerine yazılmaz → çakışma olarak raporlanır.
- TTL varsayılan 7 gün; boşaltma journal'a `QuarantinePurged` olarak kaydedilir.
- Birim çıkarılmışsa (USB) karantina öğesi `Unavailable` gösterilir, TTL ile silinmez.

## 5. Registry

- Geri almanın otoritesi journal'daki yapılandırılmış önce-durumdur (tip + ham bayt).
- Her dokunulan anahtar ayrıca insan okunur `.reg` (UTF-16 LE) olarak changeset klasörüne yazılır.
- COM/CLSID/TypeLib/Interface anahtarlarına hiçbir eylem yazamaz (`RegistryPolicyTests.ComKeys_AreDenied`).
- Silinecek anahtar ağacı > 10.000 değer ise işlem reddedilir.

## 6. Geri yükleme noktası

- `Moderate+` öncesi zorunlu. Oluşturma, `SystemRestore` sıra numarası arttığında başarılı sayılır.
- 24 saat sıklık sınırı (`SystemRestorePointCreationFrequency`) **değiştirilmez**. Nokta oluşturulamazsa kullanıcıya son noktanın tarihi gösterilir ve açık onay istenir.
- System Protection kapalıysa `Moderate+` eylemler bloklanır.

## 7. Yetki

- `CurrentUser` kapsamı: çağıranı taklit ederek yürütülür.
- `Machine` kapsamı: çağıranın token'ı `BUILTIN\Administrators` üyesi olmalı (UAC filtreli token'da deny-only olarak görünmesi yeterli).
- İstemci yol / anahtar / komut satırı göndermez; yalnızca `ActionId`, `AnalysisId`, `FindingId` ve kapalı tipli seçenekler.

## 8. Asla yapılmayacaklar

Defender / Firewall / UAC / SmartScreen / BitLocker / Secure Boot / TPM / VBS'yi zayıflatma; Windows Update'i kalıcı kapatma; RAM "boost"; Prefetch temizleme; canlı registry defrag; SSD defrag; COM/CLSID temizliği; handle'ı zorla kapatma; üçüncü parti sürücü deposu.
