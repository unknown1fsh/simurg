# AGENTS.md: Simurg için yapay zekâ asistanı rehberi

> Bu dosya, bu repoda çalışacak her yapay zekâ kod asistanı (Cursor, Antigravity, Copilot, Codex, Claude…) içindir.
> Önce bunu baştan sona oku; sonra işe başla. Kullanıcıyla **Türkçe** konuş.

---

## 1. Bu uygulama ne?

**Simurg**: Windows 10/11 için güvenli, şeffaf ve ölçülebilir bir **bakım ve optimizasyon paketi**. Wise Care 365,
CCleaner, IObit, O&O ShutUp10++, Revo Uninstaller ve Autoruns'un gerçek değer üreten özelliklerini tek uygulamada
toplar; ama onlardan farklı olarak:

- **Önce zarar verme.** Her işlem *Analiz → Önizleme → Uygula → Doğrula → Geri Al* döngüsünden geçer. Her değişiklik
  uygulanmadan önce günlüğe (journal) yazılır; tek tıkla geri alınır.
- **Placebo yok:** RAM booster, registry defrag, SSD'ye defrag, prefetch temizliği **bilinçli olarak yok**.
- **Uydurma metrik yok:** yalnızca ölçülen değerler (boşalan alan, açılış süresi, başlangıç öğeleri…).
- **Telemetri, reklam, paket yazılım yok.** İnternete yalnızca kullanıcının başlattığı işlemlerde çıkar.
- **En az yetki:** arayüz **asla** yönetici olarak çalışmaz. Yetkili işler, yalnızca önceden tanımlı komutları kabul eden
  bir Windows servisinde (Engine) yapılır.
- **İki dil:** İngilizce ve Türkçe (ilk açılışta seçilir).

- GitHub: https://github.com/unknown1fsh/simurg (herkese açık, MIT)
- Yayınlanan sürümler: v0.1.0, v0.1.1 (Releases sayfası). **v0.1.2 henüz yayınlanmadı** (bkz. §9).
- Ürün adı **Simurg**'dur; kodun eski çalışma adı **SSAY Care**'dir (aşağıya bak).

## 2. Önce bunları oku

| Dosya | Ne var |
|---|---|
| [CLAUDE.md](CLAUDE.md) | **Ana ürün şartnamesi ("master prompt").** İlkeler, mimari, güvenlik ağı, tüm özellik kapsamı, kod standartları, test stratejisi, fazlar, kabul kriterleri. Kurallar oradadır; bu dosya onun özeti ve güncel durumudur. |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Ayrıntılı mimari |
| [docs/SAFETY.md](docs/SAFETY.md) | Güvenlik ağı (journal, karantina, restore point, yasak yollar) |
| [docs/ADR/](docs/ADR) | Mimari kararlar (0001–0023). Yeni bağımlılık ya da önemli karar = yeni ADR |
| [docs/IPC-PROTOCOL.md](docs/IPC-PROTOCOL.md) · [docs/CLI.md](docs/CLI.md) · [docs/SCORING.md](docs/SCORING.md) | Pipe protokolü, `scc` komut satırı, sağlık skoru |
| [docs/SANDBOX-VERIFY.md](docs/SANDBOX-VERIFY.md) | Yıkıcı testlerin Windows Sandbox'ta çalıştırılması |
| [CHANGELOG.md](CHANGELOG.md) | Ne zaman ne yapıldı (Türkçe) |
| [README.md](README.md) / [README.tr.md](README.tr.md) | Kullanıcıya dönük tanıtım (EN önce, TR ikinci) |

Belgeler ve kod yorumları **Türkçe**dir; kod tanımlayıcıları İngilizce.

## 3. Teknoloji

- **.NET 10** (SDK `global.json`: 10.0.100), C# 14, `Nullable` açık, **`TreatWarningsAsErrors`** + Roslyn analizörleri
  (ör. CA1822). Uyarı = derleme hatası.
