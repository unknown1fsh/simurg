# Changelog

Biçim: [Keep a Changelog](https://keepachangelog.com/tr/1.1.0/), sürümleme: SemVer.

## [Unreleased]

### Faz 1 — MVP
- Engine: Windows servisi + geliştirme konsol modu, ADR-0013 yürütme/taklit modeli, `catalog.list` ve Engine tarafından belirlenen `maintenance.quick-clean` komutları.
- Temizlik (10 eylem): kullanıcı/Windows Temp, thumbnail ve shader önbelleği, kullanıcı/sistem WER raporları, bellek dökümleri; tarayıcı önbelleği, geçmişi, çerezleri (çoklu profil). Önizleme → Uygula → Geri Al uçtan uca.
- CLI: `scc` (status, list, scan, clean `--dry-run`/`--yes`/`--include`, history, rollback).
- Lokalizasyon: TR/EN kaynak projesi (184 metin).
- IPC: bağlantı kopunca istemci asılmaz/çökmez (`ipc.disconnected`); `LocalizedText` serileştirme düzeltmesi; restore point listesi okunamazsa durum "bilinmiyor".
- App (WPF + WPF-UI): kabuk, Kontrol Paneli, Temizlik, Geçmiş (Undo), Ayarlar; tray; yüzen buton (kenara yapışma, peek, çoklu monitör/DPI, tam ekranda gizlenme, kısayol, hızlı menü); "Windows ile başlat" arka plan modu.
- UI iki sürece ayrıldı (ADR-0017): yüzen buton + tray hafif `SsayCare.Tray.exe` (WinForms/GDI, GPU sürücüsü yüklemez).
  WPF ana pencere yalnızca açıkken çalışır. Ortak kod `SsayCare.Client`'ta. Ayarlar süreçler arası kilitli
  oku-değiştir-yaz ile tutulur ve dosya izleme ile eşitlenir.
- Düzeltme: Ayarlar sayfası açılırken çöküyordu (kaydırıcı sınırına int `x:Static`).
- Testler: `SsayCare.App.Tests` (sayfa XAML yükleme, temizlik akışı, simge adları) ve `SsayCare.Client.Tests`
  (geometri, menü yerleşimi, süreçler arası ayarlar, sağlık halkası); katman kuralları Tray'i kapsar. Toplam 321 test
  (1 Sandbox-only atlanır).

### Faz 0 — Temel
- Mimari doküman, SAFETY.md ve ADR 0001–0012, 0015 eklendi.
- Core sözleşmeleri: `IMaintenanceAction` yaşam döngüsü, bulgular, değişiklik kayıtları, portlar, OS uyumluluğu.
- Platform: handle tabanlı güvenli dosya işlemleri (reparse point izlenmez, TOCTOU yeniden doğrulama), kayıpsız registry, OS bilgisi, token/Authenticode denetimi, restore point servisi.
- Safety: yol politikası + deny-list, SQLite write-ahead journal, registry yedeği (.reg + yapılandırılmış anlık görüntü), birim başına karantina, rollback servisi.
- IPC: uzunluk önekli STJ protokolü, kapalı komut whitelist'i, istemci (`docs/IPC-PROTOCOL.md`).
- Engine: ACL'li pipe sunucusu, çağıran doğrulaması, komut dağıtıcı (yetki, analiz önbelleği, restore point kapısı), barındırılan servis.
- Test kiti: eylem sözleşme harness'ı (Analyze yan etkisizlik), sandbox-kapılı entegrasyon testleri, `sandbox/SsayCare.Integration.wsb`.
- CI: GitHub Actions (build, test, `dotnet format --verify-no-changes`).
