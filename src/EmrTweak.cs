using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;
using EmrTweak.Modules;

namespace EmrTweak
{
    public enum UiLanguage
    {
        TR,
        EN
    }

    public enum TweakCategory
    {
        Network,
        Performance,
        Interface,
        Privacy,
        Services
    }

    public enum RiskLevel
    {
        Safe,
        Moderate,
        Advanced
    }

    public enum TweakState
    {
        Applied,
        Default,
        Partial,
        Unknown
    }

    public sealed class ActionResult
    {
        public bool Success { get; set; }
        public string MessageTr { get; set; }
        public string MessageEn { get; set; }

        public ActionResult(bool success, string messageTr, string messageEn)
        {
            Success = success;
            MessageTr = messageTr;
            MessageEn = messageEn;
        }

        public string GetMessage(UiLanguage lang)
        {
            return lang == UiLanguage.EN ? MessageEn : MessageTr;
        }
    }

    public sealed class TweakDefinition
    {
        public string Id { get; set; }
        public string NameTr { get; set; }
        public string NameEn { get; set; }
        public TweakCategory Category { get; set; }
        public RiskLevel Risk { get; set; }
        public string DescriptionTr { get; set; }
        public string DescriptionEn { get; set; }
        public string TechnicalDetails { get; set; }
        public bool RequiresReboot { get; set; }
        public bool RequiresAdmin { get; set; }
        public Func<SystemContext, TweakState> CheckState { get; set; }
        public Func<SystemContext, ActionResult> Apply { get; set; }
        public Func<SystemContext, ActionResult> Revert { get; set; }

        public TweakDefinition()
        {
            Id = string.Empty;
            NameTr = string.Empty;
            NameEn = string.Empty;
            DescriptionTr = string.Empty;
            DescriptionEn = string.Empty;
            TechnicalDetails = string.Empty;
            RequiresReboot = false;
            RequiresAdmin = true;
        }

        public string GetName(UiLanguage lang)
        {
            return lang == UiLanguage.EN ? NameEn : NameTr;
        }

        public string GetDescription(UiLanguage lang)
        {
            return lang == UiLanguage.EN ? DescriptionEn : DescriptionTr;
        }
    }

    public sealed class SystemContext
    {
        public string OsCaption { get; set; }
        public string OsVersion { get; set; }
        public string CpuName { get; set; }
        public double TotalRamGb { get; set; }
        public bool IsAdmin { get; set; }
        public string ActiveAdapterName { get; set; }
        public string ActiveAdapterDescription { get; set; }
        public string ActiveAdapterGuid { get; set; }
        public string ActiveAdapterClassSubKey { get; set; }
        public string LocalIp { get; set; }
        public string CurrentDns { get; set; }
        public string ActivePowerPlan { get; set; }
        public string ActivePowerPlanGuid { get; set; }
        public string NetshTcpGlobalRaw { get; set; }
        public bool? TcpRssEnabled { get; set; }
        public string TcpAutoTuningLevel { get; set; }
        public string TcpEcnCapability { get; set; }
        public bool IsSafeBootEnabled { get; set; }

        public SystemContext()
        {
            OsCaption = "Windows";
            OsVersion = Environment.OSVersion.VersionString;
            CpuName = "-";
            ActiveAdapterName = "-";
            ActiveAdapterDescription = string.Empty;
            ActiveAdapterGuid = string.Empty;
            ActiveAdapterClassSubKey = string.Empty;
            LocalIp = "-";
            CurrentDns = "-";
            ActivePowerPlan = "-";
            ActivePowerPlanGuid = string.Empty;
            NetshTcpGlobalRaw = string.Empty;
            TcpRssEnabled = null;
            TcpAutoTuningLevel = string.Empty;
            TcpEcnCapability = string.Empty;
            IsSafeBootEnabled = false;
        }
    }

    public sealed class RegistrySnapshotEntry
    {
        public string TweakId { get; set; }
        public string Hive { get; set; }
        public string SubKey { get; set; }
        public string ValueName { get; set; }
        public bool Existed { get; set; }
        public string Kind { get; set; }
        public string Value { get; set; }

        public RegistrySnapshotEntry()
        {
            TweakId = string.Empty;
            Hive = string.Empty;
            SubKey = string.Empty;
            ValueName = string.Empty;
            Existed = false;
            Kind = "String";
            Value = string.Empty;
        }

        public string CompositeKey()
        {
            return (TweakId + "|" + Hive + "|" + SubKey + "|" + ValueName).ToLowerInvariant();
        }
    }

    public static class SnapshotManager
    {
        private static readonly object SyncLock = new object();
        private static string _activeTweakId = null;
        private static List<RegistrySnapshotEntry> _currentSessionEntries = null;
        private static Dictionary<string, RegistrySnapshotEntry> _baselineReg = null;
        private static Dictionary<string, string> _baselineStates = null;

        public static string SnapshotsDirectory
        {
            get
            {
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(localAppData, "EmrTweak"), "Snapshots");
            }
        }

        public static string BaselinePath
        {
            get { return Path.Combine(SnapshotsDirectory, "baseline.json"); }
        }

        public sealed class SnapshotScope : IDisposable
        {
            private readonly string _previousTweakId;
            private readonly List<RegistrySnapshotEntry> _previousEntries;
            private readonly string _tweakId;
            private bool _disposed;

            public SnapshotScope(string tweakId)
            {
                _tweakId = tweakId;
                lock (SyncLock)
                {
                    _previousTweakId = _activeTweakId;
                    _previousEntries = _currentSessionEntries;
                    _activeTweakId = tweakId;
                    _currentSessionEntries = new List<RegistrySnapshotEntry>();
                }
            }

