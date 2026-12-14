using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace DeskWidgets
{
    public static class SecretStore
    {
        private const string Prefix = "dpapi:";

        public static string Protect(string plain)
        {
            if (string.IsNullOrWhiteSpace(plain)) return "";
            if (plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;
            try
            {
                byte[] data = Encoding.UTF8.GetBytes(plain.Trim());
                byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
                return Prefix + Convert.ToBase64String(enc);
            }
            catch { return plain.Trim(); }
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return "";
            if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored.Trim();
            try
            {
                byte[] enc = Convert.FromBase64String(stored.Substring(Prefix.Length));
                byte[] data = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data).Trim();
            }
            catch { return ""; }
        }

        public static string MaskHint(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return "";
            string s = key.Trim();
            if (s.Length >= 10) return s.Substring(0, 4) + "••••••" + s.Substring(s.Length - 4);
            if (s.Length >= 5) return s.Substring(0, 2) + "••••" + s.Substring(s.Length - 2);
            return "••••";
        }
    }
    public class WidgetInstanceConfig
    {
        public string Id { get; set; }
        public string Type { get; set; }
        public bool Enabled { get; set; }
        public double? Left { get; set; }
        public double? Top { get; set; }
        public string Size { get; set; }
        public bool Topmost { get; set; }
        public bool Locked { get; set; }
        public double Opacity { get; set; }
        public Dictionary<string, object> Settings { get; set; }

        public WidgetInstanceConfig()
        {
            Enabled = true;
            Opacity = 1.0;
            Settings = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        public string GetString(string key, string fallback = "")
        {
            object v;
            if (Settings != null && Settings.TryGetValue(key, out v) && v != null)
            {
                string s = Convert.ToString(v, CultureInfo.InvariantCulture);
                return s ?? fallback;
            }
            return fallback;
        }

        public double? GetDoubleNullable(string key)
        {
            object v;
            if (Settings != null && Settings.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { }
            }
            return null;
        }

        public double GetDouble(string key, double fallback)
        {
            double? d = GetDoubleNullable(key);
            return d.HasValue ? d.Value : fallback;
        }

        public bool GetBool(string key, bool fallback)
        {
            object v;
            if (Settings != null && Settings.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { }
            }
            return fallback;
        }

        public void Set(string key, object value)
        {
            if (Settings == null) Settings = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            Settings[key] = value;
        }
    }

    public class AppConfig
    {
        public bool LockAll { get; set; }
        public bool SnapToGrid { get; set; }
        public bool? AutoThemeEnabled { get; set; }
        public bool? AutoThemeApps { get; set; }
        public bool? AutoThemeSystem { get; set; }
        public string QWeatherHost { get; set; }
        public string QWeatherKey { get; set; }
        public string CustomIpApiUrl { get; set; }
        public List<WidgetInstanceConfig> Widgets { get; set; }

        public AppConfig()
        {
            SnapToGrid = true;
            AutoThemeEnabled = true;
            AutoThemeApps = true;
            AutoThemeSystem = true;
            Widgets = new List<WidgetInstanceConfig>();
        }
    }

    public static class ConfigStore
    {
        private static readonly object Sync = new object();

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(BaseDir, "widgets-config.json"); }
        }

        public static AppConfig LoadOrMigrate()
        {
            lock (Sync)
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                if (File.Exists(ConfigPath))
                {
                    try
                    {
                        string raw = File.ReadAllText(ConfigPath, Encoding.UTF8);
                        var cfg = ser.Deserialize<AppConfig>(raw);
                        if (cfg != null)
                        {
                            if (cfg.Widgets == null) cfg.Widgets = new List<WidgetInstanceConfig>();
                            if (!cfg.AutoThemeEnabled.HasValue) cfg.AutoThemeEnabled = true;
                            if (!cfg.AutoThemeApps.HasValue) cfg.AutoThemeApps = true;
                            if (!cfg.AutoThemeSystem.HasValue) cfg.AutoThemeSystem = true;
                            cfg.QWeatherHost = SecretStore.Unprotect(cfg.QWeatherHost);
                            cfg.QWeatherKey = SecretStore.Unprotect(cfg.QWeatherKey);
                            cfg.CustomIpApiUrl = SecretStore.Unprotect(cfg.CustomIpApiUrl);
                            cfg.Widgets.RemoveAll(w =>
                                string.Equals(w.Type, "custom_api", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(w.Type, "quick_controls", StringComparison.OrdinalIgnoreCase));
                            foreach (var w in cfg.Widgets)
                            {
                                if (string.IsNullOrWhiteSpace(w.Id)) w.Id = Guid.NewGuid().ToString("N").Substring(0, 8);
                                if (w.Opacity <= 0.1 || w.Opacity > 1.0) w.Opacity = 1.0;
                                if (w.Settings == null) w.Settings = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                                else w.Settings = new Dictionary<string, object>(w.Settings, StringComparer.OrdinalIgnoreCase);

                                if (w.Settings.ContainsKey("QWeatherHost")) w.Set("QWeatherHost", SecretStore.Unprotect(w.GetString("QWeatherHost")));
                                if (w.Settings.ContainsKey("QWeatherKey")) w.Set("QWeatherKey", SecretStore.Unprotect(w.GetString("QWeatherKey")));

                                if (string.IsNullOrWhiteSpace(cfg.QWeatherHost) && !string.IsNullOrWhiteSpace(w.GetString("QWeatherHost")))
                                    cfg.QWeatherHost = w.GetString("QWeatherHost").Trim();
                                if (string.IsNullOrWhiteSpace(cfg.QWeatherKey) && !string.IsNullOrWhiteSpace(w.GetString("QWeatherKey")))
                                    cfg.QWeatherKey = w.GetString("QWeatherKey").Trim();
                            }
                            return cfg;
                        }
                    }
                    catch { }
                }

                // 首次启动：自动迁移目录内现有的 weather-config.json 和 sun-config.json
                var fresh = new AppConfig { SnapToGrid = true, LockAll = false };

                // 1. 迁移天气卡片
                var weather = new WidgetInstanceConfig
                {
                    Id = "weather-1",
                    Type = "weather",
                    Enabled = true,
                    Size = "large",
                    Topmost = false,
                    Opacity = 1.0
                };
                string oldWeatherPath = Path.Combine(BaseDir, "weather-config.json");
                if (File.Exists(oldWeatherPath))
                {
                    try
                    {
                        var dict = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(oldWeatherPath, Encoding.UTF8));
                        if (dict != null)
                        {
                            ApplyOldCommon(weather, dict);
                            CopyKey(dict, weather, "City");
                            CopyKey(dict, weather, "Lat");
                            CopyKey(dict, weather, "Lon");
                            CopyKey(dict, weather, "QWeatherHost");
                            CopyKey(dict, weather, "QWeatherKey");
                        }
                    }
                    catch { }
                }
                if (!weather.Settings.ContainsKey("City"))
                {
                    weather.Set("City", "");
                    weather.Set("Lat", null);
                    weather.Set("Lon", null);
                }
                fresh.Widgets.Add(weather);

                // 2. 迁移或初始化太阳位置卡片（默认开启 IP 自动定位）
                var sun = new WidgetInstanceConfig
                {
                    Id = "sun-1",
                    Type = "sun",
                    Enabled = true,
                    Size = "medium",
                    Topmost = false,
                    Opacity = 1.0
                };
                string oldSunPath = Path.Combine(BaseDir, "sun-config.json");
                if (File.Exists(oldSunPath))
                {
                    try
                    {
                        var dict = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(oldSunPath, Encoding.UTF8));
                        if (dict != null)
                        {
                            ApplyOldCommon(sun, dict);
                            CopyKey(dict, sun, "City");
                            CopyKey(dict, sun, "Lat");
                            CopyKey(dict, sun, "Lon");
                            CopyKey(dict, sun, "Heading");
                            CopyKey(dict, sun, "ShowCompass");
                        }
                    }
                    catch { }
                }
                if (!sun.Settings.ContainsKey("City")) sun.Set("City", "");
                if (!sun.GetDoubleNullable("Lat").HasValue) sun.Set("Lat", 39.9042);
                if (!sun.GetDoubleNullable("Lon").HasValue) sun.Set("Lon", 116.4074);
                if (!sun.GetDoubleNullable("Heading").HasValue) sun.Set("Heading", 180.0);
                if (!sun.Settings.ContainsKey("ShowCompass")) sun.Set("ShowCompass", true);
                if (!sun.Settings.ContainsKey("AutoLocate")) sun.Set("AutoLocate", true);
                fresh.Widgets.Add(sun);

                Save(fresh);
                return fresh;
            }
        }

        private static void ApplyOldCommon(WidgetInstanceConfig target, Dictionary<string, object> src)
        {
            object v;
            if (src.TryGetValue("Left", out v) && v != null) { try { target.Left = Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { } }
            if (src.TryGetValue("Top", out v) && v != null) { try { target.Top = Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { } }
            if (src.TryGetValue("Size", out v) && v != null) { target.Size = Convert.ToString(v, CultureInfo.InvariantCulture); }
            if (src.TryGetValue("Topmost", out v) && v != null) { try { target.Topmost = Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { } }
        }

        private static void CopyKey(Dictionary<string, object> src, WidgetInstanceConfig target, string key)
        {
            object v;
            if (src.TryGetValue(key, out v) && v != null)
            {
                target.Set(key, v);
            }
        }

        public static void Save(AppConfig cfg)
        {
            lock (Sync)
            {
                try
                {
                    // 仅对 API Key 使用当前 Windows 用户 DPAPI 加密，Host 与普通 URL 保持可读
                    var toSave = new AppConfig
                    {
                        LockAll = cfg.LockAll,
                        SnapToGrid = cfg.SnapToGrid,
                        AutoThemeEnabled = cfg.AutoThemeEnabled,
                        AutoThemeApps = cfg.AutoThemeApps,
                        AutoThemeSystem = cfg.AutoThemeSystem,
                        QWeatherHost = (cfg.QWeatherHost ?? "").Trim(),
                        QWeatherKey = SecretStore.Protect(cfg.QWeatherKey),
                        CustomIpApiUrl = (cfg.CustomIpApiUrl ?? "").Trim(),
                        Widgets = new List<WidgetInstanceConfig>()
                    };
                    if (cfg.Widgets != null)
                    {
                        foreach (var w in cfg.Widgets)
                        {
                            var copy = new WidgetInstanceConfig
                            {
                                Id = w.Id, Type = w.Type, Enabled = w.Enabled,
                                Left = w.Left, Top = w.Top, Size = w.Size,
                                Topmost = w.Topmost, Locked = w.Locked, Opacity = w.Opacity,
                                Settings = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                            };
                            if (w.Settings != null)
                            {
                                foreach (var kv in w.Settings)
                                {
                                    if (string.Equals(kv.Key, "QWeatherKey", StringComparison.OrdinalIgnoreCase))
                                    {
                                        copy.Settings[kv.Key] = SecretStore.Protect(Convert.ToString(kv.Value, CultureInfo.InvariantCulture));
                                    }
                                    else copy.Settings[kv.Key] = kv.Value;
                                }
                            }
                            toSave.Widgets.Add(copy);
                        }
                    }

                    var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                    string json = FormatJson(ser.Serialize(toSave));
                    string tmp = ConfigPath + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(ConfigPath)) File.Delete(ConfigPath);
                    File.Move(tmp, ConfigPath);
                }
                catch { }
            }
        }

        public static string FormatJson(string json)
        {
            var sb = new StringBuilder();
            int indent = 0;
            bool inString = false;
            bool escape = false;
            for (int i = 0; i < json.Length; i++)
            {
                char ch = json[i];
                if (inString)
                {
                    sb.Append(ch);
                    if (escape) { escape = false; }
                    else if (ch == '\\') { escape = true; }
                    else if (ch == '"') { inString = false; }
                }
                else
                {
                    switch (ch)
                    {
                        case '"':
                            inString = true;
                            sb.Append(ch);
                            break;
                        case '{':
                        case '[':
                            sb.Append(ch);
                            sb.AppendLine();
                            indent++;
                            sb.Append(' ', indent * 2);
                            break;
                        case '}':
                        case ']':
                            sb.AppendLine();
                            indent = Math.Max(0, indent - 1);
                            sb.Append(' ', indent * 2);
                            sb.Append(ch);
                            break;
                        case ',':
                            sb.Append(ch);
                            sb.AppendLine();
                            sb.Append(' ', indent * 2);
                            break;
                        case ':':
                            sb.Append(": ");
                            break;
                        default:
                            if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                            break;
                    }
                }
            }
            return sb.ToString();
        }
    }
}
