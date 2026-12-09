# ADR-0024: Wise Care 365 Pro paritesi

Durum: Kabul edildi · Tarih: 2026-12-09

## Bağlam

Kullanıcı, Wise Care 365 Pro özelliklerinin tamamını istedi. Özellik dökümü ve sonuç [docs/PARITY.md](../PARITY.md)
dosyasındadır. Güvenli ve ölçülebilir yapılabilenler eklendi; CLAUDE.md §1 ve §5 ile çelişenler eklenmedi. Yeni paket yok.

## Karar

1. **Sistem zayıflatma (`toolbox.slim.*`).** Yalnızca Windows'un kendi araçları: güncelleme indirmeleri, Delivery
   Optimization, DISM `StartComponentCleanup` (`/ResetBase` yok), hazırda bekletme aç/kapat. `powercfg /hibernate on`
   `hiberfil.sys` oluşturur; bu yüzden Engine servisinin ayrıcalık listesine **`SeCreatePagefilePrivilege`** eklendi.
   Engine serbest komut kabul etmediği için bu ayrıcalık yalnızca sabit araç listesinden kullanılır.
2. **Yetim registry kayıtları (`toolbox.registry.*`).** App Paths, Uninstall, Applications ve MuiCache; yalnızca program
   dosyasının olmadığı kanıtlanırsa. Moderate risk, `.reg` yedeği, hiçbiri ön seçili değil. COM/TypeLib/paylaşılan DLL yok.
3. **Başlangıç görevleri ve üçüncü taraf servisler.** Görev devre dışı bırakılır (silinmez); servis Elle'ye alınır.
   İkisi de journal'dan geri alınır. Microsoft görevleri ve servisleri listelenmez.
4. **Dosya bulucu.** Kullanıcı yetkisiyle, kullanıcının seçtiği klasörlerde. Windows, Program Files, ProgramData ve
   AppData dışarıda; reparse point izlenmez. Yalnızca Geri Dönüşüm Kutusu; öğe hemen öncesinde yeniden doğrulanır.
5. **Site bildirimleri.** Chromium `Preferences` dosyasında yalnızca ilgili sitenin `setting` değeri 1 → 2 yapılır;
   tarayıcı kapalıyken ve yedekle. Bu dosya biçimi belgelenmiş bir API değildir: beklenen yapı yoksa dokunulmaz.
6. **Değişiklik koruması.** Tray, yalnızca açıkken dakikada bir okur ve yalnızca bildirir. Engelleme, çekirdek sürücüsü
   ya da kanca gerektirirdi. Varsayılan kapalı (boşta kaynak bütçesi).
7. **Hariç tutma listesi.** `%LOCALAPPDATA%\SsayCare\exclusions.txt`. Engine dosyayı çağıranın klasöründen okur; liste
   kapsamı yalnızca daraltabilir. Liste var ama okunamıyorsa temizlik hiçbir şey önermez.
8. **Temizlikten sonra kapatma.** Kullanıcı açıkça seçer, 5 dakika içinde iptal edilebilir. Bu seçenekle
   `StartWhenAvailable` kapalıdır: kaçırılan görev, bilgisayar açılır açılmaz çalışıp onu kapatmamalıdır.

## Alternatifler

- Olay günlüğü için `System.Diagnostics.EventLog` paketi: `wevtutil.exe` yeterli olduğu için eklenmedi.
- Kısayollar için `WScript.Shell`: ANSI dönüşümü yüzünden `IShellLinkW` seçildi.
- Süreç kapatmayı Engine'de yapmak: yetkili süreç sonlandırma saldırı yüzeyi olurdu; kullanıcı yetkisinde kaldı.

## Sonuçlar

- Zayıflatma araçlarının Engine'in kırpılmış ayrıcalıklarıyla çalıştığı Windows Sandbox'ta doğrulanmalıdır.
- Ürün anahtarı çözümü ve `Preferences` biçimi Microsoft/Google tarafından belgelenmemiştir (VARSAYIM).
