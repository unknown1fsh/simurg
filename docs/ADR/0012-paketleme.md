# ADR-0012: Paketleme — MSI (WiX) birincil, MSIX ikincil

- Durum: Kabul edildi — 2026-12-05 (Faz 5; ayrıntı ADR-0021 §10)

## Bağlam
MSIX'te paketli servis (`desktop6:Service`) `packagedServices` ve `localSystemServices` kısıtlı yeteneklerini ve yönetici kurulumunu gerektirir; servis ACL'i, ayrıcalık budama ve kurtarma ayarları üzerinde kontrol azalır.

## Karar
- WiX (v6) MSI: App + Engine servisi + CLI.
- Opsiyonel portable ZIP: servis olmadan salt okuma/rapor modu.
- MSIX: açılmadı. Paketli servis kısıtlı yetenek ve kurumsal yan yükleme ister; servis ACL'i ve kurtarma ayarları
  üzerinde kontrol azalır (ADR-0021 §10).

## Sonuçlar
- Temiz kaldırma MSI'ın kendisindedir: servis durdurulup silinir, zamanlanmış bakım görevi silinir.
  `%ProgramData%\SsayCare` (journal, geri alma kayıtları, karantina, günlükler) varsayılan olarak korunur; yalnızca
  kullanıcı `REMOVEDATA=1` verirse silinir. Önceki taslaktaki Engine `uninstall-cleanup` komutu yazılmadı: kaldırma
  sırasında Engine durdurulmuş olur ve MSI zaten SYSTEM olarak çalışır.
- Bilinen eksikler: diğer birimlerdeki karantina klasörleri (`.SsayCareQuarantine`) ve kullanıcıların HKCU `Run`
  girdisi (tray'i Windows ile başlat) kaldırmada silinmez. Karantina 7 günlük süreyle Engine tarafından temizlenir;
  Engine kaldırıldıktan sonra bu klasörler elle silinmelidir.
