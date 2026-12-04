# ADR-0005: Komut whitelist ve "analize bağlı uygulama"

- Durum: Kabul edildi — 2026-12-04

## Bağlam
SYSTEM servisine serbest girdi (yol, registry anahtarı, komut satırı) kabul ettirmek, yerel yetki yükseltmenin en yaygın nedenidir.

## Karar
- İstemci yalnızca `ActionId`, `AnalysisId`, `FindingId[]` ve kapalı tipli seçenekler (enum, bool, sınırlı sayı) gönderir.
- `Apply` yalnızca Engine'in kendi `Analyze` çağrısında ürettiği bulguları uygular; analiz TTL'i 15 dk.
- Kullanıcı tanımlı yollar (Gelişmiş Temizleyici) istisnadır: `IPathPolicy` + çağıranı taklit ederek yürütme zorunludur.
- Bilinmeyen `ActionId` veya şema dışı alan = istek reddedilir ve loglanır.

## Sonuçlar
İstemci tarafı ele geçirilse bile Engine'e, kullanıcının zaten yapabileceğinden fazlasını yaptıramaz (makine kapsamı için bkz. ADR-0011).