            public string LastSavedSnapshotPath { get; private set; }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                List<RegistrySnapshotEntry> captured = null;
                lock (SyncLock)
                {
                    captured = _currentSessionEntries;
                    _activeTweakId = _previousTweakId;
                    _currentSessionEntries = _previousEntries;
                }
                if (captured != null && captured.Count > 0)
                {
                    LastSavedSnapshotPath = WriteTimestampedSnapshot(_tweakId, captured);
                }
            }
        }

        public static SnapshotScope BeginTweakScope(string tweakId)
        {
            EnsureBaselineLoaded();
            return new SnapshotScope(tweakId);
        }

        public static bool IsCapturing
        {
            get
            {
                lock (SyncLock)
                {
                    return !string.IsNullOrEmpty(_activeTweakId);
                }
            }
        }

        public static string HiveToString(RegistryHive hive)
        {
            return hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
        }

        public static RegistryHive StringToHive(string hive)
        {
            if (string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase))
            {
                return RegistryHive.LocalMachine;
            }
            return RegistryHive.CurrentUser;
        }

        public static void RecordRegistryBeforeChange(RegistryHive hive, string subKey, string valueName)
        {
            string tweakId;
            lock (SyncLock)
            {
                tweakId = _activeTweakId;
            }
            if (string.IsNullOrEmpty(tweakId))
            {
                return;
            }
            if (!string.IsNullOrEmpty(subKey) && subKey.IndexOf(@"Software\EmrTweak\Backups", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }

            EnsureBaselineLoaded();

            RegistryValueKind kind;
            bool existed;
            string serialized = SystemEngine.ReadRegSerialized(hive, subKey, valueName, out existed, out kind);

            RegistrySnapshotEntry entry = new RegistrySnapshotEntry
            {
                TweakId = tweakId,
                Hive = HiveToString(hive),
                SubKey = subKey == null ? string.Empty : subKey,
                ValueName = valueName == null ? string.Empty : valueName,
                Existed = existed,
                Kind = kind.ToString(),
                Value = serialized == null ? string.Empty : serialized
            };

            string ckey = entry.CompositeKey();
            bool baselineChanged = false;
            lock (SyncLock)
            {
                if (_currentSessionEntries != null)
                {
                    bool alreadyInSession = false;
                    for (int i = 0; i < _currentSessionEntries.Count; i++)
                    {
                        if (_currentSessionEntries[i].CompositeKey() == ckey)
                        {
                            alreadyInSession = true;
                            break;
                        }
                    }
                    if (!alreadyInSession)
                    {
                        _currentSessionEntries.Add(entry);
                    }
                }

                if (!_baselineReg.ContainsKey(ckey))
                {
                    _baselineReg[ckey] = entry;
                    baselineChanged = true;
                }
            }

            if (baselineChanged)
            {
                SaveBaselineFile();
            }
        }

        public static void SaveStateBaseline(string stateKey, string stateValue)
        {
            if (string.IsNullOrEmpty(stateKey)) return;
            EnsureBaselineLoaded();
            bool changed = false;
            lock (SyncLock)
            {
                if (!_baselineStates.ContainsKey(stateKey))
                {
                    _baselineStates[stateKey] = stateValue == null ? string.Empty : stateValue;
                    changed = true;
                }
            }
            if (changed)
            {
                SaveBaselineFile();
            }
        }

        public static string GetStateBaseline(string stateKey)
        {
            if (string.IsNullOrEmpty(stateKey)) return null;
            EnsureBaselineLoaded();
            lock (SyncLock)
            {
                string val;
                if (_baselineStates.TryGetValue(stateKey, out val))
                {
                    return val;
                }
            }
            return null;
        }

        public static bool HasRegistryBaselineForTweak(string tweakId)
        {
            if (string.IsNullOrEmpty(tweakId)) return false;
            EnsureBaselineLoaded();
            lock (SyncLock)
            {
                foreach (RegistrySnapshotEntry e in _baselineReg.Values)
                {
                    if (string.Equals(e.TweakId, tweakId, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public static int RestoreTweakFromBaseline(string tweakId)
        {
            if (string.IsNullOrEmpty(tweakId)) return 0;
            EnsureBaselineLoaded();
            List<RegistrySnapshotEntry> matches = new List<RegistrySnapshotEntry>();
            lock (SyncLock)
            {
                foreach (RegistrySnapshotEntry e in _baselineReg.Values)
                {
                    if (string.Equals(e.TweakId, tweakId, StringComparison.OrdinalIgnoreCase))
                    {
                        matches.Add(e);
                    }
                }
            }

            int restored = 0;
            foreach (RegistrySnapshotEntry e in matches)
            {
                RegistryHive hive = StringToHive(e.Hive);
                if (!e.Existed)
                {
                    SystemEngine.DeleteRegValueRaw(hive, e.SubKey, e.ValueName);
                }
                else
                {
                    RegistryValueKind kind = RegistryValueKind.String;
                    try
                    {
                        kind = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), e.Kind, true);
                    }
                    catch
                    {
                        kind = RegistryValueKind.String;
                    }
                    SystemEngine.WriteRegSerializedRaw(hive, e.SubKey, e.ValueName, kind, e.Value);
                }
                restored++;
            }
            return restored;
        }

        public static void RemoveTweakFromBaseline(string tweakId)
        {
            if (string.IsNullOrEmpty(tweakId)) return;
            EnsureBaselineLoaded();
            bool changed = false;
            lock (SyncLock)
            {
                List<string> toRemove = new List<string>();
                foreach (KeyValuePair<string, RegistrySnapshotEntry> kv in _baselineReg)
                {
                    if (string.Equals(kv.Value.TweakId, tweakId, StringComparison.OrdinalIgnoreCase))
                    {
                        toRemove.Add(kv.Key);
                    }
                }
                foreach (string k in toRemove)
                {
                    _baselineReg.Remove(k);
                    changed = true;
                }
            }
            if (changed)
            {
                SaveBaselineFile();
            }
        }

        private static void EnsureBaselineLoaded()
        {
            lock (SyncLock)
            {
                if (_baselineReg != null && _baselineStates != null)
                {
                    return;
                }
                _baselineReg = new Dictionary<string, RegistrySnapshotEntry>();
                _baselineStates = new Dictionary<string, string>();
            }

            try
            {
                if (!File.Exists(BaselinePath))
                {
                    return;
                }
                string json = File.ReadAllText(BaselinePath, Encoding.UTF8);
                ParseBaselineJson(json);
            }
            catch
            {
            }
        }

        private static string WriteTimestampedSnapshot(string tweakId, List<RegistrySnapshotEntry> entries)
        {
            try
            {
                Directory.CreateDirectory(SnapshotsDirectory);
                string safeId = string.IsNullOrEmpty(tweakId) ? "batch" : tweakId;
                foreach (char c in Path.GetInvalidFileNameChars())
                {
                    safeId = safeId.Replace(c, '_');
                }
                string fileName = string.Format("snapshot_{0:yyyyMMdd_HHmmssfff}_{1}.json", DateTime.Now, safeId);
                string fullPath = Path.Combine(SnapshotsDirectory, fileName);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine(string.Format("  \"timestamp\": \"{0}\",", JsonEscape(DateTime.Now.ToString("o"))));
                sb.AppendLine(string.Format("  \"tweakId\": \"{0}\",", JsonEscape(safeId)));
                sb.AppendLine("  \"entries\": [");
                for (int i = 0; i < entries.Count; i++)
                {
                    RegistrySnapshotEntry e = entries[i];
                    sb.Append("    {");
                    sb.Append(string.Format("\"tweakId\":\"{0}\",", JsonEscape(e.TweakId)));
                    sb.Append(string.Format("\"hive\":\"{0}\",", JsonEscape(e.Hive)));
                    sb.Append(string.Format("\"subKey\":\"{0}\",", JsonEscape(e.SubKey)));
                    sb.Append(string.Format("\"valueName\":\"{0}\",", JsonEscape(e.ValueName)));
                    sb.Append(string.Format("\"existed\":{0},", e.Existed ? "true" : "false"));
                    sb.Append(string.Format("\"kind\":\"{0}\",", JsonEscape(e.Kind)));
                    sb.Append(string.Format("\"value\":\"{0}\"", JsonEscape(e.Value)));
                    sb.Append(i < entries.Count - 1 ? "}," : "}");
                    sb.AppendLine();
                }
                sb.AppendLine("  ]");
                sb.AppendLine("}");

                File.WriteAllText(fullPath, sb.ToString(), new UTF8Encoding(false));
                return fullPath;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void SaveBaselineFile()
        {
            try
            {
                Directory.CreateDirectory(SnapshotsDirectory);
                List<RegistrySnapshotEntry> regList;
                List<KeyValuePair<string, string>> stateList;
                lock (SyncLock)
                {
                    regList = new List<RegistrySnapshotEntry>(_baselineReg.Values);
                    stateList = new List<KeyValuePair<string, string>>(_baselineStates);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine(string.Format("  \"updatedAt\": \"{0}\",", JsonEscape(DateTime.Now.ToString("o"))));
                sb.AppendLine("  \"states\": [");
                for (int i = 0; i < stateList.Count; i++)
                {
                    sb.Append(string.Format("    {{\"key\":\"{0}\",\"value\":\"{1}\"}}",
                        JsonEscape(stateList[i].Key),
                        JsonEscape(stateList[i].Value)));
                    sb.AppendLine(i < stateList.Count - 1 ? "," : string.Empty);
                }
                sb.AppendLine("  ],");
                sb.AppendLine("  \"registry\": [");
                for (int i = 0; i < regList.Count; i++)
                {
                    RegistrySnapshotEntry e = regList[i];
                    sb.Append("    {");
                    sb.Append(string.Format("\"tweakId\":\"{0}\",", JsonEscape(e.TweakId)));
                    sb.Append(string.Format("\"hive\":\"{0}\",", JsonEscape(e.Hive)));
                    sb.Append(string.Format("\"subKey\":\"{0}\",", JsonEscape(e.SubKey)));
                    sb.Append(string.Format("\"valueName\":\"{0}\",", JsonEscape(e.ValueName)));
                    sb.Append(string.Format("\"existed\":{0},", e.Existed ? "true" : "false"));
                    sb.Append(string.Format("\"kind\":\"{0}\",", JsonEscape(e.Kind)));
                    sb.Append(string.Format("\"value\":\"{0}\"", JsonEscape(e.Value)));
                    sb.Append(i < regList.Count - 1 ? "}," : "}");
                    sb.AppendLine();
                }
                sb.AppendLine("  ]");
                sb.AppendLine("}");

                File.WriteAllText(BaselinePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        private static void ParseBaselineJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            string[] lines = json.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.StartsWith("{\"key\":", StringComparison.Ordinal))
                {
                    string k = ExtractJsonStringField(line, "key");
                    string v = ExtractJsonStringField(line, "value");
                    if (!string.IsNullOrEmpty(k))
                    {
                        lock (SyncLock) { _baselineStates[k] = v; }
                    }
                }
                else if (line.StartsWith("{\"tweakId\":", StringComparison.Ordinal))
                {
                    RegistrySnapshotEntry e = new RegistrySnapshotEntry();
                    e.TweakId = ExtractJsonStringField(line, "tweakId");
                    e.Hive = ExtractJsonStringField(line, "hive");
                    e.SubKey = ExtractJsonStringField(line, "subKey");
                    e.ValueName = ExtractJsonStringField(line, "valueName");
                    e.Existed = line.IndexOf("\"existed\":true", StringComparison.OrdinalIgnoreCase) >= 0;
                    e.Kind = ExtractJsonStringField(line, "kind");
                    e.Value = ExtractJsonStringField(line, "value");
                    if (!string.IsNullOrEmpty(e.TweakId) && !string.IsNullOrEmpty(e.SubKey))
                    {
                        lock (SyncLock) { _baselineReg[e.CompositeKey()] = e; }
                    }
                }
            }
        }

        private static string ExtractJsonStringField(string line, string fieldName)
        {
            string token = "\"" + fieldName + "\":\"";
            int idx = line.IndexOf(token, StringComparison.Ordinal);
            if (idx < 0) return string.Empty;
            int start = idx + token.Length;
            StringBuilder sb = new StringBuilder();
            bool escaped = false;
            for (int i = start; i < line.Length; i++)
            {
                char c = line[i];
                if (escaped)
                {
                    switch (c)
                    {
                        case '\\': sb.Append('\\'); break;
                        case '"': sb.Append('"'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        default: sb.Append(c); break;
                    }
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    break;
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string JsonEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            StringBuilder sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c >= 32) sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }
    }

    public static class SystemEngine
    {
        private const string NicClassBasePath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        private const string BackupRootPath = @"Software\EmrTweak\Backups";
        private const string SettingsPath = @"Software\EmrTweak\Settings";

        public static UiLanguage LoadSavedLanguage()
        {
            string val = ReadRegString(RegistryHive.CurrentUser, SettingsPath, "Language");
            if (string.Equals(val, "EN", StringComparison.OrdinalIgnoreCase))
            {
                return UiLanguage.EN;
            }
            return UiLanguage.TR;
        }

        public static void SaveLanguage(UiLanguage lang)
        {
            try
            {
                WriteRegString(RegistryHive.CurrentUser, SettingsPath, "Language", lang == UiLanguage.EN ? "EN" : "TR");
            }
            catch
            {
            }
        }

        public static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                if (identity == null)
                {
                    return false;
                }
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        public static bool RestartAsAdministrator()
        {
            try
            {
                string exePath = Process.GetCurrentProcess().MainModule.FileName;
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static RegistryView GetRegistryView()
        {
            return Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
        }

        public static object ReadRegValue(RegistryHive hive, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
                using (RegistryKey key = baseKey.OpenSubKey(subKey, false))
                {
                    if (key == null)
                    {
                        return null;
                    }
                    return key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                }
            }
            catch
            {
                return null;
            }
        }

        public static int? ReadRegInt(RegistryHive hive, string subKey, string valueName)
        {
            object val = ReadRegValue(hive, subKey, valueName);
            if (val == null)
            {
                return null;
            }
            if (val is int)
            {
                return (int)val;
            }
            int parsed;
            if (int.TryParse(Convert.ToString(val).Trim(), out parsed))
            {
                return parsed;
            }
            return null;
        }

        public static string ReadRegString(RegistryHive hive, string subKey, string valueName)
        {
            object val = ReadRegValue(hive, subKey, valueName);
            if (val == null)
            {
                return null;
            }
            return Convert.ToString(val);
        }

        public static bool RegKeyExists(RegistryHive hive, string subKey)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
                using (RegistryKey key = baseKey.OpenSubKey(subKey, false))
                {
                    return key != null;
                }
            }
            catch
            {
                return false;
            }
        }

        public static string ReadRegSerialized(RegistryHive hive, string subKey, string valueName, out bool existed, out RegistryValueKind kind)
        {
            existed = false;
            kind = RegistryValueKind.String;
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
                using (RegistryKey key = baseKey.OpenSubKey(subKey, false))
                {
                    if (key == null)
                    {
                        return string.Empty;
                    }
                    object val = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (val == null)
                    {
                        return string.Empty;
                    }
                    existed = true;
                    kind = key.GetValueKind(valueName);
                    if (kind == RegistryValueKind.Binary && val is byte[])
                    {
                        return Convert.ToBase64String((byte[])val);
                    }
                    if (kind == RegistryValueKind.MultiString && val is string[])
                    {
                        return string.Join("\u001F", (string[])val);
                    }
                    return Convert.ToString(val, CultureInfo.InvariantCulture);
                }
            }
            catch
            {
                existed = false;
                return string.Empty;
            }
        }

        public static void WriteRegSerializedRaw(RegistryHive hive, string subKey, string valueName, RegistryValueKind kind, string serialized)
        {
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
            using (RegistryKey key = baseKey.CreateSubKey(subKey))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Registry key could not be opened: " + subKey);
                }
                if (kind == RegistryValueKind.DWord)
                {
                    int iv;
                    if (!int.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv)) iv = 0;
                    key.SetValue(valueName, iv, RegistryValueKind.DWord);
                }
                else if (kind == RegistryValueKind.QWord)
                {
                    long lv;
                    if (!long.TryParse(serialized, NumberStyles.Integer, CultureInfo.InvariantCulture, out lv)) lv = 0L;
                    key.SetValue(valueName, lv, RegistryValueKind.QWord);
                }
                else if (kind == RegistryValueKind.Binary)
                {
                    byte[] bytes = string.IsNullOrEmpty(serialized) ? new byte[0] : Convert.FromBase64String(serialized);
                    key.SetValue(valueName, bytes, RegistryValueKind.Binary);
                }
                else if (kind == RegistryValueKind.MultiString)
                {
                    string[] arr = string.IsNullOrEmpty(serialized) ? new string[0] : serialized.Split('\u001F');
                    key.SetValue(valueName, arr, RegistryValueKind.MultiString);
                }
                else if (kind == RegistryValueKind.ExpandString)
                {
                    key.SetValue(valueName, serialized == null ? string.Empty : serialized, RegistryValueKind.ExpandString);
                }
                else
                {
                    key.SetValue(valueName, serialized == null ? string.Empty : serialized, RegistryValueKind.String);
                }
            }
        }

        public static void DeleteRegValueRaw(RegistryHive hive, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
                using (RegistryKey key = baseKey.OpenSubKey(subKey, true))
                {
                    if (key != null && key.GetValue(valueName) != null)
                    {
                        key.DeleteValue(valueName, false);
                    }
                }
            }
            catch
            {
            }
        }

        public static void WriteRegDword(RegistryHive hive, string subKey, string valueName, int value)
        {
            SnapshotManager.RecordRegistryBeforeChange(hive, subKey, valueName);
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
            using (RegistryKey key = baseKey.CreateSubKey(subKey))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Registry key could not be opened: " + subKey);
                }
                key.SetValue(valueName, value, RegistryValueKind.DWord);
            }
        }

        public static void WriteRegString(RegistryHive hive, string subKey, string valueName, string value)
        {
            SnapshotManager.RecordRegistryBeforeChange(hive, subKey, valueName);
            using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
            using (RegistryKey key = baseKey.CreateSubKey(subKey))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Registry key could not be opened: " + subKey);
                }
                key.SetValue(valueName, value == null ? string.Empty : value, RegistryValueKind.String);
            }
        }

        public static void DeleteRegValue(RegistryHive hive, string subKey, string valueName)
        {
            SnapshotManager.RecordRegistryBeforeChange(hive, subKey, valueName);
            DeleteRegValueRaw(hive, subKey, valueName);
        }

        public static void DeleteRegTree(RegistryHive hive, string subKey)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, GetRegistryView()))
                {
                    baseKey.DeleteSubKeyTree(subKey, false);
                }
            }
            catch
            {
            }
        }

        public static void BackupIfNeeded(string backupGroup, RegistryHive hive, string subKey, string valueName)
        {
            string markerKey = BackupRootPath + "\\" + backupGroup;
            string existingMarker = ReadRegString(RegistryHive.CurrentUser, markerKey, valueName + "__exists");
            if (existingMarker != null)
            {
                return;
            }

            object currentVal = ReadRegValue(hive, subKey, valueName);
            if (currentVal == null)
            {
                WriteRegString(RegistryHive.CurrentUser, markerKey, valueName + "__exists", "0");
            }
            else
            {
                WriteRegString(RegistryHive.CurrentUser, markerKey, valueName + "__exists", "1");
                if (currentVal is int)
                {
                    WriteRegDword(RegistryHive.CurrentUser, markerKey, valueName, (int)currentVal);
                }
                else
                {
                    WriteRegString(RegistryHive.CurrentUser, markerKey, valueName, Convert.ToString(currentVal));
                }
            }
        }

        public static bool RestoreBackup(string backupGroup, RegistryHive hive, string subKey, string valueName)
        {
            string markerKey = BackupRootPath + "\\" + backupGroup;
            string existsFlag = ReadRegString(RegistryHive.CurrentUser, markerKey, valueName + "__exists");
            if (existsFlag == null)
            {
                return false;
            }

            if (existsFlag == "0")
            {
                DeleteRegValue(hive, subKey, valueName);
            }
            else
            {
                object backedUp = ReadRegValue(RegistryHive.CurrentUser, markerKey, valueName);
                if (backedUp is int)
                {
                    WriteRegDword(hive, subKey, valueName, (int)backedUp);
                }
                else if (backedUp != null)
                {
                    WriteRegString(hive, subKey, valueName, Convert.ToString(backedUp));
                }
            }

            DeleteRegValue(RegistryHive.CurrentUser, markerKey, valueName + "__exists");
            DeleteRegValue(RegistryHive.CurrentUser, markerKey, valueName);
            return true;
        }

        private static Encoding GetSystemOemEncoding()
        {
            try
            {
                return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            }
            catch
            {
                return Encoding.Default;
            }
        }

        public static string EscapePowerShellSingleQuoted(string value)
        {
            if (value == null) return "''";
            return "'" + value.Replace("'", "''") + "'";
        }

        public static string RunPowerShellEncoded(string script, out int exitCode, int timeoutMs)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(script == null ? string.Empty : script);
            string encoded = Convert.ToBase64String(bytes);
            return RunProcess("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded, out exitCode, timeoutMs);
        }

        public static string RunPowerShellEncoded(string script, out int exitCode)
        {
            return RunPowerShellEncoded(script, out exitCode, 35000);
        }

        public static string RunProcess(string fileName, string arguments, out int exitCode)
        {
            return RunProcess(fileName, arguments, out exitCode, 35000);
        }

        public static string RunProcess(string fileName, string arguments, out int exitCode, int timeoutMs)
        {
            Encoding oem = GetSystemOemEncoding();
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = fileName;
            psi.Arguments = arguments;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.StandardOutputEncoding = oem;
            psi.StandardErrorEncoding = oem;

            StringBuilder stdoutSb = new StringBuilder();
            StringBuilder stderrSb = new StringBuilder();
            ManualResetEventSlim outDone = new ManualResetEventSlim(false);
            ManualResetEventSlim errDone = new ManualResetEventSlim(false);

            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                    {
                        outDone.Set();
                    }
                    else
                    {
                        lock (stdoutSb)
                        {
                            if (stdoutSb.Length > 0) stdoutSb.AppendLine();
                            stdoutSb.Append(e.Data);
                        }
                    }
                };
                proc.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null)
                    {
                        errDone.Set();
                    }
                    else
                    {
                        lock (stderrSb)
                        {
                            if (stderrSb.Length > 0) stderrSb.AppendLine();
                            stderrSb.Append(e.Data);
                        }
                    }
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                bool exited = proc.WaitForExit(timeoutMs);
                if (!exited)
                {
                    try
                    {
                        if (!proc.HasExited)
                        {
                            proc.Kill();
                        }
                    }
                    catch
                    {
                    }
                    exitCode = -1;
                    outDone.Wait(500);
                    errDone.Wait(500);
                    outDone.Dispose();
                    errDone.Dispose();
                    string partialOut;
                    lock (stdoutSb) { partialOut = stdoutSb.ToString().Trim(); }
                    return string.IsNullOrEmpty(partialOut) ? "Process timed out." : partialOut;
                }

                outDone.Wait(2000);
                errDone.Wait(2000);
                exitCode = proc.ExitCode;
                outDone.Dispose();
                errDone.Dispose();

                string stdout;
                string stderr;
                lock (stdoutSb) { stdout = stdoutSb.ToString(); }
                lock (stderrSb) { stderr = stderrSb.ToString(); }

                if (!string.IsNullOrEmpty(stderr))
                {
                    return (stdout + "\n" + stderr).Trim();
                }
                return stdout.Trim();
            }
        }

        public static int? GetServiceStartMode(string serviceName)
        {
            return ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + serviceName, "Start");
        }

        public static bool ServiceExists(string serviceName)
        {
            return RegKeyExists(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + serviceName);
        }

        public static ActionResult SetServiceStartMode(string serviceName, int startMode, bool stopNow, bool startNow)
        {
            if (!ServiceExists(serviceName))
            {
                return new ActionResult(
                    false,
                    "Servis sistemde bulunamadı: " + serviceName,
                    "Service not found on system: " + serviceName
                );
            }

            WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\" + serviceName, "Start", startMode);

            try
            {
                using (ServiceController sc = new ServiceController(serviceName))
                {
                    if (stopNow && sc.Status != ServiceControllerStatus.Stopped && sc.Status != ServiceControllerStatus.StopPending)
                    {
                        if (sc.CanStop)
                        {
                            sc.Stop();
                            sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(8));
                        }
                    }
                    else if (startNow && sc.Status == ServiceControllerStatus.Stopped)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(8));
                    }
                }
            }
            catch
            {
                int exitCode;
                if (stopNow)
                {
                    RunProcess("sc.exe", string.Format("stop \"{0}\"", serviceName), out exitCode);
                }
                else if (startNow)
                {
                    RunProcess("sc.exe", string.Format("start \"{0}\"", serviceName), out exitCode);
                }
            }

            return new ActionResult(
                true,
                string.Format("{0} servisi güncellendi (Start={1}).", serviceName, startMode),
                string.Format("Service {0} updated (Start={1}).", serviceName, startMode)
            );
        }

        public static TweakState CheckMultiServiceState(string[] services, int appliedStart)
        {
            int existing = 0;
            int matched = 0;
            foreach (string svc in services)
            {
                int? mode = GetServiceStartMode(svc);
                if (mode != null)
                {
                    existing++;
                    if (mode == appliedStart)
                    {
                        matched++;
                    }
                }
            }
            if (existing == 0) return TweakState.Unknown;
            if (matched == existing) return TweakState.Applied;
            if (matched > 0) return TweakState.Partial;
            return TweakState.Default;
        }

        public static ActionResult SetMultiServiceState(string[] services, int startMode, bool stopNow, string labelTr, string labelEn)
        {
            int updated = 0;
            foreach (string svc in services)
            {
                if (ServiceExists(svc))
                {
                    ActionResult r = SetServiceStartMode(svc, startMode, stopNow, false);
                    if (r.Success) updated++;
                }
            }
            if (updated == 0)
            {
                return new ActionResult(false, labelTr + " servisi sistemde bulunamadı.", labelEn + " services not found.");
            }
            return new ActionResult(
                true,
                string.Format("{0}: {1} servis güncellendi (Start={2}).", labelTr, updated, startMode),
                string.Format("{0}: {1} services updated (Start={2}).", labelEn, updated, startMode)
            );
        }

        public static List<string> FindPhysicalAdapterClassSubKeys()
        {
            List<string> results = new List<string>();
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetRegistryView()))
                using (RegistryKey classKey = baseKey.OpenSubKey(NicClassBasePath, false))
                {
                    if (classKey == null)
                    {
                        return results;
                    }
                    foreach (string subName in classKey.GetSubKeyNames())
                    {
                        if (subName.Length != 4)
                        {
                            continue;
                        }
                        using (RegistryKey sub = classKey.OpenSubKey(subName, false))
                        {
                            if (sub == null)
                            {
                                continue;
                            }
                            string netCfg = Convert.ToString(sub.GetValue("NetCfgInstanceId", string.Empty));
                            string driverDesc = Convert.ToString(sub.GetValue("DriverDesc", string.Empty));
                            string componentId = Convert.ToString(sub.GetValue("ComponentId", string.Empty));
                            if (string.IsNullOrEmpty(netCfg))
                            {
                                continue;
                            }
                            string upperDesc = (driverDesc + " " + componentId).ToUpperInvariant();
                            if (upperDesc.Contains("RADMIN") || upperDesc.Contains("VIRTUAL") || upperDesc.Contains("HYPER-V") ||
                                upperDesc.Contains("LOOPBACK") || upperDesc.Contains("TAP-") || upperDesc.Contains("WAN MINIPORT") ||
                                upperDesc.Contains("VMWARE") || upperDesc.Contains("WIREGUARD") || upperDesc.Contains("HAMACHI"))
                            {
                                continue;
                            }
                            results.Add(NicClassBasePath + "\\" + subName);
                        }
                    }
                }
            }
            catch
            {
            }
            return results;
        }

        public static string FindClassSubKeyForGuid(string adapterGuid)
        {
            if (string.IsNullOrEmpty(adapterGuid))
            {
                return string.Empty;
            }
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetRegistryView()))
                using (RegistryKey classKey = baseKey.OpenSubKey(NicClassBasePath, false))
                {
                    if (classKey == null)
                    {
                        return string.Empty;
                    }
                    foreach (string subName in classKey.GetSubKeyNames())
                    {
                        using (RegistryKey sub = classKey.OpenSubKey(subName, false))
                        {
                            if (sub == null)
                            {
                                continue;
                            }
                            string netCfg = Convert.ToString(sub.GetValue("NetCfgInstanceId", string.Empty));
                            if (string.Equals(netCfg, adapterGuid, StringComparison.OrdinalIgnoreCase))
                            {
                                return NicClassBasePath + "\\" + subName;
                            }
                        }
                    }
                }
            }
            catch
            {
            }
            return string.Empty;
        }

        public static List<string> FindActiveTcpipInterfaceKeys(SystemContext ctx)
        {
            List<string> keys = new List<string>();
            if (ctx != null && !string.IsNullOrEmpty(ctx.ActiveAdapterGuid))
            {
                string primaryPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + ctx.ActiveAdapterGuid;
                if (RegKeyExists(RegistryHive.LocalMachine, primaryPath))
                {
                    keys.Add(primaryPath);
                }
            }

            try
            {
                string interfacesRoot = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetRegistryView()))
                using (RegistryKey root = baseKey.OpenSubKey(interfacesRoot, false))
                {
                    if (root != null)
                    {
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            string full = interfacesRoot + "\\" + sub;
                            if (keys.Contains(full))
                            {
                                continue;
                            }
                            using (RegistryKey sk = root.OpenSubKey(sub, false))
                            {
                                if (sk == null)
                                {
                                    continue;
                                }
                                string dhcpIp = Convert.ToString(sk.GetValue("DhcpIPAddress", string.Empty));
                                string staticIp = Convert.ToString(sk.GetValue("IPAddress", string.Empty));
                                if ((!string.IsNullOrEmpty(dhcpIp) && dhcpIp != "0.0.0.0") ||
                                    (!string.IsNullOrEmpty(staticIp) && staticIp != "0.0.0.0"))
                                {
                                    keys.Add(full);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
            }

            return keys;
        }

        public static SystemContext GatherSystemContext()
        {
            SystemContext ctx = new SystemContext();
            ctx.IsAdmin = IsAdministrator();

            try
            {
                using (ManagementObjectSearcher osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, BuildNumber FROM Win32_OperatingSystem"))
                {
                    foreach (ManagementObject obj in osSearcher.Get())
                    {
                        ctx.OsCaption = Convert.ToString(obj["Caption"]);
                        ctx.OsVersion = Convert.ToString(obj["Version"]) + " (Build " + Convert.ToString(obj["BuildNumber"]) + ")";
                        break;
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (ManagementObjectSearcher cpuSearcher = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor"))
                {
                    foreach (ManagementObject obj in cpuSearcher.Get())
                    {
                        ctx.CpuName = Convert.ToString(obj["Name"]).Trim();
                        break;
                    }
                }
            }
            catch
            {
            }

            try
            {
                using (ManagementObjectSearcher memSearcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject obj in memSearcher.Get())
                    {
                        double bytes;
                        if (double.TryParse(Convert.ToString(obj["TotalPhysicalMemory"]), out bytes))
                        {
                            ctx.TotalRamGb = Math.Round(bytes / (1024.0 * 1024.0 * 1024.0), 1);
                        }
                        break;
                    }
                }
            }
            catch
            {
            }

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                NetworkInterface chosen = null;
                int bestScore = -1;

                foreach (NetworkInterface nic in nics)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                    {
                        continue;
                    }

                    string descUpper = (nic.Description + " " + nic.Name).ToUpperInvariant();
                    bool isVirtual = descUpper.Contains("RADMIN") || descUpper.Contains("VPN") ||
                                     descUpper.Contains("VIRTUAL") || descUpper.Contains("HYPER-V") ||
                                     descUpper.Contains("VMWARE") || descUpper.Contains("TAP-") ||
                                     descUpper.Contains("WIREGUARD") || descUpper.Contains("HAMACHI") ||
                                     descUpper.Contains("ZEROTIER");

                    IPInterfaceProperties ipProps = nic.GetIPProperties();
                    bool hasGateway = ipProps.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                    bool hasIpv4 = ipProps.UnicastAddresses.Any(u => u.Address.AddressFamily == AddressFamily.InterNetwork);

                    int score = 0;
                    if (!isVirtual) score += 100;
                    if (hasGateway) score += 50;
                    if (hasIpv4) score += 20;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 10;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        chosen = nic;
                    }
                }

                if (chosen != null)
                {
                    ctx.ActiveAdapterName = chosen.Name;
                    ctx.ActiveAdapterDescription = chosen.Description;
                    ctx.ActiveAdapterGuid = chosen.Id;
                    ctx.ActiveAdapterClassSubKey = FindClassSubKeyForGuid(chosen.Id);

                    IPInterfaceProperties props = chosen.GetIPProperties();
                    UnicastIPAddressInformation ipv4 = props.UnicastAddresses
                        .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
                    if (ipv4 != null)
                    {
                        ctx.LocalIp = ipv4.Address.ToString();
                    }

                    List<string> dnsList = new List<string>();
                    foreach (System.Net.IPAddress dns in props.DnsAddresses)
                    {
                        if (dns.AddressFamily == AddressFamily.InterNetwork)
                        {
                            dnsList.Add(dns.ToString());
                        }
                    }
                    ctx.CurrentDns = dnsList.Count > 0 ? string.Join(", ", dnsList.ToArray()) : "DHCP";
                }
            }
            catch
            {
            }

            try
            {
                int exitCode;
                string powerOut = RunProcess("powercfg.exe", "/getactivescheme", out exitCode);
                if (exitCode == 0 && !string.IsNullOrEmpty(powerOut))
                {
                    ctx.ActivePowerPlan = powerOut.Replace("Power Scheme GUID:", string.Empty).Trim();
                    int openParen = powerOut.IndexOf('(');
                    int closeParen = powerOut.LastIndexOf(')');
                    if (openParen >= 0 && closeParen > openParen)
                    {
                        string name = powerOut.Substring(openParen + 1, closeParen - openParen - 1).Trim();
                        string guidPart = powerOut.Substring(0, openParen);
                        int colonIdx = guidPart.IndexOf(':');
                        if (colonIdx >= 0)
                        {
                            ctx.ActivePowerPlanGuid = guidPart.Substring(colonIdx + 1).Trim();
                        }
                        ctx.ActivePowerPlan = name;
                    }
                }
            }
            catch
            {
            }

            try
            {
                int exitCode;
                string psScript =
                    "$rss = ''; $at = ''; $ecn = ''; " +
                    "try { $o = Get-NetOffloadGlobalSetting -ErrorAction Stop; $rss = [string]$o.ReceiveSideScaling } catch {} " +
                    "try { $t = Get-NetTCPSetting -SettingName Internet -ErrorAction Stop | Select-Object -First 1; $at = [string]$t.AutoTuningLevelLocal; $ecn = [string]$t.EcnCapability } catch {} " +
                    "Write-Output ('RSS=' + $rss); Write-Output ('AUTOTUNE=' + $at); Write-Output ('ECN=' + $ecn)";
                string tcpOut = RunPowerShellEncoded(psScript, out exitCode, 12000);
                if (!string.IsNullOrEmpty(tcpOut))
                {
                    ctx.NetshTcpGlobalRaw = tcpOut;
                    string[] lines = tcpOut.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string line in lines)
                    {
                        if (line.StartsWith("RSS=", StringComparison.OrdinalIgnoreCase))
                        {
                            string v = line.Substring(4).Trim().ToLowerInvariant();
                            if (v == "enabled" || v == "true" || v == "1") ctx.TcpRssEnabled = true;
                            else if (v == "disabled" || v == "false" || v == "0") ctx.TcpRssEnabled = false;
                        }
                        else if (line.StartsWith("AUTOTUNE=", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.TcpAutoTuningLevel = line.Substring(9).Trim().ToLowerInvariant();
                        }
                        else if (line.StartsWith("ECN=", StringComparison.OrdinalIgnoreCase))
                        {
                            ctx.TcpEcnCapability = line.Substring(4).Trim().ToLowerInvariant();
                        }
                    }
                }
                if (ctx.TcpRssEnabled == null)
                {
                    int? regRss = ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableRSS");
                    if (regRss != null)
                    {
                        ctx.TcpRssEnabled = regRss.Value != 0;
                    }
                }
            }
            catch
            {
            }

            if (ctx.IsAdmin)
            {
                try
                {
                    int exitCode;
                    string bcd = RunProcess("bcdedit.exe", "/enum {current}", out exitCode);
                    if (exitCode == 0 && bcd.ToLowerInvariant().Contains("safeboot"))
                    {
                        ctx.IsSafeBootEnabled = true;
                    }
                }
                catch
                {
                }
            }

            return ctx;
        }

        public static ActionResult SetDnsServers(string adapterName, string primaryDns, string secondaryDns)
        {
            if (string.IsNullOrEmpty(adapterName) || adapterName == "-")
            {
                return new ActionResult(
                    false,
                    "Aktif ağ bağdaştırıcısı bulunamadı.",
                    "No active network adapter found."
                );
            }

            int exitCode;
            string output;
            if (string.IsNullOrEmpty(primaryDns))
            {
                output = RunProcess("netsh.exe", string.Format("interface ipv4 set dnsservers name=\"{0}\" source=dhcp", adapterName), out exitCode);
                if (exitCode != 0)
                {
                    return new ActionResult(
                        false,
                        "DHCP DNS ayarlanamadı: " + output,
                        "Failed to reset DNS to DHCP: " + output
                    );
                }
                int flushCode;
                RunProcess("ipconfig.exe", "/flushdns", out flushCode);
                return new ActionResult(
                    true,
                    string.Format("{0} bağdaştırıcısı için DNS Otomatik (DHCP) yapıldı ve önbellek temizlendi.", adapterName),
                    string.Format("DNS set to Automatic (DHCP) for {0} and DNS cache flushed.", adapterName)
                );
            }

            output = RunProcess("netsh.exe", string.Format("interface ipv4 set dnsservers name=\"{0}\" static {1} primary validate=no", adapterName, primaryDns), out exitCode);
            if (exitCode != 0)
            {
                return new ActionResult(
                    false,
                    "Birincil DNS ayarlanamadı: " + output,
                    "Failed to set primary DNS: " + output
                );
            }

            if (!string.IsNullOrEmpty(secondaryDns))
            {
                int exit2;
                RunProcess("netsh.exe", string.Format("interface ipv4 add dnsservers name=\"{0}\" {1} index=2 validate=no", adapterName, secondaryDns), out exit2);
            }

            int flushExit;
            RunProcess("ipconfig.exe", "/flushdns", out flushExit);
            return new ActionResult(
                true,
                string.Format("{0} DNS güncellendi: {1} / {2}", adapterName, primaryDns, secondaryDns),
                string.Format("{0} DNS updated: {1} / {2}", adapterName, primaryDns, secondaryDns)
            );
        }

        public static ActionResult FlushDnsAndResetNetwork(bool fullReset)
        {
            int exitCode;
            RunProcess("ipconfig.exe", "/flushdns", out exitCode);

            if (fullReset)
            {
                int c1;
                int c2;
                RunProcess("netsh.exe", "int ip reset", out c1);
                RunProcess("netsh.exe", "winsock reset", out c2);
                return new ActionResult(
                    true,
                    "DNS önbelleği temizlendi; TCP/IP ve Winsock sıfırlandı (Yeniden başlatma önerilir).",
                    "DNS cache flushed; TCP/IP stack and Winsock reset (Reboot recommended)."
                );
            }

            return new ActionResult(
                true,
                "DNS önbelleği başarıyla temizlendi.",
                "DNS resolver cache flushed successfully."
            );
        }

        public static ActionResult ApplyNicLowLatencyDriverDefaults()
        {
            List<string> classKeys = FindPhysicalAdapterClassSubKeys();
            if (classKeys.Count == 0)
            {
                return new ActionResult(
                    false,
                    "Fiziksel ağ adaptörü sürücü anahtarı bulunamadı.",
                    "Physical network adapter driver registry key not found."
                );
            }

            string[] props = new string[]
            {
                "AutoDisableGigabit",
                "ApCompatMode",
                "SipsEnabled",
                "ReduceSpeedOnPowerDown",
                "DMACoalescing"
            };

            int changed = 0;
            foreach (string ck in classKeys)
            {
                string grp = "nic_lat_" + Path.GetFileName(ck);
                foreach (string p in props)
                {
                    string[] candidates = new string[] { p, "*" + p };
                    foreach (string c in candidates)
                    {
                        object existing = ReadRegValue(RegistryHive.LocalMachine, ck, c);
                        if (existing != null)
                        {
                            BackupIfNeeded(grp, RegistryHive.LocalMachine, ck, c);
                            if (existing is int)
                            {
                                WriteRegDword(RegistryHive.LocalMachine, ck, c, 0);
                            }
                            else
                            {
                                WriteRegString(RegistryHive.LocalMachine, ck, c, "0");
                            }
                            changed++;
                        }
                    }
                }
            }

            return new ActionResult(
                true,
                string.Format("Ağ sürücüsü düşük gecikme varsayılanları uygulandı ({0} parametre güncellendi).", changed),
                string.Format("Network driver low-latency defaults applied ({0} parameters updated).", changed)
            );
        }

        public static ActionResult CleanTemporaryFiles()
        {
            string[] folders = new string[]
            {
                Path.GetTempPath(),
                @"C:\Windows\Temp",
                @"C:\Windows\Prefetch"
            };

            int deletedFiles = 0;
            long freedBytes = 0;

            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder))
                {
                    continue;
                }
                try
                {
                    string[] files = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly);
                    foreach (string file in files)
                    {
                        try
                        {
                            FileInfo fi = new FileInfo(file);
                            long size = fi.Length;
                            fi.Attributes = FileAttributes.Normal;
                            fi.Delete();
                            deletedFiles++;
                            freedBytes += size;
                        }
                        catch
                        {
                        }
                    }

                    string[] dirs = Directory.GetDirectories(folder, "*", SearchOption.TopDirectoryOnly);
                    foreach (string dir in dirs)
                    {
                        try
                        {
                            Directory.Delete(dir, true);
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

            double freedMb = Math.Round(freedBytes / (1024.0 * 1024.0), 2);
            return new ActionResult(
                true,
                string.Format("Temizlik tamamlandı: {0} dosya silindi, {1} MB alan açıldı.", deletedFiles, freedMb),
                string.Format("Cleanup completed: {0} files deleted, {1} MB freed.", deletedFiles, freedMb)
            );
        }

        public static ActionResult RebuildPerformanceCounters()
        {
            int c1;
            int c2;
            RunProcess("lodctr.exe", "/r", out c1);
            RunProcess("lodctr.exe", "/r", out c1);
            string wmiOut = RunProcess("winmgmt.exe", "/resyncperf", out c2);
            if (c1 == 0 || c2 == 0)
            {
                return new ActionResult(
                    true,
                    "Windows performans sayaçları (lodctr) ve WMI senkronizasyonu yenilendi.",
                    "Windows performance counters (lodctr) and WMI resync completed."
                );
            }
            return new ActionResult(
                false,
                "Sayaç onarımı tamamlanamadı: " + wmiOut,
                "Failed to rebuild counters: " + wmiOut
            );
        }

        public static ActionResult FixInstallerPermissions2502_2503()
        {
            string tempDir = Environment.ExpandEnvironmentVariables(@"%windir%\Temp");
            int c1;
            int c2;
            RunProcess("icacls.exe", string.Format("\"{0}\" /inheritance:e", tempDir), out c1);
            string outStr = RunProcess(
                "icacls.exe",
                string.Format("\"{0}\" /grant:r \"*S-1-5-32-545:(OI)(CI)F\" /grant:r \"*S-1-5-18:(OI)(CI)F\" /grant:r \"*S-1-3-0:(OI)(CI)F\" /grant:r \"*S-1-5-11:(OI)(CI)(X,AD,WD)\" /t", tempDir),
                out c2
            );
            return c2 == 0
                ? new ActionResult(true, "Windows Temp izinleri onarıldı (2502/2503 hatası düzeltildi).", "Windows Temp permissions repaired (Errors 2502/2503 fixed).")
                : new ActionResult(false, "İzin onarımı başarısız: " + outStr, "Permission repair failed: " + outStr);
        }

        public static ActionResult SyncNtpTime()
        {
            int c;
            RunProcess("sc.exe", "config w32time start= auto", out c);
            RunProcess("sc.exe", "start w32time", out c);
            RunProcess("w32tm.exe", "/config /syncfromflags:manual /manualpeerlist:\"0.pool.ntp.org 1.pool.ntp.org 2.pool.ntp.org 3.pool.ntp.org\"", out c);
            RunProcess("w32tm.exe", "/config /update", out c);
            int resyncCode;
            string outStr = RunProcess("w32tm.exe", "/resync /force", out resyncCode);
            return resyncCode == 0
                ? new ActionResult(true, "Sistem saati NTP sunucuları (pool.ntp.org) ile eşitlendi.", "System clock synchronized with NTP servers (pool.ntp.org).")
                : new ActionResult(false, "Saat eşitleme başarısız: " + outStr, "Time sync failed: " + outStr);
        }

        public static ActionResult LaunchDismAndSfcRepair()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "cmd.exe";
                psi.Arguments = "/k echo [EMR Tweak] DISM + SFC Repair && dism /online /cleanup-image /restorehealth && sfc /scannow && echo. && echo Done / Tamamlandi.";
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return new ActionResult(
                    true,
                    "DISM & SFC sistem onarım konsolu başlatıldı.",
                    "DISM & SFC system repair console launched."
                );
            }
            catch (Exception ex)
            {
                return new ActionResult(
                    false,
                    "DISM/SFC başlatılamadı: " + ex.Message,
                    "Failed to launch DISM/SFC: " + ex.Message
                );
            }
        }

        public static ActionResult SetSafeBootMode(string mode)
        {
            int code;
            string outStr;
            if (mode == "minimal")
            {
                outStr = RunProcess("bcdedit.exe", "/set {current} safeboot minimal", out code);
                return code == 0
                    ? new ActionResult(true, "Bir sonraki açılış için Güvenli Mod (Minimal) ayarlandı.", "Safe Mode (Minimal) scheduled for next boot.")
                    : new ActionResult(false, "bcdedit başarısız: " + outStr, "bcdedit failed: " + outStr);
            }
            if (mode == "network")
            {
                outStr = RunProcess("bcdedit.exe", "/set {current} safeboot network", out code);
                return code == 0
                    ? new ActionResult(true, "Bir sonraki açılış için Ağ İle Güvenli Mod ayarlandı.", "Safe Mode with Networking scheduled for next boot.")
                    : new ActionResult(false, "bcdedit başarısız: " + outStr, "bcdedit failed: " + outStr);
            }
            outStr = RunProcess("bcdedit.exe", "/deletevalue {current} safeboot", out code);
            return new ActionResult(
                true,
                "Normal önyükleme moduna dönüldü (safeboot kaldırıldı).",
                "Restored normal boot mode (safeboot removed)."
            );
        }

        public static ActionResult CreateRestorePoint(string description)
        {
            int exitCode;
            string safeDesc = EscapePowerShellSingleQuoted(description);
            string script = "Enable-ComputerRestore -Drive ($env:SystemDrive + '\\') -ErrorAction SilentlyContinue; " +
                            "Checkpoint-Computer -Description " + safeDesc + " -RestorePointType 'MODIFY_SETTINGS'";
            string output = RunPowerShellEncoded(script, out exitCode, 60000);
            if (exitCode == 0)
            {
                return new ActionResult(
                    true,
                    "Sistem Geri Yükleme Noktası oluşturuldu: " + description,
                    "System Restore Point created: " + description
                );
            }
            return new ActionResult(
                false,
                "Geri yükleme noktası oluşturulamadı (Sistem Koruması kapalı veya 24 saat limiti): " + output,
                "Failed to create restore point (System Protection disabled or 24h frequency limit): " + output
            );
        }

        public static ActionResult RestartExplorer()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("explorer");
                foreach (Process p in procs)
                {
                    try
                    {
                        p.Kill();
                        p.WaitForExit(3000);
                    }
                    catch
                    {
                    }
                }
                Thread.Sleep(400);
                Process.Start("explorer.exe");
                return new ActionResult(
                    true,
                    "Windows Gezgini (explorer.exe) yeniden başlatıldı.",
                    "Windows Explorer (explorer.exe) restarted."
                );
            }
            catch (Exception ex)
            {
                return new ActionResult(
                    false,
                    "Explorer yeniden başlatılamadı: " + ex.Message,
                    "Failed to restart Explorer: " + ex.Message
                );
            }
        }
    }

    public static class TweakCatalog
    {
        public static List<TweakDefinition> BuildAll()
        {
            List<TweakDefinition> list = new List<TweakDefinition>();

            AddNetworkTweaks(list);
            AddPerformanceTweaks(list);
            AddInterfaceTweaks(list);
            AddPrivacyTweaks(list);
            AddServiceAndSecurityTweaks(list);

            return list;
        }

        private static void AddNetworkTweaks(List<TweakDefinition> list)
        {
            // 1. Nagle Algorithm
            list.Add(new TweakDefinition
            {
                Id = "net_nagle",
                NameTr = "Nagle Algoritmasını Kapat (TcpAckFrequency & TCPNoDelay)",
                NameEn = "Disable Nagle's Algorithm (TcpAckFrequency & TCPNoDelay)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Küçük TCP paketlerinin birleştirilmesini devre dışı bırakarak çevrimiçi oyunlarda ve gerçek zamanlı bağlantılarda paket gecikmesini azaltır.",
                DescriptionEn = "Disables small TCP packet coalescing to reduce packet delay in online games and real-time connections.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\<GUID> -> TcpAckFrequency=1, TCPNoDelay=1",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    List<string> keys = SystemEngine.FindActiveTcpipInterfaceKeys(ctx);
                    if (keys.Count == 0) return TweakState.Unknown;
                    int appliedCount = 0;
                    foreach (string k in keys)
                    {
                        int? ack = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, k, "TcpAckFrequency");
                        int? nodelay = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, k, "TCPNoDelay");
                        if (ack == 1 && nodelay == 1) appliedCount++;
                    }
                    if (appliedCount == keys.Count) return TweakState.Applied;
                    if (appliedCount > 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    List<string> keys = SystemEngine.FindActiveTcpipInterfaceKeys(ctx);
                    if (keys.Count == 0) return new ActionResult(false, "Aktif TCP/IP ağ arayüzü bulunamadı.", "No active TCP/IP network interface found.");
                    foreach (string k in keys)
                    {
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, k, "TcpAckFrequency", 1);
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, k, "TCPNoDelay", 1);
                    }
                    return new ActionResult(
                        true,
                        string.Format("{0} ağ arayüzünde Nagle algoritması kapatıldı.", keys.Count),
                        string.Format("Nagle's algorithm disabled on {0} interface(s).", keys.Count)
                    );
                },
                Revert = ctx =>
                {
                    List<string> keys = SystemEngine.FindActiveTcpipInterfaceKeys(ctx);
                    foreach (string k in keys)
                    {
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, k, "TcpAckFrequency");
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, k, "TCPNoDelay");
                    }
                    return new ActionResult(true, "Nagle algoritması Windows varsayılanına döndürüldü.", "Nagle's algorithm restored to Windows defaults.");
                }
            });

            // 2. MMCSS Network Throttling
            list.Add(new TweakDefinition
            {
                Id = "net_throttling",
                NameTr = "MMCSS Ağ Kısıtlamasını Kaldır (NetworkThrottlingIndex)",
                NameEn = "Disable MMCSS Network Throttling (NetworkThrottlingIndex)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un multimedya oynatma sırasında arka plan ağ paketlerini saniyede 10 paketle sınırlandırmasını kaldırır.",
                DescriptionEn = "Removes Windows' 10-packets-per-ms background network throttling during multimedia playback.",
                TechnicalDetails = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile -> NetworkThrottlingIndex=0xFFFFFFFF",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex");
                    if (v == null) return TweakState.Default;
                    return v == -1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", -1);
                    return new ActionResult(true, "NetworkThrottlingIndex sınırsız (0xFFFFFFFF) olarak ayarlandı.", "NetworkThrottlingIndex set to unlimited (0xFFFFFFFF).");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex", 10);
                    return new ActionResult(true, "NetworkThrottlingIndex varsayılan değere (10) döndürüldü.", "NetworkThrottlingIndex restored to default (10).");
                }
            });

            // 3. NIC Power Saving & EEE
            string[] nicPowerKeys = new string[]
            {
                "EEE", "AdvancedEEE", "EnableGreenEthernet", "ULPMode", "PowerSavingMode",
                "AutoDisableGigabit", "ReduceSpeedOnPowerDown", "DMACoalescing", "EEELinkAdvertisement",
                "EeePhyEnable", "uAPSDSupport", "EnablePowerManagement", "EnableSavePowerNow",
                "PowerSaveMode", "SavePowerNowEnabled", "AutoPowerSaveModeEnabled", "SelectiveSuspend", "SipsEnabled"
            };
            list.Add(new TweakDefinition
            {
                Id = "net_nic_powersave",
                NameTr = "Ağ Kartı (NIC) Güç Tasarrufu ve EEE Modlarını Kapat",
                NameEn = "Disable NIC Power Saving & Energy Efficient Ethernet (EEE)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Energy Efficient Ethernet (EEE), Green Ethernet, DMA Coalescing ve bağlantı hızı düşürme gibi gecikme yaratan NIC güç tasarrufu özelliklerini kapatır.",
                DescriptionEn = "Disables latency-inducing NIC power-saving modes such as EEE, Green Ethernet, DMA Coalescing, and link-speed reduction.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-...}\00xx -> *EEE, *DMACoalescing, SipsEnabled, PowerSavingMode = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    List<string> classKeys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    if (classKeys.Count == 0) return TweakState.Unknown;
                    int foundAny = 0;
                    int zeroCount = 0;
                    foreach (string ck in classKeys)
                    {
                        foreach (string prop in nicPowerKeys)
                        {
                            string[] candidates = new string[] { prop, "*" + prop };
                            foreach (string c in candidates)
                            {
                                string v = SystemEngine.ReadRegString(RegistryHive.LocalMachine, ck, c);
                                if (v != null)
                                {
                                    foundAny++;
                                    if (v == "0") zeroCount++;
                                }
                            }
                        }
                    }
                    if (foundAny == 0) return TweakState.Unknown;
                    if (zeroCount == foundAny) return TweakState.Applied;
                    if (zeroCount > 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    List<string> classKeys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    if (classKeys.Count == 0) return new ActionResult(false, "Fiziksel ağ adaptörü sınıf anahtarı bulunamadı.", "Physical NIC class key not found.");
                    int modified = 0;
                    foreach (string ck in classKeys)
                    {
                        string group = "nic_pwr_" + Path.GetFileName(ck);
                        foreach (string prop in nicPowerKeys)
                        {
                            string[] candidates = new string[] { prop, "*" + prop };
                            foreach (string c in candidates)
                            {
                                object existing = SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, c);
                                if (existing != null)
                                {
                                    SystemEngine.BackupIfNeeded(group, RegistryHive.LocalMachine, ck, c);
                                    if (existing is int)
                                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, ck, c, 0);
                                    else
                                        SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, c, "0");
                                    modified++;
                                }
                            }
                        }
                    }
                    return new ActionResult(
                        true,
                        string.Format("{0} NIC güç tasarrufu parametresi kapatıldı (yedeklendi).", modified),
                        string.Format("{0} NIC power-saving parameter(s) disabled (backed up).", modified)
                    );
                },
                Revert = ctx =>
                {
                    List<string> classKeys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    int restored = 0;
                    foreach (string ck in classKeys)
                    {
                        string group = "nic_pwr_" + Path.GetFileName(ck);
                        foreach (string prop in nicPowerKeys)
                        {
                            string[] candidates = new string[] { prop, "*" + prop };
                            foreach (string c in candidates)
                            {
                                if (SystemEngine.RestoreBackup(group, RegistryHive.LocalMachine, ck, c)) restored++;
                            }
                        }
                    }
                    return new ActionResult(
                        true,
                        string.Format("{0} NIC güç tasarrufu parametresi orijinal değerine döndürüldü.", restored),
                        string.Format("{0} NIC power-saving parameter(s) restored to original values.", restored)
                    );
                }
            });

            // 4. RSS
            list.Add(new TweakDefinition
            {
                Id = "net_rss",
                NameTr = "Receive Side Scaling (RSS) Etkinleştir",
                NameEn = "Enable Receive Side Scaling (RSS)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Gelen ağ trafiğini tek bir CPU çekirdeği yerine tüm uygun işlemci çekirdeklerine dağıtarak yoğun ağ trafiğinde darboğazı önler.",
                DescriptionEn = "Distributes incoming network processing across multiple CPU cores to prevent single-core bottlenecks.",
                TechnicalDetails = "netsh int tcp set global rss=enabled + Enable-NetAdapterRss (EncodedCommand)",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    if (ctx != null && ctx.TcpRssEnabled.HasValue)
                    {
                        return ctx.TcpRssEnabled.Value ? TweakState.Applied : TweakState.Default;
                    }
                    int? regRss = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableRSS");
                    if (regRss != null)
                    {
                        return regRss.Value != 0 ? TweakState.Applied : TweakState.Default;
                    }
                    return TweakState.Unknown;
                },
                Apply = ctx =>
                {
                    string priorRss = (ctx != null && ctx.TcpRssEnabled.HasValue && !ctx.TcpRssEnabled.Value) ? "disabled" : "enabled";
                    SnapshotManager.SaveStateBaseline("net_rss_global", priorRss);

                    int code;
                    string outStr = SystemEngine.RunProcess("netsh.exe", "int tcp set global rss=enabled", out code);
                    if (ctx != null && !string.IsNullOrEmpty(ctx.ActiveAdapterName) && ctx.ActiveAdapterName != "-")
                    {
                        int psCode;
                        string psScript = "Enable-NetAdapterRss -Name " + SystemEngine.EscapePowerShellSingleQuoted(ctx.ActiveAdapterName) + " -ErrorAction SilentlyContinue";
                        SystemEngine.RunPowerShellEncoded(psScript, out psCode, 15000);
                    }
                    return code == 0
                        ? new ActionResult(true, "Receive Side Scaling (RSS) etkinleştirildi.", "Receive Side Scaling (RSS) enabled.")
                        : new ActionResult(false, "RSS etkinleştirilemedi: " + outStr, "Failed to enable RSS: " + outStr);
                },
                Revert = ctx =>
                {
                    string savedState = SnapshotManager.GetStateBaseline("net_rss_global");
                    string targetState = string.Equals(savedState, "disabled", StringComparison.OrdinalIgnoreCase) ? "disabled" : "enabled";
                    int code;
                    SystemEngine.RunProcess("netsh.exe", "int tcp set global rss=" + targetState, out code);
                    if (targetState == "enabled" && ctx != null && !string.IsNullOrEmpty(ctx.ActiveAdapterName) && ctx.ActiveAdapterName != "-")
                    {
                        int psCode;
                        string psScript = "Enable-NetAdapterRss -Name " + SystemEngine.EscapePowerShellSingleQuoted(ctx.ActiveAdapterName) + " -ErrorAction SilentlyContinue";
                        SystemEngine.RunPowerShellEncoded(psScript, out psCode, 15000);
                    }
                    return new ActionResult(
                        code == 0,
                        code == 0 ? string.Format("RSS yedeklenen varsayılan duruma ({0}) geri alındı.", targetState) : "RSS geri alınamadı.",
                        code == 0 ? string.Format("RSS restored to backed-up default state ({0}).", targetState) : "Failed to restore RSS."
                    );
                }
            });

            // 5. TCP Auto-Tuning & ECN
            list.Add(new TweakDefinition
            {
                Id = "net_autotuning",
                NameTr = "TCP Auto-Tuning Normal & ECN Kapalı (Düşük Jitter)",
                NameEn = "TCP Auto-Tuning Normal & Disable ECN (Low Jitter)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "TCP alma penceresi otomatik ayarlamasını 'normal' seviyeye alır ve eski yönlendiricilerde paket kaybı/gecikme yaratabilen ECN özelliğini kapatır.",
                DescriptionEn = "Sets TCP receive window auto-tuning to 'normal' and disables ECN to prevent jitter on incompatible routers.",
                TechnicalDetails = "netsh int tcp set global autotuninglevel=normal ecncapability=disabled",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    if (ctx == null || (string.IsNullOrEmpty(ctx.TcpAutoTuningLevel) && string.IsNullOrEmpty(ctx.TcpEcnCapability)))
                    {
                        return TweakState.Unknown;
                    }
                    bool autoNormal = string.Equals(ctx.TcpAutoTuningLevel, "normal", StringComparison.OrdinalIgnoreCase);
                    bool ecnDisabled = string.Equals(ctx.TcpEcnCapability, "disabled", StringComparison.OrdinalIgnoreCase);
                    if (autoNormal && ecnDisabled) return TweakState.Applied;
                    if (autoNormal || ecnDisabled) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    if (ctx != null)
                    {
                        SnapshotManager.SaveStateBaseline("net_autotune_level", string.IsNullOrEmpty(ctx.TcpAutoTuningLevel) ? "normal" : ctx.TcpAutoTuningLevel);
                        SnapshotManager.SaveStateBaseline("net_ecn_cap", string.IsNullOrEmpty(ctx.TcpEcnCapability) ? "default" : ctx.TcpEcnCapability);
                    }
                    int c1;
                    int c2;
                    string o1 = SystemEngine.RunProcess("netsh.exe", "int tcp set global autotuninglevel=normal", out c1);
                    string o2 = SystemEngine.RunProcess("netsh.exe", "int tcp set global ecncapability=disabled", out c2);
                    int c3;
                    SystemEngine.RunProcess("netsh.exe", "int tcp set global chimney=disabled", out c3);
                    if (c1 == 0 && c2 == 0) return new ActionResult(true, "TCP Auto-Tuning=normal ve ECN=disabled uygulandı.", "TCP Auto-Tuning=normal and ECN=disabled applied.");
                    return new ActionResult(false, "netsh hatası: " + o1 + " " + o2, "netsh failed: " + o1 + " " + o2);
                },
                Revert = ctx =>
                {
                    string savedAuto = SnapshotManager.GetStateBaseline("net_autotune_level");
                    string savedEcn = SnapshotManager.GetStateBaseline("net_ecn_cap");
                    if (string.IsNullOrEmpty(savedAuto)) savedAuto = "normal";
                    if (string.IsNullOrEmpty(savedEcn)) savedEcn = "default";
                    int c1;
                    int c2;
                    SystemEngine.RunProcess("netsh.exe", "int tcp set global autotuninglevel=" + savedAuto, out c1);
                    SystemEngine.RunProcess("netsh.exe", "int tcp set global ecncapability=" + savedEcn, out c2);
                    return new ActionResult(true, "TCP global parametreleri varsayılan duruma çekildi.", "TCP global parameters restored to defaults.");
                }
            });

            // 6. Interrupt Moderation
            list.Add(new TweakDefinition
            {
                Id = "net_interrupt_mod",
                NameTr = "Ağ Kartı Kesme Yönetimi (Interrupt Moderation) Kapat",
                NameEn = "Disable NIC Interrupt Moderation",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Ağ kartının paket kesmelerini gruplamasını kapatarak paketlerin işlemciye bekletilmeden anında iletilmesini sağlar.",
                DescriptionEn = "Disables interrupt batching on the NIC so incoming packets are delivered to the CPU immediately.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-...}\00xx -> *InterruptModeration = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    string targetKey = ctx.ActiveAdapterClassSubKey;
                    if (string.IsNullOrEmpty(targetKey))
                    {
                        List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                        if (keys.Count == 0) return TweakState.Unknown;
                        targetKey = keys[0];
                    }
                    string val = SystemEngine.ReadRegString(RegistryHive.LocalMachine, targetKey, "*InterruptModeration");
                    if (val == null) return TweakState.Unknown;
                    return val == "0" ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    int changed = 0;
                    foreach (string ck in keys)
                    {
                        if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*InterruptModeration") != null)
                        {
                            SystemEngine.BackupIfNeeded("nic_intmod_" + Path.GetFileName(ck), RegistryHive.LocalMachine, ck, "*InterruptModeration");
                            SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*InterruptModeration", "0");
                            changed++;
                        }
                    }
                    return changed > 0
                        ? new ActionResult(true, "Interrupt Moderation kapatıldı.", "Interrupt Moderation disabled.")
                        : new ActionResult(false, "Adaptörde *InterruptModeration anahtarı bulunamadı.", "*InterruptModeration key not found on adapter.");
                },
                Revert = ctx =>
                {
                    List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    foreach (string ck in keys)
                    {
                        if (!SystemEngine.RestoreBackup("nic_intmod_" + Path.GetFileName(ck), RegistryHive.LocalMachine, ck, "*InterruptModeration"))
                        {
                            if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*InterruptModeration") != null)
                                SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*InterruptModeration", "1");
                        }
                    }
                    return new ActionResult(true, "Interrupt Moderation varsayılan değere döndürüldü.", "Interrupt Moderation restored to default.");
                }
            });

            // 7. Large Send Offload (LSO v2)
            list.Add(new TweakDefinition
            {
                Id = "net_lso",
                NameTr = "Large Send Offload (LSO v2 IPv4/IPv6) Kapat",
                NameEn = "Disable Large Send Offload (LSO v2 IPv4/IPv6)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Büyük TCP segmentlerinin ağ kartı sürücüsünde biriktirilmesini engelleyerek ping dalgalanmalarını (jitter) azaltabilir.",
                DescriptionEn = "Prevents large TCP segmentation buffering in the NIC driver, helping reduce latency spikes.",
                TechnicalDetails = @"NIC Class Key -> *LsoV2IPv4 = 0, *LsoV2IPv6 = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    string targetKey = ctx.ActiveAdapterClassSubKey;
                    if (string.IsNullOrEmpty(targetKey))
                    {
                        List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                        if (keys.Count == 0) return TweakState.Unknown;
                        targetKey = keys[0];
                    }
                    string v4 = SystemEngine.ReadRegString(RegistryHive.LocalMachine, targetKey, "*LsoV2IPv4");
                    string v6 = SystemEngine.ReadRegString(RegistryHive.LocalMachine, targetKey, "*LsoV2IPv6");
                    if (v4 == null && v6 == null) return TweakState.Unknown;
                    if ((v4 == null || v4 == "0") && (v6 == null || v6 == "0")) return TweakState.Applied;
                    if (v4 == "0" || v6 == "0") return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    int changed = 0;
                    foreach (string ck in keys)
                    {
                        string grp = "nic_lso_" + Path.GetFileName(ck);
                        if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*LsoV2IPv4") != null)
                        {
                            SystemEngine.BackupIfNeeded(grp, RegistryHive.LocalMachine, ck, "*LsoV2IPv4");
                            SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*LsoV2IPv4", "0");
                            changed++;
                        }
                        if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*LsoV2IPv6") != null)
                        {
                            SystemEngine.BackupIfNeeded(grp, RegistryHive.LocalMachine, ck, "*LsoV2IPv6");
                            SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*LsoV2IPv6", "0");
                            changed++;
                        }
                    }
                    return changed > 0
                        ? new ActionResult(true, "Large Send Offload (LSO v2) kapatıldı.", "Large Send Offload (LSO v2) disabled.")
                        : new ActionResult(false, "Adaptörde LSO v2 anahtarı bulunamadı.", "LSO v2 key not found on adapter.");
                },
                Revert = ctx =>
                {
                    List<string> keys = SystemEngine.FindPhysicalAdapterClassSubKeys();
                    foreach (string ck in keys)
                    {
                        string grp = "nic_lso_" + Path.GetFileName(ck);
                        if (!SystemEngine.RestoreBackup(grp, RegistryHive.LocalMachine, ck, "*LsoV2IPv4"))
                        {
                            if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*LsoV2IPv4") != null)
                                SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*LsoV2IPv4", "1");
                        }
                        if (!SystemEngine.RestoreBackup(grp, RegistryHive.LocalMachine, ck, "*LsoV2IPv6"))
                        {
                            if (SystemEngine.ReadRegValue(RegistryHive.LocalMachine, ck, "*LsoV2IPv6") != null)
                                SystemEngine.WriteRegString(RegistryHive.LocalMachine, ck, "*LsoV2IPv6", "1");
                        }
                    }
                    return new ActionResult(true, "Large Send Offload (LSO v2) varsayılana döndürüldü.", "Large Send Offload (LSO v2) restored to default.");
                }
            });

            // 8. QoS NonBestEffortLimit
            list.Add(new TweakDefinition
            {
                Id = "net_qos_limit",
                NameTr = "QoS Ayrılabilir Bant Genişliği Sınırını (%20) Kaldır",
                NameEn = "Remove QoS Reservable Bandwidth Limit (20%)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows QoS Paket Zamanlayıcısının sistem güncellemeleri ve özel uygulamalar için ayırabildiği %20 bant genişliği sınırını %0 yapar.",
                DescriptionEn = "Sets the Windows QoS Packet Scheduler reservable bandwidth cap from 20% to 0%.",
                TechnicalDetails = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Psched -> NonBestEffortLimit = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", 0);
                    return new ActionResult(true, "QoS bant genişliği rezervasyonu %0 olarak ayarlandı.", "QoS bandwidth reservation set to 0%.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit");
                    return new ActionResult(true, "QoS bant genişliği sınırı varsayılana döndürüldü.", "QoS bandwidth limit restored to default.");
                }
            });

            // 9. NetBIOS over TCP/IP
            list.Add(new TweakDefinition
            {
                Id = "net_netbios",
                NameTr = "NetBIOS over TCP/IP (NetBT) Kapat",
                NameEn = "Disable NetBIOS over TCP/IP (NetBT)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Eski yerel ağ isim çözümleme yayınlarını (NetBIOS) kapatarak gereksiz ağ trafiğini ve saldırı yüzeyini azaltır.",
                DescriptionEn = "Disables legacy NetBIOS name broadcast traffic over TCP/IP to reduce network chatter.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces\Tcpip_* -> NetbiosOptions = 2",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    try
                    {
                        string netbtRoot = @"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces";
                        using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                        using (RegistryKey root = baseKey.OpenSubKey(netbtRoot, false))
                        {
                            if (root == null) return TweakState.Unknown;
                            string[] subs = root.GetSubKeyNames();
                            if (subs.Length == 0) return TweakState.Unknown;
                            int disabled = 0;
                            foreach (string s in subs)
                            {
                                int? opt = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, netbtRoot + "\\" + s, "NetbiosOptions");
                                if (opt == 2) disabled++;
                            }
                            if (disabled == subs.Length) return TweakState.Applied;
                            if (disabled > 0) return TweakState.Partial;
                            return TweakState.Default;
                        }
                    }
                    catch { return TweakState.Unknown; }
                },
                Apply = ctx =>
                {
                    string netbtRoot = @"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces";
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                    using (RegistryKey root = baseKey.OpenSubKey(netbtRoot, false))
                    {
                        if (root == null) return new ActionResult(false, "NetBT arayüzleri bulunamadı.", "NetBT interfaces not found.");
                        string[] subs = root.GetSubKeyNames();
                        foreach (string s in subs) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, netbtRoot + "\\" + s, "NetbiosOptions", 2);
                        return new ActionResult(
                            true,
                            string.Format("{0} arayüz için NetBIOS over TCP/IP kapatıldı.", subs.Length),
                            string.Format("NetBIOS over TCP/IP disabled on {0} interface(s).", subs.Length)
                        );
                    }
                },
                Revert = ctx =>
                {
                    string netbtRoot = @"SYSTEM\CurrentControlSet\Services\NetBT\Parameters\Interfaces";
                    using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32))
                    using (RegistryKey root = baseKey.OpenSubKey(netbtRoot, false))
                    {
                        if (root != null)
                        {
                            foreach (string s in root.GetSubKeyNames()) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, netbtRoot + "\\" + s, "NetbiosOptions", 0);
                        }
                    }
                    return new ActionResult(true, "NetBIOS ayarları varsayılana döndürüldü.", "NetBIOS settings restored to default.");
                }
            });

            // 10. Delivery Optimization P2P
            list.Add(new TweakDefinition
            {
                Id = "net_delivery_opt",
                NameTr = "Windows Teslim İyileştirme (P2P Güncelleme Paylaşımı) Kapat",
                NameEn = "Disable Windows Delivery Optimization (P2P Uploads)",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un indirdiği güncelleme dosyalarını internetteki diğer bilgisayarlara P2P üzerinden yükleyerek bant genişliğinizi tüketmesini engeller.",
                DescriptionEn = "Prevents Windows from uploading update packages to other PCs over P2P and consuming upload bandwidth.",
                TechnicalDetails = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization -> DODownloadMode = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0);
                    return new ActionResult(true, "Delivery Optimization (P2P paylaşım) kapatıldı.", "Delivery Optimization (P2P uploads) disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode");
                    return new ActionResult(true, "Delivery Optimization varsayılan moda döndürüldü.", "Delivery Optimization restored to default.");
                }
            });

            // 11. Network Discovery & SSDP Services
            string[] netDiscSvcs = new string[] { "fdPHost", "FDResPub", "lmhosts", "SSDPSRV" };
            list.Add(new TweakDefinition
            {
                Id = "net_discovery",
                NameTr = "Ağ Keşfi (SSDP / UPnP / Function Discovery) Hizmetlerini Kapat",
                NameEn = "Disable Network Discovery & SSDP/UPnP Services",
                Category = TweakCategory.Network,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Arka planda sürekli yerel ağ taraması yapan Function Discovery, SSDP ve TCP/IP NetBIOS Yardımcı hizmetlerini kapatır.",
                DescriptionEn = "Disables Function Discovery, SSDP, and NetBIOS Helper services that continuously broadcast discovery probes on the LAN.",
                TechnicalDetails = @"Services (fdPHost, FDResPub, lmhosts, SSDPSRV) -> Start = 4",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx => SystemEngine.CheckMultiServiceState(netDiscSvcs, 4),
                Apply = ctx => SystemEngine.SetMultiServiceState(netDiscSvcs, 4, true, "Ağ Keşfi Hizmetleri", "Network Discovery Services"),
                Revert = ctx => SystemEngine.SetMultiServiceState(netDiscSvcs, 3, false, "Ağ Keşfi Hizmetleri", "Network Discovery Services")
            });
        }

        private static void AddPerformanceTweaks(List<TweakDefinition> list)
        {
            // 1. MMCSS Gaming CPU Priority
            list.Add(new TweakDefinition
            {
                Id = "perf_mmcss",
                NameTr = "Oyun ve Multimedya CPU/GPU Önceliği (MMCSS)",
                NameEn = "Optimize Gaming & Multimedia CPU/GPU Priority (MMCSS)",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Arka plan görevleri için ayrılan CPU payını en aza indirir (SystemResponsiveness=0) ve oyun iş parçacıklarına yüksek GPU/CPU önceliği verir.",
                DescriptionEn = "Minimizes reserved background CPU quota (SystemResponsiveness=0) and assigns High GPU/CPU priority to game threads.",
                TechnicalDetails = @"Multimedia\SystemProfile -> SystemResponsiveness=0 | Tasks\Games -> GPU Priority=8, Priority=6, Scheduling Category=High",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? sysResp = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness");
                    int? gpuPrio = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "GPU Priority");
                    int? prio = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games", "Priority");
                    if (sysResp == 0 && gpuPrio == 8 && prio == 6) return TweakState.Applied;
                    if (sysResp == 0 || gpuPrio == 8) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 0);
                    string gamesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, gamesKey, "GPU Priority", 8);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, gamesKey, "Priority", 6);
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, gamesKey, "Scheduling Category", "High");
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, gamesKey, "SFIO Priority", "High");
                    return new ActionResult(true, "MMCSS oyun ve sistem tepkiselliği optimize edildi.", "MMCSS gaming and system responsiveness optimized.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness", 20);
                    string gamesKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, gamesKey, "GPU Priority", 8);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, gamesKey, "Priority", 2);
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, gamesKey, "Scheduling Category", "Medium");
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, gamesKey, "SFIO Priority", "Normal");
                    return new ActionResult(true, "MMCSS ayarları Windows varsayılanına döndürüldü.", "MMCSS settings restored to Windows defaults.");
                }
            });

            // 2. GameBar & FSO
            list.Add(new TweakDefinition
            {
                Id = "perf_gamebar_fso",
                NameTr = "Tam Ekran İyileştirmeleri (FSO) ve Xbox Game Bar / DVR Kapat",
                NameEn = "Disable Fullscreen Optimizations (FSO) & Xbox Game Bar / DVR",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Arka planda oyun videosu kaydeden Game DVR ve giriş gecikmesine yol açabilen Tam Ekran İyileştirmelerini kapatır.",
                DescriptionEn = "Disables background Game DVR recording and Fullscreen Optimizations that can increase input latency.",
                TechnicalDetails = @"HKCU\System\GameConfigStore -> GameDVR_Enabled=0, GameDVR_FSEBehaviorMode=2 | Policies\Windows\GameDVR -> AllowGameDVR=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? dvr = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
                    int? fse = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode");
                    int? appCap = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
                    if (dvr == 0 && fse == 2 && appCap == 0) return TweakState.Applied;
                    if (dvr == 0 || appCap == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehavior", 2);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 2);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_DXGIHonorFSEWindowsCompatible", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_EFSEFeatureFlags", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameBar", "ShowStartupPanel", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameBar", "UseNexusForGameBarEnabled", 0);
                    if (ctx.IsAdmin) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0);
                    return new ActionResult(true, "FSO ve Xbox Game Bar / DVR kapatıldı.", "FSO and Xbox Game Bar / DVR disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_HonorUserFSEBehaviorMode", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 1);
                    if (ctx.IsAdmin) SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR");
                    return new ActionResult(true, "FSO ve Game Bar varsayılan ayarlara döndürüldü.", "FSO and Game Bar restored to defaults.");
                }
            });

            // 3. Power Throttling
            list.Add(new TweakDefinition
            {
                Id = "perf_power_throttling",
                NameTr = "Windows Güç Kısıtlamasını (Power Throttling) Kapat",
                NameEn = "Disable Windows Power Throttling",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un arka plandaki veya aktif uygulamalardaki CPU frekansını güç tasarrufu adına kısmasını devre dışı bırakır.",
                DescriptionEn = "Prevents Windows from throttling CPU clock frequencies for background or active tasks to save power.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Control\Power\PowerThrottling -> PowerThrottlingOff = 1",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1);
                    return new ActionResult(true, "PowerThrottlingOff = 1 uygulandı.", "PowerThrottlingOff = 1 applied.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff");
                    return new ActionResult(true, "Power Throttling varsayılana döndürüldü.", "Power Throttling restored to default.");
                }
            });

            // 4. Ultimate Performance Power Plan
            list.Add(new TweakDefinition
            {
                Id = "perf_power_plan",
                NameTr = "EMR Nihai Performans Güç Planı & USB/NVMe Uyku Kapatma",
                NameEn = "EMR Ultimate Performance Power Plan & Disable USB/NVMe Sleep",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Nihai Performans güç şemasını etkinleştirir; NVMe boşta kalma süresini ve USB seçmeli askıya almayı 0 yaparak mikro gecikmeleri azaltır.",
                DescriptionEn = "Activates the Ultimate Performance power scheme and sets NVMe idle timeout and USB selective suspend to 0.",
                TechnicalDetails = "powercfg /setactive (Ultimate Performance) + NVMe Idle=0 + USB Selective Suspend=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    if (string.IsNullOrEmpty(ctx.ActivePowerPlan)) return TweakState.Unknown;
                    string upper = ctx.ActivePowerPlan.ToUpperInvariant();
                    string guid = string.IsNullOrEmpty(ctx.ActivePowerPlanGuid) ? string.Empty : ctx.ActivePowerPlanGuid.ToLowerInvariant();
                    if (guid == "11111111-1111-1111-1111-111111111111" ||
                        upper.Contains("ULTIMATE") || upper.Contains("NİHAİ") || upper.Contains("NIHAI") || upper.Contains("EMR"))
                    {
                        return TweakState.Applied;
                    }
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    int code;
                    string listOut = SystemEngine.RunProcess("powercfg.exe", "/l", out code);
                    string targetGuid = "11111111-1111-1111-1111-111111111111";
                    if (!listOut.Contains(targetGuid))
                    {
                        int dupCode;
                        SystemEngine.RunProcess("powercfg.exe", "/duplicatescheme e9a42b02-d5df-448d-aa00-03f14749eb61 " + targetGuid, out dupCode);
                        if (dupCode != 0) targetGuid = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
                    }
                    int actCode;
                    string actOut = SystemEngine.RunProcess("powercfg.exe", "/setactive " + targetGuid, out actCode);
                    int c1;
                    SystemEngine.RunProcess("powercfg.exe", "/changename " + targetGuid + " \"EMR Ultimate Performance\" \"Düşük gecikme ve yüksek performans güç planı\"", out c1);
                    SystemEngine.RunProcess("powercfg.exe", "/setacvalueindex scheme_current 0012ee47-9041-4b5d-9b77-535fba8b1442 d3d55efd-c1ff-424e-9dc3-441be7833010 0", out c1);
                    SystemEngine.RunProcess("powercfg.exe", "/setacvalueindex scheme_current 0012ee47-9041-4b5d-9b77-535fba8b1442 d639518a-e56d-4345-8af2-b9f32fb26109 0", out c1);
                    SystemEngine.RunProcess("powercfg.exe", "/setacvalueindex scheme_current 2a737441-1930-4402-8d77-b2bebba308a3 48e6b7a6-50f5-4782-a5d4-53bb8f07e226 0", out c1);
                    SystemEngine.RunProcess("powercfg.exe", "/setactive scheme_current", out c1);
                    return actCode == 0
                        ? new ActionResult(true, "EMR Nihai Performans güç planı ve NVMe/USB uyku kapatma uygulandı.", "EMR Ultimate Performance power plan and NVMe/USB sleep disable applied.")
                        : new ActionResult(false, "Güç planı etkinleştirilemedi: " + actOut, "Failed to activate power plan: " + actOut);
                },
                Revert = ctx =>
                {
                    int code;
                    SystemEngine.RunProcess("powercfg.exe", "/setactive 381b4222-f694-41f0-9685-ff5bb260df2e", out code);
                    return new ActionResult(code == 0, code == 0 ? "Dengeli (Balanced) güç planı etkinleştirildi." : "Dengeli güç planına geçilemedi.", code == 0 ? "Balanced power plan activated." : "Failed to switch to Balanced power plan.");
                }
            });

            // 5. GlobalTimerResolutionRequests
            list.Add(new TweakDefinition
            {
                Id = "perf_timer_res",
                NameTr = "Global Yüksek Hassasiyetli Zamanlayıcı (Timer Resolution)",
                NameEn = "Enable Global Timer Resolution Requests",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows 11'de bir uygulamanın talep ettiği yüksek zamanlayıcı çözünürlüğünün (0.5ms / 1ms) sistem genelinde geçerli olmasını sağlar.",
                DescriptionEn = "Allows high-resolution system timer requests on Windows 11 to apply globally across processes.",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\kernel -> GlobalTimerResolutionRequests = 1",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests", 1);
                    return new ActionResult(true, "GlobalTimerResolutionRequests = 1 uygulandı.", "GlobalTimerResolutionRequests = 1 applied.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "GlobalTimerResolutionRequests");
                    return new ActionResult(true, "GlobalTimerResolutionRequests varsayılana döndürüldü.", "GlobalTimerResolutionRequests restored to default.");
                }
            });

            // 6. BCD Dynamic Tick
            list.Add(new TweakDefinition
            {
                Id = "perf_bcd_dynamictick",
                NameTr = "BCD Dinamik Zamanlayıcı Kesmesini Kapat (disabledynamictick)",
                NameEn = "Disable BCD Dynamic Tick (disabledynamictick yes)",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "İşlemci boşta kaldığında zamanlayıcı kesmelerinin dinamik olarak durdurulmasını önleyerek kare süresi tutarlılığını iyileştirebilir.",
                DescriptionEn = "Prevents Windows from dynamically suppressing timer ticks on idle cores, improving frame-time consistency.",
                TechnicalDetails = "bcdedit /set disabledynamictick yes",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    if (!ctx.IsAdmin) return TweakState.Unknown;
                    int code;
                    string output = SystemEngine.RunProcess("bcdedit.exe", "/enum {current}", out code);
                    if (code != 0) return TweakState.Unknown;
                    string lower = output.ToLowerInvariant();
                    if (lower.Contains("disabledynamictick") && lower.Contains("yes")) return TweakState.Applied;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    int code;
                    string outStr = SystemEngine.RunProcess("bcdedit.exe", "/set disabledynamictick yes", out code);
                    return code == 0
                        ? new ActionResult(true, "bcdedit disabledynamictick yes ayarlandı.", "bcdedit disabledynamictick set to yes.")
                        : new ActionResult(false, "bcdedit başarısız: " + outStr, "bcdedit failed: " + outStr);
                },
                Revert = ctx =>
                {
                    int code;
                    SystemEngine.RunProcess("bcdedit.exe", "/deletevalue disabledynamictick", out code);
                    return new ActionResult(true, "disabledynamictick BCD değeri kaldırıldı.", "disabledynamictick BCD entry removed.");
                }
            });

            // 7. NTFS Tweaks
            list.Add(new TweakDefinition
            {
                Id = "perf_ntfs",
                NameTr = "NTFS Son Erişim Damgası ve 8.3 Kısa İsimlendirmeyi Kapat",
                NameEn = "Disable NTFS Last Access Timestamp & 8.3 Name Creation",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Her dosya okunduğunda diske yazılan 'Son Erişim Tarihi' güncellemelerini ve eski DOS 8.3 kısa dosya adı üretimini kapatır.",
                DescriptionEn = "Stops unnecessary disk metadata writes on file reads and disables legacy DOS 8.3 short filename creation.",
                TechnicalDetails = "fsutil behavior set disablelastaccess 1 & fsutil behavior set disable8dot3 1",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? lastAcc = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisableLastAccessUpdate");
                    int? dot83 = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsDisable8dot3NameCreation");
                    bool laOff = lastAcc == 1 || lastAcc == unchecked((int)0x80000001) || lastAcc == unchecked((int)0x80000003);
                    bool d83Off = dot83 == 1;
                    if (laOff && d83Off) return TweakState.Applied;
                    if (laOff || d83Off) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    int c1;
                    int c2;
                    SystemEngine.RunProcess("fsutil.exe", "behavior set disablelastaccess 1", out c1);
                    SystemEngine.RunProcess("fsutil.exe", "behavior set disable8dot3 1", out c2);
                    return (c1 == 0 && c2 == 0)
                        ? new ActionResult(true, "NTFS LastAccess ve 8.3 isimlendirme kapatıldı.", "NTFS LastAccess and 8.3 naming disabled.")
                        : new ActionResult(false, "fsutil komutu başarısız oldu.", "fsutil command failed.");
                },
                Revert = ctx =>
                {
                    int c1;
                    int c2;
                    SystemEngine.RunProcess("fsutil.exe", "behavior set disablelastaccess 0", out c1);
                    SystemEngine.RunProcess("fsutil.exe", "behavior set disable8dot3 2", out c2);
                    return new ActionResult(true, "NTFS davranışları varsayılana döndürüldü.", "NTFS behavior restored to default.");
                }
            });

            // 8. Background Apps
            list.Add(new TweakDefinition
            {
                Id = "perf_bg_apps",
                NameTr = "Microsoft Store Arka Plan Uygulamalarını Kapat",
                NameEn = "Disable Microsoft Store Background Apps",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "UWP / Store uygulamalarının kullanıcı açmadığı halde arka planda RAM ve ağ tüketmesini engeller.",
                DescriptionEn = "Stops UWP/Store apps from running in the background and consuming RAM/network bandwidth.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications -> GlobalUserDisabled = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v1 = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled");
                    int? v2 = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle");
                    if (v1 == 1 && v2 == 0) return TweakState.Applied;
                    if (v1 == 1 || v2 == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 0);
                    return new ActionResult(true, "Arka plan uygulamaları devre dışı bırakıldı.", "Background apps disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppGlobalToggle", 1);
                    return new ActionResult(true, "Arka plan uygulamaları etkinleştirildi.", "Background apps re-enabled.");
                }
            });

            // 9. Fast Shutdown & Zero Startup Delay
            list.Add(new TweakDefinition
            {
                Id = "perf_fast_shutdown",
                NameTr = "Hızlı Kapanış ve Oturum Başlangıç Gecikmesini Sıfırla",
                NameEn = "Fast Shutdown & Zero Startup Delay",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Kapanışta yanıt vermeyen servis/uygulama bekleme sürelerini 2 saniyeye indirir ve oturum açılışındaki yapay Explorer gecikmesini kaldırır.",
                DescriptionEn = "Reduces hung service/app shutdown timeouts to 2 seconds and removes the artificial Explorer startup delay.",
                TechnicalDetails = "WaitToKillServiceTimeout=2000, AutoEndTasks=1, StartupDelayInMSec=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    string svcTimeout = SystemEngine.ReadRegString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout");
                    string autoEnd = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "AutoEndTasks");
                    int? startupDelay = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                    if (svcTimeout == "2000" && autoEnd == "1" && startupDelay == 0) return TweakState.Applied;
                    if (autoEnd == "1" || startupDelay == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "HungAppTimeout", "2000");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "WaitToKillAppTimeOut", "2000");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "AutoEndTasks", "1");
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0);
                    if (ctx.IsAdmin) SystemEngine.WriteRegString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "2000");
                    return new ActionResult(true, "Hızlı kapanış ve 0ms başlangıç gecikmesi uygulandı.", "Fast shutdown and 0ms startup delay applied.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Control Panel\Desktop", "HungAppTimeout");
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Control Panel\Desktop", "WaitToKillAppTimeOut");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "AutoEndTasks", "0");
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec");
                    if (ctx.IsAdmin) SystemEngine.WriteRegString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "5000");
                    return new ActionResult(true, "Kapanış ve başlangıç süreleri varsayılana döndürüldü.", "Shutdown and startup timeouts restored to default.");
                }
            });

            // 10. Storage D3 & NVMe IdlePowerMode
            list.Add(new TweakDefinition
            {
                Id = "perf_storage_d3",
                NameTr = "NVMe ve SATA Disklerde D3 / IdlePowerMode Uykusunu Kapat",
                NameEn = "Disable NVMe/SATA D3 & IdlePowerMode Sleep",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "NVMe SSD sürücüsünün (stornvme) ve depolama kontrolcüsünün düşük güç uykusuna geçip anlık okuma/yazma gecikmesi yaratmasını önler.",
                DescriptionEn = "Prevents NVMe drives (stornvme) and storage controllers from entering deep sleep states that cause I/O wake latency.",
                TechnicalDetails = @"Storage\StorageD3InModernStandby=0, stornvme\Parameters\Device\IdlePowerMode=0",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? d3 = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Storage", "StorageD3InModernStandby");
                    int? nvme = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device", "IdlePowerMode");
                    if (d3 == 0 && nvme == 0) return TweakState.Applied;
                    if (d3 == 0 || nvme == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Storage", "StorageD3InModernStandby", 0);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device", "IdlePowerMode", 0);
                    return new ActionResult(true, "Depolama D3 ve NVMe IdlePowerMode kapatıldı.", "Storage D3 and NVMe IdlePowerMode disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Storage", "StorageD3InModernStandby");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\stornvme\Parameters\Device", "IdlePowerMode");
                    return new ActionResult(true, "Depolama güç ayarları varsayılana döndürüldü.", "Storage power settings restored to default.");
                }
            });

            // 11. Hibernation Off
            list.Add(new TweakDefinition
            {
                Id = "perf_hibernation",
                NameTr = "Hazırda Bekletme (Hibernation / hiberfil.sys) Kapat",
                NameEn = "Disable Hibernation (Remove hiberfil.sys)",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Hazırda bekletme dosyasını (hiberfil.sys) silerek diskte GB'larca yer açar ve Hızlı Başlatma kaynaklı sürücü kararsızlıklarını önler.",
                DescriptionEn = "Deletes hiberfil.sys to reclaim gigabytes of SSD space and eliminates Fast Startup driver issues.",
                TechnicalDetails = "powercfg /hibernate off + HibernateEnabled = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? hib = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
                    return hib == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    int code;
                    string outStr = SystemEngine.RunProcess("powercfg.exe", "/hibernate off", out code);
                    return code == 0
                        ? new ActionResult(true, "Hibernation kapatıldı ve hiberfil.sys temizlendi.", "Hibernation disabled and hiberfil.sys removed.")
                        : new ActionResult(false, "powercfg başarısız: " + outStr, "powercfg failed: " + outStr);
                },
                Revert = ctx =>
                {
                    int code;
                    string outStr = SystemEngine.RunProcess("powercfg.exe", "/hibernate on", out code);
                    return code == 0
                        ? new ActionResult(true, "Hibernation yeniden etkinleştirildi.", "Hibernation re-enabled.")
                        : new ActionResult(false, "Hibernation açılamadı: " + outStr, "Failed to enable Hibernation: " + outStr);
                }
            });

            // 12. Reserved Storage
            list.Add(new TweakDefinition
            {
                Id = "perf_reserved_storage",
                NameTr = "Windows Ayrılmış Depolama Alanını (~7 GB) Devre Dışı Bırak",
                NameEn = "Disable Windows Reserved Storage (~7 GB)",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows güncellemeleri için diskten zorunlu ayrılan ~7 GB Ayrılmış Depolama alanını serbest bırakır.",
                DescriptionEn = "Frees up ~7 GB of disk space reserved by Windows for update staging.",
                TechnicalDetails = "dism /Online /Set-ReservedStorageState /State:Disabled",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves");
                    if (v == null) return TweakState.Unknown;
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    int code;
                    string outStr = SystemEngine.RunProcess("dism.exe", "/Online /Set-ReservedStorageState /State:Disabled", out code);
                    if (code == 0)
                    {
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves", 0);
                        return new ActionResult(true, "Ayrılmış Depolama devre dışı bırakıldı.", "Reserved Storage disabled.");
                    }
                    return new ActionResult(false, "DISM hatası: " + outStr, "DISM failed: " + outStr);
                },
                Revert = ctx =>
                {
                    int code;
                    string outStr = SystemEngine.RunProcess("dism.exe", "/Online /Set-ReservedStorageState /State:Enabled", out code);
                    if (code == 0)
                    {
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager", "ShippedWithReserves", 1);
                        return new ActionResult(true, "Ayrılmış Depolama yeniden etkinleştirildi.", "Reserved Storage re-enabled.");
                    }
                    return new ActionResult(false, "DISM hatası: " + outStr, "DISM failed: " + outStr);
                }
            });

            // 13. Store App Archiving
            list.Add(new TweakDefinition
            {
                Id = "perf_store_archiving",
                NameTr = "Otomatik Mağaza Uygulaması Arşivlemeyi Kapat",
                NameEn = "Disable Automatic Microsoft Store App Archiving",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un seyrek kullanılan uygulamaları arka planda otomatik olarak buluta arşivleyip tekrar indirmesini engeller.",
                DescriptionEn = "Stops Windows from automatically archiving rarely used Store apps and re-downloading them later.",
                TechnicalDetails = @"HKLM\Software\Policies\Microsoft\Windows\Appx -> AllowAutomaticAppArchiving = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\Appx", "AllowAutomaticAppArchiving");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\Appx", "AllowAutomaticAppArchiving", 0);
                    return new ActionResult(true, "Otomatik uygulama arşivleme kapatıldı.", "Automatic Store app archiving disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\Appx", "AllowAutomaticAppArchiving");
                    return new ActionResult(true, "Otomatik uygulama arşivleme varsayılana döndürüldü.", "Automatic app archiving restored to default.");
                }
            });

            // 14. SleepStudy & Power Diagnostic Logs
            list.Add(new TweakDefinition
            {
                Id = "perf_sleep_study",
                NameTr = "Modern Standby SleepStudy ve Güç Tanılama Günlüklerini Kapat",
                NameEn = "Disable Modern Standby SleepStudy & Power Diagnostic Logs",
                Category = TweakCategory.Performance,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Arka planda sürekli olay günlüğü yazan SleepStudy, Kernel-Processor-Power ve UserModePowerService tanılama kayıtlarını kapatır.",
                DescriptionEn = "Disables background SleepStudy, Kernel-Processor-Power, and UserModePowerService diagnostic event logging.",
                TechnicalDetails = @"wevtutil set-log Microsoft-Windows-SleepStudy/Diagnostic /e:false",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? en = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WINEVT\Channels\Microsoft-Windows-SleepStudy/Diagnostic", "Enabled");
                    if (en == null) return TweakState.Unknown;
                    return en == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    int c;
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-SleepStudy/Diagnostic\" /e:false", out c);
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-Kernel-Processor-Power/Diagnostic\" /e:false", out c);
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-UserModePowerService/Diagnostic\" /e:false", out c);
                    SystemEngine.RunProcess("schtasks.exe", "/Change /TN \"\\Microsoft\\Windows\\Power Efficiency Diagnostics\\AnalyzeSystem\" /Disable", out c);
                    return new ActionResult(true, "SleepStudy ve güç tanılama günlükleri kapatıldı.", "SleepStudy and power diagnostic logs disabled.");
                },
                Revert = ctx =>
                {
                    int c;
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-SleepStudy/Diagnostic\" /e:true", out c);
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-Kernel-Processor-Power/Diagnostic\" /e:true", out c);
                    SystemEngine.RunProcess("wevtutil.exe", "set-log \"Microsoft-Windows-UserModePowerService/Diagnostic\" /e:true", out c);
                    return new ActionResult(true, "SleepStudy günlükleri yeniden etkinleştirildi.", "SleepStudy diagnostic logs re-enabled.");
                }
            });
        }

        private static void AddInterfaceTweaks(List<TweakDefinition> list)
        {
            // 1. Windows 11 Classic Context Menu
            list.Add(new TweakDefinition
            {
                Id = "ui_win11_context",
                NameTr = "Windows 11 Klasik Sağ Tık Menüsünü Etkinleştir",
                NameEn = "Enable Classic Windows 11 Context Menu",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "'Daha fazla seçenek göster' adımını kaldırarak sağ tık menüsünü doğrudan tam klasik görünümde açar.",
                DescriptionEn = "Removes the extra 'Show more options' click and opens the full classic right-click menu directly.",
                TechnicalDetails = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32 -> (Default) = """"",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string val = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "");
                    return val != null ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "", "");
                    return new ActionResult(true, "Klasik sağ tık menüsü etkinleştirildi (Explorer yenilenmeli).", "Classic context menu enabled (Restart Explorer to apply).");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegTree(RegistryHive.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}");
                    return new ActionResult(true, "Modern Windows 11 sağ tık menüsüne dönüldü.", "Restored modern Windows 11 context menu.");
                }
            });

            // 2. Taskbar End Task
            list.Add(new TweakDefinition
            {
                Id = "ui_taskbar_endtask",
                NameTr = "Görev Çubuğu Sağ Tık Menüsüne 'Görevi Sonlandır' Ekle",
                NameEn = "Add 'End Task' to Taskbar Right-Click Menu",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Görev çubuğundaki uygulama simgesine sağ tıkladığınızda Görev Yöneticisi'ni açmadan tek tıkla işlemi sonlandırma seçeneği ekler.",
                DescriptionEn = "Adds a direct 'End task' option when right-clicking taskbar icons without opening Task Manager.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings -> TaskbarEndTask = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask", 1);
                    return new ActionResult(true, "Görev çubuğuna 'Görevi Sonlandır' seçeneği eklendi.", "Added 'End task' option to taskbar.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask", 0);
                    return new ActionResult(true, "Görev çubuğu 'Görevi Sonlandır' seçeneği kapatıldı.", "Disabled 'End task' option on taskbar.");
                }
            });

            // 3. Mouse Acceleration
            list.Add(new TweakDefinition
            {
                Id = "ui_mouse_accel",
                NameTr = "Fare İvmesini (Enhance Pointer Precision) Kapat (1:1 Raw)",
                NameEn = "Disable Mouse Acceleration (1:1 Raw Input)",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "FPS oyunları ve tutarlı kas hafızası için Windows fare hızlandırma eğrisini sıfırlar.",
                DescriptionEn = "Turns off Enhance Pointer Precision for linear 1:1 mouse movement in games.",
                TechnicalDetails = @"HKCU\Control Panel\Mouse -> MouseSpeed=0, MouseThreshold1=0, MouseThreshold2=0",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string ms = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed");
                    string t1 = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1");
                    string t2 = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2");
                    if (ms == "0" && t1 == "0" && t2 == "0") return TweakState.Applied;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "0");
                    return new ActionResult(true, "Fare ivmesi tamamen kapatıldı.", "Mouse acceleration disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "1");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "6");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "10");
                    return new ActionResult(true, "Fare ivmesi Windows varsayılanına döndürüldü.", "Mouse acceleration restored to default.");
                }
            });

            // 4. File Extensions & Hidden Files
            list.Add(new TweakDefinition
            {
                Id = "ui_file_ext_hidden",
                NameTr = "Dosya Uzantılarını ve Gizli Dosyaları Göster",
                NameEn = "Show File Extensions & Hidden Files",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Güvenlik ve geliştirme kolaylığı için bilinen dosya uzantılarını (.exe, .txt) ve gizli sistem dosyalarını görünür kılar.",
                DescriptionEn = "Displays known file extensions and hidden files in File Explorer.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced -> HideFileExt=0, Hidden=1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? ext = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt");
                    int? hid = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden");
                    if (ext == 0 && hid == 1) return TweakState.Applied;
                    if (ext == 0 || hid == 1) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 1);
                    return new ActionResult(true, "Dosya uzantıları ve gizli dosyalar görünür yapıldı.", "File extensions and hidden files are now visible.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 2);
                    return new ActionResult(true, "Dosya görünümü varsayılana döndürüldü.", "File visibility restored to default.");
                }
            });

            // 5. Explorer This PC
            list.Add(new TweakDefinition
            {
                Id = "ui_explorer_thispc",
                NameTr = "Dosya Gezginini 'Bu Bilgisayar' (This PC) ile Aç",
                NameEn = "Open File Explorer to 'This PC'",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Dosya Gezgini açıldığında Hızlı Erişim yerine doğrudan sürücülerin göründüğü Bu Bilgisayar ekranını açar.",
                DescriptionEn = "Opens File Explorer directly to 'This PC' instead of Quick Access / Home.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced -> LaunchTo = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", 1);
                    return new ActionResult(true, "Dosya Gezgini 'Bu Bilgisayar' ile açılacak.", "File Explorer set to open to 'This PC'.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo", 2);
                    return new ActionResult(true, "Dosya Gezgini varsayılana döndürüldü.", "File Explorer launch view restored to default.");
                }
            });

            // 6. Compact View
            list.Add(new TweakDefinition
            {
                Id = "ui_compact_explorer",
                NameTr = "Dosya Gezgini Kompakt Görünüm (UseCompactMode)",
                NameEn = "Enable File Explorer Compact Mode",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows 11 Dosya Gezgini satırları arasındaki geniş boşlukları daraltarak ekranda daha fazla dosya görmenizi sağlar.",
                DescriptionEn = "Reduces padding between rows in Windows 11 File Explorer so more items fit on screen.",
                TechnicalDetails = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced -> UseCompactMode = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode", 1);
                    return new ActionResult(true, "Kompakt görünüm etkinleştirildi.", "Compact mode enabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "UseCompactMode", 0);
                    return new ActionResult(true, "Kompakt görünüm kapatıldı.", "Compact mode disabled.");
                }
            });

            // 7. Transfer Details EnthusiastMode
            list.Add(new TweakDefinition
            {
                Id = "ui_transfer_details",
                NameTr = "Kopyalama Penceresinde Detaylı Hız Grafiğini Varsayılan Yap",
                NameEn = "Show Detailed Speed Graph in File Transfer Dialogs",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Dosya kopyalama ve taşıma pencerelerinde 'Daha fazla ayrıntı' butonuna basmadan doğrudan hız grafiğini gösterir.",
                DescriptionEn = "Automatically expands file copy/move dialogs to show the real-time transfer speed graph.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\OperationStatusManager -> EnthusiastMode = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\OperationStatusManager", "EnthusiastMode");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\OperationStatusManager", "EnthusiastMode", 1);
                    return new ActionResult(true, "Detaylı aktarım grafiği varsayılan yapıldı.", "Detailed transfer graph set as default.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\OperationStatusManager", "EnthusiastMode", 0);
                    return new ActionResult(true, "Aktarım görünümü varsayılana döndürüldü.", "Transfer dialog restored to default.");
                }
            });

            // 8. Shortcut Naming Template
            list.Add(new TweakDefinition
            {
                Id = "ui_shortcut_text",
                NameTr = "Yeni Kısayollarda '- Kısayol' Ekini Kaldır",
                NameEn = "Remove '- Shortcut' Suffix on New Shortcuts",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Yeni kısayol oluşturulduğunda dosya adının sonuna otomatik eklenen ' - Kısayol' metnini kaldırır.",
                DescriptionEn = "Stops Windows from appending ' - Shortcut' when creating new shortcut files.",
                TechnicalDetails = @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates -> ShortcutNameTemplate = ""%s.lnk""",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string v = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate");
                    return v == "%s.lnk" ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate", "%s.lnk");
                    return new ActionResult(true, "Kısayol isim şablonu temizlendi (%s.lnk).", "Shortcut naming suffix removed (%s.lnk).");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\NamingTemplates", "ShortcutNameTemplate");
                    return new ActionResult(true, "Kısayol isim şablonu varsayılana döndürüldü.", "Shortcut naming template restored to default.");
                }
            });

            // 9. Menu & Hover Delay
            list.Add(new TweakDefinition
            {
                Id = "ui_menu_delay",
                NameTr = "Menü Açılış ve Fare Üzerine Gelme Gecikmesini Azalt",
                NameEn = "Reduce Menu Show & Mouse Hover Delay",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Alt menülerin açılış gecikmesini 0ms ve araç ipucu bekleme süresini 20ms yaparak arayüzün daha akıcı hissedilmesini sağlar.",
                DescriptionEn = "Sets menu popup delay to 0ms and tooltip hover delay to 20ms for snappier UI responsiveness.",
                TechnicalDetails = @"HKCU\Control Panel\Desktop -> MenuShowDelay=""0"", MouseHoverTime=""20""",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string m = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay");
                    string h = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MouseHoverTime");
                    if (m == "0" && h == "20") return TweakState.Applied;
                    if (m == "0" || h == "20") return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MouseHoverTime", "20");
                    return new ActionResult(true, "Menü ve hover gecikmeleri düşürüldü.", "Menu and hover delays reduced.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "400");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "MouseHoverTime", "400");
                    return new ActionResult(true, "Menü gecikmeleri 400ms varsayılanına döndürüldü.", "Menu delays restored to 400ms default.");
                }
            });

            // 10. Visual Effects
            list.Add(new TweakDefinition
            {
                Id = "ui_visual_fx",
                NameTr = "Performans Odaklı Görsel Efektler (Yazı Tipi Yumuşatmalı)",
                NameEn = "Performance Visual Effects (Keep Font Smoothing)",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Görev çubuğu ve pencere küçültme animasyonlarını kapatırken ClearType yazı tipi yumuşatmayı ve sürüklerken pencere içeriğini korur.",
                DescriptionEn = "Disables window minimize and taskbar animations while preserving ClearType font smoothing and drag contents.",
                TechnicalDetails = "TaskbarAnimations=0, MinAnimate=0, EnableAeroPeek=0, FontSmoothing=2, VisualFXSetting=3",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? ta = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations");
                    string ma = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate");
                    int? peek = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\DWM", "EnableAeroPeek");
                    if (ta == 0 && ma == "0" && peek == 0) return TweakState.Applied;
                    if (ta == 0 || ma == "0") return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "FontSmoothing", "2");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop", "DragFullWindows", "1");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0");
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 3);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\DWM", "EnableAeroPeek", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\DWM", "AlwaysHibernateThumbnails", 0);
                    return new ActionResult(true, "Performans odaklı görsel efektler uygulandı.", "Performance visual effects applied.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "1");
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\DWM", "EnableAeroPeek", 1);
                    return new ActionResult(true, "Görsel efektler varsayılana döndürüldü.", "Visual effects restored to default.");
                }
            });

            // 11. Wallpaper Compression
            list.Add(new TweakDefinition
            {
                Id = "ui_wallpaper_quality",
                NameTr = "Masaüstü Duvar Kağıdı JPEG Sıkıştırmasını Kaldır (%100)",
                NameEn = "Disable Desktop Wallpaper JPEG Compression (100%)",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un duvar kağıdı ayarlarken görselleri %85 kaliteye düşürerek bozmasını engeller.",
                DescriptionEn = "Stops Windows from compressing desktop wallpaper images down to 85% JPEG quality.",
                TechnicalDetails = @"HKCU\Control Panel\Desktop -> JPEGImportQuality = 100",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Control Panel\Desktop", "JPEGImportQuality");
                    return v == 100 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Control Panel\Desktop", "JPEGImportQuality", 100);
                    return new ActionResult(true, "Duvar kağıdı kalitesi %100 olarak ayarlandı.", "Wallpaper quality set to 100%.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Control Panel\Desktop", "JPEGImportQuality");
                    return new ActionResult(true, "Duvar kağıdı sıkıştırması varsayılana döndürüldü.", "Wallpaper compression restored to default.");
                }
            });

            // 12. Sticky Keys & Accessibility Prompts
            list.Add(new TweakDefinition
            {
                Id = "ui_sticky_keys",
                NameTr = "Yapışkan Tuşlar (5x Shift) ve Erişilebilirlik Kısayollarını Kapat",
                NameEn = "Disable Sticky Keys (5x Shift) & Accessibility Hotkeys",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Oyun sırasında 5 kez Shift'e basıldığında çıkan Yapışkan Tuşlar penceresini ve filtre/geçiş tuşu kısayollarını kapatır.",
                DescriptionEn = "Prevents the Sticky Keys popup when pressing Shift 5 times during gaming.",
                TechnicalDetails = @"HKCU\Control Panel\Accessibility\{StickyKeys,ToggleKeys,Keyboard Response,MouseKeys,HighContrast} -> Flags = ""0"" (REG_SZ)",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string s = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags");
                    string t = SystemEngine.ReadRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\ToggleKeys", "Flags");
                    if (s == "0" && t == "0") return TweakState.Applied;
                    if (s == "0" || t == "0") return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\ToggleKeys", "Flags", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\Keyboard Response", "Flags", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\MouseKeys", "Flags", "0");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\HighContrast", "Flags", "0");
                    return new ActionResult(true, "Yapışkan tuşlar ve erişilebilirlik kısayolları kapatıldı (REG_SZ).", "Sticky Keys and accessibility hotkeys disabled (REG_SZ).");
                },
                Revert = ctx =>
                {
                    if (SnapshotManager.HasRegistryBaselineForTweak("ui_sticky_keys"))
                    {
                        SnapshotManager.RestoreTweakFromBaseline("ui_sticky_keys");
                        return new ActionResult(true, "Tüm 5 erişilebilirlik anahtarı (REG_SZ) yedeklenen orijinal değerlere döndürüldü.", "All 5 accessibility keys (REG_SZ) restored from baseline snapshot.");
                    }
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\StickyKeys", "Flags", "510");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\ToggleKeys", "Flags", "62");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\Keyboard Response", "Flags", "126");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\MouseKeys", "Flags", "62");
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, @"Control Panel\Accessibility\HighContrast", "Flags", "126");
                    return new ActionResult(true, "Tüm 5 erişilebilirlik kısayolu (REG_SZ) varsayılana döndürüldü.", "All 5 accessibility hotkeys (REG_SZ) restored to defaults.");
                }
            });

            // 13. Widgets / News & Interests
            list.Add(new TweakDefinition
            {
                Id = "ui_widgets",
                NameTr = "Görev Çubuğu Widget'lar (Haberler ve İlgi Alanları) Kapat",
                NameEn = "Disable Taskbar Widgets (News & Interests)",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Görev çubuğunda arka plan web içeriği çeken Widget'lar ve Haber Akışı panelini ilke seviyesinde kapatır.",
                DescriptionEn = "Disables the Widgets / News & Interests web panel on the taskbar via system policy.",
                TechnicalDetails = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\Windows Feeds\EnableFeeds=0, Policies\Microsoft\Dsh\AllowNewsAndInterests=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? f = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds");
                    int? d = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests");
                    if (f == 0 && d == 0) return TweakState.Applied;
                    if (f == 0 || d == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0);
                    return new ActionResult(true, "Görev çubuğu Widget'lar ve Haberler kapatıldı.", "Taskbar Widgets and News feeds disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests");
                    return new ActionResult(true, "Widget'lar varsayılana döndürüldü.", "Taskbar Widgets restored to default.");
                }
            });

            // 14. Snap Layouts Flyout
            list.Add(new TweakDefinition
            {
                Id = "ui_snap_layouts",
                NameTr = "Pencere Tutturma (Snap Assist) Açılır Düzen Menüsünü Kapat",
                NameEn = "Disable Snap Layouts Hover Flyout",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Pencere büyütme düğmesinin üzerine gelindiğinde veya pencere sürüklenirken açılan Snap Layouts düzen kutusunu kapatır.",
                DescriptionEn = "Disables the Snap Layouts hover flyout on maximize buttons and top-edge drag Snap Bar.",
                TechnicalDetails = @"Explorer\Advanced -> EnableSnapAssistFlyout=0, EnableSnapBar=0",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? f = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapAssistFlyout");
                    int? b = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapBar");
                    if (f == 0 && b == 0) return TweakState.Applied;
                    if (f == 0 || b == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapAssistFlyout", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapBar", 0);
                    return new ActionResult(true, "Snap Layouts açılır menüsü kapatıldı.", "Snap Layouts flyout disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapAssistFlyout", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "EnableSnapBar", 1);
                    return new ActionResult(true, "Snap Layouts açılır menüsü etkinleştirildi.", "Snap Layouts flyout re-enabled.");
                }
            });

            // 15. Verbose Status Messages
            list.Add(new TweakDefinition
            {
                Id = "ui_verbose_status",
                NameTr = "Ayrıntılı Açılış, Kapanış ve Güncelleme Durum Mesajlarını Aç",
                NameEn = "Enable Verbose Boot, Shutdown & Logon Status Messages",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows açılırken veya kapanırken yalnızca 'Lütfen bekleyin' yerine o anda çalışan servis ve işlem bilgisini ayrıntılı gösterir.",
                DescriptionEn = "Displays detailed service and initialization status messages during Windows startup, logon, and shutdown.",
                TechnicalDetails = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System -> verbosestatus = 1",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "verbosestatus");
                    return v == 1 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "verbosestatus", 1);
                    return new ActionResult(true, "Ayrıntılı durum mesajları etkinleştirildi.", "Verbose status messages enabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "verbosestatus");
                    return new ActionResult(true, "Ayrıntılı durum mesajları kapatıldı.", "Verbose status messages disabled.");
                }
            });

            // 16. Edge Swipe
            list.Add(new TweakDefinition
            {
                Id = "ui_edge_swipe",
                NameTr = "Ekran Kenarı Kaydırma (Edge Swipe) Hareketlerini Kapat",
                NameEn = "Disable Screen Edge Swipe Gestures",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Tam ekran uygulamalarda ve dokunmatik/touchpad cihazlarda ekran kenarından yanlışlıkla sistem panellerinin açılmasını engeller.",
                DescriptionEn = "Prevents accidental system UI panels from appearing when swiping from screen edges.",
                TechnicalDetails = @"HKLM\Software\Policies\Microsoft\Windows\EdgeUI -> AllowEdgeSwipe = 0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\EdgeUI", "AllowEdgeSwipe");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\EdgeUI", "AllowEdgeSwipe", 0);
                    return new ActionResult(true, "Ekran kenarı kaydırma (Edge Swipe) kapatıldı.", "Screen edge swipe disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\EdgeUI", "AllowEdgeSwipe");
                    return new ActionResult(true, "Ekran kenarı kaydırma varsayılana döndürüldü.", "Edge swipe restored to default.");
                }
            });

            // 17. Run With Priority Context Menu
            list.Add(new TweakDefinition
            {
                Id = "ui_run_with_priority",
                NameTr = ".exe Sağ Tık Menüsüne 'Öncelikle Çalıştır' (CPU Priority) Ekle",
                NameEn = "Add 'Run With Priority' to .exe Context Menu",
                Category = TweakCategory.Interface,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Çalıştırılabilir (.exe) dosyalara sağ tıkladığınızda doğrudan High, Above Normal veya Realtime CPU önceliğiyle başlatma alt menüsü ekler.",
                DescriptionEn = "Adds a 'Priority' submenu when right-clicking .exe files to launch directly with High, Above Normal, or Realtime priority.",
                TechnicalDetails = @"HKLM\SOFTWARE\Classes\exefile\Shell\Priority\shell\{001..006}flyout",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    return SystemEngine.RegKeyExists(RegistryHive.LocalMachine, @"SOFTWARE\Classes\exefile\Shell\Priority\shell\002flyout")
                        ? TweakState.Applied
                        : TweakState.Default;
                },
                Apply = ctx =>
                {
                    string root = @"SOFTWARE\Classes\exefile\Shell\Priority";
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, root, "MUIVerb", "Priority");
                    SystemEngine.WriteRegString(RegistryHive.LocalMachine, root, "SubCommands", string.Empty);

                    string[,] items = new string[,]
                    {
                        { "001flyout", "Realtime", "powershell -NoProfile -Command \"Start-Process cmd -ArgumentList '/c start \\\"\\\" /Realtime \\\"%1\\\"' -Verb RunAs\"" },
                        { "002flyout", "High", "cmd /c start \"\" /High \"%1\"" },
                        { "003flyout", "Above normal", "cmd /c start \"\" /AboveNormal \"%1\"" },
                        { "004flyout", "Normal", "cmd /c start \"\" /Normal \"%1\"" },
                        { "005flyout", "Below normal", "cmd /c start \"\" /BelowNormal \"%1\"" },
                        { "006flyout", "Low", "cmd /c start \"\" /Low \"%1\"" }
                    };

                    for (int i = 0; i < 6; i++)
                    {
                        string itemKey = root + @"\shell\" + items[i, 0];
                        SystemEngine.WriteRegString(RegistryHive.LocalMachine, itemKey, "", items[i, 1]);
                        SystemEngine.WriteRegString(RegistryHive.LocalMachine, itemKey + @"\command", "", items[i, 2]);
                    }
                    return new ActionResult(true, ".exe sağ tık menüsüne 'Priority' alt menüsü eklendi.", "Added 'Priority' submenu to .exe context menu.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegTree(RegistryHive.LocalMachine, @"SOFTWARE\Classes\exefile\Shell\Priority");
                    return new ActionResult(true, ".exe sağ tık menüsünden 'Priority' kaldırıldı.", "Removed 'Priority' submenu from .exe context menu.");
                }
            });
        }

        private static void AddPrivacyTweaks(List<TweakDefinition> list)
        {
            // 1. Telemetry Policy
            list.Add(new TweakDefinition
            {
                Id = "priv_telemetry",
                NameTr = "Windows Telemetri ve Tanılama Verilerini Kapat",
                NameEn = "Disable Windows Telemetry & Diagnostic Data",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows'un Microsoft sunucularına tanılama ve kullanım telemetrisi göndermesini Grup İlkesi seviyesinde sıfıra indirir.",
                DescriptionEn = "Sets Windows telemetry policies to minimal/off to prevent diagnostic usage uploads.",
                TechnicalDetails = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection -> AllowTelemetry = 0, DoNotShowFeedbackNotifications = 1",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", 0);
                    return new ActionResult(true, "Windows telemetri ilkesi kapatıldı (AllowTelemetry=0).", "Windows telemetry policy disabled (AllowTelemetry=0).");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry");
                    return new ActionResult(true, "Telemetri ilkesi varsayılana döndürüldü.", "Telemetry policy restored to default.");
                }
            });

            // 2. Microsoft Copilot
            list.Add(new TweakDefinition
            {
                Id = "priv_copilot",
                NameTr = "Microsoft Copilot'u Devre Dışı Bırak",
                NameEn = "Disable Microsoft Copilot",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows görev çubuğu ve sistem entegrasyonundaki Copilot yapay zeka asistanını ilke düzeyinde kapatır.",
                DescriptionEn = "Turns off Windows Copilot integration at the user and machine policy level.",
                TechnicalDetails = @"HKCU & HKLM\Software\Policies\Microsoft\Windows\WindowsCopilot -> TurnOffWindowsCopilot = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? cu = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
                    int? lm = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
                    if (cu == 1 && lm == 1) return TweakState.Applied;
                    if (cu == 1 || lm == 1) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1);
                    if (ctx.IsAdmin) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1);
                    return new ActionResult(true, "Microsoft Copilot devre dışı bırakıldı.", "Microsoft Copilot disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
                    if (ctx.IsAdmin) SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot");
                    return new ActionResult(true, "Microsoft Copilot ilkesi kaldırıldı.", "Microsoft Copilot policy removed.");
                }
            });

            // 3. Windows Recall
            list.Add(new TweakDefinition
            {
                Id = "priv_recall",
                NameTr = "Windows Recall (AI Ekran Görüntüsü Kaydı) Kapat",
                NameEn = "Disable Windows Recall (AI Snapshots)",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows 11 24H2+ sistemlerde ekran görüntüsü ve etkinlik analizi yapan Recall özelliğini ilke üzerinden engeller.",
                DescriptionEn = "Disables Windows Recall AI screenshot and activity analysis via WindowsAI policy.",
                TechnicalDetails = @"HKCU & HKLM\Software\Policies\Microsoft\Windows\WindowsAI -> DisableAIDataAnalysis = 1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? cu = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis");
                    int? lm = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis");
                    if (cu == 1 || lm == 1) return (cu == 1 && lm == 1) ? TweakState.Applied : TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1);
                    if (ctx.IsAdmin) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1);
                    return new ActionResult(true, "Windows Recall (AI Data Analysis) kapatıldı.", "Windows Recall (AI Data Analysis) disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis");
                    if (ctx.IsAdmin) SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis");
                    return new ActionResult(true, "Windows Recall ilkesi varsayılana döndürüldü.", "Windows Recall policy restored to default.");
                }
            });

            // 4. Bing Search in Start Menu
            list.Add(new TweakDefinition
            {
                Id = "priv_bing_search",
                NameTr = "Başlat Menüsü Bing Web Araması ve Önerileri Kapat",
                NameEn = "Disable Start Menu Bing Web Search & Suggestions",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Başlat menüsüne yazdığınız yerel arama sorgularının Bing'e gönderilmesini ve arama kutusu önerilerini kapatır.",
                DescriptionEn = "Keeps Start Menu searches strictly local and disables Bing web queries and search box suggestions.",
                TechnicalDetails = @"Search\BingSearchEnabled=0, Policies\Windows\Explorer\DisableSearchBoxSuggestions=1",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? b = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled");
                    int? s = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
                    if (b == 0 && s == 1) return TweakState.Applied;
                    if (b == 0 || s == 1) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "CortanaConsent", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);
                    return new ActionResult(true, "Bing web araması ve önerileri kapatıldı.", "Bing web search and suggestions disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 1);
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions");
                    return new ActionResult(true, "Başlat menüsü web araması varsayılana döndürüldü.", "Start Menu web search restored to default.");
                }
            });

            // 5. Advertising ID
            list.Add(new TweakDefinition
            {
                Id = "priv_ad_id",
                NameTr = "Reklam Kimliği ve Kişiselleştirilmiş Deneyimleri Kapat",
                NameEn = "Disable Advertising ID & Tailored Experiences",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Uygulamaların reklam takibi için Reklam Kimliğinizi kullanmasını ve tanılama verilerine dayalı özelleştirilmiş reklamları kapatır.",
                DescriptionEn = "Blocks apps from using your Advertising ID and turns off tailored diagnostic advertising.",
                TechnicalDetails = @"AdvertisingInfo\Enabled=0, Privacy\TailoredExperiencesWithDiagnosticDataEnabled=0",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? ad = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
                    int? te = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled");
                    if (ad == 0 && te == 0) return TweakState.Applied;
                    if (ad == 0 || te == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1);
                    if (ctx.IsAdmin) SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1);
                    return new ActionResult(true, "Reklam Kimliği ve kişiselleştirilmiş deneyimler kapatıldı.", "Advertising ID and tailored experiences disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 1);
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData");
                    if (ctx.IsAdmin) SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"Software\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy");
                    return new ActionResult(true, "Reklam ayarları varsayılana döndürüldü.", "Advertising settings restored to default.");
                }
            });

            // 6. Content Delivery & Bloatware Auto-install
            string[] cdmValues = new string[]
            {
                "ContentDeliveryAllowed", "FeatureManagementEnabled", "SubscribedContentEnabled",
                "OemPreInstalledAppsEnabled", "PreInstalledAppsEnabled", "PreInstalledAppsEverEnabled",
                "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled",
                "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-310093Enabled"
            };
            list.Add(new TweakDefinition
            {
                Id = "priv_content_delivery",
                NameTr = "Sessiz Bloatware Kurulumu ve Kilit Ekranı Önerilerini Kapat",
                NameEn = "Disable Silent Bloatware Installs & Spotlight Suggestions",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows ContentDeliveryManager üzerinden reklam uygulamalarının otomatik yüklenmesini, Başlat ve kilit ekranı önerilerini durdurur.",
                DescriptionEn = "Stops silent installation of promoted apps and disables Start/Lock Screen promotional suggestions.",
                TechnicalDetails = @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager -> SilentInstalledAppsEnabled=0, ContentDeliveryAllowed=0",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    int? silent = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, key, "SilentInstalledAppsEnabled");
                    int? allowed = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, key, "ContentDeliveryAllowed");
                    int? pane = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, key, "SystemPaneSuggestionsEnabled");
                    if (silent == 0 && allowed == 0 && pane == 0) return TweakState.Applied;
                    if (silent == 0 || allowed == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    foreach (string name in cdmValues) SystemEngine.WriteRegDword(RegistryHive.CurrentUser, key, name, 0);
                    return new ActionResult(true, "ContentDeliveryManager reklam ve sessiz kurulumlar kapatıldı.", "ContentDeliveryManager ads and silent installs disabled.");
                },
                Revert = ctx =>
                {
                    string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, key, "ContentDeliveryAllowed", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, key, "SilentInstalledAppsEnabled", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, key, "SystemPaneSuggestionsEnabled", 1);
                    return new ActionResult(true, "ContentDeliveryManager varsayılana döndürüldü.", "ContentDeliveryManager restored to default.");
                }
            });

            // 7. Error Reporting & Feedback
            list.Add(new TweakDefinition
            {
                Id = "priv_error_reporting",
                NameTr = "Windows Hata Raporlama (WER) ve Geri Bildirim İsteklerini Kapat",
                NameEn = "Disable Windows Error Reporting (WER) & Feedback Prompts",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Uygulama çökmelerinde Microsoft'a hata raporu gönderilmesini ve geri bildirim bildirimlerini kapatır.",
                DescriptionEn = "Disables automatic crash dump uploads via WER and silences Windows feedback prompts.",
                TechnicalDetails = @"Policies\Windows\Windows Error Reporting\Disabled=1, Siuf\Rules\NumberOfSIUFInPeriod=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? cuWer = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled");
                    int? siuf = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod");
                    if (cuWer == 1 && siuf == 0) return TweakState.Applied;
                    if (cuWer == 1 || siuf == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0);
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Siuf\Rules", "PeriodInNanoSeconds");
                    if (ctx.IsAdmin)
                    {
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1);
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "DontSendAdditionalData", 1);
                    }
                    return new ActionResult(true, "WER hata raporlama ve geri bildirim istekleri kapatıldı.", "WER error reporting and feedback prompts disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled");
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod");
                    if (ctx.IsAdmin)
                    {
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled");
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "DontSendAdditionalData");
                    }
                    return new ActionResult(true, "Hata raporlama ayarları varsayılana döndürüldü.", "Error reporting settings restored to default.");
                }
            });

            // 8. Activity History
            list.Add(new TweakDefinition
            {
                Id = "priv_activity_history",
                NameTr = "Etkinlik Geçmişi ve Uygulama Başlatma Takibini Kapat",
                NameEn = "Disable Activity History & App Launch Tracking",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Windows Zaman Çizelgesi / Etkinlik Akışı toplanmasını ve başlatılan uygulamaların Başlat menüsü için izlenmesini kapatır.",
                DescriptionEn = "Stops Windows Activity Feed collection/uploads and disables app-launch tracking.",
                TechnicalDetails = @"Policies\Windows\System -> EnableActivityFeed=0, PublishUserActivities=0 | Explorer\Advanced\Start_TrackProgs=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? feed = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed");
                    int? track = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs");
                    if (feed == 0 && track == 0) return TweakState.Applied;
                    if (feed == 0 || track == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 0);
                    if (ctx.IsAdmin)
                    {
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0);
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0);
                        SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0);
                    }
                    return new ActionResult(true, "Etkinlik geçmişi ve uygulama takibi kapatıldı.", "Activity history and app tracking disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_TrackProgs", 1);
                    if (ctx.IsAdmin)
                    {
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed");
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities");
                        SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities");
                    }
                    return new ActionResult(true, "Etkinlik geçmişi varsayılana döndürüldü.", "Activity history restored to default.");
                }
            });

            // 9. NVIDIA & Office Telemetry
            list.Add(new TweakDefinition
            {
                Id = "priv_nvidia_office_tel",
                NameTr = "NVIDIA Denetim Masası ve Office Telemetrisini Kapat",
                NameEn = "Disable NVIDIA Control Panel & Office Telemetry",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "NVIDIA Kontrol Paneli kullanım verisi paylaşımını ve Microsoft Office 16.0 müşteri telemetri politikalarını kapatır.",
                DescriptionEn = "Opts out of NVIDIA Control Panel usage collection and Microsoft Office client telemetry.",
                TechnicalDetails = @"NVControlPanel2\Client\OptInOrOutPreference=0 | office\16.0\common\sendcustomerdata=0",
                RequiresReboot = false,
                RequiresAdmin = false,
                CheckState = ctx =>
                {
                    int? nv = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\NVIDIA Corporation\NVControlPanel2\Client", "OptInOrOutPreference");
                    int? off = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common", "sendcustomerdata");
                    if (nv == 0 && off == 0) return TweakState.Applied;
                    if (nv == 0 || off == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\NVIDIA Corporation\NVControlPanel2\Client", "OptInOrOutPreference", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common", "sendcustomerdata", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common", "qmenable", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\common\clienttelemetry", "sendtelemetry", 3);
                    return new ActionResult(true, "NVIDIA ve Office telemetri kayıtları kapatıldı.", "NVIDIA and Office telemetry disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\NVIDIA Corporation\NVControlPanel2\Client", "OptInOrOutPreference");
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common", "sendcustomerdata");
                    SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, @"Software\Policies\Microsoft\office\16.0\common", "qmenable");
                    return new ActionResult(true, "NVIDIA ve Office telemetri kayıtları varsayılana döndürüldü.", "NVIDIA and Office telemetry restored to default.");
                }
            });

            // 10. Location & Find My Device
            list.Add(new TweakDefinition
            {
                Id = "priv_location",
                NameTr = "Konum Servisleri ve 'Cihazımı Bul' Takibini Kapat",
                NameEn = "Disable Location Tracking & Find My Device",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Coğrafi Konum Hizmetini (lfsvc) devre dışı bırakır ve 'Cihazımı Bul' konum senkronizasyon politikalarını kapatır.",
                DescriptionEn = "Disables the Geolocation Service (lfsvc) and turns off Find My Device location synchronization.",
                TechnicalDetails = @"Service lfsvc Start=4 | Policies\Microsoft\FindMyDevice -> AllowFindMyDevice=0, LocationSyncEnabled=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? svc = SystemEngine.GetServiceStartMode("lfsvc");
                    int? fmd = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "AllowFindMyDevice");
                    if (svc == 4 && fmd == 0) return TweakState.Applied;
                    if (svc == 4 || fmd == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.SetServiceStartMode("lfsvc", 4, true, false);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "AllowFindMyDevice", 0);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "LocationSyncEnabled", 0);
                    SystemEngine.WriteRegDword(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "ShowGlobalPrompts", 0);
                    return new ActionResult(true, "Konum servisi ve Cihazımı Bul kapatıldı.", "Location tracking and Find My Device disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.SetServiceStartMode("lfsvc", 3, false, false);
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "AllowFindMyDevice");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\FindMyDevice", "LocationSyncEnabled");
                    return new ActionResult(true, "Konum servisleri varsayılana döndürüldü.", "Location services restored to default.");
                }
            });

            // 11. Phone Link / Mobile Devices Sync
            list.Add(new TweakDefinition
            {
                Id = "priv_phonelink",
                NameTr = "Telefon Bağlantısı (Phone Link) ve Mobil Cihaz Eşitlemeyi Kapat",
                NameEn = "Disable Phone Link & Mobile Device Sync",
                Category = TweakCategory.Privacy,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Mobil cihaz eşleştirme ve Telefon Bağlantısı arka plan senkronizasyonunu ilke düzeyinde devre dışı bırakır.",
                DescriptionEn = "Disables Phone Link and mobile device cross-device sync policies.",
                TechnicalDetails = @"Policies\System\NoConnectedUser=1, Policies\Windows\System\EnableMmx=0",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? ncu = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "NoConnectedUser");
                    int? mmx = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableMmx");
                    if (ncu == 1 && mmx == 0) return TweakState.Applied;
                    if (ncu == 1 || mmx == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "NoConnectedUser", 1);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableMmx", 0);
                    return new ActionResult(true, "Telefon Bağlantısı ve mobil cihaz eşitleme kapatıldı.", "Phone Link and mobile device sync disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "NoConnectedUser");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableMmx");
                    return new ActionResult(true, "Telefon Bağlantısı ilkesi varsayılana döndürüldü.", "Phone Link policy restored to default.");
                }
            });
        }

        private static void AddServiceAndSecurityTweaks(List<TweakDefinition> list)
        {
            // 1. SysMain
            list.Add(CreateServiceTweak(
                "svc_sysmain",
                "SysMain (Superfetch) Hizmetini Devre Dışı Bırak",
                "Disable SysMain (Superfetch) Service",
                RiskLevel.Safe,
                "SSD/NVMe sistemlerde gereksiz arka plan önbellekleme yaparak disk ve RAM kullanımı oluşturan SysMain servisini kapatır.",
                "Disables SysMain background memory preloading which is unnecessary on fast NVMe/SSD drives.",
                "SysMain",
                4,
                2
            ));

            // 2. WSearch
            list.Add(CreateServiceTweak(
                "svc_search",
                "Windows Search (Arama Dizinleme) Hizmetini Devre Dışı Bırak",
                "Disable Windows Search Indexing (WSearch)",
                RiskLevel.Moderate,
                "Sürekli dosya içeriklerini indeksleyerek disk I/O yükü oluşturan WSearch servisini kapatır.",
                "Stops the WSearch indexing service to reduce constant background disk I/O.",
                "WSearch",
                4,
                2
            ));

            // 3. DiagTrack
            list.Add(CreateServiceTweak(
                "svc_diagtrack",
                "Bağlı Kullanıcı Deneyimleri ve Telemetri (DiagTrack) Hizmetini Kapat",
                "Disable Telemetry Service (DiagTrack)",
                RiskLevel.Safe,
                "Microsoft'a arka planda tanılama ve kullanım telemetrisi toplayıp ileten DiagTrack servisini tamamen devre dışı bırakır.",
                "Completely disables the Connected User Experiences and Telemetry background service.",
                "DiagTrack",
                4,
                2
            ));

            // 4. Print Spooler
            list.Add(CreateServiceTweak(
                "svc_spooler",
                "Yazdırma Biriktiricisi (Spooler) Hizmetini Devre Dışı Bırak",
                "Disable Print Spooler Service",
                RiskLevel.Moderate,
                "Fiziksel veya PDF yazıcı kullanmıyorsanız bellekte sürekli çalışan yazdırma servisini ve saldırı yüzeyini kapatır.",
                "Disables the Print Spooler service if you do not use physical or PDF printers.",
                "Spooler",
                4,
                2
            ));

            // 5. MapsBroker
            list.Add(CreateServiceTweak(
                "svc_mapsbroker",
                "İndirilen Haritalar Yöneticisi (MapsBroker) Hizmetini Kapat",
                "Disable Downloaded Maps Manager (MapsBroker)",
                RiskLevel.Safe,
                "Windows Haritalar uygulamasının çevrimdışı harita güncelleme servisini devre dışı bırakır.",
                "Disables the offline Windows Maps background service.",
                "MapsBroker",
                4,
                2
            ));

            // 6. VBS (Core Isolation)
            list.Add(new TweakDefinition
            {
                Id = "sec_vbs",
                NameTr = "Çekirdek Yalıtımı / Sanallaştırma Tabanlı Güvenlik (VBS) Kapat",
                NameEn = "Disable Virtualization-Based Security (VBS / Core Isolation)",
                Category = TweakCategory.Services,
                Risk = RiskLevel.Advanced,
                DescriptionTr = "Oyun performansını %5-%15 artırabilen ancak çekirdek bellek bütünlüğü korumasını (HVCI/VBS) kapatan gelişmiş sistem ayarıdır.",
                DescriptionEn = "Can boost gaming FPS by 5-15% at the cost of disabling hypervisor memory integrity (HVCI/VBS).",
                TechnicalDetails = @"HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard -> EnableVirtualizationBasedSecurity = 0",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity");
                    int? hvci = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled");
                    if (v == 0 && (hvci == null || hvci == 0)) return TweakState.Applied;
                    if (v == 0) return TweakState.Partial;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0);
                    return new ActionResult(true, "VBS ve HVCI kapatıldı (Yeniden başlatma gerekir).", "VBS and HVCI disabled (Reboot required).");
                },
                Revert = ctx =>
                {
                    if (SnapshotManager.HasRegistryBaselineForTweak("sec_vbs"))
                    {
                        SnapshotManager.RestoreTweakFromBaseline("sec_vbs");
                        return new ActionResult(true, "VBS ve HVCI kaydedilen orijinal sistem durumuna döndürüldü.", "VBS and HVCI restored to saved baseline state.");
                    }
                    return new ActionResult(
                        true,
                        "Önceden kaydedilmiş VBS yedeği bulunamadı; sistem güvenliği için VBS zorla etkinleştirilmedi (mevcut durum korundu).",
                        "No prior VBS baseline snapshot found; VBS was not force-enabled (existing state preserved)."
                    );
                }
            });

            // 7. Spectre / Meltdown
            list.Add(new TweakDefinition
            {
                Id = "sec_spectre_meltdown",
                NameTr = "CPU Donanım Azaltmalarını (Spectre & Meltdown) Kapat",
                NameEn = "Disable CPU Mitigations (Spectre & Meltdown)",
                Category = TweakCategory.Services,
                Risk = RiskLevel.Advanced,
                DescriptionTr = "CPU spekülatif yürütme güvenlik yamalarını devre dışı bırakarak oyun odaklı sistemlerde I/O ve sistem çağrısı gecikmesini azaltır.",
                DescriptionEn = "Disables speculative execution mitigations to reduce syscall/I/O overhead at reduced security isolation.",
                TechnicalDetails = @"Memory Management -> FeatureSettingsOverride=3, FeatureSettingsOverrideMask=3",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
                    int? ov = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, mm, "FeatureSettingsOverride");
                    int? mask = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, mm, "FeatureSettingsOverrideMask");
                    if (ov == 3 && mask == 3) return TweakState.Applied;
                    return TweakState.Default;
                },
                Apply = ctx =>
                {
                    string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, mm, "FeatureSettingsOverride", 3);
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, mm, "FeatureSettingsOverrideMask", 3);
                    return new ActionResult(true, "Spectre/Meltdown azaltmaları kapatıldı.", "Spectre/Meltdown mitigations disabled.");
                },
                Revert = ctx =>
                {
                    string mm = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, mm, "FeatureSettingsOverride");
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, mm, "FeatureSettingsOverrideMask");
                    return new ActionResult(true, "Spectre/Meltdown azaltmaları varsayılana döndürüldü.", "Spectre/Meltdown mitigations restored to default.");
                }
            });

            // 8. FTH
            list.Add(new TweakDefinition
            {
                Id = "sec_fth",
                NameTr = "Hata Toleranslı Yığın (Fault Tolerant Heap - FTH) Kapat",
                NameEn = "Disable Fault Tolerant Heap (FTH)",
                Category = TweakCategory.Services,
                Risk = RiskLevel.Safe,
                DescriptionTr = "Sık çöken uygulamalar için Windows'un otomatik devreye soktuğu ve bellek performansını düşürebilen FTH mekanizmasını kapatır.",
                DescriptionEn = "Disables Windows Fault Tolerant Heap shimming which can degrade application memory allocation performance.",
                TechnicalDetails = @"HKLM\SOFTWARE\Microsoft\FTH -> Enabled = 0",
                RequiresReboot = true,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\FTH", "Enabled");
                    return v == 0 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\FTH", "Enabled", 0);
                    return new ActionResult(true, "Fault Tolerant Heap (FTH) kapatıldı.", "Fault Tolerant Heap (FTH) disabled.");
                },
                Revert = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\FTH", "Enabled", 1);
                    return new ActionResult(true, "Fault Tolerant Heap (FTH) etkinleştirildi.", "Fault Tolerant Heap (FTH) enabled.");
                }
            });

            // 9. Windows Automatic Updates -> Notify Only
            list.Add(new TweakDefinition
            {
                Id = "svc_auto_updates",
                NameTr = "Otomatik Windows Güncellemelerini Yalnızca Bildirim Moduna Al",
                NameEn = "Set Automatic Windows Updates to Notify Only (No Auto-Reboot)",
                Category = TweakCategory.Services,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Windows'un arka planda izinsiz güncelleme indirip bilgisayarı yeniden başlatmasını önler; güncelleme için bildirim verir.",
                DescriptionEn = "Prevents automatic background downloads and unexpected restarts; notifies before downloading updates.",
                TechnicalDetails = @"HKLM\SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU -> AUOptions = 2",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? v = SystemEngine.ReadRegInt(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AUOptions");
                    return v == 2 ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx =>
                {
                    SystemEngine.WriteRegDword(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AUOptions", 2);
                    return new ActionResult(true, "Otomatik güncellemeler yalnızca bildirim moduna (AUOptions=2) alındı.", "Windows Updates set to notify-only mode (AUOptions=2).");
                },
                Revert = ctx =>
                {
                    SystemEngine.DeleteRegValue(RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "AUOptions");
                    return new ActionResult(true, "Windows Update ayarı varsayılana döndürüldü.", "Windows Update policy restored to default.");
                }
            });

            // 10. Bluetooth Services
            string[] btSvcs = new string[] { "bthserv", "BTAGService", "BthAvctpSvc" };
            list.Add(new TweakDefinition
            {
                Id = "svc_bluetooth",
                NameTr = "Bluetooth Arka Plan Hizmetlerini Devre Dışı Bırak",
                NameEn = "Disable Bluetooth Background Services",
                Category = TweakCategory.Services,
                Risk = RiskLevel.Moderate,
                DescriptionTr = "Bluetooth kulaklık veya çevre birimi kullanmayan masaüstü sistemlerde Bluetooth servislerini kapatır.",
                DescriptionEn = "Disables Bluetooth support services on systems that do not use Bluetooth peripherals.",
                TechnicalDetails = @"Services (bthserv, BTAGService, BthAvctpSvc) -> Start = 4",
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx => SystemEngine.CheckMultiServiceState(btSvcs, 4),
                Apply = ctx => SystemEngine.SetMultiServiceState(btSvcs, 4, true, "Bluetooth Hizmetleri", "Bluetooth Services"),
                Revert = ctx => SystemEngine.SetMultiServiceState(btSvcs, 3, false, "Bluetooth Hizmetleri", "Bluetooth Services")
            });
        }

        private static TweakDefinition CreateServiceTweak(
            string id, string nameTr, string nameEn, RiskLevel risk,
            string descTr, string descEn, string serviceName, int appliedStart, int defaultStart)
        {
            return new TweakDefinition
            {
                Id = id,
                NameTr = nameTr,
                NameEn = nameEn,
                Category = TweakCategory.Services,
                Risk = risk,
                DescriptionTr = descTr,
                DescriptionEn = descEn,
                TechnicalDetails = string.Format(@"HKLM\SYSTEM\CurrentControlSet\Services\{0} -> Start={1} (Default={2})", serviceName, appliedStart, defaultStart),
                RequiresReboot = false,
                RequiresAdmin = true,
                CheckState = ctx =>
                {
                    int? start = SystemEngine.GetServiceStartMode(serviceName);
                    if (start == null) return TweakState.Unknown;
                    return start == appliedStart ? TweakState.Applied : TweakState.Default;
                },
                Apply = ctx => SystemEngine.SetServiceStartMode(serviceName, appliedStart, true, false),
                Revert = ctx => SystemEngine.SetServiceStartMode(serviceName, defaultStart, false, false)
            };
        }
    }

    public sealed class MainWindow : Window
    {
        public const string AppVersion = "2.0.0";

        private static readonly Brush BgCanvas = FreezeBrush("#0D1117");
        private static readonly Brush BgSurface = FreezeBrush("#161B22");
        private static readonly Brush BgInteractive = FreezeBrush("#1F2631");
        private static readonly Brush BorderSubtle = FreezeBrush("#30363D");
        private static readonly Brush InkPrimary = FreezeBrush("#F0F6FC");
        private static readonly Brush InkSecondary = FreezeBrush("#B1BAC4");
        private static readonly Brush InkConsole = FreezeBrush("#79C0FF");
        private static readonly Brush AccentPrimary = FreezeBrush("#10B981");
        private static readonly Brush AppliedBg = FreezeBrush("#064E3B");
        private static readonly Brush AppliedFg = FreezeBrush("#6EE7B7");
        private static readonly Brush RiskModBg = FreezeBrush("#451A03");
        private static readonly Brush RiskModFg = FreezeBrush("#FCD34D");
        private static readonly Brush RiskAdvBg = FreezeBrush("#450A0A");
        private static readonly Brush RiskAdvFg = FreezeBrush("#FCA5A5");
        private static readonly Brush DefaultBadgeBg = FreezeBrush("#21262D");

        private static readonly Style PrimaryBtnStyle = BuildButtonStyle("#059669", "#047857");
        private static readonly Style SecondaryBtnStyle = BuildButtonStyle("#2B3442", "#354052");

        private static Style BuildButtonStyle(string hoverHex, string pressedHex)
        {
            string xaml = string.Format(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Setter Property='SnapsToDevicePixels' Value='True'/>" +
                "<Setter Property='Template'>" +
                "<Setter.Value>" +
                "<ControlTemplate TargetType='Button'>" +
                "<Border x:Name='bd' Background='{{TemplateBinding Background}}' " +
                "BorderBrush='{{TemplateBinding BorderBrush}}' " +
                "BorderThickness='{{TemplateBinding BorderThickness}}' " +
                "CornerRadius='6' Padding='{{TemplateBinding Padding}}'>" +
                "<ContentPresenter HorizontalAlignment='{{TemplateBinding HorizontalContentAlignment}}' " +
                "VerticalAlignment='{{TemplateBinding VerticalContentAlignment}}'/>" +
                "</Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsMouseOver' Value='True'>" +
                "<Setter TargetName='bd' Property='Background' Value='{0}'/>" +
                "</Trigger>" +
                "<Trigger Property='IsPressed' Value='True'>" +
                "<Setter TargetName='bd' Property='Background' Value='{1}'/>" +
                "</Trigger>" +
                "<Trigger Property='IsKeyboardFocused' Value='True'>" +
                "<Setter TargetName='bd' Property='BorderBrush' Value='#10B981'/>" +
                "</Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>" +
                "</Setter.Value>" +
                "</Setter>" +
                "</Style>",
                hoverHex,
                pressedHex
            );
            return (Style)XamlReader.Parse(xaml);
        }

        private readonly List<TweakDefinition> _allTweaks;
        private readonly Dictionary<string, TweakState> _stateCache;
        private readonly List<Button> _navButtons;
        private SystemContext _ctx;
        private UiLanguage _lang;

        private string _activeTab;
        private string _searchQuery;

        private SystemMetricsSnapshot _beforeSnapshot;
        private SystemMetricsSnapshot _afterSnapshot;
        private List<DnsBenchmarkResult> _dnsBenchResults;
        private double _bestDnsMs;
        private string _bestDnsName;
        private List<CleanupCategory> _cleanupCategories;
        private HashSet<string> _selectedCleanupIds;
        private List<StartupItem> _startupItems;
        private List<BloatAppItem> _bloatItems;
        private string _latestReleaseTag;
        private string _latestReleaseUrl;
        private bool _isBusy;

        private TextBlock _brandSubText;
        private StackPanel _contentHost;
        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private TextBox _logBox;
        private TextBlock _logTitle;
        private Button _clearLogBtn;
        private Border _adminBadge;
        private TextBlock _adminBadgeText;
        private Button _elevateBtn;
        private TextBlock _sidebarStatsText;
        private Border _busyBar;
        private TextBlock _busyText;
        private Button _updateBtn;

        private Button _langBtn;
        private Button _refreshBtn;
        private Button _restorePtBtn;
        private Button _restartExpBtn;
        private Button _exportBtn;

        public MainWindow()
        {
            _allTweaks = TweakCatalog.BuildAll();
            _stateCache = new Dictionary<string, TweakState>();
            _navButtons = new List<Button>();
            _lang = SystemEngine.LoadSavedLanguage();
            _activeTab = "overview";
            _searchQuery = string.Empty;
            _dnsBenchResults = new List<DnsBenchmarkResult>();
            _bestDnsMs = 0;
            _bestDnsName = "-";
            _cleanupCategories = new List<CleanupCategory>();
            _selectedCleanupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _startupItems = new List<StartupItem>();
            _bloatItems = new List<BloatAppItem>();
            _latestReleaseTag = string.Empty;
            _latestReleaseUrl = string.Empty;
            _isBusy = false;

            _ctx = new SystemContext();
            _ctx.IsAdmin = SystemEngine.IsAdministrator();

            Width = 1320;
            Height = 840;
            MinWidth = 1040;
            MinHeight = 680;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = BgCanvas;
            Foreground = InkPrimary;
            FontFamily = new FontFamily("Segoe UI");

            BuildShell();
            ApplyChromeTranslations();
            UpdateSidebarStats();
            RenderActiveView();

            Loaded += (s, e) =>
            {
                RefreshSystemStateAsync(true);
                CheckForUpdatesAsync();
            };

            Log(L(
                "EMR Tweak v" + AppVersion + " başlatıldı. " + _allTweaks.Count + " yerel sistem ve ağ ayarı hazır.",
                "EMR Tweak v" + AppVersion + " initialized. " + _allTweaks.Count + " native system and network tweaks ready."
            ));
        }

        private string L(string tr, string en)
        {
            return _lang == UiLanguage.EN ? en : tr;
        }

        private static Brush FreezeBrush(string hex)
        {
            Color color = (Color)ColorConverter.ConvertFromString(hex);
            SolidColorBrush b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        private void BuildShell()
        {
            Grid root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(255) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border sidebar = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 1, 0),
                Padding = new Thickness(16, 20, 16, 16)
            };
            Grid.SetColumn(sidebar, 0);

            DockPanel sideDock = new DockPanel();

            StackPanel sideTop = new StackPanel();
            DockPanel.SetDock(sideTop, Dock.Top);

            TextBlock brandTitle = new TextBlock
            {
                Text = "EMR TWEAK",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = InkPrimary
            };
            _brandSubText = new TextBlock
            {
                FontSize = 12,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 2, 0, 12)
            };

            _adminBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                BorderThickness = new Thickness(1)
            };
            _adminBadgeText = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _adminBadge.Child = _adminBadgeText;

            _elevateBtn = CreateActionButton("", false);
            _elevateBtn.Margin = new Thickness(0, 0, 0, 14);
            _elevateBtn.Click += (s, e) =>
            {
                if (SystemEngine.RestartAsAdministrator())
                {
                    if (Application.Current != null) Application.Current.Shutdown();
                }
                else
                {
                    Log(L("Yönetici yükseltme (UAC) iptal edildi.", "Administrator elevation (UAC) was canceled."));
                }
            };

            sideTop.Children.Add(brandTitle);
            sideTop.Children.Add(_brandSubText);
            sideTop.Children.Add(_adminBadge);
            sideTop.Children.Add(_elevateBtn);

            Border sideBottom = new Border
            {
                Background = BgCanvas,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12)
            };
            DockPanel.SetDock(sideBottom, Dock.Bottom);
            _sidebarStatsText = new TextBlock
            {
                FontSize = 12,
                Foreground = InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            };
            sideBottom.Child = _sidebarStatsText;

            StackPanel navPanel = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            AddNavButton(navPanel, "overview");
            AddNavButton(navPanel, "network");
            AddNavButton(navPanel, "performance");
            AddNavButton(navPanel, "interface");
            AddNavButton(navPanel, "privacy");
            AddNavButton(navPanel, "services");
            AddNavButton(navPanel, "cleanup");
            AddNavButton(navPanel, "tools");

            sideDock.Children.Add(sideTop);
            sideDock.Children.Add(sideBottom);
            sideDock.Children.Add(navPanel);
            sidebar.Child = sideDock;

            Grid rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(155) });
            Grid.SetColumn(rightGrid, 1);

            Border topBar = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 12, 20, 12)
            };
            Grid.SetRow(topBar, 0);

            Grid topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid searchWrap = new Grid { Margin = new Thickness(0, 0, 14, 0) };
            Border searchBorder = new Border
            {
                Background = BgCanvas,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6)
            };
            Grid searchInner = new Grid();
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                Foreground = InkPrimary,
                CaretBrush = InkPrimary,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchPlaceholder = new TextBlock
            {
                Foreground = InkSecondary,
                Opacity = 0.7,
                FontSize = 13,
                IsHitTestVisible = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += (s, e) =>
            {
                _searchQuery = _searchBox.Text == null ? string.Empty : _searchBox.Text.Trim();
                _searchPlaceholder.Visibility = string.IsNullOrEmpty(_searchQuery) ? Visibility.Visible : Visibility.Collapsed;
                RenderActiveView();
            };
            searchInner.Children.Add(_searchBox);
            searchInner.Children.Add(_searchPlaceholder);
            searchBorder.Child = searchInner;
            searchWrap.Children.Add(searchBorder);
            Grid.SetColumn(searchWrap, 0);

            StackPanel topActions = new StackPanel { Orientation = Orientation.Horizontal };
            Grid.SetColumn(topActions, 1);

            _updateBtn = CreateActionButton("", true);
            _updateBtn.Margin = new Thickness(0, 0, 8, 0);
            _updateBtn.Visibility = Visibility.Collapsed;
            _updateBtn.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_latestReleaseUrl))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(_latestReleaseUrl) { UseShellExecute = true });
                    }
                    catch
                    {
                    }
                }
            };

            _langBtn = CreateActionButton("", false);
            _langBtn.Margin = new Thickness(0, 0, 8, 0);
            _langBtn.Click += (s, e) =>
            {
                SetLanguage(_lang == UiLanguage.TR ? UiLanguage.EN : UiLanguage.TR);
            };

            _refreshBtn = CreateActionButton("", false);
            _refreshBtn.Margin = new Thickness(0, 0, 8, 0);
            _refreshBtn.Click += (s, e) =>
            {
                RefreshSystemStateAsync(false);
            };

            _restorePtBtn = CreateActionButton("", false);
            _restorePtBtn.Margin = new Thickness(0, 0, 8, 0);
            _restorePtBtn.Click += (s, e) =>
            {
                if (!_ctx.IsAdmin)
                {
                    Log(L("HATA: Geri yükleme noktası oluşturmak için Yönetici yetkisi gerekir.", "ERROR: Administrator rights are required to create a restore point."));
                    return;
                }
                RunBackgroundWork(
                    L("Sistem Geri Yükleme Noktası oluşturuluyor...", "Creating System Restore Point..."),
                    () => SystemEngine.CreateRestorePoint("EMR Tweak v" + AppVersion + " Backup"),
                    res =>
                    {
                        Log(res.GetMessage(_lang));
                    }
                );
            };

            _restartExpBtn = CreateActionButton("", false);
            _restartExpBtn.Margin = new Thickness(0, 0, 8, 0);
            _restartExpBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Explorer yeniden başlatılıyor...", "Restarting Explorer..."),
                    () => SystemEngine.RestartExplorer(),
                    res =>
                    {
                        Log(res.GetMessage(_lang));
                    }
                );
            };

            _exportBtn = CreateActionButton("", true);
            _exportBtn.Click += (s, e) => ExportReport();

            topActions.Children.Add(_updateBtn);
            topActions.Children.Add(_langBtn);
            topActions.Children.Add(_refreshBtn);
            topActions.Children.Add(_restorePtBtn);
            topActions.Children.Add(_restartExpBtn);
            topActions.Children.Add(_exportBtn);

            topGrid.Children.Add(searchWrap);
            topGrid.Children.Add(topActions);
            topBar.Child = topGrid;

            _busyBar = new Border
            {
                Background = AppliedBg,
                BorderBrush = AccentPrimary,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(20, 6, 20, 6),
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(_busyBar, 1);
            StackPanel busySp = new StackPanel { Orientation = Orientation.Horizontal };
            ProgressBar pb = new ProgressBar
            {
                IsIndeterminate = true,
                Width = 90,
                Height = 6,
                Foreground = AccentPrimary,
                Background = BgCanvas,
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            _busyText = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = AppliedFg,
                VerticalAlignment = VerticalAlignment.Center
            };
            busySp.Children.Add(pb);
            busySp.Children.Add(_busyText);
            _busyBar.Child = busySp;

            ScrollViewer scroller = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(24, 20, 24, 24)
            };
            Grid.SetRow(scroller, 2);
            _contentHost = new StackPanel();
            scroller.Content = _contentHost;

            Border logContainer = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 10, 16, 10)
            };
            Grid.SetRow(logContainer, 3);

            DockPanel logDock = new DockPanel();
            DockPanel logHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(logHeader, Dock.Top);

            _logTitle = new TextBlock
            {
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = InkSecondary,
                VerticalAlignment = VerticalAlignment.Center
            };
            _clearLogBtn = CreateActionButton("", false);
            _clearLogBtn.Padding = new Thickness(10, 3, 10, 3);
            _clearLogBtn.FontSize = 11;
            _clearLogBtn.Click += (s, e) => { _logBox.Clear(); };
            DockPanel.SetDock(_clearLogBtn, Dock.Right);

            logHeader.Children.Add(_clearLogBtn);
            logHeader.Children.Add(_logTitle);

            _logBox = new TextBox
            {
                IsReadOnly = true,
                Background = BgCanvas,
                Foreground = InkConsole,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(8, 6, 8, 6)
            };

            logDock.Children.Add(logHeader);
            logDock.Children.Add(_logBox);
            logContainer.Child = logDock;

            rightGrid.Children.Add(topBar);
            rightGrid.Children.Add(_busyBar);
            rightGrid.Children.Add(scroller);
            rightGrid.Children.Add(logContainer);

            root.Children.Add(sidebar);
            root.Children.Add(rightGrid);
            Content = root;
        }

        private void AddNavButton(StackPanel parent, string tabKey)
        {
            Button btn = new Button
            {
                Tag = tabKey,
                Content = string.Empty,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 2, 0, 2),
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Style = SecondaryBtnStyle
            };
            btn.Click += (s, e) =>
            {
                _activeTab = tabKey;
                if (!string.IsNullOrEmpty(_searchBox.Text))
                {
                    _searchBox.Text = string.Empty;
                }
                else
                {
                    UpdateNavStyles();
                    RenderActiveView();
                }
            };
            _navButtons.Add(btn);
            parent.Children.Add(btn);
        }

        private void SetLanguage(UiLanguage lang)
        {
            _lang = lang;
            SystemEngine.SaveLanguage(lang);
            ApplyChromeTranslations();
            UpdateSidebarStats();
            RenderActiveView();
            Log(L("Arayüz dili Türkçe olarak ayarlandı.", "Interface language switched to English."));
        }

        private void ApplyChromeTranslations()
        {
            Title = L("EMR Tweak v" + AppVersion + " — Windows & Ağ Optimizasyon Stüdyosu", "EMR Tweak v" + AppVersion + " — Windows & Network Optimization Studio");
            _brandSubText.Text = L("v" + AppVersion + " • Windows & Ağ Optimizasyonu", "v" + AppVersion + " • Windows & Network Optimization");
            _elevateBtn.Content = L("Yönetici Olarak Yeniden Başlat", "Restart as Administrator");
            _searchPlaceholder.Text = L(
                "Tüm ayarlarda ara (örn: nagle, dns, copilot, vbs, sağ tık)...",
                "Search all tweaks (e.g. nagle, dns, copilot, vbs, context menu)..."
            );
            _langBtn.Content = L("Dil: TR ⇄ EN", "Lang: EN ⇄ TR");
            _refreshBtn.Content = L("Durumları Yenile", "Refresh Status");
            _restorePtBtn.Content = L("Geri Yükleme Noktası", "Restore Point");
            _restartExpBtn.Content = L("Explorer Yenile", "Restart Explorer");
            _exportBtn.Content = L("Rapor Dışa Aktar", "Export Report");
            _logTitle.Text = L("İŞLEM GÜNLÜĞÜ (CANLI KONSOL)", "OPERATION LOG (LIVE CONSOLE)");
            _clearLogBtn.Content = L("Temizle", "Clear");
            if (!string.IsNullOrEmpty(_latestReleaseTag))
            {
                _updateBtn.Content = string.Format(L("Yeni Sürüm: {0}", "Update: {0}"), _latestReleaseTag);
            }

            foreach (Button btn in _navButtons)
            {
                string key = Convert.ToString(btn.Tag);
                switch (key)
                {
                    case "overview": btn.Content = L("Genel Bakış & Profiller", "Overview & Profiles"); break;
                    case "network": btn.Content = L("Ağ & Düşük Gecikme", "Network & Low Latency"); break;
                    case "performance": btn.Content = L("Performans & Oyun", "Performance & Gaming"); break;
                    case "interface": btn.Content = L("Windows & Arayüz", "Windows & Interface"); break;
                    case "privacy": btn.Content = L("Gizlilik & Telemetri", "Privacy & Telemetry"); break;
                    case "services": btn.Content = L("Servisler & Güvenlik", "Services & Security"); break;
                    case "cleanup": btn.Content = L("Temizlik & Başlangıç", "Cleanup & Startup"); break;
                    case "tools": btn.Content = L("Sistem Araçları & Onarım", "System Tools & Repair"); break;
                }
            }

            if (_ctx != null)
            {
                UpdateAdminBadge();
            }
            UpdateNavStyles();
        }

        private void UpdateAdminBadge()
        {
            if (_ctx.IsAdmin)
            {
                _adminBadge.Background = AppliedBg;
                _adminBadge.BorderBrush = AccentPrimary;
                _adminBadgeText.Text = L("YÖNETİCİ YETKİSİ AKTİF", "ADMINISTRATOR ACTIVE");
                _adminBadgeText.Foreground = AppliedFg;
                _elevateBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                _adminBadge.Background = RiskModBg;
                _adminBadge.BorderBrush = RiskModFg;
                _adminBadgeText.Text = L("STANDART MOD (SINIRLI)", "STANDARD MODE (LIMITED)");
                _adminBadgeText.Foreground = RiskModFg;
                _elevateBtn.Visibility = Visibility.Visible;
            }
        }

        private void UpdateNavStyles()
        {
            foreach (Button btn in _navButtons)
            {
                string key = Convert.ToString(btn.Tag);
                bool active = key == _activeTab && string.IsNullOrEmpty(_searchQuery);
                btn.Background = active ? BgInteractive : Brushes.Transparent;
                btn.BorderBrush = active ? AccentPrimary : Brushes.Transparent;
                btn.Foreground = active ? InkPrimary : InkSecondary;
            }
        }

        private Button CreateActionButton(string text, bool isPrimary)
        {
            Button btn = new Button
            {
                Content = text,
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                Background = isPrimary ? AccentPrimary : BgInteractive,
                Foreground = isPrimary ? BgCanvas : InkPrimary,
                BorderBrush = isPrimary ? AccentPrimary : BorderSubtle,
                Style = isPrimary ? PrimaryBtnStyle : SecondaryBtnStyle
            };
            return btn;
        }

        internal int VerifyAllTabsRenderAndBilingual()
        {
            string[] tabs = new string[] { "overview", "network", "performance", "interface", "privacy", "services", "cleanup", "tools" };
            int renderedTabs = 0;

            UiLanguage[] langs = new UiLanguage[] { UiLanguage.TR, UiLanguage.EN };
            foreach (UiLanguage lang in langs)
            {
                _lang = lang;
                ApplyChromeTranslations();
                UpdateSidebarStats();

                foreach (string tab in tabs)
                {
                    _searchQuery = string.Empty;
                    _activeTab = tab;
                    RenderActiveView();
                    if (_contentHost.Children.Count == 0)
                    {
                        throw new InvalidOperationException("Empty tab view: " + tab + " (" + lang + ")");
                    }
                    if (lang == UiLanguage.TR) renderedTabs++;
                }

                _searchQuery = "nagle";
                RenderActiveView();
                if (_contentHost.Children.Count == 0)
                {
                    throw new InvalidOperationException("Search result empty for 'nagle' (" + lang + ")");
                }
            }

            _lang = SystemEngine.LoadSavedLanguage();
            _searchQuery = string.Empty;
            _activeTab = "overview";
            ApplyChromeTranslations();
            RenderActiveView();
            return renderedTabs;
        }

        private void SetBusy(bool busy, string message)
        {
            _isBusy = busy;
            _busyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            _busyText.Text = string.IsNullOrEmpty(message) ? string.Empty : message;
        }

        private void RunBackgroundWork<T>(string busyMessage, Func<T> work, Action<T> onCompleted)
        {
            if (_isBusy)
            {
                Log(L("Başka bir arka plan işlemi devam ediyor, lütfen bekleyin...", "Another background operation is in progress, please wait..."));
                return;
            }
            SetBusy(true, busyMessage);
            Task.Run(() =>
            {
                T result = default(T);
                Exception error = null;
                try
                {
                    result = work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                Dispatcher.Invoke(new Action(() =>
                {
                    SetBusy(false, string.Empty);
                    if (error != null)
                    {
                        Log(L("HATA: ", "ERROR: ") + error.Message);
                    }
                    else if (onCompleted != null)
                    {
                        onCompleted(result);
                    }
                }));
            });
        }

        private void CheckForUpdatesAsync()
        {
            Task.Run(() =>
            {
                string tag;
                string url;
                string err;
                bool hasUpdate = false;
                try
                {
                    hasUpdate = UpdateChecker.CheckLatestRelease(AppVersion, out tag, out url, out err);
                }
                catch
                {
                    tag = string.Empty;
                    url = string.Empty;
                }
                if (hasUpdate && !string.IsNullOrEmpty(tag))
                {
                    Dispatcher.Invoke(new Action(() =>
                    {
                        _latestReleaseTag = tag;
                        _latestReleaseUrl = url;
                        _updateBtn.Content = string.Format(L("Yeni Sürüm: {0}", "Update: {0}"), tag);
                        _updateBtn.Visibility = Visibility.Visible;
                        Log(string.Format(L("Yeni EMR Tweak sürümü mevcut: {0}", "New EMR Tweak release available: {0}"), tag));
                    }));
                }
            });
        }

        private void RefreshSystemStateAsync(bool captureBeforeMetrics)
        {
            SetBusy(true, L("Sistem, kayıt defteri ve ağ durumları taranıyor...", "Scanning system, registry, and network states..."));
            Task.Run(() =>
            {
                SystemContext newCtx = SystemEngine.GatherSystemContext();
                Dictionary<string, TweakState> newCache = new Dictionary<string, TweakState>();
                foreach (TweakDefinition t in _allTweaks)
                {
                    TweakState st = TweakState.Unknown;
                    try
                    {
                        st = t.CheckState(newCtx);
                    }
                    catch
                    {
                        st = TweakState.Unknown;
                    }
                    newCache[t.Id] = st;
                }

                SystemMetricsSnapshot initialSnap = null;
                if (captureBeforeMetrics)
                {
                    try
                    {
                        initialSnap = SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName);
                    }
                    catch
                    {
                    }
                }

                Dispatcher.Invoke(new Action(() =>
                {
                    _ctx = newCtx;
                    _stateCache.Clear();
                    foreach (KeyValuePair<string, TweakState> kv in newCache)
                    {
                        _stateCache[kv.Key] = kv.Value;
                    }
                    if (captureBeforeMetrics && initialSnap != null && _beforeSnapshot == null)
                    {
                        _beforeSnapshot = initialSnap;
                    }
                    SetBusy(false, string.Empty);
                    UpdateAdminBadge();
                    UpdateSidebarStats();
                    UpdateNavStyles();
                    RenderActiveView();
                    if (!captureBeforeMetrics)
                    {
                        Log(L("Sistem ve kayıt defteri durumları yenilendi.", "System and registry states refreshed."));
                    }
                }));
            });
        }

        private void RefreshSystemState()
        {
            RefreshSystemStateAsync(false);
        }

        private void UpdateSidebarStats()
        {
            if (_ctx == null) return;
            int appliedCount = _stateCache.Values.Count(v => v == TweakState.Applied);
            _sidebarStatsText.Text = string.Format(
                L(
                    "Aktif Ayar: {0} / {1}\nAğ: {2}\nGüç: {3}\nDil: Türkçe",
                    "Active Tweaks: {0} / {1}\nNetwork: {2}\nPower: {3}\nLanguage: English"
                ),
                appliedCount,
                _allTweaks.Count,
                _ctx.ActiveAdapterName,
                _ctx.ActivePowerPlan
            );
        }

        private void RenderActiveView()
        {
            _contentHost.Children.Clear();
            UpdateNavStyles();

            if (!string.IsNullOrEmpty(_searchQuery))
            {
                RenderSearchResults();
                return;
            }

            switch (_activeTab)
            {
                case "overview":
                    RenderOverviewTab();
                    break;
                case "network":
                    RenderNetworkTab();
                    break;
                case "performance":
                    RenderCategoryTab(
                        TweakCategory.Performance,
                        L("Performans & Oyun Optimizasyonları", "Performance & Gaming Optimizations"),
                        L("Gecikmeyi düşüren, CPU/GPU önceliğini artıran ve arka plan kaynak tüketimini azaltan yerel sistem ayarları.", "Native system tweaks that lower latency, boost CPU/GPU priority, and trim background overhead.")
                    );
                    break;
                case "interface":
                    RenderCategoryTab(
                        TweakCategory.Interface,
                        L("Windows & Arayüz İyileştirmeleri", "Windows & Interface Tweaks"),
                        L("Windows 11/10 Dosya Gezgini, sağ tık menüsü, fare ivmesi ve masaüstü hızlandırma ayarları.", "File Explorer, right-click context menu, mouse acceleration, and desktop responsiveness settings.")
                    );
                    break;
                case "privacy":
                    RenderCategoryTab(
                        TweakCategory.Privacy,
                        L("Gizlilik, Telemetri & Yapay Zeka Kontrolü", "Privacy, Telemetry & AI Controls"),
                        L("Telemetri servislerini, Copilot, Windows Recall, konum takibi ve reklam kimliğini ilke düzeyinde kontrol edin.", "Control Windows telemetry, Copilot, Recall, location tracking, and advertising policies.")
                    );
                    break;
                case "services":
                    RenderCategoryTab(
                        TweakCategory.Services,
                        L("Servisler & Güvenlik Azaltmaları", "Services & Security Mitigations"),
                        L("Arka plan Windows hizmetlerini yönetin ve VBS/Spectre gibi gelişmiş sistem güvenlik/performans dengesini ayarlayın.", "Manage background Windows services and advanced VBS/Spectre performance-security tradeoffs.")
                    );
                    break;
                case "cleanup":
                    RenderCleanupTab();
                    break;
                case "tools":
                    RenderToolsTab();
                    break;
            }
        }

        private void RenderSearchResults()
        {
            string q = _searchQuery.ToLowerInvariant();
            List<TweakDefinition> matched = _allTweaks.Where(t =>
                t.NameTr.ToLowerInvariant().Contains(q) ||
                t.NameEn.ToLowerInvariant().Contains(q) ||
                t.DescriptionTr.ToLowerInvariant().Contains(q) ||
                t.DescriptionEn.ToLowerInvariant().Contains(q) ||
                t.TechnicalDetails.ToLowerInvariant().Contains(q) ||
                t.Id.ToLowerInvariant().Contains(q)
            ).ToList();

            AddSectionHeader(
                string.Format(L("Arama Sonuçları: \"{0}\"", "Search Results: \"{0}\""), _searchQuery),
                string.Format(L("{0} eşleşen ayar bulundu.", "{0} matching tweak(s) found."), matched.Count)
            );

            if (matched.Count == 0)
            {
                AddInfoBanner(L("Eşleşen ayar bulunamadı. Farklı bir anahtar kelime deneyin.", "No matching tweaks found. Try a different keyword."), false);
                return;
            }

            foreach (TweakDefinition t in matched)
            {
                _contentHost.Children.Add(BuildTweakCard(t));
            }
        }

        private void RenderOverviewTab()
        {
            AddSectionHeader(
                L("Sistem Özeti & Hazır Profiller", "System Overview & One-Click Profiles"),
                L("Canlı donanım, ağ ve optimizasyon durumunu görüntüleyin veya tek tıkla profil uygulayın.", "Inspect live hardware, network, and optimization telemetry or apply curated presets in one click.")
            );

            Grid statsGrid = new Grid { Margin = new Thickness(0, 0, 0, 22) };
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            statsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            statsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            int appliedCount = _stateCache.Values.Count(v => v == TweakState.Applied);

            AddStatCard(statsGrid, 0, 0, L("İŞLETİM SİSTEMİ", "OPERATING SYSTEM"), _ctx.OsCaption, _ctx.OsVersion);
            AddStatCard(statsGrid, 2, 0, L("İŞLEMCİ & BELLEK", "CPU & MEMORY"), _ctx.CpuName, string.Format("{0} GB RAM", _ctx.TotalRamGb));
            AddStatCard(statsGrid, 4, 0, L("AKTİF GÜÇ PLANI", "ACTIVE POWER PLAN"), _ctx.ActivePowerPlan, string.IsNullOrEmpty(_ctx.ActivePowerPlanGuid) ? "powercfg" : _ctx.ActivePowerPlanGuid);
            AddStatCard(statsGrid, 0, 2, L("AĞ BAĞDAŞTIRICISI", "NETWORK ADAPTER"), _ctx.ActiveAdapterName + " (" + _ctx.LocalIp + ")", "DNS: " + _ctx.CurrentDns);
            AddStatCard(statsGrid, 2, 2, L("UYGULANAN AYARLAR", "APPLIED TWEAKS"), string.Format(L("{0} / {1} Aktif", "{0} / {1} Active"), appliedCount, _allTweaks.Count), L("Canlı kayıt defteri ve servis taraması", "Live registry & service scan"));
            AddStatCard(statsGrid, 4, 2, L("SİSTEM MODÜLLERİ", "SYSTEM MODULES"), L("EMR Yerel Motor Hazır", "EMR Native Engine Ready"), L("7 Dahili Bakım & Onarım Aracı", "7 Built-in Repair & Maintenance Tools"));

            _contentHost.Children.Add(statsGrid);

            RenderMetricsReportCard();

            DockPanel profHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            StackPanel profActions = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(profActions, Dock.Right);

            Button exportJsonBtn = CreateActionButton(L("Profil Dışa Aktar (.json)", "Export Profile (.json)"), false);
            exportJsonBtn.Margin = new Thickness(0, 0, 8, 0);
            exportJsonBtn.Click += (s, e) => ExportProfileJsonDialog();

            Button importJsonBtn = CreateActionButton(L("Profil İçe Aktar (.json)", "Import Profile (.json)"), false);
            importJsonBtn.Click += (s, e) => ImportProfileJsonDialog();

            profActions.Children.Add(exportJsonBtn);
            profActions.Children.Add(importJsonBtn);

            TextBlock profTitle = new TextBlock
            {
                Text = L("Tek Tık Optimizasyon Profilleri", "One-Click Optimization Profiles"),
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };
            profHeader.Children.Add(profActions);
            profHeader.Children.Add(profTitle);
            _contentHost.Children.Add(profHeader);

            Grid profGrid = new Grid();
            profGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            profGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            profGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            profGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            profGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
            profGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddProfileCard(
                profGrid, 0, 0,
                L("1. Oyun & Düşük Gecikme Profili", "1. Gaming & Low Latency Profile"),
                L("MMCSS oyun önceliği, FSO/GameBar kapatma, Power Throttling kapatma, Nihai güç planı, Timer Resolution, fare ivmesi ve yapışkan tuşlar kapatmayı uygular.", "Applies MMCSS gaming priority, FSO/GameBar disable, Power Throttling off, Ultimate power plan, Timer Resolution, raw mouse, and Sticky Keys off."),
                new string[] { "perf_mmcss", "perf_gamebar_fso", "perf_power_throttling", "perf_power_plan", "perf_timer_res", "perf_ntfs", "perf_bg_apps", "perf_fast_shutdown", "ui_mouse_accel", "ui_sticky_keys" },
                false
            );
            AddProfileCard(
                profGrid, 2, 0,
                L("2. Ağ & Ping Optimizasyon Profili", "2. Network & Ping Optimization Profile"),
                L("Nagle algoritmasını kapatır, MMCSS ağ kısıtlamasını kaldırır, NIC güç tasarrufu/EEE kapatır, RSS, TCP Auto-Tuning, P2P teslim kapatma ve QoS sınırını optimize eder.", "Disables Nagle, removes MMCSS throttling, disables NIC power saving/EEE, tunes RSS, TCP Auto-Tuning, P2P Delivery Optimization, and QoS limits."),
                new string[] { "net_nagle", "net_throttling", "net_nic_powersave", "net_rss", "net_autotuning", "net_qos_limit", "net_delivery_opt" },
                false
            );
            AddProfileCard(
                profGrid, 0, 2,
                L("3. Gizlilik & Telemetri Kalkanı Profili", "3. Privacy & Telemetry Shield Profile"),
                L("Windows telemetri, Copilot, Windows Recall, konum servisi, Bing araması, Reklam Kimliği, sessiz bloatware, WER ve DiagTrack servisini kapatır.", "Disables telemetry, Copilot, Windows Recall, Location service, Bing search, Advertising ID, silent bloatware, WER, and DiagTrack service."),
                new string[] { "priv_telemetry", "priv_copilot", "priv_recall", "priv_location", "priv_bing_search", "priv_ad_id", "priv_content_delivery", "priv_error_reporting", "priv_activity_history", "priv_nvidia_office_tel", "svc_diagtrack" },
                false
            );
            AddProfileCard(
                profGrid, 2, 2,
                L("4. Varsayılanlara Dön (Güvenli Sıfırlama)", "4. Reset to Defaults (Safe Revert)"),
                L("Uygulanan temel performans, ağ, arayüz ve gizlilik ayarlarını güvenli biçimde Windows fabrika varsayılanlarına geri alır.", "Safely reverts core performance, network, interface, and privacy tweaks back to Windows defaults."),
                new string[] { "net_nagle", "net_throttling", "net_nic_powersave", "net_qos_limit", "net_delivery_opt", "perf_mmcss", "perf_gamebar_fso", "perf_power_throttling", "perf_bg_apps", "ui_mouse_accel", "ui_sticky_keys", "priv_telemetry", "priv_bing_search", "priv_ad_id" },
                true
            );

            _contentHost.Children.Add(profGrid);
        }

        private void RenderMetricsReportCard()
        {
            Border card = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 22)
            };

            StackPanel sp = new StackPanel();
            DockPanel header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            WrapPanel btns = new WrapPanel();
            DockPanel.SetDock(btns, Dock.Right);

            Button capBeforeBtn = CreateActionButton(L("Önce Yakala", "Capture Before"), false);
            capBeforeBtn.Margin = new Thickness(0, 0, 6, 4);
            capBeforeBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Önce (Before) sistem metrikleri yakalanıyor...", "Capturing Before system metrics..."),
                    () => SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName),
                    snap =>
                    {
                        _beforeSnapshot = snap;
                        Log(L("Önce (Before) performans ölçümü kaydedildi.", "Before performance snapshot captured."));
                        RenderActiveView();
                    }
                );
            };

            Button capAfterBtn = CreateActionButton(L("Sonra Yakala", "Capture After"), true);
            capAfterBtn.Margin = new Thickness(0, 0, 6, 4);
            capAfterBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Sonra (After) sistem metrikleri yakalanıyor...", "Capturing After system metrics..."),
                    () => SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName),
                    snap =>
                    {
                        _afterSnapshot = snap;
                        Log(L("Sonra (After) performans ölçümü kaydedildi.", "After performance snapshot captured."));
                        RenderActiveView();
                    }
                );
            };

            Button copyMdBtn = CreateActionButton(L("Markdown Kopyala", "Copy Markdown"), false);
            copyMdBtn.Margin = new Thickness(0, 0, 6, 4);
            copyMdBtn.Click += (s, e) =>
            {
                SystemMetricsSnapshot b = _beforeSnapshot != null ? _beforeSnapshot : SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName);
                SystemMetricsSnapshot a = _afterSnapshot != null ? _afterSnapshot : SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName);
                string md = SystemMetricsSnapshot.BuildMarkdownReport(b, a, _lang == UiLanguage.EN);
                Clipboard.SetText(md);
                Log(L("Önce / Sonra Markdown performans raporu panoya kopyalandı.", "Before / After Markdown report copied to clipboard."));
            };

            Button savePngBtn = CreateActionButton(L("PNG Kart Kaydet", "Save PNG Card"), false);
            savePngBtn.Margin = new Thickness(0, 0, 0, 4);
            savePngBtn.Click += (s, e) =>
            {
                SaveFileDialog dlg = new SaveFileDialog();
                dlg.Filter = "PNG Image (*.png)|*.png";
                dlg.FileName = string.Format("EmrTweak_Report_{0:yyyyMMdd_HHmmss}.png", DateTime.Now);
                if (dlg.ShowDialog() == true)
                {
                    try
                    {
                        SystemMetricsSnapshot b = _beforeSnapshot != null ? _beforeSnapshot : SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName);
                        SystemMetricsSnapshot a = _afterSnapshot != null ? _afterSnapshot : SystemMetricsSnapshot.Capture(_bestDnsMs, _bestDnsName);
                        string path = SystemMetricsSnapshot.SaveComparisonPng(b, a, _lang == UiLanguage.EN, dlg.FileName);
                        Log(L("Performans karşılaştırma PNG kartı kaydedildi: ", "Performance comparison PNG card saved: ") + path);
                    }
                    catch (Exception ex)
                    {
                        Log(L("PNG kaydetme hatası: ", "PNG save error: ") + ex.Message);
                    }
                }
            };

            btns.Children.Add(capBeforeBtn);
            btns.Children.Add(capAfterBtn);
            btns.Children.Add(copyMdBtn);
            btns.Children.Add(savePngBtn);

            StackPanel titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = L("Önce & Sonra Performans Rapor Kartı", "Before vs. After Performance Report Card"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = L("Optimizasyon öncesi ve sonrası disk, RAM, işlem sayısı, başlangıç uygulamaları ve DNS gecikmesini karşılaştırın.", "Compare disk space, RAM usage, running processes, startup apps, and DNS latency before and after optimization."),
                FontSize = 12,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 2, 0, 0)
            });

            header.Children.Add(btns);
            header.Children.Add(titleStack);
            sp.Children.Add(header);

            Grid tbl = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            tbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            tbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tbl.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddMetricsRow(tbl, 0, L("METRİK", "METRIC"), L("ÖNCE", "BEFORE"), L("SONRA", "AFTER"), L("FARK", "DELTA"), true, InkSecondary);

            if (_beforeSnapshot == null)
            {
                AddMetricsRow(tbl, 1, L("Sistem Ölçümü", "System Snapshot"), L("Hazırlanıyor...", "Capturing..."), "-", "-", false, InkSecondary);
            }
            else
            {
                SystemMetricsSnapshot b = _beforeSnapshot;
                SystemMetricsSnapshot a = _afterSnapshot;

                string diskB = string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", b.FreeDiskGb);
                string diskA = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", a.FreeDiskGb) : "-";
                string diskD = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:+0.00;-0.00;0.00} GB", a.FreeDiskGb - b.FreeDiskGb) : "-";
                AddMetricsRow(tbl, 1, L("Boş Disk Alanı (C:)", "Free Disk Space (C:)"), diskB, diskA, diskD, false, (a != null && a.FreeDiskGb > b.FreeDiskGb) ? AppliedFg : InkConsole);

                string procB = b.ProcessCount.ToString(CultureInfo.InvariantCulture);
                string procA = a != null ? a.ProcessCount.ToString(CultureInfo.InvariantCulture) : "-";
                string procD = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}", a.ProcessCount - b.ProcessCount) : "-";
                AddMetricsRow(tbl, 2, L("Çalışan İşlemler", "Running Processes"), procB, procA, procD, false, (a != null && a.ProcessCount < b.ProcessCount) ? AppliedFg : InkConsole);

                string ramB = string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB ({1:0}%)", b.UsedRamGb, b.RamUsagePercent);
                string ramA = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB ({1:0}%)", a.UsedRamGb, a.RamUsagePercent) : "-";
                string ramD = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0} GB", a.UsedRamGb - b.UsedRamGb) : "-";
                AddMetricsRow(tbl, 3, L("RAM Kullanımı", "RAM Usage"), ramB, ramA, ramD, false, (a != null && a.UsedRamGb < b.UsedRamGb) ? AppliedFg : InkConsole);

                string stB = b.StartupAppCount.ToString(CultureInfo.InvariantCulture);
                string stA = a != null ? a.StartupAppCount.ToString(CultureInfo.InvariantCulture) : "-";
                string stD = a != null ? string.Format(CultureInfo.InvariantCulture, "{0:+0;-0;0}", a.StartupAppCount - b.StartupAppCount) : "-";
                AddMetricsRow(tbl, 4, L("Başlangıç Uygulamaları", "Startup Apps"), stB, stA, stD, false, (a != null && a.StartupAppCount < b.StartupAppCount) ? AppliedFg : InkConsole);

                string dnsB = b.BestDnsMs > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms ({1})", b.BestDnsMs, b.BestDnsName) : "-";
                string dnsA = (a != null && a.BestDnsMs > 0) ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms ({1})", a.BestDnsMs, a.BestDnsName) : "-";
                string dnsD = (a != null && a.BestDnsMs > 0 && b.BestDnsMs > 0) ? string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0} ms", a.BestDnsMs - b.BestDnsMs) : "-";
                AddMetricsRow(tbl, 5, L("En Hızlı DNS", "Best DNS Latency"), dnsB, dnsA, dnsD, false, (a != null && a.BestDnsMs > 0 && b.BestDnsMs > 0 && a.BestDnsMs < b.BestDnsMs) ? AppliedFg : InkConsole);
            }

            sp.Children.Add(tbl);
            card.Child = sp;
            _contentHost.Children.Add(card);
        }

        private void AddMetricsRow(Grid grid, int rowIdx, string c0, string c1, string c2, string c3, bool isHeader, Brush deltaBrush)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            string[] cols = new string[] { c0, c1, c2, c3 };
            for (int i = 0; i < 4; i++)
            {
                Border cell = new Border
                {
                    Background = isHeader ? BgCanvas : Brushes.Transparent,
                    BorderBrush = BorderSubtle,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 6, 8, 6)
                };
                TextBlock tb = new TextBlock
                {
                    Text = cols[i],
                    FontSize = isHeader ? 11 : 12,
                    FontWeight = isHeader ? FontWeights.Bold : (i == 3 ? FontWeights.SemiBold : FontWeights.Normal),
                    FontFamily = (i > 0 && !isHeader) ? new FontFamily("Consolas") : new FontFamily("Segoe UI"),
                    Foreground = isHeader ? InkSecondary : (i == 3 ? deltaBrush : (i == 0 ? InkPrimary : InkSecondary))
                };
                cell.Child = tb;
                Grid.SetRow(cell, rowIdx);
                Grid.SetColumn(cell, i);
                grid.Children.Add(cell);
            }
        }

        private void ExportProfileJsonDialog()
        {
            List<string> appliedIds = new List<string>();
            foreach (TweakDefinition t in _allTweaks)
            {
                TweakState st;
                if (_stateCache.TryGetValue(t.Id, out st) && st == TweakState.Applied)
                {
                    appliedIds.Add(t.Id);
                }
            }

            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "EMR Tweak Profile (*.json)|*.json";
            dlg.FileName = string.Format("EmrTweak_Profile_{0:yyyyMMdd}.json", DateTime.Now);
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    string json = ProfileSharing.ExportProfileJson(Path.GetFileNameWithoutExtension(dlg.FileName), appliedIds);
                    File.WriteAllText(dlg.FileName, json, new UTF8Encoding(false));
                    Log(string.Format(L("Profil JSON olarak dışa aktarıldı ({0} ayar): {1}", "Profile exported to JSON ({0} tweaks): {1}"), appliedIds.Count, dlg.FileName));
                }
                catch (Exception ex)
                {
                    Log(L("Profil dışa aktarma hatası: ", "Profile export error: ") + ex.Message);
                }
            }
        }

        private void ImportProfileJsonDialog()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Filter = "EMR Tweak Profile (*.json)|*.json";
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    string json = File.ReadAllText(dlg.FileName, Encoding.UTF8);
                    string profileName;
                    List<string> ids = ProfileSharing.ImportProfileJson(json, out profileName);
                    if (ids == null || ids.Count == 0)
                    {
                        Log(L("İçe aktarılan profil dosyasında uygulanacak ayar bulunamadı.", "No tweaks found in the imported profile JSON."));
                        return;
                    }
                    string label = string.IsNullOrEmpty(profileName) ? Path.GetFileNameWithoutExtension(dlg.FileName) : profileName;
                    ApplyProfileBatch(label, ids.ToArray(), false);
                }
                catch (Exception ex)
                {
                    Log(L("Profil içe aktarma hatası: ", "Profile import error: ") + ex.Message);
                }
            }
        }

        private void AddStatCard(Grid grid, int col, int row, string label, string value, string sub)
        {
            Border card = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 14, 16, 14)
            };
            Grid.SetColumn(card, col);
            Grid.SetRow(card, row);

            StackPanel sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 0, 0, 6)
            });
            sp.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(value) ? "-" : value,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            sp.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(sub) ? string.Empty : sub,
                FontSize = 12,
                Foreground = InkConsole,
                FontFamily = new FontFamily("Consolas"),
                Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            card.Child = sp;
            grid.Children.Add(card);
        }

        private void AddProfileCard(Grid grid, int col, int row, string title, string desc, string[] tweakIds, bool isRevert)
        {
            Border card = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16)
            };
            Grid.SetColumn(card, col);
            Grid.SetRow(card, row);

            DockPanel dock = new DockPanel();
            string btnLabel = isRevert
                ? L("Profili Geri Al (Varsayılan)", "Revert Profile (Defaults)")
                : string.Format(L("Profili Uygula ({0} Ayar)", "Apply Profile ({0} Tweaks)"), tweakIds.Length);
            Button btn = CreateActionButton(btnLabel, !isRevert);
            btn.Margin = new Thickness(0, 12, 0, 0);
            btn.HorizontalAlignment = HorizontalAlignment.Left;
            DockPanel.SetDock(btn, Dock.Bottom);

            btn.Click += (s, e) => ApplyProfileBatch(title, tweakIds, isRevert);

            StackPanel body = new StackPanel();
            body.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                Margin = new Thickness(0, 0, 0, 6)
            });
            body.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 12,
                Foreground = InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18
            });

            dock.Children.Add(btn);
            dock.Children.Add(body);
            card.Child = dock;
            grid.Children.Add(card);
        }

        private void RenderNetworkTab()
        {
            AddSectionHeader(
                L("Ağ & Düşük Gecikme Optimizasyonu", "Network & Low Latency Optimization"),
                L("Hızlı DNS geçişi, TCP/IP onarım araçları ve düşük ping için ağ sürücüsü/kayıt defteri ince ayarları.", "Quick DNS switching, TCP/IP repair utilities, and low-ping network driver/registry optimizations.")
            );

            Border dnsCard = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 18)
            };

            StackPanel dnsPanel = new StackPanel();
            dnsPanel.Children.Add(new TextBlock
            {
                Text = L("Hızlı DNS Değiştirici & Ağ Onarım Araçları", "Quick DNS Switcher & Network Repair Tools"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary
            });
            dnsPanel.Children.Add(new TextBlock
            {
                Text = string.Format(
                    L("Aktif Bağdaştırıcı: {0}  |  Yerel IP: {1}  |  Mevcut DNS: {2}", "Active Adapter: {0}  |  Local IP: {1}  |  Current DNS: {2}"),
                    _ctx.ActiveAdapterName, _ctx.LocalIp, _ctx.CurrentDns
                ),
                FontSize = 12,
                FontFamily = new FontFamily("Consolas"),
                Foreground = InkConsole,
                Margin = new Thickness(0, 4, 0, 12)
            });

            WrapPanel dnsButtons = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            AddDnsPresetButton(dnsButtons, "Cloudflare (1.1.1.1)", "1.1.1.1", "1.0.0.1");
            AddDnsPresetButton(dnsButtons, "Google (8.8.8.8)", "8.8.8.8", "8.8.4.4");
            AddDnsPresetButton(dnsButtons, "Quad9 (9.9.9.9)", "9.9.9.9", "149.112.112.112");
            AddDnsPresetButton(dnsButtons, L("AdGuard Reklam Engelleyici", "AdGuard Ad-Blocking"), "94.140.14.14", "94.140.15.15");
            AddDnsPresetButton(dnsButtons, "OpenDNS (208.67.222.222)", "208.67.222.222", "208.67.220.220");
            AddDnsPresetButton(dnsButtons, L("Otomatik DNS (DHCP)", "Automatic DNS (DHCP)"), string.Empty, string.Empty);

            WrapPanel repairButtons = new WrapPanel();
            Button benchBtn = CreateActionButton(L("DNS Hız Testi Başlat (Ping Benchmark)", "Run DNS Benchmark"), true);
            benchBtn.Margin = new Thickness(0, 0, 8, 6);
            benchBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("DNS sunucuları paralel olarak test ediliyor...", "Benchmarking DNS servers in parallel..."),
                    () => DnsBenchmarkEngine.RunBenchmark(),
                    results =>
                    {
                        _dnsBenchResults = results != null ? results : new List<DnsBenchmarkResult>();
                        DnsBenchmarkResult fastest = _dnsBenchResults.FirstOrDefault(r => r.Reachable);
                        if (fastest != null)
                        {
                            _bestDnsMs = fastest.AvgMs;
                            _bestDnsName = fastest.Name;
                            Log(string.Format(L("DNS Benchmark tamamlandı. En hızlı: {0} ({1:0.0} ms)", "DNS Benchmark complete. Fastest: {0} ({1:0.0} ms)"), fastest.Name, fastest.AvgMs));
                        }
                        else
                        {
                            Log(L("DNS Benchmark tamamlandı, erişilebilir sunucu bulunamadı.", "DNS Benchmark complete; no reachable servers found."));
                        }
                        RenderActiveView();
                    }
                );
            };

            Button flushBtn = CreateActionButton(L("DNS Önbelleğini Temizle (Flush DNS)", "Flush DNS Cache"), false);
            flushBtn.Margin = new Thickness(0, 0, 8, 6);
            flushBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("DNS önbelleği temizleniyor...", "Flushing DNS cache..."),
                    () => SystemEngine.FlushDnsAndResetNetwork(false),
                    r => Log(r.GetMessage(_lang))
                );
            };

            Button resetNetBtn = CreateActionButton(L("TCP/IP & Winsock Sıfırla", "Reset TCP/IP & Winsock"), false);
            resetNetBtn.Margin = new Thickness(0, 0, 8, 6);
            resetNetBtn.Click += (s, e) =>
            {
                if (!_ctx.IsAdmin)
                {
                    Log(L("HATA: TCP/IP ve Winsock sıfırlama için Yönetici yetkisi gerekir.", "ERROR: Administrator rights required to reset TCP/IP and Winsock."));
                    return;
                }
                RunBackgroundWork(
                    L("TCP/IP ve Winsock sıfırlanıyor...", "Resetting TCP/IP & Winsock..."),
                    () => SystemEngine.FlushDnsAndResetNetwork(true),
                    r =>
                    {
                        Log(r.GetMessage(_lang));
                        RefreshSystemStateAsync(false);
                    }
                );
            };

            Button nicDefaultsBtn = CreateActionButton(L("EMR Ağ Sürücüsü Düşük Gecikme Varsayılanları", "Apply EMR NIC Low-Latency Defaults"), false);
            nicDefaultsBtn.Margin = new Thickness(0, 0, 8, 6);
            nicDefaultsBtn.Click += (s, e) =>
            {
                if (!_ctx.IsAdmin)
                {
                    Log(L("HATA: NIC sürücü kayıt defteri değişikliği için Yönetici yetkisi gerekir.", "ERROR: Administrator rights required to modify NIC driver registry."));
                    return;
                }
                RunBackgroundWork(
                    L("NIC düşük gecikme sürücü varsayılanları uygulanıyor...", "Applying NIC low-latency driver defaults..."),
                    () => SystemEngine.ApplyNicLowLatencyDriverDefaults(),
                    r =>
                    {
                        Log(r.GetMessage(_lang));
                        RefreshSystemStateAsync(false);
                    }
                );
            };

            repairButtons.Children.Add(benchBtn);
            repairButtons.Children.Add(flushBtn);
            repairButtons.Children.Add(resetNetBtn);
            repairButtons.Children.Add(nicDefaultsBtn);

            dnsPanel.Children.Add(dnsButtons);
            dnsPanel.Children.Add(repairButtons);

            if (_dnsBenchResults != null && _dnsBenchResults.Count > 0)
            {
                Border benchBox = new Border
                {
                    Background = BgCanvas,
                    BorderBrush = BorderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12),
                    Margin = new Thickness(0, 12, 0, 0)
                };
                StackPanel benchList = new StackPanel();
                double maxMs = 100.0;
                foreach (DnsBenchmarkResult r in _dnsBenchResults)
                {
                    if (r.Reachable && r.AvgMs > maxMs) maxMs = r.AvgMs;
                }

                bool firstReachableMarked = false;
                foreach (DnsBenchmarkResult r in _dnsBenchResults)
                {
                    DnsBenchmarkResult current = r;
                    bool isFastest = current.Reachable && !firstReachableMarked;
                    if (isFastest) firstReachableMarked = true;

                    Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    StackPanel nameCol = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    nameCol.Children.Add(new TextBlock
                    {
                        Text = current.Name + " (" + current.Primary + ")",
                        FontSize = 12,
                        FontWeight = isFastest ? FontWeights.Bold : FontWeights.Normal,
                        Foreground = isFastest ? AppliedFg : InkPrimary,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 6, 0)
                    });
                    if (isFastest)
                    {
                        nameCol.Children.Add(CreatePill(L("EN HIZLI", "FASTEST"), AppliedBg, AppliedFg));
                    }
                    Grid.SetColumn(nameCol, 0);

                    Border barTrack = new Border
                    {
                        Background = BgSurface,
                        CornerRadius = new CornerRadius(3),
                        Height = 10,
                        Margin = new Thickness(8, 0, 12, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    double ratio = current.Reachable ? Math.Min(1.0, Math.Max(0.08, current.AvgMs / maxMs)) : 0.0;
                    Border barFill = new Border
                    {
                        Background = isFastest ? AccentPrimary : InkConsole,
                        CornerRadius = new CornerRadius(3),
                        Height = 10,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Width = Math.Round(ratio * 220.0)
                    };
                    barTrack.Child = barFill;
                    Grid.SetColumn(barTrack, 1);

                    TextBlock msText = new TextBlock
                    {
                        Text = current.Reachable ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", current.AvgMs) : L("Erişilemedi", "Timeout"),
                        FontSize = 12,
                        FontFamily = new FontFamily("Consolas"),
                        Foreground = current.Reachable ? (isFastest ? AppliedFg : InkConsole) : RiskAdvFg,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(msText, 2);

                    Button applyDnsBtn = CreateActionButton(L("Uygula", "Apply"), isFastest);
                    applyDnsBtn.Padding = new Thickness(10, 4, 10, 4);
                    applyDnsBtn.Click += (s2, e2) =>
                    {
                        if (!_ctx.IsAdmin)
                        {
                            Log(L("HATA: DNS değiştirmek için Yönetici yetkisi gerekir.", "ERROR: Administrator rights required to change DNS servers."));
                            return;
                        }
                        RunBackgroundWork(
                            string.Format(L("{0} DNS uygulanıyor...", "Applying {0} DNS..."), current.Name),
                            () => SystemEngine.SetDnsServers(_ctx.ActiveAdapterName, current.Primary, current.Secondary),
                            res =>
                            {
                                Log(res.GetMessage(_lang));
                                RefreshSystemStateAsync(false);
                            }
                        );
                    };
                    Grid.SetColumn(applyDnsBtn, 3);

                    row.Children.Add(nameCol);
                    row.Children.Add(barTrack);
                    row.Children.Add(msText);
                    row.Children.Add(applyDnsBtn);
                    benchList.Children.Add(row);
                }

                benchBox.Child = benchList;
                dnsPanel.Children.Add(benchBox);
            }

            dnsCard.Child = dnsPanel;
            _contentHost.Children.Add(dnsCard);

            RenderCategoryTweaks(TweakCategory.Network);
        }

        private void AddDnsPresetButton(WrapPanel panel, string label, string p1, string p2)
        {
            Button btn = CreateActionButton(label, false);
            btn.Margin = new Thickness(0, 0, 8, 8);
            btn.Click += (s, e) =>
            {
                if (!_ctx.IsAdmin)
                {
                    Log(L("HATA: DNS değiştirmek için Yönetici yetkisi gerekir.", "ERROR: Administrator rights required to change DNS servers."));
                    return;
                }
                RunBackgroundWork(
                    string.Format(L("DNS uygulanıyor: {0}...", "Applying DNS: {0}..."), label),
                    () => SystemEngine.SetDnsServers(_ctx.ActiveAdapterName, p1, p2),
                    r =>
                    {
                        Log(r.GetMessage(_lang));
                        RefreshSystemStateAsync(false);
                    }
                );
            };
            panel.Children.Add(btn);
        }

        private void RenderCategoryTab(TweakCategory category, string title, string subtitle)
        {
            AddSectionHeader(title, subtitle);

            Button applySafeBtn = CreateActionButton(L("Bu Kategorideki Tüm Güvenli Ayarları Uygula", "Apply All Safe Tweaks in Category"), true);
            applySafeBtn.Margin = new Thickness(0, 0, 0, 16);
            applySafeBtn.HorizontalAlignment = HorizontalAlignment.Left;
            applySafeBtn.Click += (s, e) =>
            {
                string[] ids = _allTweaks.Where(t => t.Category == category && t.Risk == RiskLevel.Safe).Select(t => t.Id).ToArray();
                ApplyProfileBatch(title, ids, false);
            };
            _contentHost.Children.Add(applySafeBtn);

            RenderCategoryTweaks(category);
        }

        private void RenderCategoryTweaks(TweakCategory category)
        {
            List<TweakDefinition> items = _allTweaks.Where(t => t.Category == category).ToList();
            foreach (TweakDefinition t in items)
            {
                _contentHost.Children.Add(BuildTweakCard(t));
            }
        }

        private Border BuildTweakCard(TweakDefinition tweak)
        {
            TweakState state = _stateCache.ContainsKey(tweak.Id) ? _stateCache[tweak.Id] : TweakState.Unknown;

            Border card = new Border
            {
                Background = BgSurface,
                BorderBrush = state == TweakState.Applied ? AccentPrimary : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 0, 12)
            };

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
            WrapPanel titleRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };

            titleRow.Children.Add(new TextBlock
            {
                Text = tweak.GetName(_lang),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                Margin = new Thickness(0, 0, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            });
            titleRow.Children.Add(CreateStateBadge(state));
            titleRow.Children.Add(CreateRiskBadge(tweak.Risk));
            if (tweak.RequiresReboot)
            {
                titleRow.Children.Add(CreatePill(L("Yeniden Başlatma Gerekebilir", "Reboot Recommended"), DefaultBadgeBg, InkSecondary));
            }

            left.Children.Add(titleRow);
            left.Children.Add(new TextBlock
            {
                Text = tweak.GetDescription(_lang),
                FontSize = 13,
                Foreground = InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 6)
            });

            Border previewBox = new Border
            {
                Background = BgCanvas,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(10, 7, 10, 7),
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed
            };
            StackPanel previewSp = new StackPanel();
            previewSp.Children.Add(new TextBlock
            {
                Text = L("Hedef Kayıt Defteri / Komut / Servis:", "Target Registry / Command / Service:"),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 0, 0, 2)
            });
            previewSp.Children.Add(new TextBlock
            {
                Text = tweak.TechnicalDetails,
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                Foreground = InkConsole,
                TextWrapping = TextWrapping.Wrap
            });
            previewSp.Children.Add(new TextBlock
            {
                Text = string.Format(
                    L("Otomatik Yedek: %LocalAppData%\\EmrTweak\\Snapshots\\baseline.json  |  Yönetici: {0}",
                      "Auto Snapshot: %LocalAppData%\\EmrTweak\\Snapshots\\baseline.json  |  Admin: {0}"),
                    tweak.RequiresAdmin ? L("Gerekli", "Required") : L("İsteğe Bağlı", "Optional")
                ),
                FontSize = 10,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 4, 0, 0)
            });
            previewBox.Child = previewSp;

            Button togglePreviewBtn = CreateActionButton(L("Ne Değiştiriyor? ▾", "What Changes? ▾"), false);
            togglePreviewBtn.Padding = new Thickness(8, 3, 8, 3);
            togglePreviewBtn.FontSize = 11;
            togglePreviewBtn.HorizontalAlignment = HorizontalAlignment.Left;
            togglePreviewBtn.Click += (s, e) =>
            {
                bool show = previewBox.Visibility != Visibility.Visible;
                previewBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                togglePreviewBtn.Content = show
                    ? L("Detayı Gizle ▴", "Hide Details ▴")
                    : L("Ne Değiştiriyor? ▾", "What Changes? ▾");
            };

            left.Children.Add(togglePreviewBtn);
            left.Children.Add(previewBox);
            Grid.SetColumn(left, 0);

            StackPanel right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(right, 1);

            string applyLabel = state == TweakState.Applied ? L("Yeniden Uygula", "Re-apply") : L("Uygula", "Apply");
            Button applyBtn = CreateActionButton(applyLabel, state != TweakState.Applied);
            applyBtn.Margin = new Thickness(0, 0, 8, 0);
            applyBtn.Click += (s, e) => ExecuteSingleTweak(tweak, false);

            Button revertBtn = CreateActionButton(L("Geri Al", "Revert"), false);
            revertBtn.Click += (s, e) => ExecuteSingleTweak(tweak, true);

            right.Children.Add(applyBtn);
            right.Children.Add(revertBtn);

            grid.Children.Add(left);
            grid.Children.Add(right);
            card.Child = grid;
            return card;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GB", bytes / (1024.0 * 1024.0 * 1024.0));
            }
            if (bytes >= 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", bytes / (1024.0 * 1024.0));
            }
            if (bytes >= 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", bytes / 1024.0);
            }
            return bytes + " B";
        }

        private void RenderCleanupTab()
        {
            AddSectionHeader(
                L("Derin Disk Temizleyici, Başlangıç & Bloatware Yönetimi", "Deep Disk Cleaner, Startup & Bloatware Manager"),
                L("Temizlik öncesi kazanılacak alanı önizleyin, başlangıç uygulamalarını yönetin ve gereksiz UWP uygulamalarını güvenle kaldırın.", "Preview reclaimable disk space before cleaning, toggle startup programs, and safely remove curated UWP bloatware.")
            );

            // 1. Deep Disk Cleaner Card
            Border cleanerCard = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 18)
            };
            StackPanel cleanerSp = new StackPanel();
            DockPanel cleanerHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            WrapPanel cleanerBtns = new WrapPanel();
            DockPanel.SetDock(cleanerBtns, Dock.Right);

            Button scanDiskBtn = CreateActionButton(L("Alanı Tara", "Scan Space"), false);
            scanDiskBtn.Margin = new Thickness(0, 0, 8, 4);
            scanDiskBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Önbellek ve geçici klasörler taranıyor...", "Scanning cache and temporary folders..."),
                    () => DeepDiskCleaner.ScanReclaimableSpace(),
                    cats =>
                    {
                        _cleanupCategories = cats != null ? cats : new List<CleanupCategory>();
                        _selectedCleanupIds.Clear();
                        long total = 0;
                        foreach (CleanupCategory c in _cleanupCategories)
                        {
                            _selectedCleanupIds.Add(c.Id);
                            total += c.BytesFound;
                        }
                        Log(string.Format(L("Disk taraması tamamlandı: {0} geri kazanılabilir alan bulundu.", "Disk scan complete: {0} reclaimable space found."), FormatBytes(total)));
                        RenderActiveView();
                    }
                );
            };

            Button cleanDiskBtn = CreateActionButton(L("Seçilenleri Temizle", "Clean Selected"), true);
            cleanDiskBtn.Margin = new Thickness(0, 0, 0, 4);
            cleanDiskBtn.Click += (s, e) =>
            {
                List<string> ids = new List<string>(_selectedCleanupIds);
                if (ids.Count == 0)
                {
                    Log(L("Lütfen önce 'Alanı Tara' butonuna basın ve en az bir kategori seçin.", "Please click 'Scan Space' first and select at least one category."));
                    return;
                }
                RunBackgroundWork(
                    L("Seçilen geçici ve önbellek dosyaları temizleniyor...", "Cleaning selected cache and temporary files..."),
                    () =>
                    {
                        int deleted;
                        string sumTr;
                        string sumEn;
                        DeepDiskCleaner.CleanCategories(ids, out deleted, out sumTr, out sumEn);
                        return new ActionResult(true, sumTr, sumEn);
                    },
                    res =>
                    {
                        Log(res.GetMessage(_lang));
                        RunBackgroundWork(
                            L("Kalan alan yeniden taranıyor...", "Re-scanning remaining space..."),
                            () => DeepDiskCleaner.ScanReclaimableSpace(),
                            cats =>
                            {
                                _cleanupCategories = cats != null ? cats : new List<CleanupCategory>();
                                RenderActiveView();
                            }
                        );
                    }
                );
            };

            cleanerBtns.Children.Add(scanDiskBtn);
            cleanerBtns.Children.Add(cleanDiskBtn);

            StackPanel cleanerTitleSp = new StackPanel();
            cleanerTitleSp.Children.Add(new TextBlock
            {
                Text = L("Derin Disk Temizleyici (Önizlemeli)", "Deep Disk Cleaner (With Preview)"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary
            });
            cleanerTitleSp.Children.Add(new TextBlock
            {
                Text = L("Temp, Prefetch, Windows Update İndirmeleri, Shader Cache, Crash Dumps ve Teslim İyileştirme önbellekleri.", "Temp, Prefetch, Windows Update Downloads, Shader Cache, Crash Dumps, and Delivery Optimization caches."),
                FontSize = 12,
                Foreground = InkSecondary
            });
            cleanerHeader.Children.Add(cleanerBtns);
            cleanerHeader.Children.Add(cleanerTitleSp);
            cleanerSp.Children.Add(cleanerHeader);

            if (_cleanupCategories.Count == 0)
            {
                cleanerSp.Children.Add(new TextBlock
                {
                    Text = L("Önizleme görmek için 'Alanı Tara' butonuna tıklayın.", "Click 'Scan Space' to preview reclaimable space per category."),
                    FontSize = 12,
                    Foreground = InkSecondary,
                    Margin = new Thickness(0, 4, 0, 0)
                });
            }
            else
            {
                long totalBytes = 0;
                int totalFiles = 0;
                foreach (CleanupCategory cat in _cleanupCategories)
                {
                    CleanupCategory current = cat;
                    if (_selectedCleanupIds.Contains(current.Id))
                    {
                        totalBytes += current.BytesFound;
                        totalFiles += current.FileCount;
                    }

                    Grid row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(95) });

                    CheckBox cb = new CheckBox
                    {
                        Content = _lang == UiLanguage.EN ? current.NameEn : current.NameTr,
                        IsChecked = _selectedCleanupIds.Contains(current.Id),
                        Foreground = InkPrimary,
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    cb.Checked += (s2, e2) => { _selectedCleanupIds.Add(current.Id); };
                    cb.Unchecked += (s2, e2) => { _selectedCleanupIds.Remove(current.Id); };
                    Grid.SetColumn(cb, 0);

                    TextBlock fc = new TextBlock
                    {
                        Text = string.Format(L("{0} dosya", "{0} files"), current.FileCount),
                        FontSize = 12,
                        Foreground = InkSecondary,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(fc, 1);

                    TextBlock sz = new TextBlock
                    {
                        Text = FormatBytes(current.BytesFound),
                        FontSize = 12,
                        FontFamily = new FontFamily("Consolas"),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = current.BytesFound > 0 ? AppliedFg : InkSecondary,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(sz, 2);

                    row.Children.Add(cb);
                    row.Children.Add(fc);
                    row.Children.Add(sz);
                    cleanerSp.Children.Add(row);
                }

                Border totalBanner = new Border
                {
                    Background = BgCanvas,
                    BorderBrush = AccentPrimary,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 10, 0, 0)
                };
                totalBanner.Child = new TextBlock
                {
                    Text = string.Format(
                        L("Toplam Geri Kazanılabilir Alan: {0} ({1} dosya)", "Total Reclaimable Space: {0} ({1} files)"),
                        FormatBytes(totalBytes), totalFiles
                    ),
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = AppliedFg
                };
                cleanerSp.Children.Add(totalBanner);
            }

            cleanerCard.Child = cleanerSp;
            _contentHost.Children.Add(cleanerCard);

            // 2. Startup Manager Card
            Border startupCard = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 18)
            };
            StackPanel startupSp = new StackPanel();
            DockPanel startupHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            Button scanStartupBtn = CreateActionButton(L("Başlangıcı Tara", "Scan Startup"), false);
            DockPanel.SetDock(scanStartupBtn, Dock.Right);
            scanStartupBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Başlangıç uygulamaları taranıyor...", "Scanning startup items..."),
                    () => StartupBloatManager.ScanStartupItems(),
                    items =>
                    {
                        _startupItems = items != null ? items : new List<StartupItem>();
                        Log(string.Format(L("{0} başlangıç öğesi listelendi.", "{0} startup item(s) listed."), _startupItems.Count));
                        RenderActiveView();
                    }
                );
            };

            StackPanel startupTitleSp = new StackPanel();
            startupTitleSp.Children.Add(new TextBlock
            {
                Text = L("Başlangıç Uygulamaları Yöneticisi (Startup Manager)", "Startup Applications Manager"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary
            });
            startupTitleSp.Children.Add(new TextBlock
            {
                Text = L("HKCU / HKLM başlangıç girdilerini komutunu kaybetmeden güvenli biçimde açıp kapatın.", "Safely enable or disable HKCU / HKLM startup entries without losing their command path."),
                FontSize = 12,
                Foreground = InkSecondary
            });
            startupHeader.Children.Add(scanStartupBtn);
            startupHeader.Children.Add(startupTitleSp);
            startupSp.Children.Add(startupHeader);

            if (_startupItems.Count == 0)
            {
                startupSp.Children.Add(new TextBlock
                {
                    Text = L("Başlangıç öğelerini görmek için 'Başlangıcı Tara' butonuna tıklayın.", "Click 'Scan Startup' to inspect startup applications."),
                    FontSize = 12,
                    Foreground = InkSecondary
                });
            }
            else
            {
                foreach (StartupItem item in _startupItems)
                {
                    StartupItem current = item;
                    Border rowBox = new Border
                    {
                        Background = BgCanvas,
                        BorderBrush = BorderSubtle,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 4, 0, 0)
                    };
                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    StackPanel info = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
                    WrapPanel topLine = new WrapPanel();
                    topLine.Children.Add(new TextBlock
                    {
                        Text = current.Name,
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = InkPrimary,
                        Margin = new Thickness(0, 0, 8, 2)
                    });
                    topLine.Children.Add(CreatePill(
                        current.IsEnabled ? L("AKTİF", "ENABLED") : L("DEVRE DIŞI", "DISABLED"),
                        current.IsEnabled ? AppliedBg : DefaultBadgeBg,
                        current.IsEnabled ? AppliedFg : InkSecondary
                    ));
                    topLine.Children.Add(CreatePill(current.Location, DefaultBadgeBg, InkSecondary));
                    info.Children.Add(topLine);
                    info.Children.Add(new TextBlock
                    {
                        Text = current.Command,
                        FontSize = 11,
                        FontFamily = new FontFamily("Consolas"),
                        Foreground = InkConsole,
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    Grid.SetColumn(info, 0);

                    Button toggleBtn = CreateActionButton(current.IsEnabled ? L("Devre Dışı Bırak", "Disable") : L("Etkinleştir", "Enable"), !current.IsEnabled);
                    toggleBtn.VerticalAlignment = VerticalAlignment.Center;
                    toggleBtn.Click += (s2, e2) =>
                    {
                        if (current.IsMachineScope && !_ctx.IsAdmin)
                        {
                            Log(L("HATA: HKLM başlangıç öğesini değiştirmek için Yönetici yetkisi gerekir.", "ERROR: Administrator rights required to modify HKLM startup items."));
                            return;
                        }
                        bool targetEnable = !current.IsEnabled;
                        RunBackgroundWork(
                            string.Format(L("{0} başlangıç durumu güncelleniyor...", "Updating startup state for {0}..."), current.Name),
                            () =>
                            {
                                string err;
                                bool ok = StartupBloatManager.SetStartupItemEnabled(current, targetEnable, out err);
                                return new ActionResult(
                                    ok,
                                    ok ? string.Format("{0} -> {1}", current.Name, targetEnable ? "Etkinleştirildi" : "Devre dışı bırakıldı") : "Hata: " + err,
                                    ok ? string.Format("{0} -> {1}", current.Name, targetEnable ? "Enabled" : "Disabled") : "Error: " + err
                                );
                            },
                            res =>
                            {
                                Log(res.GetMessage(_lang));
                                _startupItems = StartupBloatManager.ScanStartupItems();
                                RenderActiveView();
                            }
                        );
                    };
                    Grid.SetColumn(toggleBtn, 1);

                    row.Children.Add(info);
                    row.Children.Add(toggleBtn);
                    rowBox.Child = row;
                    startupSp.Children.Add(rowBox);
                }
            }

            startupCard.Child = startupSp;
            _contentHost.Children.Add(startupCard);

            // 3. Safe UWP Bloatware Remover Card
            Border bloatCard = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 0, 12)
            };
            StackPanel bloatSp = new StackPanel();
            DockPanel bloatHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };

            Button scanBloatBtn = CreateActionButton(L("Bloatware Tara", "Scan Bloatware"), false);
            DockPanel.SetDock(scanBloatBtn, Dock.Right);
            scanBloatBtn.Click += (s, e) =>
            {
                RunBackgroundWork(
                    L("Kurulu UWP bloatware uygulamaları taranıyor...", "Scanning installed UWP bloatware apps..."),
                    () => StartupBloatManager.ScanBloatApps(),
                    items =>
                    {
                        _bloatItems = items != null ? items : new List<BloatAppItem>();
                        int installed = _bloatItems.Count(b => b.IsInstalled);
                        Log(string.Format(L("Bloatware taraması tamamlandı: {0} kurulu uygulama bulundu.", "Bloatware scan complete: {0} installed app(s) found."), installed));
                        RenderActiveView();
                    }
                );
            };

            StackPanel bloatTitleSp = new StackPanel();
            bloatTitleSp.Children.Add(new TextBlock
            {
                Text = L("Güvenli UWP Bloatware Kaldırıcı", "Safe Curated UWP Bloatware Remover"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary
            });
            bloatTitleSp.Children.Add(new TextBlock
            {
                Text = L("Microsoft Store, Ayarlar, Hesap Makinesi ve Windows Defender'a asla dokunmaz.", "Never touches Microsoft Store, Settings, Calculator, or Windows Defender."),
                FontSize = 12,
                Foreground = InkSecondary
            });
            bloatHeader.Children.Add(scanBloatBtn);
            bloatHeader.Children.Add(bloatTitleSp);
            bloatSp.Children.Add(bloatHeader);

            if (_bloatItems.Count == 0)
            {
                bloatSp.Children.Add(new TextBlock
                {
                    Text = L("Kurulu gereksiz Windows uygulamalarını taramak için 'Bloatware Tara' butonuna tıklayın.", "Click 'Scan Bloatware' to check for removable preinstalled UWP apps."),
                    FontSize = 12,
                    Foreground = InkSecondary
                });
            }
            else
            {
                foreach (BloatAppItem app in _bloatItems)
                {
                    BloatAppItem current = app;
                    Border rowBox = new Border
                    {
                        Background = BgCanvas,
                        BorderBrush = BorderSubtle,
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(10, 8, 10, 8),
                        Margin = new Thickness(0, 4, 0, 0)
                    };
                    Grid row = new Grid();
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    StackPanel info = new StackPanel();
                    WrapPanel topLine = new WrapPanel();
                    topLine.Children.Add(new TextBlock
                    {
                        Text = _lang == UiLanguage.EN ? current.DisplayNameEn : current.DisplayNameTr,
                        FontSize = 13,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = InkPrimary,
                        Margin = new Thickness(0, 0, 8, 2)
                    });
                    topLine.Children.Add(CreatePill(
                        current.IsInstalled ? L("KURULU", "INSTALLED") : L("KALDIRILDI / YOK", "NOT INSTALLED"),
                        current.IsInstalled ? RiskModBg : AppliedBg,
                        current.IsInstalled ? RiskModFg : AppliedFg
                    ));
                    info.Children.Add(topLine);
                    info.Children.Add(new TextBlock
                    {
                        Text = current.PackagePattern,
                        FontSize = 11,
                        FontFamily = new FontFamily("Consolas"),
                        Foreground = InkSecondary
                    });
                    Grid.SetColumn(info, 0);

                    if (current.IsInstalled)
                    {
                        Button rmBtn = CreateActionButton(L("Kaldır", "Remove"), false);
                        rmBtn.VerticalAlignment = VerticalAlignment.Center;
                        rmBtn.Click += (s2, e2) =>
                        {
                            RunBackgroundWork(
                                string.Format(L("{0} kaldırılıyor...", "Removing {0}..."), current.Name),
                                () =>
                                {
                                    string err;
                                    bool ok = StartupBloatManager.RemoveBloatApp(current.PackagePattern, out err);
                                    return new ActionResult(
                                        ok,
                                        ok ? current.DisplayNameTr + " kaldırıldı." : "Kaldırılamadı: " + err,
                                        ok ? current.DisplayNameEn + " removed." : "Removal failed: " + err
                                    );
                                },
                                res =>
                                {
                                    Log(res.GetMessage(_lang));
                                    RunBackgroundWork(
                                        L("UWP listesi yenileniyor...", "Refreshing UWP list..."),
                                        () => StartupBloatManager.ScanBloatApps(),
                                        items =>
                                        {
                                            _bloatItems = items != null ? items : new List<BloatAppItem>();
                                            RenderActiveView();
                                        }
                                    );
                                }
                            );
                        };
                        Grid.SetColumn(rmBtn, 1);
                        row.Children.Add(rmBtn);
                    }

                    row.Children.Add(info);
                    rowBox.Child = row;
                    bloatSp.Children.Add(rowBox);
                }
            }

            bloatCard.Child = bloatSp;
            _contentHost.Children.Add(bloatCard);
        }

        private void RenderToolsTab()
        {
            AddSectionHeader(
                L("Sistem Araçları & Onarım", "System Tools & Repair"),
                L("EMR Tweak yerleşik bakım, izin onarımı, temizlik, zaman eşitleme ve önyükleme yönetim araçları.", "Built-in EMR Tweak maintenance, permission repair, cleanup, time sync, and boot management utilities.")
            );

            // 1. NIC Low-Latency Driver Defaults
            AddToolCard(
                L("EMR Ağ Sürücüsü & Kayıt Defteri Optimizasyonu (NIC Defaults)", "EMR Network Driver & Registry Optimization (NIC Defaults)"),
                L("Fiziksel ağ adaptöründe AutoDisableGigabit, ApCompatMode, SipsEnabled, ReduceSpeedOnPowerDown ve DMACoalescing değerlerini 0 yaparak gecikmeyi düşürür.", "Sets AutoDisableGigabit, ApCompatMode, SipsEnabled, ReduceSpeedOnPowerDown, and DMACoalescing to 0 on physical NIC keys."),
                "HKLM\\...\\Control\\Class\\{4d36e972-...} -> *DMACoalescing, SipsEnabled, AutoDisableGigabit = 0",
                L("Çalıştır", "Run"),
                true,
                true,
                () => SystemEngine.ApplyNicLowLatencyDriverDefaults()
            );

            // 2. Temp & Cache Cleanup
            AddToolCard(
                L("Geçici Dosyalar ve Önbellek Temizliği (Temp & Prefetch)", "Temporary Files & Cache Cleanup (Temp & Prefetch)"),
                L("Kullanıcı %TEMP%, C:\\Windows\\Temp ve C:\\Windows\\Prefetch klasörlerindeki kilitli olmayan geçici dosyaları temizler ve açılan disk alanını raporlar.", "Removes unlocked temporary files from %TEMP%, C:\\Windows\\Temp, and C:\\Windows\\Prefetch and reports freed disk space."),
                "%TEMP% | C:\\Windows\\Temp | C:\\Windows\\Prefetch",
                L("Temizle", "Clean Now"),
                false,
                true,
                () => SystemEngine.CleanTemporaryFiles()
            );

            // 3. Rebuild Performance Counters & WMI
            AddToolCard(
                L("Performans Sayaçları ve WMI Onarımı", "Rebuild Performance Counters & WMI"),
                L("Eksik veya bozuk Windows performans sayaçlarını ve WMI performans veritabanını yeniden oluşturur.", "Rebuilds corrupt or missing Windows performance counters and resynchronizes WMI performance classes."),
                "lodctr /r && winmgmt /resyncperf",
                L("Onar", "Rebuild"),
                true,
                false,
                () => SystemEngine.RebuildPerformanceCounters()
            );

            // 4. Fix Errors 2502 & 2503
            AddToolCard(
                L("Windows Installer (2502 / 2503) İzin Onarımı", "Fix Windows Installer Errors (2502 / 2503)"),
                L("Program kurulum/kaldırma sırasında oluşan 2502 ve 2503 hatalarını çözmek için C:\\Windows\\Temp klasörü ACL izinlerini standart SID'lerle sıfırlar.", "Resets C:\\Windows\\Temp ACL permissions with standard Windows SIDs to resolve installer errors 2502 and 2503."),
                "icacls %windir%\\Temp /grant:r *S-1-5-32-545:(OI)(CI)F ...",
                L("İzinleri Onar", "Fix Permissions"),
                true,
                false,
                () => SystemEngine.FixInstallerPermissions2502_2503()
            );

            // 5. NTP Time Sync
            AddToolCard(
                L("NTP Atomik Saat Senkronizasyonu (pool.ntp.org)", "NTP Atomic Clock Synchronization (pool.ntp.org)"),
                L("Windows Saat hizmetini (w32time) başlatır ve sistem saatini global NTP sunucularıyla zorunlu olarak eşitler.", "Starts w32time and forces immediate clock synchronization with pool.ntp.org NTP servers."),
                "w32tm /config /manualpeerlist:\"0.pool.ntp.org ...\" && w32tm /resync /force",
                L("Saati Eşitle", "Sync Clock"),
                true,
                false,
                () => SystemEngine.SyncNtpTime()
            );

            // 6. DISM & SFC Repair
            AddToolCard(
                L("DISM & SFC Sistem Dosyası Onarımı", "DISM & SFC System File Integrity Repair"),
                L("Bozuk Windows bileşen deposunu ve korumalı sistem dosyalarını onarmak için yönetici konsolunda DISM RestoreHealth + SFC /scannow başlatır.", "Launches an elevated console running DISM /RestoreHealth and sfc /scannow to repair system files."),
                "dism /online /cleanup-image /restorehealth && sfc /scannow",
                L("Onarımı Başlat", "Start Repair"),
                true,
                false,
                () => SystemEngine.LaunchDismAndSfcRepair()
            );

            // 7. Safe Mode Boot Control
            Border safeCard = new Border
            {
                Background = BgSurface,
                BorderBrush = _ctx.IsSafeBootEnabled ? AccentPrimary : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 0, 12)
            };

            StackPanel safeSp = new StackPanel();
            WrapPanel safeHeader = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            safeHeader.Children.Add(new TextBlock
            {
                Text = L("Güvenli Mod (Safe Mode) Önyükleme Kontrolü", "Safe Mode Boot Control"),
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                Margin = new Thickness(0, 0, 10, 4)
            });
            safeHeader.Children.Add(CreatePill(
                _ctx.IsSafeBootEnabled ? L("GÜVENLİ MOD AKTİF", "SAFE BOOT ARMED") : L("NORMAL ÖNYÜKLEME", "NORMAL BOOT"),
                _ctx.IsSafeBootEnabled ? RiskModBg : AppliedBg,
                _ctx.IsSafeBootEnabled ? RiskModFg : AppliedFg
            ));

            safeSp.Children.Add(safeHeader);
            safeSp.Children.Add(new TextBlock
            {
                Text = L("Sonraki yeniden başlatmada sistemin Güvenli Mod'da açılmasını ayarlayın veya normal önyüklemeye geri döndürün.", "Schedule Windows to boot into Safe Mode on next restart or return to normal boot."),
                FontSize = 13,
                Foreground = InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });
            safeSp.Children.Add(new TextBlock
            {
                Text = "bcdedit /set {current} safeboot [minimal | network]  |  bcdedit /deletevalue {current} safeboot",
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                Foreground = InkConsole,
                Margin = new Thickness(0, 0, 0, 12)
            });

            WrapPanel safeBtns = new WrapPanel();
            Button sbMin = CreateActionButton(L("Güvenli Mod (Minimal)", "Safe Mode (Minimal)"), false);
            sbMin.Margin = new Thickness(0, 0, 8, 4);
            sbMin.Click += (s, e) => RunToolAction(true, () => SystemEngine.SetSafeBootMode("minimal"));

            Button sbNet = CreateActionButton(L("Ağ İle Güvenli Mod", "Safe Mode (Networking)"), false);
            sbNet.Margin = new Thickness(0, 0, 8, 4);
            sbNet.Click += (s, e) => RunToolAction(true, () => SystemEngine.SetSafeBootMode("network"));

            Button sbNormal = CreateActionButton(L("Normal Önyüklemeye Dön", "Return to Normal Boot"), true);
            sbNormal.Margin = new Thickness(0, 0, 8, 4);
            sbNormal.Click += (s, e) => RunToolAction(true, () => SystemEngine.SetSafeBootMode("normal"));

            safeBtns.Children.Add(sbMin);
            safeBtns.Children.Add(sbNet);
            safeBtns.Children.Add(sbNormal);
            safeSp.Children.Add(safeBtns);
            safeCard.Child = safeSp;
            _contentHost.Children.Add(safeCard);
        }

        private void AddToolCard(string title, string desc, string tech, string btnLabel, bool requiresAdmin, bool isPrimary, Func<ActionResult> action)
        {
            Border card = new Border
            {
                Background = BgSurface,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(18, 14, 18, 14),
                Margin = new Thickness(0, 0, 0, 12)
            };

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel { Margin = new Thickness(0, 0, 18, 0) };
            left.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = InkPrimary,
                Margin = new Thickness(0, 0, 0, 6)
            });
            left.Children.Add(new TextBlock
            {
                Text = desc,
                FontSize = 13,
                Foreground = InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 0, 0, 6)
            });
            left.Children.Add(new TextBlock
            {
                Text = tech,
                FontSize = 11,
                FontFamily = new FontFamily("Consolas"),
                Foreground = InkConsole,
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(left, 0);

            Button btn = CreateActionButton(btnLabel, isPrimary);
            btn.VerticalAlignment = VerticalAlignment.Center;
            btn.Click += (s, e) => RunToolAction(requiresAdmin, action);
            Grid.SetColumn(btn, 1);

            grid.Children.Add(left);
            grid.Children.Add(btn);
            card.Child = grid;
            _contentHost.Children.Add(card);
        }

        private void RunToolAction(bool requiresAdmin, Func<ActionResult> action)
        {
            if (requiresAdmin && !_ctx.IsAdmin)
            {
                Log(L(
                    "HATA: Bu sistem aracı Yönetici yetkisi gerektirir. Sol panelden 'Yönetici Olarak Yeniden Başlat' butonunu kullanın.",
                    "ERROR: This system tool requires Administrator privileges. Use 'Restart as Administrator' on the left panel."
                ));
                return;
            }
            RunBackgroundWork(
                L("Sistem aracı çalıştırılıyor...", "Running system tool..."),
                () => action(),
                r =>
                {
                    if (r != null) Log(r.GetMessage(_lang));
                    RefreshSystemStateAsync(false);
                }
            );
        }

        private Border CreateStateBadge(TweakState state)
        {
            switch (state)
            {
                case TweakState.Applied:
                    return CreatePill(L("UYGULANDI", "APPLIED"), AppliedBg, AppliedFg);
                case TweakState.Partial:
                    return CreatePill(L("KISMİ", "PARTIAL"), RiskModBg, RiskModFg);
                case TweakState.Default:
                    return CreatePill(L("VARSAYILAN", "DEFAULT"), DefaultBadgeBg, InkSecondary);
                default:
                    return CreatePill(L("BİLİNMİYOR", "UNKNOWN"), DefaultBadgeBg, InkSecondary);
            }
        }

        private Border CreateRiskBadge(RiskLevel risk)
        {
            switch (risk)
            {
                case RiskLevel.Safe:
                    return CreatePill(L("Güvenli", "Safe"), AppliedBg, AppliedFg);
                case RiskLevel.Moderate:
                    return CreatePill(L("Orta Seviye", "Moderate"), RiskModBg, RiskModFg);
                default:
                    return CreatePill(L("Gelişmiş", "Advanced"), RiskAdvBg, RiskAdvFg);
            }
        }

        private Border CreatePill(string text, Brush bg, Brush fg)
        {
            Border b = new Border
            {
                Background = bg,
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 6, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg
            };
            return b;
        }

        private void AddSectionHeader(string title, string subtitle)
        {
            _contentHost.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = InkPrimary
            });
            _contentHost.Children.Add(new TextBlock
            {
                Text = subtitle,
                FontSize = 13,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 4, 0, 18),
                TextWrapping = TextWrapping.Wrap
            });
        }

        private void AddInfoBanner(string message, bool isSuccess)
        {
            Border b = new Border
            {
                Background = isSuccess ? AppliedBg : BgSurface,
                BorderBrush = isSuccess ? AccentPrimary : BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 14)
            };
            b.Child = new TextBlock
            {
                Text = message,
                FontSize = 13,
                Foreground = isSuccess ? AppliedFg : InkSecondary,
                TextWrapping = TextWrapping.Wrap
            };
            _contentHost.Children.Add(b);
        }

        private void ExecuteSingleTweak(TweakDefinition tweak, bool revert)
        {
            if (tweak.RequiresAdmin && !_ctx.IsAdmin)
            {
                Log(string.Format(
                    L("HATA [{0}]: Bu ayar Yönetici yetkisi gerektirir. Sol panelden 'Yönetici Olarak Yeniden Başlat' butonuna tıklayın.", "ERROR [{0}]: Administrator rights required. Click 'Restart as Administrator' on the left sidebar."),
                    tweak.GetName(_lang)
                ));
                return;
            }

            string verb = revert ? L("GERİ AL", "REVERT") : L("UYGULA", "APPLY");
            SystemContext ctxCopy = _ctx;
            RunBackgroundWork(
                string.Format("[{0}] {1}...", verb, tweak.GetName(_lang)),
                () =>
                {
                    if (revert)
                    {
                        return tweak.Revert(ctxCopy);
                    }
                    using (SnapshotManager.BeginTweakScope(tweak.Id))
                    {
                        return tweak.Apply(ctxCopy);
                    }
                },
                res =>
                {
                    if (res != null)
                    {
                        Log(string.Format("[{0}] {1}: {2}", verb, tweak.GetName(_lang), res.GetMessage(_lang)));
                    }
                    RefreshSystemStateAsync(false);
                }
            );
        }

        private void ApplyProfileBatch(string profileName, string[] tweakIds, bool revert)
        {
            SystemContext ctxCopy = _ctx;
            UiLanguage langCopy = _lang;
            Log(string.Format(L("Profil başlatılıyor: {0} ({1} ayar)...", "Starting profile: {0} ({1} tweaks)..."), profileName, tweakIds.Length));

            RunBackgroundWork(
                string.Format(L("Profil uygulanıyor: {0}...", "Applying profile: {0}..."), profileName),
                () =>
                {
                    int ok = 0;
                    int fail = 0;
                    List<string> lines = new List<string>();
                    foreach (string id in tweakIds)
                    {
                        TweakDefinition tweak = _allTweaks.FirstOrDefault(t => t.Id == id);
                        if (tweak == null) continue;
                        if (tweak.RequiresAdmin && !ctxCopy.IsAdmin)
                        {
                            fail++;
                            lines.Add((langCopy == UiLanguage.EN ? "SKIPPED (Admin Required): " : "ATLANDI (Yönetici Gerekli): ") + tweak.GetName(langCopy));
                            continue;
                        }
                        try
                        {
                            ActionResult res;
                            if (revert)
                            {
                                res = tweak.Revert(ctxCopy);
                            }
                            else
                            {
                                using (SnapshotManager.BeginTweakScope(tweak.Id))
                                {
                                    res = tweak.Apply(ctxCopy);
                                }
                            }
                            if (res.Success) ok++; else fail++;
                            lines.Add("  -> " + tweak.GetName(langCopy) + ": " + res.GetMessage(langCopy));
                        }
                        catch (Exception ex)
                        {
                            fail++;
                            lines.Add((langCopy == UiLanguage.EN ? "  -> ERROR (" : "  -> HATA (") + tweak.GetName(langCopy) + "): " + ex.Message);
                        }
                    }
                    lines.Add(string.Format(
                        langCopy == UiLanguage.EN
                            ? "Profile completed ({0}): {1} succeeded, {2} failed/skipped."
                            : "Profil tamamlandı ({0}): {1} başarılı, {2} başarısız/atlandı.",
                        profileName, ok, fail
                    ));
                    return lines;
                },
                lines =>
                {
                    if (lines != null)
                    {
                        foreach (string line in lines)
                        {
                            Log(line);
                        }
                    }
                    RefreshSystemStateAsync(false);
                }
            );
        }

        private void ExportReport()
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string fileName = string.Format("EmrTweak_Report_{0:yyyyMMdd_HHmmss}.txt", DateTime.Now);
                string targetPath = Path.Combine(desktop, fileName);

                StringBuilder sb = new StringBuilder();
                sb.AppendLine(L("=== EMR TWEAK SİSTEM DURUM RAPORU ===", "=== EMR TWEAK SYSTEM STATUS REPORT ==="));
                sb.AppendLine(L("Tarih: ", "Date: ") + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                sb.AppendLine("OS: " + _ctx.OsCaption + " | " + _ctx.OsVersion);
                sb.AppendLine("CPU: " + _ctx.CpuName + " | RAM: " + _ctx.TotalRamGb + " GB");
                sb.AppendLine(L("Yönetici: ", "Administrator: ") + (_ctx.IsAdmin ? L("Evet", "Yes") : L("Hayır", "No")));
                sb.AppendLine(L("Ağ Bağdaştırıcısı: ", "Network Adapter: ") + _ctx.ActiveAdapterName + " (" + _ctx.LocalIp + ") DNS: " + _ctx.CurrentDns);
                sb.AppendLine(L("Güç Planı: ", "Power Plan: ") + _ctx.ActivePowerPlan);
                sb.AppendLine();
                sb.AppendLine(L("=== TWEAK DURUMLARI ===", "=== TWEAK STATES ==="));
                foreach (TweakDefinition t in _allTweaks)
                {
                    TweakState st = _stateCache.ContainsKey(t.Id) ? _stateCache[t.Id] : TweakState.Unknown;
                    sb.AppendLine(string.Format("[{0,-10}] [{1,-11}] {2} ({3})", st, t.Category, t.GetName(_lang), t.Id));
                }

                File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(true));
                Log(L("Sistem durum raporu kaydedildi: ", "System status report saved: ") + targetPath);
            }
            catch (Exception ex)
            {
                Log(L("Rapor dışa aktarma hatası: ", "Report export error: ") + ex.Message);
            }
        }

        private void Log(string message)
        {
            string line = string.Format("[{0:HH:mm:ss}] {1}", DateTime.Now, message);
            if (!string.IsNullOrEmpty(_logBox.Text))
            {
                _logBox.AppendText(Environment.NewLine + line);
            }
            else
            {
                _logBox.AppendText(line);
            }
            _logBox.ScrollToEnd();
        }
    }

    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                if (!Console.IsOutputRedirected)
                {
                    AttachConsole(-1);
                }

                if (args.Any(a => string.Equals(a, "--list-tweaks", StringComparison.OrdinalIgnoreCase)))
                {
                    return RunListTweaks();
                }

                if (args.Any(a => string.Equals(a, "--self-test", StringComparison.OrdinalIgnoreCase)))
                {
                    return RunSelfTest();
                }
            }

            Application app = new Application();
            MainWindow window = new MainWindow();
            app.Run(window);
            return 0;
        }

        private static int RunListTweaks()
        {
            List<TweakDefinition> tweaks = TweakCatalog.BuildAll();
            SystemContext ctx = SystemEngine.GatherSystemContext();
            Console.WriteLine("CATALOG_COUNT=" + tweaks.Count);
            foreach (TweakDefinition t in tweaks)
            {
                TweakState st = TweakState.Unknown;
                try { st = t.CheckState(ctx); } catch { st = TweakState.Unknown; }
                Console.WriteLine(string.Format("{0}\t{1}\t{2}\t{3}\t{4}\t{5}", t.Id, t.Category, t.Risk, st, t.NameTr, t.NameEn));
            }
            return 0;
        }

        private static int RunSelfTest()
        {
            try
            {
                List<TweakDefinition> tweaks = TweakCatalog.BuildAll();
                Console.WriteLine("CATALOG_COUNT=" + tweaks.Count);
                if (tweaks.Count < 60)
                {
                    Console.WriteLine("FAIL: CATALOG_COUNT < 60");
                    return 1;
                }

                // Unique IDs + Bilingual completeness + Zero external/Atlas dependency check
                HashSet<string> ids = new HashSet<string>();
                foreach (TweakDefinition t in tweaks)
                {
                    if (!ids.Add(t.Id))
                    {
                        Console.WriteLine("FAIL: Duplicate tweak id " + t.Id);
                        return 1;
                    }
                    if (string.IsNullOrWhiteSpace(t.NameTr) || string.IsNullOrWhiteSpace(t.NameEn) ||
                        string.IsNullOrWhiteSpace(t.DescriptionTr) || string.IsNullOrWhiteSpace(t.DescriptionEn))
                    {
                        Console.WriteLine("FAIL: Missing TR/EN translation on " + t.Id);
                        return 1;
                    }
                    string combined = (t.Id + " " + t.NameTr + " " + t.NameEn + " " + t.DescriptionTr + " " + t.DescriptionEn + " " + t.TechnicalDetails).ToLowerInvariant();
                    if (combined.Contains("atlas"))
                    {
                        Console.WriteLine("FAIL: External Atlas reference found in " + t.Id);
                        return 1;
                    }
                }
                Console.WriteLine("BILINGUAL_CHECK_OK");
                Console.WriteLine("NO_ATLAS_DEPENDENCY_OK");

                // Live system state scan
                SystemContext ctx = SystemEngine.GatherSystemContext();
                int scanned = 0;
                foreach (TweakDefinition t in tweaks)
                {
                    TweakState st = t.CheckState(ctx);
                    scanned++;
                    GC.KeepAlive(st);
                }
                Console.WriteLine(string.Format("LIVE_STATE_SCAN_OK (Scanned={0}, OS={1}, Adapter={2}, Power={3})", scanned, ctx.OsCaption, ctx.ActiveAdapterName, ctx.ActivePowerPlan));

                // Safe reversible HKCU registry test
                string testKey = @"Software\EmrTweak\SelfTest";
                SystemEngine.WriteRegDword(RegistryHive.CurrentUser, testKey, "PingOptTest", 1337);
                int? readBack = SystemEngine.ReadRegInt(RegistryHive.CurrentUser, testKey, "PingOptTest");
                if (readBack != 1337)
                {
                    Console.WriteLine("FAIL: REVERSIBLE_REGISTRY_TEST write/read mismatch");
                    return 1;
                }
                SystemEngine.DeleteRegValue(RegistryHive.CurrentUser, testKey, "PingOptTest");
                SystemEngine.DeleteRegTree(RegistryHive.CurrentUser, testKey);
                if (SystemEngine.RegKeyExists(RegistryHive.CurrentUser, testKey))
                {
                    Console.WriteLine("FAIL: REVERSIBLE_REGISTRY_TEST cleanup failed");
                    return 1;
                }
                Console.WriteLine("REVERSIBLE_REGISTRY_TEST_OK");

                // Universal JSON Snapshot backup & restore test
                string snapTestKey = @"Software\EmrTweak\SelfTestSnapshot";
                string snapTweakId = "selftest_snap";
                SystemEngine.WriteRegString(RegistryHive.CurrentUser, snapTestKey, "Flags", "510");
                string savedSnapPath = string.Empty;
                using (SnapshotManager.SnapshotScope scope = SnapshotManager.BeginTweakScope(snapTweakId))
                {
                    SystemEngine.WriteRegString(RegistryHive.CurrentUser, snapTestKey, "Flags", "0");
                    scope.Dispose();
                    savedSnapPath = scope.LastSavedSnapshotPath;
                }
                if (string.IsNullOrEmpty(savedSnapPath) || !File.Exists(savedSnapPath))
                {
                    Console.WriteLine("FAIL: SNAPSHOT_BACKUP_OK snapshot file not created");
                    return 1;
                }
                int restoredCount = SnapshotManager.RestoreTweakFromBaseline(snapTweakId);
                string restoredVal = SystemEngine.ReadRegString(RegistryHive.CurrentUser, snapTestKey, "Flags");
                SnapshotManager.RemoveTweakFromBaseline(snapTweakId);
                SystemEngine.DeleteRegTree(RegistryHive.CurrentUser, snapTestKey);
                try { File.Delete(savedSnapPath); } catch { }
                if (restoredCount < 1 || restoredVal != "510")
                {
                    Console.WriteLine("FAIL: SNAPSHOT_BACKUP_OK restore mismatch: " + restoredVal);
                    return 1;
                }
                Console.WriteLine("SNAPSHOT_BACKUP_OK");

                // Async RunProcess normal + timeout kill test (no deadlock, no InvalidOperationException)
                int procOkCode;
                string procOkOut = SystemEngine.RunProcess("cmd.exe", "/c echo ASYNC_OK", out procOkCode, 5000);
                if (procOkCode != 0 || procOkOut.IndexOf("ASYNC_OK", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Console.WriteLine("FAIL: RUNPROCESS_ASYNC_OK normal run failed");
                    return 1;
                }
                int timeoutCode;
                SystemEngine.RunProcess("cmd.exe", "/c ping -n 6 127.0.0.1 >nul", out timeoutCode, 350);
                if (timeoutCode != -1)
                {
                    Console.WriteLine("FAIL: RUNPROCESS_ASYNC_OK timeout did not return -1");
                    return 1;
                }
                Console.WriteLine("RUNPROCESS_ASYNC_OK");

                // Metrics Snapshot + Markdown + PNG card test
                SystemMetricsSnapshot snapBefore = SystemMetricsSnapshot.Capture(18.4, "Cloudflare");
                SystemMetricsSnapshot snapAfter = SystemMetricsSnapshot.Capture(12.1, "Cloudflare");
                string mdReport = SystemMetricsSnapshot.BuildMarkdownReport(snapBefore, snapAfter, true);
                if (string.IsNullOrWhiteSpace(mdReport) || mdReport.IndexOf("|", StringComparison.Ordinal) < 0)
                {
                    Console.WriteLine("FAIL: METRICS_REPORT_OK markdown report empty");
                    return 1;
                }
                string tmpPng = Path.Combine(Path.GetTempPath(), "emrtweak_selftest_card.png");
                try
                {
                    SystemMetricsSnapshot.SaveComparisonPng(snapBefore, snapAfter, true, tmpPng);
                    FileInfo pngFi = new FileInfo(tmpPng);
                    if (!pngFi.Exists || pngFi.Length < 1000)
                    {
                        Console.WriteLine("FAIL: METRICS_REPORT_OK PNG card invalid");
                        return 1;
                    }
                }
                finally
                {
                    try { if (File.Exists(tmpPng)) File.Delete(tmpPng); } catch { }
                }
                Console.WriteLine("METRICS_REPORT_OK");

                // Deep Disk Cleaner scan test
                List<CleanupCategory> scanCats = DeepDiskCleaner.ScanReclaimableSpace();
                if (scanCats == null || scanCats.Count == 0)
                {
                    Console.WriteLine("FAIL: CLEANER_SCAN_OK returned empty categories");
                    return 1;
                }
                Console.WriteLine("CLEANER_SCAN_OK (Categories=" + scanCats.Count + ")");

                // Profile JSON Export / Import round-trip test
                List<string> sampleIds = new List<string>();
                sampleIds.Add("net_nagle");
                sampleIds.Add("perf_mmcss");
                string exportedJson = ProfileSharing.ExportProfileJson("SelfTestProfile", sampleIds);
                string importedName;
                List<string> importedIds = ProfileSharing.ImportProfileJson(exportedJson, out importedName);
                if (importedIds == null || importedIds.Count != 2 || importedIds[0] != "net_nagle" || importedIds[1] != "perf_mmcss")
                {
                    Console.WriteLine("FAIL: PROFILE_JSON_OK round-trip mismatch");
                    return 1;
                }
                Console.WriteLine("PROFILE_JSON_OK");

                // WPF UI instantiation + TR/EN tab rendering check
                MainWindow smokeWin = new MainWindow();
                int tabCount = smokeWin.VerifyAllTabsRenderAndBilingual();
                smokeWin.Close();
                Console.WriteLine(string.Format("UI_INSTANTIATION_OK (Tabs={0}, LangSwitch=True)", tabCount));

                Console.WriteLine("SELF_TEST_RESULT=PASS");
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("SELF_TEST_RESULT=FAIL");
                Console.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
