# ADR-0009: Registry yedeği

- Durum: Kabul edildi — 2026-12-04

## Seçenekler
- `RegSaveKeyEx` (hive formatı): eksiksiz ama ikili, okunamaz, geri yükleme tüm anahtarı ezer.
- `reg.exe export`: okunur ama süreç başlatır, çıktı ayrıştırması kırılgan.
- **Yapılandırılmış önce-durum (journal) + kendi `.reg` exporter'ımız.**

## Karar
Geri almanın otoritesi journal'daki yapılandırılmış veri (değer tipi + ham bayt, anahtar ağacı). Ayrıca denetim için UTF-16 LE `.reg` dosyası yazılır. Exporter round-trip testleriyle doğrulanır.

## Sonuçlar
COM/CLSID/TypeLib/Interface anahtarları politika düzeyinde yazmaya kapalıdır.