- **WPF** + **WPF-UI 4.3** (lepoco) + **CommunityToolkit.Mvvm** (`[ObservableProperty] public partial …`, `[RelayCommand]`).
- **CsWin32**, **SQLite** (Microsoft.Data.Sqlite), **Serilog**, xUnit + FluentAssertions (+ `System.IO.Abstractions`).
- Paket sürümleri merkezi: `Directory.Packages.props`. Ortak ayarlar ve **sürüm numarası**: `Directory.Build.props`.
- Kurulum: **WiX v6** MSI + Burn `Setup.exe` (`installer/`, `installer/bundle/`).
- Çözüm dosyası: **`SsayCare.slnx`**.

## 4. Mimari (kısa)

```
Simurg.exe (WPF, kullanıcı)  ─┐
Simurg.Tray.exe (tray + yüzen buton, hafif) ─┼─ Named pipe (ACL'li, tipli, kapalı komut listesi) ─► Simurg.Engine.exe
scc.exe (CLI)                 ─┘                                                       (Windows servisi, LocalSystem)
```

- **Engine** serbest komut/yol **kabul etmez**; yalnızca `ActionId` + doğrulanmış parametre. İstemci exe'nin adı ve
  kurulum klasöründe olması doğrulanır (`Simurg.exe`, `Simurg.Tray.exe`, `scc.exe`).
  → Bu yüzden **debug derlemesi Engine'e bağlanamaz**; gerçek davranışı görmek için kurulum yapılmalı.
- Katmanlar: UI → IPC → Engine → Modules → Platform. `Core` hiçbir şeye bağlı değil. UI iş mantığı içermez.
  Katman sınırları testle korunur: `tests/SsayCare.Engine.Tests/ProjectReferenceRulesTests.cs` (yeni proje referansı
  eklersen kuralı da güncelle).
- Tek pencere süreci (mutex). Tray ayrı, hafif süreçtir (ADR-0017). Ayarlar: `%LOCALAPPDATA%\SsayCare\settings.json`
  (`SettingsStore`, iki süreç aynı dosyaya güvenle yazar).

### Projeler (`src/`)

| Proje | Çıktı | Görev |
|---|---|---|
| `SsayCare.Core` | | Domain: eylem sözleşmeleri, risk, changeset, sağlık skoru. Bağımlılıksız |
| `SsayCare.Platform` | | Win32/WMI/Registry/Dosya soyutlamaları ve uygulamaları |
| `SsayCare.Safety` | | Journal, karantina, registry yedeği, restore point, geri alma |
| `SsayCare.Modules.*` | | Cleaning, Optimization, Privacy, Security, Updates, Monitoring, Toolbox |
| `SsayCare.Rules` | | JSON temizlik kuralları + winapp2.ini içe aktarıcı |
| `SsayCare.Ipc` | | Pipe mesajları (`Protocol/Messages.cs`), istemci/sunucu |
| `SsayCare.Engine` | `Simurg.Engine.exe` | Windows servisi |
| `SsayCare.Client` | | UI tarafı ortak: `EngineGateway`, `SettingsStore`, `UiCulture`, `StartupRegistration`, `UiProcesses`… |
| `SsayCare.App` | `Simurg.exe` | WPF ana pencere (MVVM) |
| `SsayCare.Tray` | `Simurg.Tray.exe` | Tray simgesi + yüzen buton |
| `SsayCare.Cli` | `scc.exe` | Komut satırı |
| `SsayCare.Uninstaller` | `Uninstall.exe` | Kurulum klasöründeki kaldırıcı (asıl kaldırıcıyı başlatır) |
| `SsayCare.Localization` | | TR/EN metinler |

`tests/` altında her projenin `*.Tests` karşılığı + `SsayCare.IntegrationTests` + `SsayCare.Testing` (ortak sahteler).

## 5. "SSAY Care" → "Simurg" adlandırması (önemli)

Ürün **Simurg** olarak yeniden adlandırıldı (ADR-0023). **Kullanıcının gördüğü her şey Simurg**:
- pencere başlıkları, exe adları (`Simurg*.exe`), kurulum klasörü `%ProgramFiles%\Simurg`;
- kısayollar, Uygulamalar listesi, servisin görünen adı "Simurg Engine".

