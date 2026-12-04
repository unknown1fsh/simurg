# ADR-0003: Yetki ayrımı — Windows Service + Named Pipe

- Durum: Kabul edildi — 2026-12-04

## Seçenekler
1. **LocalSystem Windows Service + ACL'li Named Pipe** — UAC her işlemde sorulmaz; tek denetim noktası.
2. Her işlemde UAC ile yükseltilmiş yardımcı süreç — basit, ama kullanıcıyı UAC'ye "evet" demeye alıştırır; zamanlanmış bakım ve oyun modu geri alımı yapılamaz.
3. COM Elevation Moniker — yine UAC istemi; COM kaydı karmaşık.

## Karar
Seçenek 1. Servis `RequiredPrivileges` ile ayrıcalık budamasına tabidir; servis kurtarma seçenekleri "yeniden başlat" (3 kez) sonra dur.

## Sonuçlar
Servis bir LPE yüzeyidir; bu yüzden ADR-0005, ADR-0007 ve ADR-0011 zorunlu tamamlayıcılardır.
