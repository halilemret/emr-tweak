# EMR Tweak v2.0.0 — Windows & Network Optimization Studio

**EMR Tweak**, Windows 10 / 11 sistemlerini ve ağ altyapısını güvenli, geri alınabilir (evrensel JSON Snapshot + Sistem Geri Yükleme noktası) ve şeffaf biçimde optimize etmek için geliştirilmiş, harici betiklere ihtiyaç duymayan yerel bir .NET 4.8 WPF masaüstü uygulamasıdır.  
**EMR Tweak** is a standalone native .NET 4.8 WPF desktop utility designed to safely optimize Windows 10 / 11 system settings and network stacks with universal JSON snapshot rollback, transparent command/registry previews, and live **Turkish (`TR`) / English (`EN`)** language switching.

---

## Özellikler / Features

- **63 Yerel Windows & Ağ Ayarı / 63 Native Tweaks across 5 Categories:**
  - **Ağ & Düşük Gecikme / Network & Low Latency (`11`):** Nagle (`TCPAckFrequency` / `TcpNoDelay`), `NetworkThrottlingIndex`, NIC Güç Tasarrufu / EEE, RSS (Receive Side Scaling), TCP Auto-Tuning, Interrupt Moderation, LSO (Large Send Offload), QoS Bant Genişliği Sınırı, NetBIOS over TCP/IP, Delivery Optimization P2P, Ağ Bulma (Network Discovery).
  - **Performans & Oyun / Performance & Gaming (`14`):** MMCSS Oyun Önceliği, Game Bar & FSO (Fullscreen Optimizations), Power Throttling, Nihai / Yüksek Performans Güç Planı, Timer Resolution, BCD Dynamic Tick, NTFS (8.3 & LastAccess), Arka Plan Uygulamaları, Hızlı Kapatma, Storage D3, Hazırda Bekletme (Hibernation), Ayrılmış Depolama (Reserved Storage), Mağaza Uygulama Arşivleme, Sleep Study.
  - **Arayüz & Deneyim / Interface & UX (`17`):** Windows 11 Klasik Sağ Tık Menüsü, Görev Çubuğu Görevi Sonlandır, Fare İvmesi (Raw Input), Dosya Uzantıları & Gizli Dosyalar, Gezgin "Bu Bilgisayar" Açılışı, Kompakt Gezgin Modu, Detaylı Dosya Aktarım Penceresi, Kısayol Metni Soneki, Menü Açılma Gecikmesi, Görsel Efektler, %100 Duvar Kağıdı Kalitesi, Yapışkan Tuşlar, Widget'lar, Snap Düzenleri, Ayrıntılı Açılış/Kapanış Durumu, Kenar Kaydırma (Edge Swipe), Öncelikle Çalıştır (Run with Priority).
  - **Gizlilik & Telemetri / Privacy & Telemetry (`11`):** Windows Telemetri, Copilot, Windows Recall, Bing Web Araması, Reklam Kimliği, İçerik Teslimi / Sessiz Bloatware, Windows Hata Raporlama (WER), Etkinlik Geçmişi, NVIDIA & Office Telemetri, Konum Servisi, Telefon Bağlantısı (Phone Link).
  - **Servisler & Güvenlik / Services & Security (`10`):** SysMain, Windows Search, DiagTrack (Bağlı Kullanıcı Deneyimleri), Yazdırma Biriktiricisi (Spooler), MapsBroker, VBS / Bellek Bütünlüğü, Spectre & Meltdown Korumaları, Fault Tolerant Heap (FTH), Windows Otomatik Güncellemeler, Bluetooth Servisleri.
  - Her ayar için uygulanacak Kayıt Defteri / komut önizlemesi ve değişiklik öncesi otomatik **Evrensel JSON Snapshot** (`%LocalAppData%\EmrTweak\Snapshots`) yedekleme ve geri alma desteği.
- **4 Tek Tık Optimizasyon Profili / 4 One-Click Optimization Profiles:**
  1. **Oyun & Düşük Gecikme Profili / Gaming & Low Latency Profile**
  2. **Ağ & Ping Optimizasyon Profili / Network & Ping Optimization Profile**
  3. **Gizlilik & Telemetri Kalkanı Profili / Privacy & Telemetry Shield Profile**
  4. **Varsayılanlara Dön (Güvenli Sıfırlama) / Reset to Defaults (Safe Revert)**
- **Öncesi vs. Sonrası Performans Karnesi / Before vs. After Performance Report Card:**
  - Boş disk alanı, çalışan işlem sayısı, RAM kullanımı, başlangıç uygulamaları ve en hızlı DNS gecikmesini ölçerek farkları (delta) karşılaştırır; **Markdown** ve **PNG (900x480)** olarak dışa aktarır.
- **Gerçek Paralel DNS Karşılaştırma / Real Parallel DNS Benchmark:**
  - Cloudflare (`1.1.1.1`), Google (`8.8.8.8`), Quad9 (`9.9.9.9`), AdGuard (`94.140.14.14`) ve OpenDNS (`208.67.222.222`) sunucularını paralel ICMP ping ile ölçer, tek tıkla uygular veya DHCP'ye sıfırlar.
