# Wise Care 365 Pro ↔ Simurg

Döküm, Wise Care 365'in kendi sayfalarından çıkarıldı (2026-12): [ürün sayfası](https://www.wisecleaner.com/wise-care-365.html),
[menü temizliği](https://wisecleaner.com/help/wisecare365/advanced/menu.html),
[registry temizliği](https://wisecleaner.com/help/wisecare365/advanced/register.html),
[sürüm haberleri](https://www.wisecleaner.com/blog_sort_8.html). **Yeni** = ADR-0024 ile eklendi.

## Karşılananlar

| Wise Care 365 | Simurg'da yeri |
|---|---|
| PC Checkup, sağlık puanı | Kontrol Paneli (her puanın nedeni görünür) |
| Common / Custom Cleaner, tarayıcı ve uygulama önbellekleri | Temizlik. **Yeni:** Cursor, Claude, LM Studio, Notion, Obsidian, Signal |
| Advanced Cleaner, Big Files, boş klasör, geçersiz kısayol | **Yeni:** Temizlik → Dosya bulucu |
| Dışlama listesi | **Yeni:** Temizlik → Hariç tutulanlar |
| Registry Cleaner | **Yeni:** Temizlik → Registry (yalnızca kanıtlanabilir kategoriler) |
| System Slimming | **Yeni:** Temizlik → Sistem zayıflatma. Windows.old, Windows'un Depolama ayarından kaldırılır |
| Startup Manager, zamanlanmış görevler, servisler | Optimizasyon. **Yeni:** görevler ve üçüncü taraf servisler |
| PC Tune-up | Optimizasyon. **Yeni:** 8 ayar |
| Context Menu Cleaner | Optimizasyon |
| Disk Defrag | Optimizasyon (HDD birleştirme, SSD TRIM) |
| Game Optimizer | Oyun Modu |
| Privacy Eraser, Disk Eraser, File Shredder | Gizlilik |
| Password Generator | **Yeni:** Gizlilik → Parola üretici |
| Tarayıcı bildirimleri | **Yeni:** Gizlilik → Site bildirimleri |
| PC Protector | **Yeni:** Ayarlar → Değişiklik koruması (engellemez, bildirir) |
| Process Monitor | İzleme. **Yeni:** süreç kapatma |
| Hardware Overview, OS bilgisi | İzleme. **Yeni:** İşletim sistemi sekmesi |
| PC kullanım geçmişi | **Yeni:** İzleme → Etkinlik |
| Uninstaller, Store uygulamaları, Duplicate Finder | Araç Kutusu |
| Driver / Software Updater | Güncellemeler (Windows Update ve winget) |
| Auto Shutdown, System Restore, Geri Dönüşüm Kutusu | **Yeni:** Araç Kutusu → Sistem araçları |
| Scheduled PC Care | Profiller ve zamanlama. **Yeni:** günlük, aylık, temizlikten sonra kapat |
| Floating Window | Yüzen buton |

## Bilinçli olarak yok

| Wise Care 365 | Neden | Simurg'daki karşılığı |
|---|---|---|
| Memory Optimizer | Belleği boşaltmak Windows'u yavaşlatır (placebo) | Kaynak uyarıları, en yoğun süreçler |
| Registry Defrag | Ölçülebilir kazancı yok, riskli | — |
| COM, ActiveX, paylaşılan DLL registry temizliği | En çok sistem bozan kategori | Yalnızca kanıtlanabilir yetim kayıtlar |
| Ağ tampon/TCP ayarları | Windows bunları kendi ayarlar | Ağ onarımı, DNS |
| Force Deleter | Handle'ı zorla kapatmak veri bozar | Dosya kilidi bulucu |
| Sıcaklık ve fan | Çekirdek sürücüsü gerekir | — |
| Değişikliği engelleyen koruma | Çekirdek sürücüsü ya da kanca gerekir | Bildiren koruma |
| Kayıtlı tarayıcı parolalarını silme | Geri alınamaz veri kaybı | Tarayıcının kendi ayarı |
| WiseX (bulut yapay zekâ) | Veri dışarı gider | — |

## Henüz yok

Tarayıcı çerezleri için site beyaz listesi, silinmiş dosya kurtarma, tüm diskte anında arama, hatırlatıcı, klasör
gizleme/kilitleme, Explorer sağ tık "parçala" girdisi, TR/EN dışındaki diller, temalar, yazı boyutu ayarı, taşınabilir sürüm.
