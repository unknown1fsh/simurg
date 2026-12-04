# ADR-0010: Sistem geri yükleme noktası stratejisi

- Durum: Kabul edildi — 2026-12-04

## Karar
- Birincil: `SRSetRestorePointW` (srclient.dll); yedek: WMI `root\default:SystemRestore.CreateRestorePoint`.
- Başarı ölçütü: `SystemRestore` sınıfındaki en yüksek `SequenceNumber`'ın artması. Artmadıysa sonuç `Skipped(FrequencyLimit)`.
- `SystemRestorePointCreationFrequency` **değiştirilmez**. Kullanıcıya son noktanın tarihi gösterilir; devam açık onay ister.
- System Protection kapalıysa `Moderate+` eylemler bloklanır, açma önerilir.

## Doğrulama
- Microsoft Learn (`SRSetRestorePointW`): sıklık penceresi içinde çağrı TRUE döner ama **önceki** noktanın sıra numarasını verir. Bu nedenle başarı yalnızca sıra numarasının artmasıyla kabul edilir (karar teyit edildi).
- Hâlâ DOĞRULA: Windows 11 24H2/25H2'de davranış farkı ve servis sürecinde COM güvenlik gereksinimi (`CoInitializeSecurity`). Deney: `RestorePointSandboxTests` (yalnızca `SSAYCARE_SANDBOX=1`, `sandbox/SsayCare.Integration.wsb`).