- **Başlangıç & Güvenli Bloatware Yöneticisi / Startup & Safe Bloatware Manager:**
  - HKCU/HKLM `Run` ve `StartupApproved` başlangıç girdilerini veri kaybı olmadan açıp kapatır; yalnızca doğrulanmış güvenli ön-yüklü uygulamaları (BingNews, BingWeather, SolitaireCollection, GetHelp, Getstarted, WindowsFeedbackHub, YourPhone, Clipchamp, MixedReality.Portal, ZuneVideo, People, SkypeApp) kaldırır — Store, Settings, Calculator ve Defender'a kesinlikle dokunmaz.
- **Önizlemeli Derin Disk Temizleyici / Previewable Deep Disk Cleaner:**
  - Kullanıcı Temp, Windows Temp, Prefetch, Windows Update İndirme Önbelleği, DirectX / NVIDIA / AMD Shader Önbellekleri, Çökme Dökümleri ve Delivery Optimization önbelleklerini kategori bazlı tarar, kazanılacak alanı önizler ve güvenli biçimde temizler.
- **7 Yerleşik Sistem Aracı ve Onarım / 7 Built-in System Tools & Repair Actions:**
  1. **NIC Low-Latency Driver Defaults** (Aktif fiziksel ağ bağdaştırıcısı için düşük gecikmeli sürücü parametreleri)
  2. **Temp & Prefetch Cleanup** (Geçici dosya ve önbellek temizliği)
  3. **Rebuild Performance Counters & WMI** (Performans sayaçları ve WMI deposu onarımı)
  4. **Fix Windows Installer 2502/2503 SID Permissions** (`C:\Windows\Temp` için SID tabanlı `icacls` izin onarımı)
  5. **NTP Atomic Time Sync** (Windows Zaman servisi ve atomik saat eşitleme)
  6. **DISM & SFC Launch** (`DISM /Online /Cleanup-Image /RestoreHealth` ve `sfc /scannow`)
  7. **Safe Mode Boot Control** (`bcdedit` Güvenli Mod önyükleme anahtarı kontrolü)
- **Profil JSON Dışa/İçe Aktarma & Uygulama İçi Güncelleme Kontrolü / Profile JSON Export/Import & In-App Update Checker:**
  - Mevcut uygulanan tweak setini `.json` profili olarak dışa aktarabilir, paylaşabilir veya içe aktarabilirsiniz; GitHub Releases üzerinden yeni sürüm kontrolü yapabilirsiniz.
- **Canlı TR / EN Dil Seçici / Live TR / EN Language Switcher:**
  - Üst çubuktan anında Türkçe ve İngilizce arasında geçiş (`HKCU\Software\EmrTweak\Settings\Language`).

---

## Kurulum & İndirme / Installation & Downloads

Tüm resmi paketler **GitHub Actions** ile tekrarlanabilir (reproducible) biçimde derlenir, otomatik doğrulamadan geçer ve SHA-256 doğrulama özetleriyle (`SHA256SUMS.txt`) birlikte [GitHub Releases](https://github.com/halilemret/emr-tweak/releases) sayfasında yayınlanır:

- **Kurulum Sihirbazı / Windows Installer:** `EmrTweak-Setup.exe`
  - `%LocalAppData%\Programs\EmrTweak` konumuna kurar, Masaüstü ve Başlat Menüsü kısayolları oluşturur ve Windows Yüklü Uygulamalar (Program Ekle/Kaldır) kaydını ekler.
  - Sessiz kurulum / Silent install: `EmrTweak-Setup.exe --silent` (isteğe bağlı `--dir "C:\Ozel\Klasor"`)
  - Kaldırma / Uninstall: `Uninstall-EmrTweak.exe --uninstall`
- **Taşınabilir Sürüm / Portable Executable:** `EmrTweak-Portable.exe`
  - Kurulum gerektirmeden doğrudan çalıştırılabilir.
- **Bütünlük Doğrulama / Checksum Verification:** `SHA256SUMS.txt`

> **Not / Note:** Sistem düzeyi kayıt defteri (`HKLM`), `netsh`, `powercfg`, `bcdedit` ve servis işlemleri için uygulamayı **Yönetici olarak (Run as Administrator)** çalıştırmanız önerilir.

---

## Kaynaktan Derleme ve Doğrulama / Build from Source & Verification

Gereksinimler / Requirements:
- Windows 10 / 11 (x64)
- .NET Framework 4.8 (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` — Windows ile yerleşik gelir / built into Windows)
- PowerShell 5.1+

```powershell
# Derle (src\EmrTweak.cs + src\Modules\*.cs -> EmrTweak.exe, EmrTweak-Setup.exe ve dist/ paketleri)
# Build binaries & setup installer into dist/
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Otomatik doğrulama paketini çalıştır
# Run automated verification suite
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\Verify-EmrTweak.ps1
```

CI/CD: [`.github/workflows/release.yml`](.github/workflows/release.yml) her `main` push / PR'da `build.ps1` ve `tests/Verify-EmrTweak.ps1` adımlarını `windows-latest` üzerinde çalıştırır; `v*` etiketlerinde (`git tag v2.0.0`) otomatik GitHub Release oluşturur.

---

## Lisans / License

[MIT License](LICENSE) — © 2026 Halil Emre Topaloglu
