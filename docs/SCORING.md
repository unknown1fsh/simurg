# Sağlık Skoru (Açıklanabilir)

Skor **100'den başlar**; her kesinti kaynağıyla birlikte listelenir (`HealthDeduction.Source`). Uydurma ya da
tahmini puan yoktur:

- Tabloda olmayan rapor öğesi skoru **etkilemez**.
- Durumu `Unknown` olan öğe (ölçülemedi) **ceza almaz**; "bilinmiyor" listesinde gösterilir.
- Üretilemeyen rapor da "bilinmiyor" listesine girer.
- Aynı anahtardan gelen kesintiler `Sınır` değerini aşamaz (ör. üç güvenlik duvarı profili en fazla 20 puan).
- Skor 0'ın altına inmez.

Kaynak kod: `src/SsayCare.Core/Health/HealthScoring.cs`. Aşağıdaki tablo koddaki `Weights` ile **birebir aynıdır**;
`HealthScoringTests` belgeyi okuyup karşılaştırır — biri değişip diğeri değişmezse test başarısız olur.

## Rapor ağırlıkları

Anahtar nokta ile bitiyorsa önek eşleşmesidir (`firewall.` → `firewall.domain`, `firewall.private`, `firewall.public`).

| Rapor | Öğe anahtarı | Kötü | Uyarı | Sınır |
|---|---|---|---|---|
| security.status | defender.realtime | 15 | 8 | 15 |
| security.status | defender | 15 | 8 | 15 |
| security.status | antivirus.product | 15 | 10 | 15 |
| security.status | defender.signatures | 8 | 5 | 8 |
| security.status | defender.tamper | 5 | 3 | 5 |
| security.status | firewall. | 10 | 3 | 20 |
| security.status | uac | 10 | 5 | 10 |
| security.status | smartscreen | 5 | 3 | 5 |
| security.status | administrators | 5 | 3 | 5 |
| security.status | secure-boot | 5 | 3 | 5 |
| security.status | tpm | 3 | 2 | 3 |
| security.status | memory-integrity | 3 | 2 | 3 |
| security.status | encryption | 5 | 3 | 5 |
| security.status | startup.entry | 5 | 2 | 10 |
| security.status | ports | 5 | 2 | 5 |
| updates.status | pending | 10 | 5 | 10 |
| updates.status | reboot | 5 | 3 | 5 |
| updates.status | failures | 5 | 3 | 5 |

## Ölçülen olgular

| Kaynak | Koşul | Puan |
|---|---|---|
| facts/restore-protection | Sistem koruması (geri yükleme) kapalı | 10 |
| facts/interrupted-changesets | Yarım kalmış (geri alınması önerilen) changeset var | 5 |
| facts/safe-reclaimable | Hızlı Temizlik ile boşaltılabilecek alan ≥ 1 GB | 2 |
| facts/safe-reclaimable | Hızlı Temizlik ile boşaltılabilecek alan ≥ 10 GB | 5 |

Boşaltılabilir alan, Hızlı Temizlik'e uygun eylemlerin **yalnızca analiziyle** ölçülür; skor hesabı hiçbir şey uygulamaz.
Bir eylem analiz edilemezse toplam "bilinmiyor" sayılır.

## Neden bu ağırlıklar

- Güvenlik korumaları (gerçek zamanlı koruma, güvenlik duvarı, UAC) en yüksek ağırlıktadır: kapalı olmaları doğrudan
  saldırı yüzeyidir.
- Disk alanı düşük ağırlıktadır: dolu bir önbellek bir "sorun" değil, kazanç fırsatıdır (CLAUDE.md §1.2 — korku
  pazarlaması yok).
- Başlangıç öğesi sayısı, süreç sayısı ve açılış süresi skora **girmez**; ölçülür ve trend olarak gösterilir. Bunlar için
  evrensel "iyi" bir eşik yoktur.

## Ölçüm geçmişi

`health.get` her çağrıldığında bir örnek üretir; çağıran kullanıcı için en fazla **saatte bir** kaydedilir
(`%ProgramData%\SsayCare\metrics.db`), **90 günden** eski örnekler silinir. Alanlar: sistem sürücüsü boş alanı, etkin
başlangıç öğeleri, son açılış süresi (Event ID 100 `BootTime`), süreç sayısı, commit edilmiş bellek, skor. Ölçülemeyen
alan boş kalır.
