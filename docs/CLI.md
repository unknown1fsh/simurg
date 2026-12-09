# `scc` — Simurg komut satırı

`scc.exe`, ana pencereyle **aynı IPC sözleşmesini** kullanan Engine istemcisidir. Kendi başına hiçbir şeyi değiştirmez:
her işlem Engine'de whitelist, kapsam, risk ve geri yükleme noktası denetiminden geçer. Yönetici olarak çalıştırmak
gerekmez; makine kapsamlı eylemler için yönetici hesabı (Engine denetler) gerekir.

## Komutlar

| Komut | Ne yapar | Değişiklik |
|---|---|---|
| `scc status` | Engine ve Sistem Koruması durumu | yok |
| `scc list` | Bu bilgisayarda desteklenen eylemler | yok |
| `scc scan [eylem...]` | Analiz (eylem verilmezse tümü) | yok |
| `scc clean <eylem...> [--dry-run] [--include <bulgu>] [--hint <metin>] [--yes]` | Varsayılan seçimi (ve `--include` ile eklenenleri) önizler, onay ister, uygular | var, journal'da |
| `scc clean --profile <kimlik> [--dry-run] [--yes]` | Profili çalıştırır: yalnızca Low ve altı eylemlerin varsayılan bulguları; gerisi "gözden geçir" | var, journal'da |
| `scc quick-clean [--scheduled [--shutdown]]` | Hızlı Temizlik: Engine'in seçtiği Safe, kullanıcı kapsamlı eylemlerin varsayılan bulguları | var, journal'da |
| `scc health [--format text\|json\|html] [--output dosya]` | PC Kontrolü: açıklanabilir sağlık skoru (docs/SCORING.md) | yok (yalnızca ölçüm geçmişi) |
| `scc history` | Son 25 changeset | yok |
| `scc rollback <changeset>` | Bir changeset'i geri alır | var |
| `scc reports` | Salt okuma raporların listesi | yok |
| `scc report <rapor> [--format text\|json\|html] [--output dosya]` | Raporu üretir | yok |
| `scc drift` | Uygulanmış ayarlardan geri çevrilenler (yalnızca bildirir) | yok |

Yerleşik profiller: `safe` (Hızlı Temizlik listesi), `balanced`, `gamer`, `developer`. Özel profiller
`%LOCALAPPDATA%\SsayCare\profiles.json` dosyasındadır (uygulamada Temizlik → Profiller ve zamanlama → içe/dışa aktar).

`--json`, `--format json` ile aynıdır. `--output` yalnızca `report` ve `health` için geçerlidir; dosya UTF-8 (BOM'suz)
yazılır. HTML çıktısı tek dosyadır: script, font ya da görsel yüklemez (CSP `default-src 'none'`), tüm metin kaçışlıdır.

Anlamı belirsiz komut satırı (ör. hem eylem hem `--profile`, bilinmeyen seçenek, `--scheduled` yalnızca `quick-clean`
ile) çalıştırılmaz: kullanım metni gösterilir ve çıkış kodu 1 döner.

## Çıkış kodları

| Kod | Anlam |
|---|---|
| 0 | Başarılı |
| 1 | Kullanım hatası (bilinmeyen komut/seçenek, bilinmeyen profil ya da rapor) |
| 2 | Engine'e bağlanılamadı (servis çalışmıyor ya da sunucu doğrulanamadı) |
| 3 | Komut reddedildi ya da başarısız oldu, ya da kullanıcı onay vermedi / iptal etti |
| 4 | Tamamlandı ama bazı öğeler başarısız (ayrıntı çıktıda; changeset Geçmiş'te) |

## Zamanlanmış çalıştırma

Uygulamadaki "Zamanlanmış bakım" ayarı, kullanıcı adına ve en az yetkiyle bir Görev Zamanlayıcı görevi
(`\Simurg\Quick Clean`) oluşturur. Görev `scc.exe quick-clean --scheduled` çalıştırır; pil ile başlamaz, pile geçince
durur, en fazla 1 saat sürer. `--scheduled` ilerleme göstermez ve sonucu
`%LOCALAPPDATA%\SsayCare\logs\scheduled.log` dosyasına yazar (256 KB'ta `.old` olarak döner). Safe dışında hiçbir şey
otomatik çalışmaz.

"Temizlikten sonra kapat" seçiliyse `--shutdown` eklenir (yalnızca `--scheduled` ile geçerli): temizlik bitince Windows
5 dakikalık kapatma sayacı başlatır. İptal: Araç Kutusu → Sistem araçları ya da `shutdown /a`.

## Örnekler

```powershell
scc health --format html --output saglik.html
scc clean --profile developer --dry-run
scc report security.status --format json --output guvenlik.json
scc quick-clean
```