**Bilerek değiştirilmeyenler** (geriye uyumluluk; yeniden adlandırma):
- kod ad alanları ve proje adları (`SsayCare.*`), çözüm `SsayCare.slnx`;
- servis adı `SsayCareEngine`, pipe adı, veri klasörleri (`%LOCALAPPDATA%\SsayCare`, `%ProgramData%\SsayCare`).

Ürün adı kodda `SsayCare.Core.AppInfo.ProductName` sabitinden okunur.

## 6. Pazarlıksız kurallar

1. **UI asla yönetici değildir.** Yetki gerektiren her şey Engine'de, whitelist komutla.
2. **Analiz yan etkisizdir** (`AnalyzeAsync` hiçbir şey yazmaz; testle kanıtlanır). Uygula öncesi journal'a yaz.
3. **Yasak yollar:** System32, kullanıcı belgeleri, OneDrive; reparse point/junction **izlenmez**.
   Defender/Firewall/UAC/SmartScreen/BitLocker **zayıflatılmaz**.
4. **Metinler:** kullanıcıya görünen her metin `src/SsayCare.Localization/strings.tsv` içindedir
   (`anahtar<TAB>İngilizce<TAB>Türkçe`, BOM yok, satır içi `\n` kaçışı). Düzenledikten sonra:
   `powershell -File scripts/gen-resx.ps1` (resx dosyalarını üretir; elle düzenleme). Kodda `Loc.Get("anahtar")`,
   XAML'de `{l:Loc anahtar}`.
5. **XAML'de satır içi stil yok:** stiller `src/SsayCare.App/Themes/Styles.xaml` ve `Brand.xaml` içinde.
   Tasarım: yalnızca koyu tema, siyah yüzeyler + turuncu "ateş" degradesi (`Brand.*` anahtarları).
6. **Yeni bağımlılık = önce ADR** (`docs/ADR/00NN-*.md`, Türkçe).
7. **Exception yutma yok**, `ConfigureAwait(false)` kütüphane katmanında, sihirli string yok.
8. **Commit:** Conventional Commits (`feat(app): …`, `fix(installer): …`, `docs: …`, `chore(release): …`).
9. **Test geçti demeden önce testi çalıştır.** Çalıştırmadıysan "çalıştırmadım" de.
10. **Yıkıcı entegrasyon testleri geliştirme makinesinde çalıştırılmaz**: yalnızca Windows Sandbox
    (`SSAYCARE_SANDBOX=1` olmadan kendilerini atlar).
11. Kullanıcının e-postası özeldir; commit'ler `46747545+unknown1fsh@users.noreply.github.com` ile yazılır
    (repo git ayarı zaten böyle). Hiçbir yere kişisel e-posta yazma.

## 7. Derle, test et, paketle

```powershell
dotnet build SsayCare.slnx
dotnet test --solution SsayCare.slnx --no-build          # ~763 test; 1'i yalnızca Sandbox'ta koşar (atlanır)
dotnet format SsayCare.slnx --verify-no-changes --no-restore   # CI bunu da denetler
.\scripts\build-installer.ps1                            # → artifacts\installer\x64\Simurg-Setup-<sürüm>-x64.exe
                                                         #   ve artifacts\installer\x64\tr-TR\Simurg-<sürüm>-x64.msi
```

- Kurulum yönetici onayı (UAC) ister; **kullanıcı çalıştırır**. Yeni sürüm kurulurken eskisi önce kendi kaldırıcısıyla
  tamamen kaldırılır (ADR-0022 §5). Kullanıcı verisi korunur; silmek için `/uninstall REMOVEDATA=1`.
- Bilinen kararsız test: Engine testlerinden biri nadiren tam takımda kırılıp tekrar çalıştırmada geçiyor (henüz
  incelenmedi). Kırılırsa önce tekrar çalıştır, sonra kök nedeni araştır.
- `rtk` aracı varsa test çıktısı için `rtk bypass dotnet test …` kullan (`rtk dotnet test` desteklenmeyen bir bayrak ekliyor).

## 8. Sürüm yayınlama

