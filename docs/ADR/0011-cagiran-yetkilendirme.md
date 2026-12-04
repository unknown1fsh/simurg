# ADR-0011: Çağıran yetkilendirme ve ActionScope

- Durum: Kabul edildi — 2026-12-04

## Bağlam
Servis SYSTEM'dir; paylaşılan bir PC'de standart kullanıcının makine geneli ayarları değiştirebilmesi fiilen yetki yükseltmedir.

## Karar
| Scope | Çağıran | Yürütme |
|---|---|---|
| `CurrentUser` | Pipe'a bağlanabilen her interaktif kullanıcı | `ImpersonateNamedPipeClient` altında |
| `Machine` | Token'ı `BUILTIN\Administrators` grubunu içeren (UAC filtreli token'da deny-only olarak bulunması yeterli) | SYSTEM bağlamında |

Ek derinlik savunması: istemci sürecinin Authenticode imzası ve yayıncı parmak izi doğrulanır (geliştirme derlemesinde bayrakla gevşetilir). İmza kontrolü asıl güvence **değildir**.

## Sonuçlar
Standart kullanıcı UI'da makine kapsamlı eylemleri "Yönetici hesabı gerekir" açıklamasıyla devre dışı görür.
