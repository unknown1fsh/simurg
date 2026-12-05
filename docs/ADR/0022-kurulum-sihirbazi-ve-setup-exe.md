# ADR-0022: Kurulum sihirbazı ve Setup.exe

- Durum: Kabul edildi
- Tarih: 2026-12-05
- İlgili: ADR-0003 (ayrıcalık budaması), ADR-0012 (paketleme), ADR-0021 §10 (MSI)

## Bağlam

ADR-0021'deki MSI'ın arayüzü yoktu: çift tıklayınca doğrudan kuruyordu, seçenekler yalnızca komut satırından
verilebiliyordu. Ürün olarak dağıtım için şunlar istendi:
- tek bir `.exe` ile kurulum;
- adım adım ilerleyen bir sihirbaz;
- masaüstüne simge eklensin mi sorusu.

## Karar

1. **MSI'a WixUI sihirbazı (WixToolset.UI.wixext 6.0.2).** Akış: Hoş geldiniz → Kurulum seçenekleri → Kurulmaya hazır
   → İlerleme → Bitti. Seçenekler adımında "Masaüstüne simge ekle" onay kutusu vardır (varsayılan işaretli,
   `DESKTOPSHORTCUT`). Dil `tr-TR`; `en-US` metinleri hazırdır (`-Culture en-US`).
2. **Setup.exe = WiX Burn paketi, WixInternalUIBootstrapperApplication (WixToolset.BootstrapperApplications.wixext 6.0.2).**
   Kendi arayüzü yoktur; MSI'ın sihirbazını gösterir. Böylece tek bir arayüz bakımı yapılır ve MSI kurumsal dağıtım
   (sessiz kurulum, GPO/Intune) için ayrıca kullanılabilir.
3. **Klasör seçme adımı yok.** Engine LocalSystem olarak çalışır ve ikilisi kurulum klasöründedir. Kullanıcının
   yazabildiği bir klasör seçilebilseydi, servis ikilisi standart kullanıcı tarafından değiştirilip SYSTEM yetkisi
   alınabilirdi (yerel yetki yükseltme). Kurulum her zaman `%ProgramFiles%\SSAY Care` altındadır.
4. **"Bitince uygulamayı başlat" kutusu yok.** Kurulumun son ekranı yükseltilmiş süreçte çalışır; oradan başlatılan
   arayüz yönetici olarak açılırdı ve "UI asla yönetici olarak çalışmaz" ilkesi (CLAUDE.md §1.7) bozulurdu.
5. **Aynı sürüm yükseltmesi.** `MajorUpgrade AllowSameVersionUpgrades="yes"`: her derleme yeni ürün kodu aldığından aynı
   sürümün yeniden kurulumu eskisinin yerine geçer (ICE61 bu yüzden bilinçli olarak bastırılır).
   **Temiz yükseltme (sonradan eklendi):** sıra her zaman: açık arayüz süreçlerini kapat → kurulu sürümün KENDİ tam
   kaldırma sırasını çalıştır (`MajorUpgrade Schedule="afterInstallValidate"`, ayrı işlem: dosyalar, kısayollar,
   servis kaydı, kayıt defteri) → yenisini kur. Kapatma ani (immediate) bir eylemdir (`CloseRunningUi`, InstallValidate
   öncesi, yalnızca yükseltme ve kaldırmada): `taskkill` önce nazik kapatma ister, 2 sn sonra kalanları sonlandırır
   (`Simurg*.exe` ve eski `SsayCare*.exe`). Gerekçe: açık kalan tray süreci kurulum klasörünü çalışma klasörü olarak
   tuttuğu için eski klasör boş hâlde geride kalıyordu. Arayüz süreçleri yalnızca Engine istemcisidir; işlemler
   Engine'de journal ile yürüdüğünden kapatılmaları veri kaybettirmez.
   *Reddedilen:* `afterInstallInitialize` + `util:CloseApplication` (tek işlem). CloseApplication'ın ertelenmiş
   eylemleri RemoveExistingProducts'tan önce betiğe girince Windows Installer 2613 hatası verir (sahada görüldü).
7. **Kurulum klasöründe kaldırıcı: `Uninstall.exe`** (`src/SsayCare.Uninstaller`). Kendisi hiçbir şey silmez: onay
   alır, Uygulamalar listesinin kullandığı kaldırıcıyı (paket önbelleğindeki Setup.exe `/uninstall`; MSI doğrudan
   kurulduysa `msiexec /x {ÜrünKodu}`) yönetici onayıyla başlatır ve hemen çıkar, böylece silinecek klasörü açık
   tutmaz. Yükseltilmiş çalışacak yol yalnızca yöneticinin yazabildiği paket önbelleği altındaysa kabul edilir;
   bağımsız değişkenler kayıt defterinden okunmaz, sabittir (`UninstallCommandResolver`).
6. **Veri silme yine yalnızca açık istekle:** `SsayCare-Setup-<sürüm>-x64.exe /uninstall REMOVEDATA=1`.

## Alternatifler

| Seçenek | Neden seçilmedi |
|---|---|
| WixStdBA özel tema (onay kutusu paket arayüzünde) | Tema XML'i ve MSI arayüzü ayrı ayrı bakılır; MSI'ı doğrudan çalıştıran kurumsal kullanıcı seçeneği göremez. |
| Inno Setup / NSIS | Servis kurulumu, temiz kaldırma ve geri alınabilir kurulum MSI'da yerleşik; ikinci bir kurulum teknolojisi gereksiz. |
| MSIX | Ayrıcalıklı Windows servisi ve makine geneli zamanlanmış görev MSIX'te kısıtlı (ADR-0012). |
| Masaüstü sorusunu son ekranda sormak | Kısayol kurulum sırasında Windows Installer tarafından oluşturulmalı ki kaldırmada silinsin; son ekrandan oluşturulan kısayol izlenmez. |

## Sonuçlar

- Çıktı: `artifacts/installer/<platform>/SsayCare-Setup-<sürüm>-<platform>.exe` ve
  `artifacts/installer/<platform>/<kültür>/SsayCare-<sürüm>-<platform>.msi`.
- İmzalama: `release.yml` önce MSI'ı imzalar, sonra Setup.exe'yi derler; Setup.exe'nin gömülü motoru `wix burn detach`
  ile ayrılıp imzalanır, geri takılır, en son paketin kendisi imzalanır.
- DOĞRULA (Sandbox): `bal:Overridable` REMOVEDATA değişkeninin kaldırmada MSI'a iletilmesi; `wix burn detach/reattach`
  sözdizimi ilk imzalı sürümde.
- Arayüz uygulamasının kendi simgesi (`.ico`) henüz yok; kısayollar `SsayCare.exe`'nin varsayılan simgesini gösterir.
