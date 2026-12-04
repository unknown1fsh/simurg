# ADR-0006: Changeset Journal — SQLite WAL + write-ahead durum makinesi

- Durum: Kabul edildi — 2026-12-04

## Seçenekler
| Seçenek | Artı | Eksi |
|---|---|---|
| **SQLite (Microsoft.Data.Sqlite), elle SQL, sıralı migration betikleri** | Atomik, sorgulanabilir, tek dosya | Şema yönetimi elle |
| SQLite + EF Core | Migration aracı | Büyük bağımlılık, trimming sorunları, gereksiz soyutlama |
| Append-only JSONL | Basit, okunur | Sorgu/indeks yok, kısmi yazma kurtarması zor |
| ESENT | Windows'ta yerleşik | Zor API, araç desteği zayıf |

## Karar
SQLite, `journal_mode=WAL`, `synchronous=FULL`, `foreign_keys=ON`. Durumlar: `Planned → Prepared → Applied → Verified`, yan dallar `NotApplied`, `Failed`, `RolledBack`, `RollbackFailed`. API, `Prepared` kaydı olmadan uygulamaya izin vermez (`IPreparedChange`).

## Sonuçlar
Açılışta `Prepared` kayıtlar `Interrupted` olarak raporlanır; otomatik geri alma yapılmaz.
