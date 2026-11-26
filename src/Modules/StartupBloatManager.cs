using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;

namespace EmrTweak.Modules
{
    public sealed class StartupItem
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string Location { get; set; }
        public bool IsEnabled { get; set; }
        public bool IsMachineScope { get; set; }

        public StartupItem()
        {
            Name = string.Empty;
            Command = string.Empty;
            Location = string.Empty;
            IsEnabled = true;
            IsMachineScope = false;
        }
    }

    public sealed class BloatAppItem
    {
        public string Name { get; set; }
        public string PackagePattern { get; set; }
        public string DisplayNameTr { get; set; }
        public string DisplayNameEn { get; set; }
        public bool IsInstalled { get; set; }

        public BloatAppItem()
        {
            Name = string.Empty;
            PackagePattern = string.Empty;
            DisplayNameTr = string.Empty;
            DisplayNameEn = string.Empty;
            IsInstalled = false;
        }
    }

    public static class StartupBloatManager
    {
        private const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string DisabledBackupSubKey = @"Software\EmrTweak\EmrTweakDisabledRun";

        private sealed class CuratedBloatDef
        {
            public string Name;
            public string PackagePattern;
            public string DisplayNameTr;
            public string DisplayNameEn;

            public CuratedBloatDef(string name, string packagePattern, string displayNameTr, string displayNameEn)
            {
                Name = name;
                PackagePattern = packagePattern;
                DisplayNameTr = displayNameTr;
                DisplayNameEn = displayNameEn;
            }
        }

        // Safe curated allowlist only. Never includes Store, Settings, Calculator, or Defender.
        private static readonly CuratedBloatDef[] CuratedBloatApps = new CuratedBloatDef[]
        {
            new CuratedBloatDef("BingNews", "Microsoft.BingNews", "Microsoft Haberler (Bing News)", "Microsoft News (Bing News)"),
            new CuratedBloatDef("BingWeather", "Microsoft.BingWeather", "Hava Durumu (Bing Weather)", "Weather (Bing Weather)"),
            new CuratedBloatDef("SolitaireCollection", "Microsoft.MicrosoftSolitaireCollection", "Microsoft Solitaire Collection", "Microsoft Solitaire Collection"),
            new CuratedBloatDef("GetHelp", "Microsoft.GetHelp", "Yardım Al (Get Help)", "Get Help"),
            new CuratedBloatDef("Getstarted", "Microsoft.Getstarted", "İpuçları (Get Started)", "Tips (Get Started)"),
            new CuratedBloatDef("WindowsFeedbackHub", "Microsoft.WindowsFeedbackHub", "Geri Bildirim Merkezi", "Feedback Hub"),
            new CuratedBloatDef("YourPhone", "Microsoft.YourPhone", "Telefon Bağlantısı (Your Phone)", "Phone Link (Your Phone)"),
            new CuratedBloatDef("Clipchamp", "Clipchamp.Clipchamp", "Microsoft Clipchamp", "Microsoft Clipchamp"),
            new CuratedBloatDef("MixedReality.Portal", "Microsoft.MixedReality.Portal", "Karma Gerçeklik Portalı", "Mixed Reality Portal"),
            new CuratedBloatDef("ZuneVideo", "Microsoft.ZuneVideo", "Filmler ve TV (Zune Video)", "Movies & TV (Zune Video)"),
            new CuratedBloatDef("People", "Microsoft.People", "Kişiler (People)", "People"),
            new CuratedBloatDef("SkypeApp", "Microsoft.SkypeApp", "Skype", "Skype")
        };

        public static List<StartupItem> ScanStartupItems()
        {
            List<StartupItem> items = new List<StartupItem>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ScanHiveStartupItems(Registry.CurrentUser, false, "HKCU\\Run", items, seen);
            ScanHiveStartupItems(Registry.LocalMachine, true, "HKLM\\Run", items, seen);

            items.Sort(delegate(StartupItem a, StartupItem b)
            {
                int cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0)
                {
                    return cmp;
                }
                return a.IsMachineScope.CompareTo(b.IsMachineScope);
            });

            return items;
        }

        private static void ScanHiveStartupItems(
            RegistryKey root,
            bool isMachineScope,
            string locationLabel,
            List<StartupItem> items,
            HashSet<string> seen)
        {
            Dictionary<string, bool> approvedStatus = ReadStartupApprovedMap(root);

            try
            {
                using (RegistryKey runKey = root.OpenSubKey(RunSubKey, false))
                {
                    if (runKey != null)
                    {
                        string[] names = runKey.GetValueNames();
                        for (int i = 0; i < names.Length; i++)
                        {
                            string valueName = names[i];
                            if (string.IsNullOrEmpty(valueName))
                            {
                                continue;
                            }

                            object val = runKey.GetValue(valueName);
                            string cmd = val != null ? val.ToString() : string.Empty;
                            string dedupKey = (isMachineScope ? "M:" : "U:") + valueName;
                            if (!seen.Add(dedupKey))
                            {
                                continue;
                            }

                            bool isEnabled = true;
                            bool approvedVal;
                            if (approvedStatus.TryGetValue(valueName, out approvedVal))
                            {
                                isEnabled = approvedVal;
                            }

                            StartupItem item = new StartupItem();
                            item.Name = valueName;
                            item.Command = cmd;
                            item.Location = locationLabel;
                            item.IsEnabled = isEnabled;
                            item.IsMachineScope = isMachineScope;
                            items.Add(item);
                        }
                    }
                }
            }
            catch
            {
            }

            // Also include items moved to our backup disabled key so the command is never lost.
            try
            {
                using (RegistryKey backupKey = root.OpenSubKey(DisabledBackupSubKey, false))
                {
                    if (backupKey != null)
                    {
                        string[] names = backupKey.GetValueNames();
                        for (int i = 0; i < names.Length; i++)
                        {
                            string valueName = names[i];
                            if (string.IsNullOrEmpty(valueName))
                            {
                                continue;
                            }

                            string dedupKey = (isMachineScope ? "M:" : "U:") + valueName;
                            if (!seen.Add(dedupKey))
                            {
                                continue;
                            }

                            object val = backupKey.GetValue(valueName);
                            string cmd = val != null ? val.ToString() : string.Empty;

                            StartupItem item = new StartupItem();
                            item.Name = valueName;
                            item.Command = cmd;
                            item.Location = locationLabel;
                            item.IsEnabled = false;
                            item.IsMachineScope = isMachineScope;
                            items.Add(item);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static Dictionary<string, bool> ReadStartupApprovedMap(RegistryKey root)
        {
            Dictionary<string, bool> map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (RegistryKey approvedKey = root.OpenSubKey(ApprovedRunSubKey, false))
                {
                    if (approvedKey == null)
                    {
                        return map;
                    }

                    string[] names = approvedKey.GetValueNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        string name = names[i];
                        byte[] raw = approvedKey.GetValue(name) as byte[];
                        if (raw != null && raw.Length >= 1)
                        {
                            // Windows StartupApproved convention: even first byte (0x02, 0x06) = enabled, odd (0x03, 0x07) = disabled
                            bool enabled = (raw[0] & 1) == 0;
                            map[name] = enabled;
                        }
                    }
                }
            }
            catch
            {
            }

            return map;
        }

        public static bool SetStartupItemEnabled(StartupItem item, bool enable, out string error)
        {
            error = string.Empty;
            if (item == null || string.IsNullOrEmpty(item.Name))
            {
                error = "Invalid startup item.";
                return false;
            }

            RegistryKey root = item.IsMachineScope ? Registry.LocalMachine : Registry.CurrentUser;

            try
            {
                // Ensure item exists in Run if we are enabling a previously backed-up entry
                if (enable)
                {
                    using (RegistryKey backupKey = root.OpenSubKey(DisabledBackupSubKey, true))
                    {
                        if (backupKey != null)
                        {
                            object savedCmd = backupKey.GetValue(item.Name);
                            if (savedCmd != null)
                            {
                                using (RegistryKey runKey = root.CreateSubKey(RunSubKey))
                                {
                                    if (runKey != null)
                                    {
                                        runKey.SetValue(item.Name, savedCmd.ToString(), RegistryValueKind.String);
                                    }
                                }
                                backupKey.DeleteValue(item.Name, false);
                            }
                        }
                    }
                }

                // Prefer native StartupApproved\Run toggle so the original Run command stays intact
                bool approvedUpdated = false;
                try
                {
                    using (RegistryKey approvedKey = root.CreateSubKey(ApprovedRunSubKey))
                    {
                        if (approvedKey != null)
                        {
                            byte[] statusBytes = new byte[12];
                            statusBytes[0] = enable ? (byte)0x02 : (byte)0x03;
                            approvedKey.SetValue(item.Name, statusBytes, RegistryValueKind.Binary);
                            approvedUpdated = true;
                        }
                    }
                }
                catch
                {
                    approvedUpdated = false;
                }

                if (!approvedUpdated)
                {
                    // Fallback: move cleanly between Run and EmrTweakDisabledRun without losing command
                    if (enable)
                    {
                        using (RegistryKey runKey = root.CreateSubKey(RunSubKey))
                        {
                            if (runKey != null && !string.IsNullOrEmpty(item.Command))
                            {
                                runKey.SetValue(item.Name, item.Command, RegistryValueKind.String);
                            }
                        }
                    }
                    else
                    {
                        string commandToSave = item.Command;
                        using (RegistryKey runKey = root.OpenSubKey(RunSubKey, true))
                        {
                            if (runKey != null)
                            {
                                object existing = runKey.GetValue(item.Name);
                                if (existing != null)
                                {
                                    commandToSave = existing.ToString();
                                }
                                runKey.DeleteValue(item.Name, false);
                            }
                        }

                        using (RegistryKey backupKey = root.CreateSubKey(DisabledBackupSubKey))
                        {
                            if (backupKey != null)
                            {
                                backupKey.SetValue(item.Name, commandToSave != null ? commandToSave : string.Empty, RegistryValueKind.String);
                            }
                        }
                    }
                }

                item.IsEnabled = enable;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static List<BloatAppItem> ScanBloatApps()
        {
            HashSet<string> installedPackages = GetInstalledAppxPackageNames();
            List<BloatAppItem> list = new List<BloatAppItem>();

            for (int i = 0; i < CuratedBloatApps.Length; i++)
            {
                CuratedBloatDef def = CuratedBloatApps[i];
                bool isInstalled = false;

                foreach (string pkg in installedPackages)
                {
                    if (pkg.IndexOf(def.PackagePattern, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        pkg.IndexOf(def.Name, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isInstalled = true;
                        break;
                    }
                }

                BloatAppItem item = new BloatAppItem();
                item.Name = def.Name;
                item.PackagePattern = def.PackagePattern;
                item.DisplayNameTr = def.DisplayNameTr;
                item.DisplayNameEn = def.DisplayNameEn;
                item.IsInstalled = isInstalled;
                list.Add(item);
            }

            return list;
        }

        public static bool RemoveBloatApp(string packagePattern, out string error)
        {
            error = string.Empty;
            if (string.IsNullOrEmpty(packagePattern))
            {
                error = "Package pattern cannot be empty.";
                return false;
            }

            // Strict allowlist validation to prevent command injection and protect critical apps
            string canonicalPattern = null;
            for (int i = 0; i < CuratedBloatApps.Length; i++)
            {
                if (string.Equals(CuratedBloatApps[i].PackagePattern, packagePattern, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(CuratedBloatApps[i].Name, packagePattern, StringComparison.OrdinalIgnoreCase))
                {
                    canonicalPattern = CuratedBloatApps[i].PackagePattern;
                    break;
                }
            }

            if (canonicalPattern == null)
            {
                error = "Package is not in the safe curated allowlist.";
                return false;
            }

            string script = string.Format(
                "$ErrorActionPreference = 'Stop'; " +
                "Get-AppxPackage -Name '*{0}*' | Remove-AppxPackage -ErrorAction Stop; " +
                "try {{ Get-AppxProvisionedPackage -Online | Where-Object {{ $_.DisplayName -like '*{0}*' }} | Remove-AppxProvisionedPackage -Online -ErrorAction SilentlyContinue | Out-Null }} catch {{ }}",
                canonicalPattern);

            string stdOut;
            string stdErr;
            int exitCode = RunPowerShellEncoded(script, 30000, out stdOut, out stdErr);
            if (exitCode == 0)
            {
                return true;
            }

            error = !string.IsNullOrEmpty(stdErr) ? stdErr.Trim() : string.Format("PowerShell exited with code {0}.", exitCode);
            return false;
        }

        private static HashSet<string> GetInstalledAppxPackageNames()
        {
            HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string stdOut;
            string stdErr;
            int exitCode = RunPowerShellEncoded("Get-AppxPackage | Select-Object -ExpandProperty Name", 15000, out stdOut, out stdErr);
            if (exitCode != 0 || string.IsNullOrEmpty(stdOut))
            {
                return names;
            }

            string[] lines = stdOut.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.Length > 0)
                {
                    names.Add(trimmed);
                }
            }

            return names;
        }

        private static int RunPowerShellEncoded(string script, int timeoutMs, out string stdOut, out string stdErr)
        {
            stdOut = string.Empty;
            stdErr = string.Empty;

            try
            {
                byte[] bytes = Encoding.Unicode.GetBytes(script);
                string encoded = Convert.ToBase64String(bytes);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        stdErr = "Failed to start PowerShell process.";
                        return -1;
                    }

                    StringBuilder outBuilder = new StringBuilder();
                    StringBuilder errBuilder = new StringBuilder();

                    proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            outBuilder.AppendLine(e.Data);
                        }
                    };
                    proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            errBuilder.AppendLine(e.Data);
                        }
                    };

                    proc.BeginOutputReadLine();
                    proc.BeginErrorReadLine();

                    if (!proc.WaitForExit(timeoutMs))
                    {
                        try
                        {
                            proc.Kill();
                        }
                        catch
                        {
                        }
                        stdErr = "PowerShell command timed out.";
                        return -2;
                    }

                    proc.WaitForExit();
                    stdOut = outBuilder.ToString();
                    stdErr = errBuilder.ToString();
                    return proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                stdErr = ex.Message;
                return -1;
            }
        }
    }
}
