# EMR Tweak — Windows & Network Optimization Studio

**EMR Tweak**, Windows 10 / 11 sistemlerini ve ağ altyapısını güvenli, geri alınabilir (snapshot + Sistem Geri Yükleme noktası) ve şeffaf biçimde optimize etmek için geliştirilmiş, harici betiklere ihtiyaç duymayan yerel bir .NET 4.8 WPF masaüstü uygulamasıdır.  
**EMR Tweak** is a standalone native .NET 4.8 WPF desktop utility designed to safely optimize Windows 10 / 11 system settings and network stacks with full snapshot rollback and live **Turkish (`TR`) / English (`EN`)** language switching.

---

## Özellikler / Features

- **63 Yerel Windows & Ağ Ayarı / 63 Native Tweaks across 5 Categories:**
  - **Ağ & Gecikme / Network & Latency (`11`):** Nagle / TCPAckFrequency, NetworkThrottlingIndex, TcpNoDelay, ECN, RSC, DNS Cache TTL, NIC power saving controls, SMB/NetBIOS hardening, etc.
  - **Sistem & Performans / Performance (`14`):** GameDVR, HAGS, MMCSS, Power Plan optimization, NTFS 8.3 & LastAccess, Hibernation/Fast Startup options, Background apps, SysMain, Storage Sense, etc.
  - **Arayüz & Deneyim / Interface & UX (`17`):** Classic Context Menu (Win11), Taskbar alignment/Search/Widgets/Chat, File Extensions, Hidden Files, Verbose Boot/Shutdown Status, Snap Assist controls, Dark Mode, etc.
  - **Gizlilik & Telemetri / Privacy & Telemetry (`11`):** DiagTrack, Advertising ID, Tailored Experiences, Activity History, Cortana/Web Search, Copilot/Recall controls, Location/Feedback frequency, etc.
  - **Servis Yönetimi / Services (`10`):** Spooler, Fax, RemoteRegistry, Xbox services, Bluetooth services, Connected User Experiences, MapsBroker, etc.
- **4 Tek Tık Optimizasyon Profili / 4 One-Click Optimization Profiles:**
  - **Rekabetçi Oyuncu / Competitive Gamer**
  - **Düşük Gecikme Ağ / Low Latency Network**
  - **Dengeli Optimizasyon / Balanced Optimization**
  - **Güvenli Gizlilik / Safe Privacy**
- **7 Yerleşik Sistem Aracı ve Onarım / 7 Built-in System Tools & Repair Actions:**
  1. **NIC Low-Latency Driver Defaults** (Aktif fiziksel ağ bağdaştırıcısı için düşük gecikmeli sürücü parametreleri / Low-latency driver defaults for active physical NIC)
  2. **Temp & Prefetch Cleanup** (Geçici dosya ve önbellek temizliği)
  3. **Rebuild Performance Counters & WMI** (Performans sayaçları ve WMI deposu onarımı)
  4. **Fix Windows Installer 2502/2503 SID Permissions** (`C:\Windows\Temp` için SID tabanlı `icacls` izin onarımı)
  5. **NTP Atomic Time Sync** (Windows Zaman servisi ve atomik saat eşitleme)
  6. **DISM & SFC Launch** (`DISM /Online /Cleanup-Image /RestoreHealth` ve `sfc /scannow`)
  7. **Safe Mode Boot Control** (`bcdedit` Güvenli Mod önyükleme anahtarı kontrolü)
- **DNS Karşılaştırma ve Tek Tık Değiştirici / DNS Benchmark & One-Click Switcher:**
  - Cloudflare (`1.1.1.1`), Google (`8.8.8.8`), Quad9 (`9.9.9.9`), AdGuard (`94.140.14.14`), OpenDNS (`208.67.222.222`) gecikme testi ve DHCP sıfırlama.
- **Geri Alınabilir Snapshot & Yedekleme / Reversible Backup & Restore:**
  - Değişiklik öncesi otomatik JSON snapshot (`%LocalAppData%\EmrTweak\Snapshots`) ve Sistem Geri Yükleme noktası oluşturma desteği.
- **Canlı TR / EN Dil Seçici / Live TR / EN Language Switcher:**
  - Üst çubuktan anında Türkçe ve İngilizce arasında geçiş (`HKCU\Software\EmrTweak\Settings\Language`).

---

## Kurulum / Installation

En güncel sürümü [GitHub Releases](https://github.com/halilemret/emr-tweak/releases) sayfasından indirebilirsiniz:

- **Kurulum Sihirbazı / Windows Installer:** `EmrTweak-Setup.exe`
  - `%LocalAppData%\Programs\EmrTweak` konumuna kurar, Masaüstü ve Başlat Menüsü kısayolları oluşturur ve Windows Yüklü Uygulamalar (Program Ekle/Kaldır) kaydını ekler.
  - Sessiz kurulum / Silent install: `EmrTweak-Setup.exe --silent`
  - Kaldırma / Uninstall: `Uninstall-EmrTweak.exe --uninstall`
- **Taşınabilir Sürüm / Portable Executable:** `EmrTweak-Portable.exe`
  - Kurulum gerektirmeden doğrudan çalıştırılabilir.

> **Not / Note:** Sistem düzeyi kayıt defteri (`HKLM`), `netsh`, `powercfg`, `bcdedit` ve servis işlemleri için uygulamayı **Yönetici olarak (Run as Administrator)** çalıştırmanız önerilir.

---

## Kaynaktan Derleme ve Doğrulama / Build from Source & Verification

Gereksinimler / Requirements:
- Windows 10 / 11 (x64)
- .NET Framework 4.8 (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` — Windows ile yerleşik gelir / built into Windows)
- PowerShell 5.1+

```powershell
# Derle (EmrTweak.exe, EmrTweak-Setup.exe ve dist/ paketlerini oluşturur)
# Build binaries & setup installer into dist/
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# Otomatik doğrulama paketini çalıştır
# Run automated verification suite
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\Verify-EmrTweak.ps1
```

---

## Lisans / License

[MIT License](LICENSE) — © 2026 Halil Emre Topaloglu
