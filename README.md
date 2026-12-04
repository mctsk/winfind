# WinFind — Windows için Glass Temalı Spotlight Arama

macOS Spotlight'tan ilham alan, gerçek Windows 11 DWM **Frosted Glass (Buzlu Cam / Acrylic)** temalı, hızlı uygulama ve dosya arama aracı.

## Özellikler
- **Gerçek Glass Tema**: Windows 11 DWM Acrylic (`DWMSBT_TRANSIENTWINDOW` / `AcrylicBlurBehind`) arka plan bulanıklığı, yarı saydam katmanlar ve ışık yansımalı (specular) cam kenarlıklar.
- **`Win + Space` Kısayolu**: Düşük seviyeli klavye kancası (`WH_KEYBOARD_LL`) ile Windows'un varsayılan dil değiştirme kısayolunu ve Başlat menüsü çakışmasını engelleyerek her yerden anında açılır/kapanır.
- **Uygulama Arama**: Başlat Menüsü kısayolları (`.lnk`, `.url`), Microsoft Store / UWP uygulamaları (`shell:AppsFolder`) ve temel Windows sistem araçlarını (Ayarlar, Görev Yöneticisi, Denetim Masası vb.) yüksek çözünürlüklü ikonlarıyla bulur.
- **Hızlı Dosya & Klasör Arama**: Masaüstü, OneDrive, Belgeler, İndirilenler, Resimler ve sabit sürücülerdeki dosya/klasörleri arka planda indeksler; `FileSystemWatcher` ile yeni/değişen dosyaları anlık takip eder. Türkçe karakter duyarsız (`ı/i`, `ş/s`, `ğ/g`, `ü/u`, `ö/o`, `ç/c`), kısaltma (`vsc` → `Visual Studio Code`) ve bulanık (fuzzy) eşleşmeyi destekler.
- **Windows Çalıştır (`Win + R`) Desteği**: `ncpa.cpl`, `appwiz.cpl`, `services.msc`, `regedit`, `winver`, `dxdiag`, parametreli komutlar (`mstsc /v:192.168.1.10`, `cmd /k ipconfig`, `chrome --incognito`), ortam değişkenleri (`%temp%`, `%appdata%`, `%localappdata%`), kabuk klasörleri (`shell:startup`, `shell:recent`), URI/URL adresleri (`ms-settings:windowsupdate`, `https://...`) ve `>` önekiyle doğrudan komut çalıştırma (`> dir`) desteklenir. `Ctrl + Shift + Enter` ile tıpkı `Win + R`'de olduğu gibi **Yönetici Olarak** çalıştırılabilir.
- **Son Açılan 10 Uygulama Kutusu**: `Win + Space` kısayolu tetiklendiğinde arama çubuğunun hemen altında **ayrı bir şeffaf Windows 11 kutusu** açılır ve Windows kullanım geçmişinden (`UserAssist`), açık pencerelerden ve WinFind geçmişinden derlenen **en son açılan 10 uygulamayı** `5 × 2` simge ızgarası halinde sunar. Yön tuşlarıyla (`↓↑←→` + `Enter`) veya fareyle tek tıkla çalıştırılabilir; yazı yazmaya başladığınızda otomatik gizlenir.
- **Son Açılan 10 Uygulama Kutusu**: `Win + Space` kısayolu tetiklendiğinde arama çubuğunun hemen altında **ayrı bir şeffaf Windows 11 kutusu** açılır ve Windows kullanım geçmişinden (`UserAssist`), açık pencerelerden ve WinFind geçmişinden derlenen **en son açılan 10 uygulamayı** `5 × 2` simge ızgarası halinde sunar. Yön tuşlarıyla (`↓↑←→` + `Enter`) veya fareyle tek tıkla çalıştırılabilir; yazı yazmaya başladığınızda otomatik gizlenir.
- **Kategori Filtreleri (`Uygulama`, `Dosya`, `Klasör`)**: Arama sonuçlarının hemen üzerinde yer alan 3 filtre kapsülü ile sonuçları tek tıkla veya **`Tab` / `Shift + Tab`** tuşuyla filtreleyebilir, her kategorideki eşleşme sayısını anlık görebilirsiniz.
- **Joker Karakter (`*` ve `?`) ile Arama**: `*.sln`, `*.pdf`, `rapor_202?.xlsx`, `*.xlsx hesap` veya `masaüstü\*.cs` gibi kalıplarla dosya uzantısına, adına ya da klasör yoluna göre filtreleme yapar. En son değiştirilen dosyaları en üstte sıralar.
- **Joker Karakter (`*` ve `?`) ile Arama**: `*.sln`, `*.pdf`, `rapor_202?.xlsx`, `*.xlsx hesap` veya `masaüstü\*.cs` gibi kalıplarla dosya uzantısına, adına ya da klasör yoluna göre filtreleme yapar. En son değiştirilen dosyaları en üstte sıralar.
- **Spotlight Hızlı Önizleme Paneli**: Seçili öğenin büyük ikonu veya görsel önizlemesini, boyutunu, değiştirilme tarihini ve tam konumunu sağ panelde gösterir.
- **Hızlı Hesaplama**: Arama çubuğuna `245 * 18` gibi matematiksel ifadeler yazıldığında anında sonucu hesaplar.
- **Sistem Tepsisi (System Tray)**: Arka planda hafifçe çalışır; sağ tık menüsünden **Windows Başlangıcında Çalıştır** ve **İndeksi Yenile** seçenekleri sunulur.

## Klavye Kısayolları
| Kısayol | İşlev |
|---|---|
| `Win + Space` | WinFind Spotlight penceresini aç / kapat |
| `Tab` / `Shift + Tab` | `Uygulama` / `Dosya` / `Klasör` filtreleri arasında geçiş yap |
| `↑` / `↓` | Sonuçlar arasında gezin |
| `Enter` | Seçili uygulamayı çalıştır veya dosyayı/klasörü aç |
| `Ctrl + Enter` | Dosyanın bulunduğu klasörü Gezgin'de aç ve seç |
| `Ctrl + Shift + Enter` | Seçili uygulamayı Yönetici Olarak Çalıştır |
| `Ctrl + C` | Seçili öğenin tam dosya yolunu panoya kopyala |
| `Esc` | Arama penceresini kapat |

## Çalıştırma ve Derleme

```powershell
# Geliştirme / Çalıştırma
dotnet run -c Release

# Tek parça çalıştırılabilir (.exe) olarak yayınlama
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```
