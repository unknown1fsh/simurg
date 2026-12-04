# ADR-0015: Test stratejisi

- Durum: Kabul edildi — 2026-12-04

## Karar
- Okuma ve yazma arayüzleri ayrıdır (`IReadOnlyRegistry` / `IRegistry` vb.); `AnalyzeAsync` yalnızca okuma arayüzlerini alır.
- Paylaşılan test kiti (`SsayCare.Testing`): bellek içi registry, `MockFileSystem`, yazmayı exception'a çeviren sarmalayıcılar, sahte saat.
- Sözleşme testleri tüm `IMaintenanceAction` implementasyonlarını reflection ile bulur.
- Gerçek dosya sistemi testleri yalnızca test başına geçici dizinde (junction testleri dahil, yıkıcı değil).
- Yıkıcı entegrasyon testleri `[Trait("Category","Destructive")]` ve yalnızca `SSAYCARE_SANDBOX=1` ortamında çalışır (Windows Sandbox `.wsb`).
- Araçlar: xUnit v3, FluentAssertions yerine **AwesomeAssertions** (FluentAssertions 8+ ticari lisansa geçti; API uyumlu çatal), NSubstitute.

## Sonuçlar
Geliştirme makinesinde ve CI'da yıkıcı test çalışmaz.
