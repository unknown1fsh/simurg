# ADR-0012: Paketleme — MSI (WiX) birincil, MSIX ikincil

- Durum: Önerildi (Faz 5'te prototiple kesinleşecek) — 2026-12-04

## Bağlam
MSIX'te paketli servis (`desktop6:Service`) `packagedServices` ve `localSystemServices` kısıtlı yeteneklerini ve yönetici kurulumunu gerektirir; servis ACL'i, ayrıcalık budama ve kurtarma ayarları üzerinde kontrol azalır.

## Karar
- WiX (v6) MSI: App + Engine servisi + CLI.
- Opsiyonel portable ZIP: servis olmadan salt okuma/rapor modu.
- MSIX: Faz 5'te prototip; servis kısıtları kabul edilebilirse ikincil kanal.

## Sonuçlar
Temiz kaldırma (servis, görevler, ProgramData, birim karantinaları) MSI custom action'ı yerine Engine'in `uninstall-cleanup` komutu ile yapılır ve kullanıcı onayı ister.
