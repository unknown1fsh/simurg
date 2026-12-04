# ADR-0007: Güvenli dosya işlemleri

- Durum: Kabul edildi — 2026-12-04

## Bağlam
SYSTEM olarak kullanıcıya yazılabilir dizinlerde (Temp) silme yapmak, junction/symlink takası ile korumalı dosya silme saldırısına açıktır. Ayrıca yol kontrolü ile silme arasında yol değişebilir (TOCTOU).

## Karar
1. Kanonikleştirme (`\\?\`, `..` çözümü, kısa ad genişletme), ADS reddi.
2. İzinli kök + sabit deny-list kontrolü.
3. `CreateFile(..., FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS)` ile handle; reparse point ve bulut yer tutucu öznitelikleri → atla.
4. `GetFinalPathNameByHandle` ile handle'ın gerçek yolu yeniden 2. adımdan geçer.
5. Silme `SetFileInformationByHandle(FileDispositionInfoEx)`, taşıma `FileRenameInfoEx` ile **aynı handle üzerinden**.
6. `CurrentUser` kapsamındaki işlemler `ImpersonateNamedPipeClient` altında yürür.

## Sonuçlar
`System.IO.Abstractions` yalnızca okuma/keşif için; yıkıcı işlemler `ISecureFileOps` üzerinden. FAT/exFAT'ta POSIX silme semantiği yoksa klasik disposition'a düşülür (DOĞRULA: Faz 0 deneyi).
