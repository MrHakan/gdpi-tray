# GoodbyeDPI Tray

[![Downloads](https://img.shields.io/github/downloads/MrHakan/gdpi-tray/total?style=for-the-badge&logo=github&label=downloads&color=0078d4)](https://github.com/MrHakan/gdpi-tray/releases)
[![Latest release](https://img.shields.io/github/v/release/MrHakan/gdpi-tray?style=for-the-badge&include_prereleases&label=release&color=1f2937)](https://github.com/MrHakan/gdpi-tray/releases/latest)

[GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI)'ı yalnızca seçtiğin uygulamalara uygulayan, sistem tepsisinde çalışan küçük bir Windows aracı.
Örneğin sadece Discord'u açar; tarayıcın ve diğer programlar olduğu gibi bağlanmaya devam eder.

![GoodbyeDPI Tray](docs/screenshot.png)

## Özellikler

- **Uygulama bazlı:** Sadece listedeki uygulamaların (ör. `Discord.exe`) bağlantıları GoodbyeDPI'dan geçer.
- **Değiştirilmemiş motor:** Arkada resmi `goodbyedpi.exe` 0.2.3rc3 çalışır. Varsayılan parametreler `--blacklist hosts.txt -5`, yani paketteki `2_any_country.cmd` ile aynı ayar.
- **Windows ile başlat:** Oturum açılınca arka planda başlar.
- **Yalnızca sistem tepsisi:** Görev çubuğunda görünmez. Pencereyi kapatmak programı kapatmaz.
- **UAC sormaz:** Yönetici yetkisiyle çalışır, ancak onay yalnızca ilk açılışta bir kez istenir. Sonraki açılışlar Görev Zamanlayıcı üzerinden yapılır.

## Kurulum

[Releases](https://github.com/MrHakan/gdpi-tray/releases) sayfasından:

- `GoodbyeDPI-Tray-x.y.z-setup.exe`: Kurulum dosyası. Program Files'a kurar, Başlat menüsüne kısayol ekler, kaldırıcıyla birlikte gelir.
- `GoodbyeDPI-Tray-x.y.z-portable.zip`: Kurulumsuz sürüm. Bir klasöre açıp `GdpiTray.exe`'yi çalıştırman yeterli.

Gereksinimler: Windows 10/11 x64 ve .NET Framework 4.8 (Windows'ta yerleşik gelir).

Dosyalar imzasız olduğu için SmartScreen uyarı verebilir; "Ek bilgi → Yine de çalıştır" ile geçebilirsin. Bazı antivirüsler WinDivert sürücüsünü "riskware" olarak işaretleyebilir. Bu durum GoodbyeDPI'ın kendisi için de geçerlidir.

## Kullanım

- **Ekle…** ile çalışan bir uygulamayı seç ya da bir `.exe` dosyası göster. Eşleştirme dosya adına göre yapılır, yani Discord güncellenip klasörü değişse de çalışmaya devam eder.
- **Bağlantı** sütunu, o uygulamanın bu oturumda GoodbyeDPI'dan geçen bağlantı sayısını gösterir. Uygulamanın gerçekten işlendiğini buradan görebilirsin.
- **Alan adları…** butonu `hosts.txt`'yi (`--blacklist` listesi) açar. Dosyayı kaydedince motor kendiliğinden yeniden başlar.
- **GoodbyeDPI parametreleri** kutusuna istediğin goodbyedpi parametrelerini yazabilirsin. Değişiklik Enter ile uygulanır.
- Tepsi simgesinin rengi durumu gösterir: yeşil çalışıyor, gri kapalı, kırmızı hata.
- Çıkmak için tepsi simgesine sağ tıklayıp **Çıkış**'ı seç.
- Roblox için listeye `RobloxPlayerBeta.exe`'yi ekle.

Aynı anda `.cmd` dosyalarıyla açılmış başka bir goodbyedpi çalışmamalı, çünkü o kopya tüm uygulamalara uygulanır. Program bunu fark edip kapatmayı teklif eder.

## Nasıl çalışır

GoodbyeDPI uygulamaları birbirinden ayıramaz; WinDivert ile tüm trafiği görür. GoodbyeDPI Tray, `goodbyedpi.exe`'yi değiştirmeden önüne kendi WinDivert filtresini koyar:

1. Filtre, goodbyedpi'ın değiştirebileceği giden paketleri (80/443 TCP verisi ve QUIC Initial paketleri) goodbyedpi'dan önce, daha yüksek öncelikle yakalar. Paketin hangi sürece ait olduğunu Windows'un bağlantı tablosundan bulur.
2. Paket seçili bir uygulamaya aitse aynı tutamaçtan geri gönderilir. Daha düşük öncelikte çalışan goodbyedpi onu her zamanki gibi işler.
3. Diğer paketler en düşük öncelikli bir tutamaçtan gönderilir. WinDivert, gönderilen bir paketi gönderen tutamaçla aynı veya daha yüksek öncelikteki tutamaçlara tekrar göstermez. Bu yüzden goodbyedpi bu paketleri hiç görmez.

`goodbyedpi.exe` programın iş nesnesi (job object) içinde çalışır. Program kapanır ya da çökerse goodbyedpi de onunla birlikte kapanır, yani hiçbir zaman filtresiz şekilde tüm uygulamalara uygulanır halde kalmaz.

Uygulama ayrımı giden trafiğe uygulanır. `--dns-addr` gibi DNS yönlendirmesi uygulamaya göre ayrılamaz, çünkü DNS sorgularını Windows'un DNS istemcisi gönderir. Bu seçenek kullanılırsa tüm uygulamalara uygulanır.

## Kaynaktan derleme

.NET SDK 6 veya üstü gerekir.

```powershell
.\build.ps1            # dist\ klasörüne çalıştırılabilir halini koyar
.\build.ps1 -Release   # ek olarak out\ klasörüne portable zip ve kurulum dosyası üretir (Inno Setup ISCC.exe gerekir)
```

## Lisans

GPL-3.0. `engine/` klasöründeki GoodbyeDPI (Apache-2.0) ve WinDivert (LGPL-3.0) ikili dosyaları kendi lisanslarıyla dağıtılır; lisans metinleri `licenses/` klasöründedir. Kaynak kodları: [ValdikSS/GoodbyeDPI](https://github.com/ValdikSS/GoodbyeDPI), [basil00/WinDivert](https://github.com/basil00/WinDivert).
