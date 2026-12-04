# Changelog

Biçim: [Keep a Changelog](https://keepachangelog.com/tr/1.1.0/), sürümleme: SemVer.

## [Unreleased]

### Faz 0 — Temel
- Mimari doküman, SAFETY.md ve ADR 0001–0012, 0015 eklendi.
- Core sözleşmeleri: `IMaintenanceAction` yaşam döngüsü, bulgular, değişiklik kayıtları, portlar, OS uyumluluğu.
- Platform: handle tabanlı güvenli dosya işlemleri (reparse point izlenmez, TOCTOU yeniden doğrulama), kayıpsız registry, OS bilgisi, token/Authenticode denetimi, restore point servisi.
- Safety: yol politikası + deny-list, SQLite write-ahead journal, registry yedeği (.reg + yapılandırılmış anlık görüntü), birim başına karantina, rollback servisi.
- IPC: uzunluk önekli STJ protokolü, kapalı komut whitelist'i, istemci (`docs/IPC-PROTOCOL.md`).
- Engine: ACL'li pipe sunucusu, çağıran doğrulaması, komut dağıtıcı (yetki, analiz önbelleği, restore point kapısı), barındırılan servis.
- Test kiti: eylem sözleşme harness'ı (Analyze yan etkisizlik), sandbox-kapılı entegrasyon testleri, `sandbox/SsayCare.Integration.wsb`.
- CI: GitHub Actions (build, test, `dotnet format --verify-no-changes`).
