# ADR-0010: Sistem geri yükleme noktası stratejisi

- Durum: Kabul edildi — 2026-12-04

## Karar
- Birincil: `SRSetRestorePointW` (srclient.dll); yedek: WMI `root\default:SystemRestore.CreateRestorePoint`.
- Başarı ölçütü: `SystemRestore` sınıfındaki en yüksek `SequenceNumber`'ın artması. Artmadıysa sonuç `Skipped(FrequencyLimit)`.
- `SystemRestorePointCreationFrequency` **değiştirilmez**. Kullanıcıya son noktanın tarihi gösterilir; devam açık onay ister.
- System Protection kapalıysa `Moderate+` eylemler bloklanır, açma önerilir.

## DOĞRULA
24 saat penceresinde API'nin dönüş kodu; Windows 11 24H2/25H2'de davranış farkı. Deney: Sandbox'ta art arda iki nokta.