1. Sürümü yükselt: `Directory.Build.props` (`<Version>`), `installer/Directory.Build.props` (`ProductVersion`),
   `scripts/build-installer.ps1` ve `sandbox/verify/prepare.ps1` (`$Version`), README'lerdeki
   `Simurg-Setup-<sürüm>-x64.exe` örneği, `CHANGELOG.md` (`## [x.y.z] - tarih`).
2. Derle + test + `build-installer.ps1`.
3. Commit → `git push` → `gh release create vX.Y.Z <Setup.exe> <msi> SHA256SUMS-x64.txt --title "Simurg X.Y.Z" --notes-file …`
   (notlar önce İngilizce sonra Türkçe; derleme **imzasız**, SmartScreen notu ekle).
4. Etiket `.github/workflows/release.yml`'yi tetikler: CI x64 + arm64 derler ve dosyaları **aynı adla** sürüme yükler
   (`--clobber`), yani x64 dosyaları CI derlemesiyle değişir ve arm64 eklenir.

## 9. Güncel durum (2026-12-05)

**Yerelde, henüz push edilmemiş 3 commit var** (`git log origin/main..HEAD`):
- `chore(release): 0.1.2`: sürüm 0.1.2'ye yükseltildi.
- `feat(app): first-run setup wizard`: ilk açılış kurulum sihirbazı.
- `fix(app): keep the wizard's first PC check on the dashboard; tidy wizard steps`.

**v0.1.2 içeriği (yayınlanmadı, kullanıcı onayı bekliyor):**
- **İlk açılış sihirbazı** (`src/SsayCare.App/ViewModels/SetupWizardViewModel.cs`, `Views/SetupWizardWindow.xaml`):
  dil (EN/TR) → tercihler (yüzen buton, Windows ile başlat, kaynak uyarıları, uzman modu) →
  "Uygulamanızı hazır hale getiriyoruz" (ayarları kaydet, motora bağlan, Sistem Koruması, ilk PC kontrolü, tray'i
  başlat) → "Simurg'u başlat". `AppSettings.SetupCompleted` false iken ana pencereden önce açılır.
  Yarıda kapatılırsa hiçbir şey kaydedilmez.
- Kontrol Paneli, oturumdaki son PC kontrolünü (sihirbazınki dahil) eski kayıtlı skor yerine gösterir.
- İngilizce arayüzde Türkçe bölge ayarıyla "ENGİNE" gibi noktalı İ hatası düzeltildi (XAML dili = arayüz dili).
- README'lerde İngilizce/Türkçe Kontrol Paneli görüntüleri yan yana.

**Kullanıcıdan beklenen:** `artifacts\installer\x64\Simurg-Setup-0.1.2-x64.exe` kurulup sihirbaz son hâliyle
denenecek; onay gelince push + `v0.1.2` yayını.

**Açık noktalar / sonraki işler:**
- Sihirbazın tercihler sayfasında "Devam"a ilk tıklamanın bir kez yutulduğu görüldü (otomasyonla test edilirken;
  ikinci tıklama çalıştı). Elle doğrulanmalı.
- Kararsız Engine testi (§7).
- Kod imzalama yok (SmartScreen uyarısı). `release.yml` imzalama için hazır, sertifika gizli değişkenleri bekliyor.
- CLAUDE.md §11 fazlarının tamamı CHANGELOG'da işaretli; yeni özellikler için CLAUDE.md §6'daki kapsam ve
  §1'deki ilkeler esas alınır.

## 10. Çalışma şekli

- Küçük, derlenebilir adımlar; her adımda `dotnet build` ve `dotnet test`.
- Değişiklikten sonra kullanıcıya dört başlıkla kısa rapor: **ne yapıldı / ne test edildi / bilinen riskler / sonraki adım**.
- Arayüz değişikliğini mümkünse kurulu uygulamada gözle doğrula (debug derlemesi Engine'e bağlanamaz, §4).
- Bir Windows API'sinin davranışından emin değilsen uydurma; belirt ve doğrulama yolu öner.
- Güvenli yapılamayan özelliği **yapma**; nedenini yaz ve güvenli alternatif öner. "Rakipte var" gerekçe değildir.
