# ADR-0013: Yürütme ve kimlik taklidi (impersonation) modeli

- Durum: Kabul edildi — 2026-12-04
- İlgili: ADR-0003 (yetki ayrımı), ADR-0007 (güvenli dosya işlemleri), ADR-0008 (karantina), ADR-0011 (çağıran yetkilendirme)

## Bağlam
Engine LocalSystem olarak çalışır; işlemlerin çoğu ise çağıran kullanıcının profilini hedefler (Temp, tarayıcı önbelleği).
İki yanlış uç var:
- Her şeyi SYSTEM olarak yapmak: kullanıcı kontrolündeki girdi (ör. Firefox `profiles.ini` içindeki mutlak yol) SYSTEM'e
  başka bir kullanıcının dosyasını taşıtabilir — klasik LPE.
- Her şeyi taklit ederek yapmak: journal ve karantina SYSTEM/Administrators ACL'li olduğu için kullanıcı kimliğiyle yazılamaz;
  ACL'leri gevşetmek, kullanıcının karantinadaki kanıtı ya da journal'ı kurcalamasına izin verir.

## Seçenekler
1. **Analiz taklitli, Apply/Rollback SYSTEM; yıkıcı dosya çağrıları taklitli; kökler çağıranın klasörlerine kilitli.**
2. Her işlem için kullanıcı bağlamında ayrı yardımcı süreç — izolasyon iyi, fakat karantina/journal yazımı yine SYSTEM'e döner; karmaşıklık yüksek.
3. Tamamen SYSTEM + yol politikası — politika tek savunma hattı olur; bir hata doğrudan LPE.

## Karar
Seçenek 1:
- `CurrentUser` kapsamlı eylemlerde `AnalyzeAsync`, çağıranın token'ıyla taklit edilerek çalışır (`ScopeExecutor.RunAnalysisAsync`).
  Kullanıcının okuyamadığı hiçbir şey bulguya dönüşmez.
- `ApplyAsync`/`RollbackAsync` SYSTEM olarak çalışır (journal + karantina erişimi). Ancak `CurrentUser` kapsamında
  **silme** çağrıları (`DeleteFile`, `DeleteEmptyDirectory`) `ImpersonatingFileOps` ile kullanıcı kimliğine düşürülür:
  dosya sisteminin kendi ACL'si ikinci savunma hattıdır.
- Karantinaya taşıma SYSTEM olarak yapılır (hedef SYSTEM ACL'li). Bu yüzden `CurrentUser` kökleri **yalnızca** çağıranın
  token'ından çözülen `LocalAppData`/`RoamingAppData` altında olabilir (`UserFolderResolver`, `SHGetKnownFolderPath`);
  dışarı çıkan kök sessizce düşer. Göreli olmayan veya `..` içeren tarayıcı profil yolları reddedilir.
- `Machine` kapsamı (Windows\Temp, sistem WER) yalnızca çağıran yönetici grubundaysa kabul edilir (ADR-0011).

## Sonuçlar
- Taklit sınırı dosya başına değil çağrı başınadır; maliyet ölçülebilir ama kabul edilebilir (Faz 1'de ölçülmedi — Faz 5 performans bütçesinde).
- Yetkisiz geliştirme Engine'i (konsol modu) Machine kapsamını tarayamaz ve geri yükleme noktalarını listeleyemez; durum "bilinmiyor" olarak raporlanır.
- Yeni bir `CurrentUser` modülü eklemek, köklerini `ActionEnvironment.User` üzerinden kurmayı zorunlu kılar; testler (`User_scope_targets_outside_the_callers_appdata_are_dropped`) bunu kanıtlar.
