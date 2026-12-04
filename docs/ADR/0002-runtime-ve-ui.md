# ADR-0002: Runtime ve UI — .NET 10 + WPF (WPF-UI)

- Durum: Kabul edildi — 2026-12-04

## Seçenekler
| Seçenek | Artı | Eksi |
|---|---|---|
| **.NET 10 + WPF + WPF-UI** | Olgun; `AllowsTransparency` + topmost + `WS_EX_NOACTIVATE` yüzen pencere sorunsuz; Win32/COM/WMI birinci sınıf | WPF'in yeni yatırımı sınırlı; Mica WPF-UI üzerinden |
| WinUI 3 | Modern Fluent, yerel Mica | Şeffaf/kenarlıksız topmost pencere zahmetli; paketleme/dağıtım karmaşık |
| Avalonia | Çapraz platform | Bu ürün Windows'a özel; Win32 entegrasyonu için fayda yok |
| Electron / Java | — | Master prompt'ta gerekçesiyle reddedildi |

## Karar
.NET 10 (LTS), C# 14, `net10.0-windows`, WPF + lepoco/wpfui + CommunityToolkit.Mvvm.

## Sonuçlar
Kütüphane katmanları (`Core`, `Ipc`) WPF'e bağımlı değildir; ileride UI değiştirilebilir.
