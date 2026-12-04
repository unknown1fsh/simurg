# ADR-0008: Karantina tasarımı

- Durum: Kabul edildi — 2026-12-04

## Seçenekler (birimler arası)
a. **Birim başına `X:\.SsayCareQuarantine`** (gizli+sistem, ACL SYSTEM+Administrators) — her zaman anlık rename, ACL/ADS korunur.
b. Sistem birimine kopyala+sil — yavaş, C: dolabilir, ACL/ADS kopyalama riskli.
c. Diğer birimlerde yalnızca `Safe` silmeler — işlevsellik kaybı.

## Karar
(a). Sistem biriminde kök `%ProgramData%\SsayCare\Quarantine`. Her öğe için manifest (yol, boyut, SHA-256, öznitelikler, zaman damgaları, sahip SID). TTL 7 gün.

## Sonuçlar
Çıkarılabilir birim takılı değilse öğeler `Unavailable` olur ve TTL ile silinmez. Kaldırıcı (uninstall) tüm birimlerdeki karantina köklerini kullanıcı onayıyla temizler.
