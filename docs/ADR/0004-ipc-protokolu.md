# ADR-0004: IPC — çerçeveli JSON (System.Text.Json source-gen)

- Durum: Kabul edildi — 2026-12-04

## Seçenekler
| Seçenek | Artı | Eksi |
|---|---|---|
| **STJ source-gen, `[u32 LE uzunluk][UTF-8 JSON]`** | Ek bağımlılık yok, trimming/AOT uyumlu, kapalı polimorfik tip listesi | Payload daha büyük (yerel pipe'ta önemsiz) |
| MessagePack | Hızlı, küçük | Ek bağımlılık; "typeless" mod deserileştirme riski taşır |
| gRPC over named pipes | Şema, akış | Ağır; HTTP/2 yığını gereksiz |

## Karar
STJ source-gen. Maksimum çerçeve 4 MiB; aşılırsa bağlantı kapatılır. El sıkışmada `ProtocolVersion` karşılaştırılır.
Pipe: `\\.\pipe\SsayCare.Engine.v1`, `FirstPipeInstance`, DACL: SYSTEM/Administrators Full, INTERACTIVE ReadWrite, NETWORK Deny.

## Sonuçlar
Ayrıntılı mesaj şeması `docs/IPC-PROTOCOL.md` içinde tutulur.
