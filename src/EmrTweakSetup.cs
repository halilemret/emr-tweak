using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace EmrTweakSetup
{
    public sealed class SetupOptions
    {
        public string InstallDir { get; set; }
        public string DesktopDir { get; set; }
        public string StartMenuDir { get; set; }
        public bool CreateDesktopShortcut { get; set; }
        public bool CreateStartMenuShortcut { get; set; }
        public bool RegisterUninstallEntry { get; set; }
        public bool LaunchAfterInstall { get; set; }
        public bool StopRunningApp { get; set; }
    }

    public sealed class SetupResult
    {
        public bool Success { get; set; }
        public string MessageTr { get; set; }
        public string MessageEn { get; set; }
        public string InstalledExePath { get; set; }
    }

    public static class SetupEngine
    {
        public const string AppVersion = "2.0.0";
        public const string PayloadResourceName = "EmrTweak.exe";
        public const string MainExeName = "EmrTweak.exe";
        public const string UninstallerExeName = "Uninstall-EmrTweak.exe";
        public const string ShortcutFileName = "EMR Tweak.lnk";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EmrTweak";
        public const string SettingsRegPath = @"Software\EmrTweak\Settings";

        public static string GetDefaultInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, @"Programs\EmrTweak");
        }

        public static string LoadPreferredLanguage()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SettingsRegPath, false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("Language");
                        if (val != null)
                        {
                            string s = val.ToString().Trim().ToUpperInvariant();
                            if (s == "EN") return "EN";
                        }
                    }
                }
            }
            catch
            {
            }
            return "TR";
        }

        public static Stream OpenPayloadStream()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            return asm.GetManifestResourceStream(PayloadResourceName);
        }

        public static long GetPayloadSize()
        {
            using (Stream s = OpenPayloadStream())
            {
                if (s == null) return 0;
                return s.Length;
            }
        }

        public static void CreateWindowsShortcut(string shortcutPath, string targetPath, string workingDir, string description)
        {
            string parentDir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("WScript.Shell COM object could not be resolved.");
            }

            object shellObj = Activator.CreateInstance(shellType);
            object shortcutObj = shellType.InvokeMember(
                "CreateShortcut",
                BindingFlags.InvokeMethod,
                null,
                shellObj,
                new object[] { shortcutPath }
            );

            Type shortcutType = shortcutObj.GetType();
            shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcutObj, new object[] { targetPath });
            shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcutObj, new object[] { workingDir });
            shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcutObj, new object[] { targetPath + ",0" });
            shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcutObj, new object[] { description });
            shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcutObj, null);
        }

        private static void StopRunningEmrTweakProcesses()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("EmrTweak");
                for (int i = 0; i < procs.Length; i++)
                {
                    try
                    {
                        procs[i].Kill();
                        procs[i].WaitForExit(3000);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        public static SetupResult Install(SetupOptions options)
        {
            if (options == null || string.IsNullOrEmpty(options.InstallDir))
            {
                return new SetupResult
                {
                    Success = false,
                    MessageTr = "Geçersiz kurulum klasörü belirtildi.",
                    MessageEn = "Invalid installation directory specified."
                };
            }

            try
            {
                string targetDir = Path.GetFullPath(options.InstallDir.Trim());
                if (options.StopRunningApp)
                {
                    StopRunningEmrTweakProcesses();
                }

                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                string targetExe = Path.Combine(targetDir, MainExeName);
                using (Stream payload = OpenPayloadStream())
                {
                    if (payload == null)
                    {
                        return new SetupResult
                        {
                            Success = false,
                            MessageTr = "Kurulum paketi içinde EmrTweak.exe gömülü kaynağı bulunamadı.",
                            MessageEn = "Embedded EmrTweak.exe payload could not be found in installer."
                        };
                    }

                    using (FileStream fs = new FileStream(targetExe, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        payload.CopyTo(fs);
                    }
                }

                string targetUninstaller = Path.Combine(targetDir, UninstallerExeName);
                string currentExe = Assembly.GetExecutingAssembly().Location;
                if (!string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetUninstaller), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(currentExe, targetUninstaller, true);
                }

                if (options.CreateDesktopShortcut && !string.IsNullOrEmpty(options.DesktopDir))
                {
                    string desktopLnk = Path.Combine(options.DesktopDir, ShortcutFileName);
                    CreateWindowsShortcut(
                        desktopLnk,
                        targetExe,
                        targetDir,
                        "EMR Tweak - Windows & Network Optimization Studio"
                    );
                }

                if (options.CreateStartMenuShortcut && !string.IsNullOrEmpty(options.StartMenuDir))
                {
                    string startMenuLnk = Path.Combine(options.StartMenuDir, ShortcutFileName);
                    CreateWindowsShortcut(
                        startMenuLnk,
                        targetExe,
                        targetDir,
                        "EMR Tweak - Windows & Network Optimization Studio"
                    );
                }

                if (options.RegisterUninstallEntry)
                {
                    WriteUninstallRegistry(targetDir, targetExe, targetUninstaller);
                }

                return new SetupResult
                {
                    Success = true,
                    InstalledExePath = targetExe,
                    MessageTr = string.Format("EMR Tweak v{0} başarıyla kuruldu: {1}", AppVersion, targetDir),
                    MessageEn = string.Format("EMR Tweak v{0} installed successfully to: {1}", AppVersion, targetDir)
                };
            }
            catch (Exception ex)
            {
                return new SetupResult
                {
                    Success = false,
                    MessageTr = string.Format("Kurulum başarısız: {0}", ex.Message),
                    MessageEn = string.Format("Installation failed: {0}", ex.Message)
                };
            }
        }

        private static void WriteUninstallRegistry(string installDir, string exePath, string uninstallerPath)
        {
            long bytes = 0;
            if (File.Exists(exePath))
            {
                bytes += new FileInfo(exePath).Length;
            }
            if (File.Exists(uninstallerPath))
            {
                bytes += new FileInfo(uninstallerPath).Length;
            }
            int sizeKb = (int)Math.Max(1, bytes / 1024);

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallRegPath))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Failed to create HKCU uninstall registry key.");
                }
                key.SetValue("DisplayName", "EMR Tweak", RegistryValueKind.String);
                key.SetValue("DisplayVersion", AppVersion, RegistryValueKind.String);
                key.SetValue("Publisher", "Halil Emre Topaloglu", RegistryValueKind.String);
                key.SetValue("InstallLocation", installDir, RegistryValueKind.String);
                key.SetValue("DisplayIcon", exePath, RegistryValueKind.String);
                key.SetValue("UninstallString", string.Format("\"{0}\" --uninstall", uninstallerPath), RegistryValueKind.String);
                key.SetValue("URLInfoAbout", "https://github.com/halilemret/emr-tweak", RegistryValueKind.String);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                key.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
            }
        }

        public static string DetectInstalledDirectory(string fallbackDir)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(UninstallRegPath, false))
                {
                    if (key != null)
                    {
                        object loc = key.GetValue("InstallLocation");
                        if (loc != null && !string.IsNullOrEmpty(loc.ToString()))
                        {
                            return loc.ToString();
                        }
                    }
                }
            }
            catch
            {
            }
            return string.IsNullOrEmpty(fallbackDir) ? GetDefaultInstallDir() : fallbackDir;
        }

        public static SetupResult Uninstall(string customInstallDir, bool stopRunningApp)
        {
            try
            {
                if (stopRunningApp)
                {
                    StopRunningEmrTweakProcesses();
                }

                string targetDir = Path.GetFullPath(DetectInstalledDirectory(customInstallDir));

                string desktopLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), ShortcutFileName);
                if (File.Exists(desktopLnk))
                {
                    File.Delete(desktopLnk);
                }

                string startMenuLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), ShortcutFileName);
                if (File.Exists(startMenuLnk))
                {
                    File.Delete(startMenuLnk);
                }

                string mainExe = Path.Combine(targetDir, MainExeName);
                if (File.Exists(mainExe))
                {
                    File.Delete(mainExe);
                }

                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree(UninstallRegPath, false);
                }
                catch
                {
                }

                string uninstallerPath = Path.Combine(targetDir, UninstallerExeName);
                string currentExe = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                bool selfRunning = string.Equals(currentExe, Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase);

                if (File.Exists(uninstallerPath))
                {
                    if (selfRunning)
                    {
                        ScheduleSelfDelete(uninstallerPath, targetDir);
                    }
                    else
                    {
                        File.Delete(uninstallerPath);
                        TryRemoveEmptyDirectory(targetDir);
                    }
                }
                else
                {
                    TryRemoveEmptyDirectory(targetDir);
                }

                return new SetupResult
                {
                    Success = true,
                    MessageTr = string.Format("EMR Tweak kaldırıldı: {0}", targetDir),
                    MessageEn = string.Format("EMR Tweak uninstalled from: {0}", targetDir)
                };
            }
            catch (Exception ex)
            {
                return new SetupResult
                {
                    Success = false,
                    MessageTr = string.Format("Kaldırma hatası: {0}", ex.Message),
                    MessageEn = string.Format("Uninstall failed: {0}", ex.Message)
                };
            }
        }

        private static void TryRemoveEmptyDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0)
                {
                    Directory.Delete(dir, false);
                }
            }
            catch
            {
            }
        }

        public static string EscapePowerShellSingleQuoted(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            return value.Replace("'", "''");
        }

        public static string BuildSelfDeleteArguments(string exePath, string dirPath)
        {
            string escapedExe = EscapePowerShellSingleQuoted(exePath);
            string escapedDir = EscapePowerShellSingleQuoted(dirPath);
            string script = string.Format(
                "Start-Sleep -Seconds 2; " +
                "$exe = '{0}'; " +
                "$dir = '{1}'; " +
                "if (Test-Path -LiteralPath $exe) {{ Remove-Item -LiteralPath $exe -Force -ErrorAction SilentlyContinue }}; " +
                "if ((Test-Path -LiteralPath $dir) -and ((Get-ChildItem -LiteralPath $dir -Force -ErrorAction SilentlyContinue | Measure-Object).Count -eq 0)) {{ Remove-Item -LiteralPath $dir -Force -ErrorAction SilentlyContinue }}",
                escapedExe,
                escapedDir
            );
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            return "-NoProfile -WindowStyle Hidden -EncodedCommand " + encoded;
        }

        private static void ScheduleSelfDelete(string exePath, string dirPath)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = BuildSelfDeleteArguments(exePath, dirPath);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            catch
            {
            }
        }
    }

    public sealed class SetupWindow : Window
    {
        private string _lang;
        private TextBlock _titleLabel;
        private TextBlock _subtitleLabel;
        private TextBlock _payloadBadge;
        private Button _btnTr;
        private Button _btnEn;
        private TextBlock _pathHeader;
        private TextBox _pathBox;
        private Button _btnDefaultPath;
        private TextBlock _optionsHeader;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkUninstallReg;
        private CheckBox _chkLaunchAfter;
        private Border _statusBanner;
        private TextBlock _statusText;
        private Button _btnInstall;
        private Button _btnUninstall;
        private Button _btnClose;

        private string _lastStatusTr;
        private string _lastStatusEn;
        private bool _lastStatusIsError;

        private static Brush BrushFromHex(string hex)
        {
            BrushConverter bc = new BrushConverter();
            Brush b = (Brush)bc.ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        private static Style BuildButtonStyle(string normalBg, string hoverBg, string pressedBg, string fgHex, string borderHex)
        {
            string xaml = string.Format(
                "<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"Button\">" +
                "<Setter Property=\"Background\" Value=\"{0}\"/>" +
                "<Setter Property=\"Foreground\" Value=\"{3}\"/>" +
                "<Setter Property=\"BorderBrush\" Value=\"{4}\"/>" +
                "<Setter Property=\"BorderThickness\" Value=\"1\"/>" +
                "<Setter Property=\"Padding\" Value=\"14,8\"/>" +
                "<Setter Property=\"FontSize\" Value=\"13\"/>" +
                "<Setter Property=\"FontWeight\" Value=\"SemiBold\"/>" +
                "<Setter Property=\"Cursor\" Value=\"Hand\"/>" +
                "<Setter Property=\"Template\">" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType=\"Button\">" +
                "<Border x:Name=\"Bd\" Background=\"{{TemplateBinding Background}}\" " +
                "BorderBrush=\"{{TemplateBinding BorderBrush}}\" " +
                "BorderThickness=\"{{TemplateBinding BorderThickness}}\" " +
                "CornerRadius=\"6\" Padding=\"{{TemplateBinding Padding}}\">" +
                "<ContentPresenter HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                "<Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{1}\"/>" +
                "</Trigger>" +
                "<Trigger Property=\"IsPressed\" Value=\"True\">" +
                "<Setter TargetName=\"Bd\" Property=\"Background\" Value=\"{2}\"/>" +
                "</Trigger>" +
                "<Trigger Property=\"IsKeyboardFocused\" Value=\"True\">" +
                "<Setter TargetName=\"Bd\" Property=\"BorderBrush\" Value=\"#10B981\"/>" +
                "</Trigger>" +
                "<Trigger Property=\"IsEnabled\" Value=\"False\">" +
                "<Setter Property=\"Opacity\" Value=\"0.55\"/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>",
                normalBg, hoverBg, pressedBg, fgHex, borderHex
            );
            return (Style)XamlReader.Parse(xaml);
        }

        public SetupWindow(string initialLang)
        {
            _lang = (initialLang == "EN") ? "EN" : "TR";
            _lastStatusTr = "Kuruluma hazır. Hedef klasörü seçip Kur düğmesine tıklayın.";
            _lastStatusEn = "Ready to install. Verify the target folder and click Install.";
            _lastStatusIsError = false;

            Width = 620;
            Height = 490;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BrushFromHex("#0D1117");
            Foreground = BrushFromHex("#F0F6FC");
            FontFamily = new FontFamily("Segoe UI");

            BuildVisualTree();
            ApplyLanguageStrings();
        }

        public string CurrentLanguage
        {
            get { return _lang; }
        }

        public string InstallButtonText
        {
            get { return _btnInstall != null && _btnInstall.Content != null ? _btnInstall.Content.ToString() : ""; }
        }

        private void BuildVisualTree()
        {
            Grid root = new Grid();
            root.Margin = new Thickness(20);
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top Header
            DockPanel header = new DockPanel();
            header.LastChildFill = true;
            header.Margin = new Thickness(0, 0, 0, 14);

            StackPanel langPanel = new StackPanel();
            langPanel.Orientation = Orientation.Horizontal;
            langPanel.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(langPanel, Dock.Right);

            _btnTr = new Button();
            _btnTr.Content = "TR";
            _btnTr.MinWidth = 46;
            _btnTr.Margin = new Thickness(0, 0, 6, 0);
            _btnTr.Click += delegate { SetLanguage("TR"); };

            _btnEn = new Button();
            _btnEn.Content = "EN";
            _btnEn.MinWidth = 46;
            _btnEn.Click += delegate { SetLanguage("EN"); };

            langPanel.Children.Add(_btnTr);
            langPanel.Children.Add(_btnEn);
            header.Children.Add(langPanel);

            StackPanel titleStack = new StackPanel();
            _titleLabel = new TextBlock();
            _titleLabel.FontSize = 20;
            _titleLabel.FontWeight = FontWeights.Bold;
            _titleLabel.Foreground = BrushFromHex("#F0F6FC");

            _subtitleLabel = new TextBlock();
            _subtitleLabel.FontSize = 12.5;
            _subtitleLabel.Foreground = BrushFromHex("#9BA3B0");
            _subtitleLabel.Margin = new Thickness(0, 3, 0, 6);

            _payloadBadge = new TextBlock();
            _payloadBadge.FontSize = 11.5;
            _payloadBadge.Foreground = BrushFromHex("#34D399");

            titleStack.Children.Add(_titleLabel);
            titleStack.Children.Add(_subtitleLabel);
            titleStack.Children.Add(_payloadBadge);
            header.Children.Add(titleStack);

            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // Main Card Surface
            Border card = new Border();
            card.Background = BrushFromHex("#161B22");
            card.BorderBrush = BrushFromHex("#30363D");
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(18);

            StackPanel cardBody = new StackPanel();

            _pathHeader = new TextBlock();
            _pathHeader.FontSize = 13;
            _pathHeader.FontWeight = FontWeights.SemiBold;
            _pathHeader.Foreground = BrushFromHex("#F0F6FC");
            _pathHeader.Margin = new Thickness(0, 0, 0, 6);
            cardBody.Children.Add(_pathHeader);

            Grid pathGrid = new Grid();
            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            pathGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            pathGrid.Margin = new Thickness(0, 0, 0, 16);

            _pathBox = new TextBox();
            _pathBox.Text = SetupEngine.GetDefaultInstallDir();
            _pathBox.Background = BrushFromHex("#0D1117");
            _pathBox.Foreground = BrushFromHex("#F0F6FC");
            _pathBox.BorderBrush = BrushFromHex("#30363D");
            _pathBox.BorderThickness = new Thickness(1);
            _pathBox.Padding = new Thickness(10, 7, 10, 7);
            _pathBox.FontSize = 12.5;
            _pathBox.VerticalContentAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_pathBox, 0);

            _btnDefaultPath = new Button();
            _btnDefaultPath.Margin = new Thickness(8, 0, 0, 0);
            _btnDefaultPath.Style = BuildButtonStyle("#2B3442", "#354052", "#232B38", "#F0F6FC", "#30363D");
            _btnDefaultPath.Click += delegate { _pathBox.Text = SetupEngine.GetDefaultInstallDir(); };
            Grid.SetColumn(_btnDefaultPath, 1);

            pathGrid.Children.Add(_pathBox);
            pathGrid.Children.Add(_btnDefaultPath);
            cardBody.Children.Add(pathGrid);

            _optionsHeader = new TextBlock();
            _optionsHeader.FontSize = 13;
            _optionsHeader.FontWeight = FontWeights.SemiBold;
            _optionsHeader.Foreground = BrushFromHex("#F0F6FC");
            _optionsHeader.Margin = new Thickness(0, 0, 0, 8);
            cardBody.Children.Add(_optionsHeader);

            _chkDesktop = BuildCheckBox(true);
            _chkStartMenu = BuildCheckBox(true);
            _chkUninstallReg = BuildCheckBox(true);
            _chkLaunchAfter = BuildCheckBox(true);

            cardBody.Children.Add(_chkDesktop);
            cardBody.Children.Add(_chkStartMenu);
            cardBody.Children.Add(_chkUninstallReg);
            cardBody.Children.Add(_chkLaunchAfter);

            _statusBanner = new Border();
            _statusBanner.Background = BrushFromHex("#0D1117");
            _statusBanner.BorderBrush = BrushFromHex("#30363D");
            _statusBanner.BorderThickness = new Thickness(1);
            _statusBanner.CornerRadius = new CornerRadius(6);
            _statusBanner.Padding = new Thickness(12, 9, 12, 9);
            _statusBanner.Margin = new Thickness(0, 14, 0, 0);

            _statusText = new TextBlock();
            _statusText.FontSize = 12;
            _statusText.TextWrapping = TextWrapping.Wrap;
            _statusBanner.Child = _statusText;
            cardBody.Children.Add(_statusBanner);

            card.Child = cardBody;
            Grid.SetRow(card, 1);
            root.Children.Add(card);

            // Footer Action Bar
            DockPanel footer = new DockPanel();
            footer.Margin = new Thickness(0, 16, 0, 0);
            footer.LastChildFill = false;

            _btnUninstall = new Button();
            _btnUninstall.Style = BuildButtonStyle("#DC2626", "#B91C1C", "#991B1B", "#F0F6FC", "#DC2626");
            _btnUninstall.Click += OnUninstallClicked;
            DockPanel.SetDock(_btnUninstall, Dock.Left);

            _btnClose = new Button();
            _btnClose.Style = BuildButtonStyle("#2B3442", "#354052", "#232B38", "#F0F6FC", "#30363D");
            _btnClose.Margin = new Thickness(8, 0, 0, 0);
            _btnClose.MinWidth = 96;
            _btnClose.Click += delegate { Close(); };
            DockPanel.SetDock(_btnClose, Dock.Right);

            _btnInstall = new Button();
            _btnInstall.Style = BuildButtonStyle("#059669", "#047857", "#065F46", "#F0F6FC", "#059669");
            _btnInstall.MinWidth = 140;
            _btnInstall.Click += OnInstallClicked;
            DockPanel.SetDock(_btnInstall, Dock.Right);

            footer.Children.Add(_btnUninstall);
            footer.Children.Add(_btnClose);
            footer.Children.Add(_btnInstall);

            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;
        }

        private CheckBox BuildCheckBox(bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.IsChecked = isChecked;
            cb.Foreground = BrushFromHex("#F0F6FC");
            cb.FontSize = 12.5;
            cb.Margin = new Thickness(0, 0, 0, 7);
            return cb;
        }

        public void SetLanguage(string lang)
        {
            _lang = (lang == "EN") ? "EN" : "TR";
            ApplyLanguageStrings();
        }

        private void ApplyLanguageStrings()
        {
            bool en = (_lang == "EN");
            long payloadKb = Math.Max(1, SetupEngine.GetPayloadSize() / 1024);

            Title = en
                ? string.Format("EMR Tweak v{0} Setup Wizard", SetupEngine.AppVersion)
                : string.Format("EMR Tweak v{0} Kurulum Sihirbazı", SetupEngine.AppVersion);

            _titleLabel.Text = en
                ? string.Format("EMR Tweak v{0} Setup Wizard", SetupEngine.AppVersion)
                : string.Format("EMR Tweak v{0} Kurulum Sihirbazı", SetupEngine.AppVersion);

            _subtitleLabel.Text = en
                ? "Native Windows & Network Optimization Studio — 63 Tweaks & 7 System Repair Tools"
                : "Yerel Windows & Ağ Optimizasyon Stüdyosu — 63 Tweak ve 7 Sistem Onarım Aracı";

            _payloadBadge.Text = en
                ? string.Format("Embedded Standalone Package: {0:N0} KB", payloadKb)
                : string.Format("Gömülü Tek Paket Boyutu: {0:N0} KB", payloadKb);

            _pathHeader.Text = en ? "Installation Directory" : "Kurulum Klasörü";
            _btnDefaultPath.Content = en ? "Default" : "Varsayılan";
            _optionsHeader.Text = en ? "Installation Options" : "Kurulum Seçenekleri";

            _chkDesktop.Content = en ? "Create Desktop shortcut (EMR Tweak)" : "Masaüstü kısayolu oluştur (EMR Tweak)";
            _chkStartMenu.Content = en ? "Create Start Menu shortcut" : "Başlat Menüsü kısayolu oluştur";
            _chkUninstallReg.Content = en ? "Register in Windows Installed Apps (Uninstall support)" : "Windows Yüklü Uygulamalar kaydı ekle (Program Kaldır desteği)";
            _chkLaunchAfter.Content = en ? "Launch EMR Tweak after installation completes" : "Kurulum tamamlandıktan sonra EMR Tweak'i başlat";

            _btnInstall.Content = en ? "Install" : "Kur";
            _btnUninstall.Content = en ? "Uninstall" : "Kaldır";
            _btnClose.Content = en ? "Close" : "Kapat";

            Style activeLang = BuildButtonStyle("#059669", "#047857", "#065F46", "#F0F6FC", "#059669");
            Style inactiveLang = BuildButtonStyle("#2B3442", "#354052", "#232B38", "#9BA3B0", "#30363D");
            _btnTr.Style = en ? inactiveLang : activeLang;
            _btnEn.Style = en ? activeLang : inactiveLang;

            RefreshStatusBanner();
        }

        private void RefreshStatusBanner()
        {
            _statusText.Text = (_lang == "EN") ? _lastStatusEn : _lastStatusTr;
            _statusText.Foreground = _lastStatusIsError ? BrushFromHex("#F87171") : BrushFromHex("#9BA3B0");
        }

        private void OnInstallClicked(object sender, RoutedEventArgs e)
        {
            SetupOptions opts = new SetupOptions
            {
                InstallDir = _pathBox.Text,
                DesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                StartMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                CreateDesktopShortcut = _chkDesktop.IsChecked == true,
                CreateStartMenuShortcut = _chkStartMenu.IsChecked == true,
                RegisterUninstallEntry = _chkUninstallReg.IsChecked == true,
                LaunchAfterInstall = _chkLaunchAfter.IsChecked == true,
                StopRunningApp = true
            };

            SetupResult res = SetupEngine.Install(opts);
            _lastStatusTr = res.MessageTr;
            _lastStatusEn = res.MessageEn;
            _lastStatusIsError = !res.Success;
            RefreshStatusBanner();

            if (res.Success && opts.LaunchAfterInstall && !string.IsNullOrEmpty(res.InstalledExePath) && File.Exists(res.InstalledExePath))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(res.InstalledExePath);
                    psi.WorkingDirectory = Path.GetDirectoryName(res.InstalledExePath);
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                }
                catch (Exception ex)
                {
                    _lastStatusTr += " (Başlatma uyarısı: " + ex.Message + ")";
                    _lastStatusEn += " (Launch warning: " + ex.Message + ")";
                    RefreshStatusBanner();
                }
            }
        }

        private void OnUninstallClicked(object sender, RoutedEventArgs e)
        {
            SetupResult res = SetupEngine.Uninstall(_pathBox.Text, true);
            _lastStatusTr = res.MessageTr;
            _lastStatusEn = res.MessageEn;
            _lastStatusIsError = !res.Success;
            RefreshStatusBanner();
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i].Trim().ToLowerInvariant();
                    if (arg == "--self-test")
                    {
                        return RunSelfTest();
                    }
                    if (arg == "--uninstall")
                    {
                        SetupResult uRes = SetupEngine.Uninstall(null, true);
                        Console.WriteLine(uRes.MessageEn);
                        return uRes.Success ? 0 : 1;
                    }
                    if (arg == "--silent")
                    {
                        string dir = SetupEngine.GetDefaultInstallDir();
                        for (int j = 0; j + 1 < args.Length; j++)
                        {
                            if (args[j].Trim().ToLowerInvariant() == "--dir")
                            {
                                dir = args[j + 1];
                            }
                        }
                        SetupOptions opts = new SetupOptions
                        {
                            InstallDir = dir,
                            DesktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                            StartMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                            CreateDesktopShortcut = true,
                            CreateStartMenuShortcut = true,
                            RegisterUninstallEntry = true,
                            LaunchAfterInstall = false,
                            StopRunningApp = true
                        };
                        SetupResult iRes = SetupEngine.Install(opts);
                        Console.WriteLine(iRes.MessageEn);
                        return iRes.Success ? 0 : 1;
                    }
                }
            }

            string lang = SetupEngine.LoadPreferredLanguage();
            Application app = new Application();
            SetupWindow win = new SetupWindow(lang);
            app.Run(win);
            return 0;
        }

        private static int RunSelfTest()
        {
            long payloadBytes = SetupEngine.GetPayloadSize();
            if (payloadBytes < 150000)
            {
                Console.WriteLine(string.Format("SELF_TEST_FAIL: Embedded payload too small ({0} bytes)", payloadBytes));
                return 1;
            }
            Console.WriteLine(string.Format("SETUP_PAYLOAD_OK (Bytes={0})", payloadBytes));

            string tempDir = Path.Combine(Path.GetTempPath(), "EmrTweakSetupTest_" + Guid.NewGuid().ToString("N"));
            try
            {
                SetupOptions dryRun = new SetupOptions
                {
                    InstallDir = tempDir,
                    DesktopDir = tempDir,
                    StartMenuDir = null,
                    CreateDesktopShortcut = true,
                    CreateStartMenuShortcut = false,
                    RegisterUninstallEntry = false,
                    LaunchAfterInstall = false,
                    StopRunningApp = false
                };

                SetupResult installRes = SetupEngine.Install(dryRun);
                if (!installRes.Success)
                {
                    Console.WriteLine("SELF_TEST_FAIL: " + installRes.MessageEn);
                    return 1;
                }

                string mainExe = Path.Combine(tempDir, SetupEngine.MainExeName);
                string uninstallerExe = Path.Combine(tempDir, SetupEngine.UninstallerExeName);
                string shortcutLnk = Path.Combine(tempDir, SetupEngine.ShortcutFileName);

                if (!File.Exists(mainExe) || !File.Exists(uninstallerExe) || !File.Exists(shortcutLnk))
                {
                    Console.WriteLine("SELF_TEST_FAIL: Dry-run output files missing.");
                    return 1;
                }
                Console.WriteLine("SETUP_INSTALL_TEST_OK");
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }

            bool uiOk = false;
            string uiError = "";
            Thread staThread = new Thread(new ThreadStart(delegate
            {
                try
                {
                    SetupWindow w = new SetupWindow("TR");
                    string trBtn = w.InstallButtonText;
                    w.SetLanguage("EN");
                    string enBtn = w.InstallButtonText;
                    w.SetLanguage("TR");
                    string trBack = w.InstallButtonText;

                    if (trBtn == "Kur" && enBtn == "Install" && trBack == "Kur")
                    {
                        uiOk = true;
                    }
                    else
                    {
                        uiError = string.Format("Unexpected button labels: {0} / {1} / {2}", trBtn, enBtn, trBack);
                    }
                    w.Close();
                }
                catch (Exception ex)
                {
                    uiError = ex.Message;
                }
            }));
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (!uiOk)
            {
                Console.WriteLine("SELF_TEST_FAIL: UI test failed: " + uiError);
                return 1;
            }
            Console.WriteLine("SETUP_UI_OK (LangSwitch=True)");

            string trickyDir = @"C:\Temp\Emr & Tweak's %TEMP% ^Test";
            string trickyExe = trickyDir + @"\Uninstall-EmrTweak.exe";
            string selfDeleteArgs = SetupEngine.BuildSelfDeleteArguments(trickyExe, trickyDir);
            const string expectedPrefix = "-NoProfile -WindowStyle Hidden -EncodedCommand ";
            if (string.IsNullOrEmpty(selfDeleteArgs) || !selfDeleteArgs.StartsWith(expectedPrefix, StringComparison.Ordinal))
            {
                Console.WriteLine("SELF_TEST_FAIL: Self-delete command missing EncodedCommand prefix.");
                return 1;
            }
            if (selfDeleteArgs.IndexOf('&') >= 0 || selfDeleteArgs.IndexOf('%') >= 0 || selfDeleteArgs.IndexOf('^') >= 0)
            {
                Console.WriteLine("SELF_TEST_FAIL: Self-delete arguments contain raw shell metacharacters.");
                return 1;
            }
            string b64Payload = selfDeleteArgs.Substring(expectedPrefix.Length);
            string decodedScript = Encoding.Unicode.GetString(Convert.FromBase64String(b64Payload));
            if (decodedScript.IndexOf("-LiteralPath", StringComparison.Ordinal) < 0 ||
                decodedScript.IndexOf("Emr & Tweak''s %TEMP% ^Test", StringComparison.Ordinal) < 0)
            {
                Console.WriteLine("SELF_TEST_FAIL: Decoded self-delete script did not escape paths safely.");
                return 1;
            }
            Console.WriteLine("SETUP_ESCAPING_OK");

            Console.WriteLine("SETUP_SELF_TEST_RESULT=PASS");
            return 0;
        }
    }
}
