using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace EmrTweak.Modules
{
    public static class ProfileSharing
    {
        public static string ExportProfileJson(string profileName, List<string> tweakIds)
        {
            string safeName = string.IsNullOrEmpty(profileName) ? "Custom Profile" : profileName;
            List<string> ids = tweakIds != null ? tweakIds : new List<string>();

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            sb.Append("  \"schema\": \"emr-tweak-profile-v1\",");
            sb.AppendLine();
            sb.Append("  \"name\": \"");
            sb.Append(EscapeJsonString(safeName));
            sb.AppendLine("\",");
            sb.Append("  \"exportedAt\": \"");
            sb.Append(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            sb.AppendLine("\",");
            sb.Append("  \"tweaks\": [");

            List<string> unique = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (!string.IsNullOrEmpty(id))
                {
                    string trimmed = id.Trim();
                    if (trimmed.Length > 0 && seen.Add(trimmed))
                    {
                        unique.Add(trimmed);
                    }
                }
            }

            if (unique.Count > 0)
            {
                sb.AppendLine();
                for (int i = 0; i < unique.Count; i++)
                {
                    sb.Append("    \"");
                    sb.Append(EscapeJsonString(unique[i]));
                    sb.Append("\"");
                    if (i < unique.Count - 1)
                    {
                        sb.Append(",");
                    }
                    sb.AppendLine();
                }
                sb.Append("  ]");
            }
            else
            {
                sb.Append("]");
            }

            sb.AppendLine();
            sb.Append("}");
            return sb.ToString();
        }

        public static List<string> ImportProfileJson(string json, out string profileName)
        {
            profileName = "Imported Profile";
            List<string> result = new List<string>();

            if (string.IsNullOrEmpty(json))
            {
                return result;
            }

            string parsedName = ExtractJsonStringProperty(json, "name");
            if (!string.IsNullOrEmpty(parsedName))
            {
                profileName = parsedName;
            }

            List<string> parsedTweaks = ExtractJsonStringArrayProperty(json, "tweaks");
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parsedTweaks.Count; i++)
            {
                string item = parsedTweaks[i];
                if (!string.IsNullOrEmpty(item))
                {
                    string trimmed = item.Trim();
                    if (trimmed.Length > 0 && seen.Add(trimmed))
                    {
                        result.Add(trimmed);
                    }
                }
            }

            return result;
        }

        internal static string EscapeJsonString(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder(input.Length + 8);
            for (int i = 0; i < input.Length; i++)
            {
                char c = input[i];
                switch (c)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\b':
                        sb.Append("\\b");
                        break;
                    case '\f':
                        sb.Append("\\f");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (c < 0x20)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }

            return sb.ToString();
        }

        internal static string ExtractJsonStringProperty(string json, string propertyName)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(propertyName))
            {
                return string.Empty;
            }

            int pos = FindJsonPropertyValueStart(json, propertyName);
            if (pos < 0 || pos >= json.Length || json[pos] != '"')
            {
                return string.Empty;
            }

            int nextPos;
            return ReadJsonString(json, pos, out nextPos);
        }

        private static List<string> ExtractJsonStringArrayProperty(string json, string propertyName)
        {
            List<string> items = new List<string>();
            int pos = FindJsonPropertyValueStart(json, propertyName);
            if (pos < 0 || pos >= json.Length || json[pos] != '[')
            {
                return items;
            }

            pos++; // skip '['
            while (pos < json.Length)
            {
                pos = SkipWhitespace(json, pos);
                if (pos >= json.Length)
                {
                    break;
                }

                char c = json[pos];
                if (c == ']')
                {
                    break;
                }
                if (c == ',')
                {
                    pos++;
                    continue;
                }
                if (c == '"')
                {
                    int nextPos;
                    string value = ReadJsonString(json, pos, out nextPos);
                    items.Add(value);
                    pos = nextPos;
                }
                else
                {
                    pos++;
                }
            }

            return items;
        }

        private static int FindJsonPropertyValueStart(string json, string propertyName)
        {
            int pos = 0;
            while (pos < json.Length)
            {
                if (json[pos] == '"')
                {
                    int afterKey;
                    string key = ReadJsonString(json, pos, out afterKey);
                    int scan = SkipWhitespace(json, afterKey);
                    if (scan < json.Length && json[scan] == ':')
                    {
                        int valueStart = SkipWhitespace(json, scan + 1);
                        if (string.Equals(key, propertyName, StringComparison.Ordinal))
                        {
                            return valueStart;
                        }
                        pos = valueStart;
                        continue;
                    }
                    pos = afterKey;
                }
                else
                {
                    pos++;
                }
            }

            return -1;
        }

        private static int SkipWhitespace(string text, int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            return index;
        }

        private static string ReadJsonString(string json, int quoteIndex, out int nextIndex)
        {
            StringBuilder sb = new StringBuilder();
            int i = quoteIndex + 1;
            while (i < json.Length)
            {
                char c = json[i];
                if (c == '"')
                {
                    nextIndex = i + 1;
                    return sb.ToString();
                }
                if (c == '\\' && i + 1 < json.Length)
                {
                    i++;
                    char esc = json[i];
                    switch (esc)
                    {
                        case '"':
                            sb.Append('"');
                            break;
                        case '\\':
                            sb.Append('\\');
                            break;
                        case '/':
                            sb.Append('/');
                            break;
                        case 'b':
                            sb.Append('\b');
                            break;
                        case 'f':
                            sb.Append('\f');
                            break;
                        case 'n':
                            sb.Append('\n');
                            break;
                        case 'r':
                            sb.Append('\r');
                            break;
                        case 't':
                            sb.Append('\t');
                            break;
                        case 'u':
                            if (i + 4 < json.Length)
                            {
                                string hex = json.Substring(i + 1, 4);
                                int codePoint;
                                if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out codePoint))
                                {
                                    sb.Append((char)codePoint);
                                    i += 4;
                                }
                            }
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
                i++;
            }

            nextIndex = json.Length;
            return sb.ToString();
        }
    }

    public static class UpdateChecker
    {
        private const string LatestReleaseApiUrl = "https://api.github.com/repos/halilemret/emr-tweak/releases/latest";

        public static bool CheckLatestRelease(string currentVersion, out string latestTag, out string releaseUrl, out string error)
        {
            latestTag = string.Empty;
            releaseUrl = string.Empty;
            error = string.Empty;

            try
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                }
                catch
                {
                }

                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(LatestReleaseApiUrl);
                request.Method = "GET";
                request.UserAgent = "EmrTweak";
                request.Accept = "application/vnd.github+json";
                request.Timeout = 5000;
                request.ReadWriteTimeout = 5000;

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                {
                    using (Stream stream = response.GetResponseStream())
                    {
                        if (stream == null)
                        {
                            error = "Empty response stream.";
                            return false;
                        }

                        using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string body = reader.ReadToEnd();
                            latestTag = ProfileSharing.ExtractJsonStringProperty(body, "tag_name");
                            releaseUrl = ProfileSharing.ExtractJsonStringProperty(body, "html_url");

                            if (string.IsNullOrEmpty(latestTag))
                            {
                                error = "Release tag not found in GitHub response.";
                                return false;
                            }

                            return IsNewerVersion(currentVersion, latestTag);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool IsNewerVersion(string currentVersion, string latestTag)
        {
            string curNorm = NormalizeVersionString(currentVersion);
            string latNorm = NormalizeVersionString(latestTag);

            if (string.IsNullOrEmpty(latNorm))
            {
                return false;
            }
            if (string.IsNullOrEmpty(curNorm))
            {
                return true;
            }

            Version curVer;
            Version latVer;
            if (Version.TryParse(curNorm, out curVer) && Version.TryParse(latNorm, out latVer))
            {
                return latVer > curVer;
            }

            return !string.Equals(curNorm, latNorm, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeVersionString(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring(1);
            }

            int dashIndex = trimmed.IndexOf('-');
            if (dashIndex > 0)
            {
                trimmed = trimmed.Substring(0, dashIndex);
            }

            return trimmed.Trim();
        }
    }
}
