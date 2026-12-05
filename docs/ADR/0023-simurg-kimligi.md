# ADR-0023: Ürün adı "Simurg" ve turuncu/siyah görsel kimlik

- Durum: Kabul edildi
- Tarih: 2026-12-05

## Bağlam

Ürün sahibi, menülerde gezinirken görünümü sade ve eski buldu. İlk logo taslağı (mor/pembe yıldız) başka bir ürünün
simgesine benzediği için reddedildi. İstenen: efsanevi, akılda kalan bir ad ve canlı turuncu + koyu siyah tonlarda,
baştan yenilenmiş bir arayüz.

## Karar

1. **Ad: Simurg.** Türk-İran mitolojisindeki ölümsüz, şifa veren kuş. Yalnızca kullanıcının gördüğü her yer değişir:
   pencere ve menü metinleri, kurulum sihirbazı, kısayollar, Uygulamalar listesi, kurulum klasörü
   (`%ProgramFiles%\Simurg`), yürütülebilir dosyalar (`Simurg.exe`, `Simurg.Tray.exe`, `Simurg.Engine.exe`;
   `scc.exe` aynı kalır), servis görünen adı ("Simurg Engine") ve zamanlanmış görev (`\Simurg\Quick Clean`).
2. **Değişmeyenler (bilinçli):** kod ad alanları ve proje adları (`SsayCare.*`), servis adı `SsayCareEngine`, pipe adı,
   mutex/olay adları, `%ProgramData%\SsayCare` ve `%LocalAppData%\SsayCare` veri klasörleri. Bunları değiştirmek
   kullanıcıya bir şey kazandırmaz; journal, karantina, ayarlar ve geri alma kayıtlarını taşıma riski getirir.
3. **Yalnızca koyu tema.** Kimlik siyah yüzeyler (#0A0A0C → #202026) ve ateş gradyanı (#FFE07A → #FFB000 → #FF7A00 →
   #FF3D00) üzerine kuruludur; açık tema seçeneği kaldırıldı (ayar dosyasındaki eski değer yok sayılır, silinmez).
   Renkler `Themes/Brand.xaml`'de, stiller `Themes/Styles.xaml`'de; görünümlerde satır içi stil yok.
4. **Logo vektördür** (`Brand.LogoDrawing`): alevden kanatlı Simurg. `scripts/build-brand-assets.ps1` aynı çizimden
   `.ico` (16–256 px), 512 px PNG ve WiX sihirbaz görsellerini üretir; tek kaynak, elle düzenlenen bitmap yok.
5. **Grafikler bağımlılıksız:** halka gösterge (`Controls/RingGauge`) ve dolgulu çizgi grafik (`Controls/TrendChart`)
   `OnRender` ile çizilir. Grafik kitaplığı eklenmedi (performans bütçesi, CLAUDE.md §7).

## Yükseltme (SSAY Care → Simurg)

- MSI aynı `UpgradeCode`'u kullanır; eski sürüm ve `%ProgramFiles%\SSAY Care` klasörü yükseltmede kaldırılır.
- "Windows ile başlat" girdisi (HKCU Run, eski değer adı `SsayCare`) uygulama ilk açıldığında yeni tray yoluna taşınır.
- Eski zamanlanmış görev (`\SSAY Care\Quick Clean`) artık var olmayan klasördeki `scc.exe`'yi gösterir; kurulum onu
  siler. Kullanıcı planı Otomasyon sayfasından yeniden kurar (görev kullanıcı adına oluşturulduğu için MSI yeniden
  oluşturamaz).

## Sonuçlar

- ADR-0017 ve ADR-0022'deki dosya adları tarihsel kayıttır; güncel adlar bu ADR'dedir.
- İmzalama ve SmartScreen itibarı yeni dosya adlarıyla sıfırdan başlar (imza yine aynı sertifikayla yapılır).
