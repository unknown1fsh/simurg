# ADR-0017: UI süreç ayrımı — hafif tray/yüzen buton süreci + isteğe bağlı WPF ana pencere

- Durum: Kabul edildi — 2026-12-04
- İlgili: ADR-0002 (WPF + WPF-UI), CLAUDE.md §7 (performans bütçesi: boşta < %0,5 CPU, < 60 MB private bytes)

## Bağlam
Faz 1'de tray, yüzen buton ve ana pencere aynı WPF sürecindeydi. Ölçüm (Release, `--background`, yalnızca tray + buton):

| Süreç | Private bytes |
|---|---|
| WPF (tray + yüzen buton) | ~125 MB |
| Aynı makinede boş WinForms penceresi | ~61 MB |
| Penceresiz .NET süreci | ~6 MB |

İki ayrı neden var:
1. **WPF kendi kodumuzdan bağımsız olarak Direct3D cihazı açar** ve GPU kullanıcı modu sürücülerini (bu makinede NVIDIA +
   Intel) yükler. `RenderOptions.ProcessRenderMode = SoftwareOnly`, GC ayarları, tema sözlüklerini kaldırmak sonucu değiştirmedi.
2. **Pencere açan her sürece enjekte edilen üçüncü taraf kancalar** (bu makinede RivaTuner Statistics Server,
   `RTSSHooks64.dll`, tahmini ~53 MB). Bu bizim kontrolümüzde değil ve donanım/yazılım kurulumuna göre değişir.

GDI ile çizilen bir pencere 1. maliyeti hiç ödemez. 2. maliyet ölçüm ortamının özelliğidir. Bütçe, temiz bir ortamda
ölçülerek doğrulanır (Windows Sandbox / temiz VM).

## Seçenekler
1. **Ayrı hafif süreç (WinForms/GDI, katmanlı pencere) + WPF ana pencere isteğe bağlı ayrı süreçte.**
2. Bütçeyi "donanıma bağlı" diye gevşetmek: sorun ortadan kalkmaz; buton her makinede GPU sürücüsü taşır.
3. Tek süreçte WPF'i sonradan yüklemek: WPF bir kez yüklenince D3D cihazı süreç ömrü boyunca kalır, kazanç geçici.
4. Saf Win32 (C/C++ ya da CsWin32 ile el yazımı pencere): en küçük süreç, fakat ikinci bir UI teknolojisi ve erişilebilirlik
   (UIA) işi bizde kalır. WinForms aynı GDI yolunu kullanır ve erişilebilirliği hazır gelir.

## Karar
Seçenek 1.
- **`SsayCare.Tray.exe`** (WinForms, `UseWPF` yok): tray simgesi, yüzen buton (UpdateLayeredWindow ile piksel başı alfa),
  hızlı menü, kısayol, tam ekran algılama. "Windows ile başlat" bu süreci kaydeder (`--background` argümanı gerekmez).
- **`SsayCare.exe`** (WPF): yalnızca ana pencere. Pencere kapanınca süreç biter, D3D maliyeti boşa kalmaz.
  Başlarken tray süreci çalışmıyorsa onu başlatır.
- **`SsayCare.Client`** (UI teknolojisinden bağımsız kütüphane): ayarlar, Engine geçidi, hızlı temizlik, yüzen buton
  geometrisi, sağlık halkası değerlendirmesi, süreçler arası sinyaller. İki süreç de aynı kodu kullanır.
- **Süreçler arası iletişim:** yalnızca aynı oturumdaki adlandırılmış olaylar (`Local\SsayCare.App.Show`,
  `...ShowSettings`, `...Exit`). Bunlar yetki taşımaz: en kötü durumda aynı kullanıcının başka bir süreci pencereyi açtırır
  ya da kapattırır. Engine'e giden her şey yine pipe + whitelist (ADR-0005) üzerinden gider.
- **Ayarlar:** tek dosya, iki yazar. Her yazma `Local\SsayCare.Settings` mutex'i altında dosyayı yeniden okur, değişikliği
  uygular, atomik yazar (read-modify-write). Böylece bir süreç diğerinin değişikliğini ezmez. Diğer süreç değişikliği
  `FileSystemWatcher` ile alır.
- WPF projesi tray projesine yalnızca birlikte dağıtım (aynı klasöre kopyalanma) için başvurur. Tray türlerinin tümü
  `internal`'dır, App onları kullanamaz (`ProjectReferenceRulesTests`).

## Sonuçlar
- (+) Boşta yalnızca GDI süreci çalışır. GPU sürücüsü yüklenmez; bellek, kancasız ortamda bütçenin çok altında olmalı.
  DOĞRULA: Windows Sandbox'ta ölçüm.
- (+) Ana pencere kapanınca WPF belleği tamamen geri verilir.
- (−) İki UI teknolojisi var: yüzen butonun görünümü XAML değil GDI+ kodu. Tema renkleri `FabPalette` içinde elle eşlenir.
- (−) Hızlı menü ayrı bir WinForms penceresidir ve klavye kullanılabilsin diye açılınca odak alır. Butonun kendisi hâlâ
  odak çalmaz.
- (−) Ana pencereyi ilk açış, WPF süreç başlatması kadar sürer (soğuk başlatma, ~1 sn). DOĞRULA: ölçüm.
