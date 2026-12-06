<div align="center">

🌐 [English](README.md) · **Türkçe**

<img src="assets/brand/logo-512.png" alt="Simurg logosu" width="148" />

# Simurg

### Bilgisayarın için efsanevi bakım

*Küllerinden doğan kuş gibi: Windows'unu temizler, onarır, yeniden canlandırır, ama önce zarar vermemeye yemin eder.*

[![İndir](https://img.shields.io/github/v/release/unknown1fsh/simurg?label=%C4%B0ndir&style=for-the-badge&color=FF7A00&labelColor=0A0A0C)](https://github.com/unknown1fsh/simurg/releases/latest)
![Windows 11](https://img.shields.io/badge/Windows-11%20%7C%2010%2022H2-FFB000?style=for-the-badge&labelColor=0A0A0C&logo=windows11&logoColor=white)
![.NET 10](https://img.shields.io/badge/.NET-10-FF3D00?style=for-the-badge&labelColor=0A0A0C&logo=dotnet&logoColor=white)
![Telemetri yok](https://img.shields.io/badge/telemetri-yok-22C55E?style=for-the-badge&labelColor=0A0A0C)
[![MIT](https://img.shields.io/badge/lisans-MIT-FFFFFF?style=for-the-badge&labelColor=0A0A0C)](LICENSE)

**[⬇️ Simurg'u indir](https://github.com/unknown1fsh/simurg/releases/latest)** · [Özellikler](#-neler-yapar) · [Güvenlik ağı](#%EF%B8%8F-g%C3%BCvenlik-a%C4%9F%C4%B1-%C3%B6nce-zarar-verme) · [Komut satırı](#-komut-sat%C4%B1r%C4%B1-scc)

<table>
<tr>
<td align="center"><img src="docs/images/dashboard-en.png" alt="Simurg Kontrol Paneli, İngilizce" width="420" /><br /><sub>🇬🇧 English</sub></td>
<td align="center"><img src="docs/images/dashboard-tr.png" alt="Simurg Kontrol Paneli, Türkçe" width="420" /><br /><sub>🇹🇷 Türkçe</sub></td>
</tr>
</table>

</div>

---

## 🔥 Efsane

Doğu masallarında **Simurg**, dünyanın bütün bilgisini taşıyan, yaralıyı tüyüyle iyileştiren ölümsüz kuştur. Bu
program da aynı işi yapar: bilgisayarının neye ihtiyacı olduğunu bilir, iyileştirir ve **hiçbir şeyi uydurmaz**.

Piyasadaki bakım araçlarının çoğu "1.247 sorun bulundu!" diye bağırır, kayıt defterini yamalar, RAM'i "boşaltır" ve
"PC'n %34 hızlandı" der. Simurg bunların hiçbirini yapmaz.

| Başkaları | Simurg |
|---|---|
| Korkutan sorun sayıları | Her bulgu: ne olduğu, **neden önemli olduğu**, kazanç ve risk rozeti |
| "%34 daha hızlı!" | Yalnızca **ölçülen** değerler: boşalan alan, başlangıç öğeleri, açılış süresi, önce/sonra |
| Geri dönüşü olmayan silme | Önizle → Uygula → Doğrula → **Tek tıkla geri al** |
| RAM booster, registry defrag, SSD'ye defrag | **Placebo yok.** Neden yapılmadığı açıkça yazılır |
| Reklam, paket yazılım, telemetri | **Sıfır.** İnternete yalnızca senin başlattığın işlemlerde çıkar |
| Her şey yönetici olarak | Arayüz **asla** yönetici değildir; yetkili işler kilitli bir servistedir |
| Menülere gömülü ayarlar | **İlk açılış sihirbazı**: dil, tercihler, saniyeler içinde hazır |
| Tek dil | **Türkçe ve İngilizce**, ilk açılışta seçilir |

## ✨ Neler yapar

<table>
<tr>
<td width="50%" valign="top">

### 🩺 Sağlık skoru
Tek tıkla **PC Kontrolü**. 0–100 skorun her puanı hangi bulgudan geldiğini gösterir ("−5: Bekleyen güncellemeler").
Okunamayan bilgi puan düşürmez. 30/90 günlük trend, önce/sonra metrikleri.

### 🧹 Temizlik
Windows ve kullanıcı Temp, küçük resim ve gölgelendirici önbellekleri, hata raporları, bellek dökümleri.
Chrome, Edge, Firefox, Brave, Opera, Vivaldi; **çoklu profil**, önbellek, geçmiş ve çerez ayrı ayrı.
Discord, Teams, Slack, Spotify, Steam, VS Code önbellekleri. Geliştirici önbellekleri ve eski derleme çıktıları.
**winapp2.ini** içe aktarıcı (topluluk kuralları, önizleme zorunlu).

### ⚡ Optimizasyon
Başlangıç yöneticisi (Görev Yöneticisi ile uyumlu, silmez, kapatır), servis profilleri (kritik servisler kilitli),
Windows ayarları (web araması, öneriler, Copilot, Recall, klasik bağlam menüsü), bağlam menüsü temizliği,
HDD birleştirme / SSD TRIM (Windows'un kendi motoru), Oyun Modu.

</td>
<td width="50%" valign="top">

### 🔒 Gizlilik ve güvenlik
İz silici (Çalıştır geçmişi, son öğeler, Office MRU), yalnızca **belgelenmiş** politika anahtarlarıyla gizlilik
ayarları ve Windows bunları geri çevirirse **sapma uyarısı**. Hangi uygulamanın kameraya, mikrofona, konuma ne zaman
eriştiğini gösteren zaman çizelgesi. Defender, Güvenlik Duvarı, UAC, SmartScreen, BitLocker, Secure Boot, TPM, açık
portlar: salt okuma durum raporu.

### 🔄 Güncellemeler
**winget** ile uygulama güncellemeleri. Sürücüler yalnızca **Windows Update**'ten; üçüncü taraf sürücü sitesi yok.

### 🧰 Araç kutusu
Onarım merkezi (SFC, DISM, chkdsk, Windows Update sıfırlama), artık taramalı kaldırıcı, disk haritası, kopya dosya
bulucu (XxHash3), dosya kilidi bulucu, Store uygulamaları, Windows Sandbox başlatıcı, isteğe bağlı VirusTotal
**karma** sorgusu (dosya yüklenmez).

### 📈 İzleme
Canlı CPU, bellek, disk ve ağ halkaları, son 2 dakikanın grafikleri, en yoğun süreçler, donanım envanteri.

</td>
</tr>
</table>

<div align="center">
<img src="docs/images/monitoring.png" alt="İzleme: canlı CPU, bellek, disk ve ağ" width="49%" />
<img src="docs/images/cleaning.png" alt="Temizlik: risk rozetli eylem kartları" width="49%" />
</div>

## 🛡️ Güvenlik ağı: önce zarar verme

Simurg'un kalbi bir **güvenlik katmanıdır**; her özellik buradan geçer ([SAFETY.md](docs/SAFETY.md)).

- **Değişiklik günlüğü (journal):** her değişiklik uygulanmadan **önce** SQLite'a yazılır. Elektrik kesilse bile yarım
  kalan iş açılışta bulunur ve geri alınabilir.
- **Karantina:** riskli dosyalar silinmez, 7 gün karantinada bekler. Kayıt defteri değişiklikleri önce `.reg` olarak
  yedeklenir.
- **Sistem geri yükleme noktası:** orta ve üstü riskli işlemlerden önce oluşturulur; oluşturulamazsa sessizce devam
  edilmez.
- **Yasak bölge:** System32, belgelerin, OneDrive klasörleri asla hedef olamaz. Bağlantı noktaları (junction/symlink)
  izlenmez. Defender, Güvenlik Duvarı, UAC, SmartScreen, BitLocker zayıflatılmaz; yalnızca güçlendirme önerilir.
- **En az yetki:** arayüz standart kullanıcıyla çalışır. Yetkili motor yalnızca önceden tanımlı, doğrulanmış
  komutları kabul eden bir Windows servisidir; serbest komut ya da yol kabul etmez.
- **Geri Al zaman çizelgesi:** geçmişteki herhangi bir işlem tek tıkla geri alınır; geri alınamayanlar açıkça yazılır.

## 📥 Kurulum

1. [Sürümler](https://github.com/unknown1fsh/simurg/releases/latest) sayfasından **`Simurg-Setup-<sürüm>-x64.exe`**
   dosyasını indir.
2. Çalıştır, Türkçe kurulum sihirbazını izle; masaüstü simgesini isteyip istemediğini sorar.
3. Başlat menüsünden ya da masaüstünden **Simurg**'u aç. Kısa bir ilk açılış sihirbazı dilini (**English** ya da
   **Türkçe**) ve tercihlerini (yüzen buton, Windows ile başlat, uyarılar, uzman modu) sorar, sonra uygulamayı hazır
   hale getirir: motora bağlanır, Sistem Korumasını denetler ve ilk PC kontrolünü yapar. Hepsini daha sonra
   *Ayarlar*'dan değiştirebilirsin.

> [!NOTE]
> İlk sürümler henüz kod imzalı değil. Windows SmartScreen "Windows bilgisayarınızı korudu" diyebilir:
> **Ek bilgi → Yine de çalıştır**. İndirdiğin dosyayı sürüm sayfasındaki **SHA-256** özetiyle doğrulayabilirsin:
> `Get-FileHash .\Simurg-Setup-<sürüm>-x64.exe`

- **Güncelleme:** yeni sürümün Setup.exe'sini çalıştırman yeterli. Açık Simurg pencereleri kapatılır, eski sürüm
  kendi kaldırıcısıyla tamamen kaldırılır, yenisi kurulur. Ayarların, geçmişin ve karantinan korunur.
- **Kaldırma:** *Ayarlar → Uygulamalar* ya da `C:\Program Files\Simurg\Uninstall.exe`. Verilerin varsayılan olarak
  korunur; tamamen silmek için: `Simurg-Setup-<sürüm>-x64.exe /uninstall REMOVEDATA=1`
- **Kurumsal / sessiz kurulum:** `msiexec /i Simurg-<sürüm>-x64.msi /qn DESKTOPSHORTCUT=0`

**Gereksinimler:** Windows 11 (23H2, 24H2, 25H2) x64. Windows 10 22H2 en iyi çaba ile desteklenir. .NET kurmana gerek
yok; çalışma zamanı pakettedir.

## ⌨️ Komut satırı: `scc`

Her şey script'lenebilir ([CLI.md](docs/CLI.md)):

```powershell
scc status                          # motor ve Sistem Koruması durumu
scc health                          # açıklanabilir sağlık skoru (yalnızca okur)
scc clean --profile safe --dry-run  # neyin değişeceğini göster, hiçbir şeyi değiştirme
scc quick-clean                     # yalnızca Güvenli öğeler
scc history                         # son değişiklikler
scc rollback <id>                   # geri al
scc report security.status --format html --output rapor.html
```

Çıkış kodları: `0` başarılı · `1` kullanım · `2` motor yok · `3` başarısız/iptal · `4` hatalarla tamamlandı.

## 🏗️ Mimari

```
┌──────────────────────────────┐   Named pipe (ACL'li, kapalı komut listesi)   ┌────────────────────────────────┐
│ Simurg.exe   (WPF, kullanıcı)│ ◄───────────────────────────────────────────► │ Simurg.Engine (Windows servisi)│
│ Simurg.Tray  (tray, GDI)     │                                               │ journal · karantina · geri al  │
│ scc.exe      (komut satırı)  │                                               │ restore point · zamanlayıcı    │
└──────────────────────────────┘                                               └────────────────────────────────┘
```

**.NET 10 · WPF + WPF-UI · CommunityToolkit.Mvvm · CsWin32 · SQLite · Serilog · WiX v6.**
Katman sınırları testlerle korunur: arayüz yetkili koda hiç bağlanamaz. Ayrıntılar:
[ARCHITECTURE.md](docs/ARCHITECTURE.md) · [ADR'ler](docs/ADR) · [IPC protokolü](docs/IPC-PROTOCOL.md) ·
[Skorlama](docs/SCORING.md)

### Kaynaktan derleme

```powershell
dotnet build SsayCare.slnx
dotnet test --solution SsayCare.slnx
.\scripts\build-installer.ps1            # MSI + Setup.exe → artifacts\installer\x64
```

> [!WARNING]
> Yıkıcı entegrasyon testleri yalnızca **Windows Sandbox** içinde çalışır ([SANDBOX-VERIFY.md](docs/SANDBOX-VERIFY.md)).
> Geliştirme makinende çalıştırma.

## 📜 Lisans

[MIT](LICENSE). Simurg ücretsizdir ve öyle kalacak.

---

<div align="center">

<img src="assets/brand/logo-512.png" alt="" width="40" />

**Simurg**: küllerinden doğan bakım.

</div>
