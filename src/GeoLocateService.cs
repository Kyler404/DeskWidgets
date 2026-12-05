using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DeskWidgets
{
    public class GeoLocationResult
    {
        public string City;
        public double Lat;
        public double Lon;
        public string Ip;
        public string Source;
    }

    /// <summary>
    /// 共享地理定位服务（供天气卡片与太阳位置共用）：
    /// 1. 优先通过国内直连接口获取本机真实宽带公网 IP（绕开代理/TUN 海外节点漂移）
    /// 2. 将真实 IP 交给用户的和风天气 GeoAPI (/geo/v2/city/lookup) 解析城市与经纬度
    /// 3. 若未配置和风 Key 或解析失败，自动回退国内城市名 -> Open-Meteo / Nominatim -> ip-api
    /// </summary>
    public static class GeoLocateService
    {
        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        }

        public static Tuple<string, string> ResolveQWeatherCreds(WidgetInstanceConfig cfg)
        {
            string host = cfg != null ? SecretStore.Unprotect(cfg.GetString("QWeatherHost", "")) : "";
            string key = cfg != null ? SecretStore.Unprotect(cfg.GetString("QWeatherKey", "")) : "";

            // 若当前组件未存 Key，优先读取全局配置 widgets-config.json（自动解密 DPAPI 字段）
            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(key))
            {
                try
                {
                    if (File.Exists(ConfigStore.ConfigPath))
                    {
                        var appCfg = CreateSerializer().Deserialize<AppConfig>(File.ReadAllText(ConfigStore.ConfigPath, Encoding.UTF8));
                        if (appCfg != null)
                        {
                            if (string.IsNullOrEmpty(host) && !string.IsNullOrWhiteSpace(appCfg.QWeatherHost)) host = SecretStore.Unprotect(appCfg.QWeatherHost);
                            if (string.IsNullOrEmpty(key) && !string.IsNullOrWhiteSpace(appCfg.QWeatherKey)) key = SecretStore.Unprotect(appCfg.QWeatherKey);
                            if ((string.IsNullOrEmpty(host) || string.IsNullOrEmpty(key)) && appCfg.Widgets != null)
                            {
                                foreach (var w in appCfg.Widgets)
                                {
                                    string h = SecretStore.Unprotect(w.GetString("QWeatherHost", ""));
                                    string k = SecretStore.Unprotect(w.GetString("QWeatherKey", ""));
                                    if (!string.IsNullOrEmpty(h) && !string.IsNullOrEmpty(k))
                                    {
                                        host = h; key = k; break;
                                    }
                                }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(key))
            {
                try
                {
                    string oldPath = Path.Combine(ConfigStore.BaseDir, "weather-config.json");
                    if (File.Exists(oldPath))
                    {
                        var d = CreateSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(oldPath, Encoding.UTF8));
                        if (d != null)
                        {
                            if (string.IsNullOrEmpty(host) && d.ContainsKey("QWeatherHost")) host = Convert.ToString(d["QWeatherHost"]).Trim();
                            if (string.IsNullOrEmpty(key) && d.ContainsKey("QWeatherKey")) key = Convert.ToString(d["QWeatherKey"]).Trim();
                        }
                    }
                }
                catch { }
            }

            host = Regex.Replace(host ?? "", "^https?://", "").Trim().TrimEnd('/');
            key = (key ?? "").Trim();
            return Tuple.Create(host, key);
        }

        public static string ResolveCustomIpApiUrl()
        {
            try
            {
                if (File.Exists(ConfigStore.ConfigPath))
                {
                    var appCfg = CreateSerializer().Deserialize<AppConfig>(File.ReadAllText(ConfigStore.ConfigPath, Encoding.UTF8));
                    if (appCfg != null && !string.IsNullOrWhiteSpace(appCfg.CustomIpApiUrl))
                        return SecretStore.Unprotect(appCfg.CustomIpApiUrl);
                }
            }
            catch { }
            return "";
        }

        public static GeoLocationResult LocateByIp(string qHost, string qKey)
        {
            return LocateByIp(qHost, qKey, ResolveCustomIpApiUrl());
        }

        public static GeoLocationResult LocateByIp(string qHost, string qKey, string customIpApiUrl)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            qHost = Regex.Replace(qHost ?? "", "^https?://", "").Trim().TrimEnd('/');
            qKey = (qKey ?? "").Trim();
            customIpApiUrl = (customIpApiUrl ?? "").Trim();

            string realIp = null;
            string fallbackCity = null;

            // 0. 若用户配置了自定义 IP / 定位接口，优先调用并智能解析
            if (!string.IsNullOrEmpty(customIpApiUrl))
            {
                try
                {
                    string raw = GetText(customIpApiUrl, 6, Encoding.UTF8, "DeskWidgets/1.0").Trim();
                    if (raw.StartsWith("{"))
                    {
                        var obj = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                        if (obj != null)
                        {
                            // 若内含 data 子对象则向下探测一层
                            var inner = (obj.ContainsKey("data") && obj["data"] is Dictionary<string, object>)
                                ? (Dictionary<string, object>)obj["data"] : obj;

                            double? lat = TryExtractDouble(inner, "lat", "latitude");
                            double? lon = TryExtractDouble(inner, "lon", "lng", "longitude");
                            string city = TryExtractString(inner, "city", "cityName", "regionName", "district", "name");
                            string ip = TryExtractString(inner, "ip", "query", "clientIp");

                            if (lat.HasValue && lon.HasValue)
                            {
                                return new GeoLocationResult
                                {
                                    City = string.IsNullOrEmpty(city) ? "自定义定位" : city,
                                    Lat = lat.Value,
                                    Lon = lon.Value,
                                    Ip = ip,
                                    Source = "自定义定位 API"
                                };
                            }
                            if (!string.IsNullOrEmpty(ip)) realIp = ip;
                            if (!string.IsNullOrEmpty(city)) fallbackCity = city;
                            if (string.IsNullOrEmpty(fallbackCity) && inner.ContainsKey("location") && inner["location"] is ArrayList)
                            {
                                var locs = (ArrayList)inner["location"];
                                for (int i = Math.Min(3, locs.Count - 1); i >= 1; i--)
                                {
                                    string s = Convert.ToString(locs[i]).Trim();
                                    if (!string.IsNullOrEmpty(s)) { fallbackCity = s; break; }
                                }
                            }
                        }
                    }
                    else
                    {
                        var m = Regex.Match(raw, @"\b(\d{1,3}(?:\.\d{1,3}){3})\b");
                        if (m.Success) realIp = m.Groups[1].Value;
                    }
                }
                catch { }
            }

            // 1. 优先用国内直连接口拿真实宽带 IP（代理规则模式下直连不走日本/香港等海外节点）
            if (string.IsNullOrEmpty(realIp) && string.IsNullOrEmpty(fallbackCity))
            {
                try
                {
                    var ipip = GetJson("https://myip.ipip.net/json", 5, null);
                    var data = ipip != null && ipip.ContainsKey("data") ? ipip["data"] as Dictionary<string, object> : null;
                    if (data != null)
                    {
                        if (data.ContainsKey("ip")) realIp = Convert.ToString(data["ip"]).Trim();
                        var locs = data.ContainsKey("location") ? data["location"] as ArrayList : null;
                        if (locs != null)
                        {
                            // ["中国","省","市","区","运营商"] -> 取最细粒度的市/区名
                            for (int i = Math.Min(3, locs.Count - 1); i >= 1; i--)
                            {
                                string s = Convert.ToString(locs[i]).Trim();
                                if (!string.IsNullOrEmpty(s)) { fallbackCity = s; break; }
                            }
                        }
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(realIp))
            {
                try
                {
                    string raw = GetText("https://cip.cc", 5, Encoding.UTF8, "curl/8.0");
                    var m = Regex.Match(raw, @"IP\s*:\s*([0-9\.]+)");
                    if (m.Success) realIp = m.Groups[1].Value.Trim();
                    var ma = Regex.Match(raw, @"地址\s*:\s*([^\r\n]+)");
                    if (ma.Success)
                    {
                        var parts = ma.Groups[1].Value.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length >= 2) fallbackCity = parts[parts.Length - 1];
                    }
                }
                catch { }
            }

            if (string.IsNullOrEmpty(realIp))
            {
                try
                {
                    string raw = GetText("https://whois.pconline.com.cn/ipJson.jsp?json=true", 5, Encoding.GetEncoding("GBK"), null);
                    var m = Regex.Match(raw, "\"ip\"\\s*:\\s*\"([0-9\\.]+)\"");
                    if (m.Success) realIp = m.Groups[1].Value;
                    var mc = Regex.Match(raw, "\"city\"\\s*:\\s*\"([^\"]+)\"");
                    if (mc.Success && !string.IsNullOrEmpty(mc.Groups[1].Value)) fallbackCity = mc.Groups[1].Value;
                }
                catch { }
            }

            // 2. 用拿到的真实公网 IP 直接请求用户的和风天气 GeoAPI 解析城市与精准经纬度
            if (!string.IsNullOrEmpty(realIp) && !string.IsNullOrEmpty(qHost) && !string.IsNullOrEmpty(qKey))
            {
                try
                {
                    var qw = LookupQWeather(realIp, qHost, qKey);
                    if (qw != null)
                    {
                        qw.Ip = realIp;
                        qw.Source = "和风天气 IP 定位";
                        return qw;
                    }
                }
                catch { }
            }

            // 3. 若未配和风 Key 但拿到了国内城市名，则用城市名解析坐标（不再错误落回海外代理节点）
            if (!string.IsNullOrEmpty(fallbackCity))
            {
                try
                {
                    var byCity = ResolveCity(fallbackCity, qHost, qKey);
                    byCity.Ip = realIp;
                    byCity.Source = "国内 IP 定位";
                    return byCity;
                }
                catch { }
            }

            // 4. 最终回退海外 ip-api（若已拿到真实 realIp，显式按 realIp 查询避免落到代理出口节点）
            string ipApiUrl = !string.IsNullOrEmpty(realIp)
                ? "http://ip-api.com/json/" + Uri.EscapeDataString(realIp) + "?lang=zh-CN"
                : "http://ip-api.com/json/?lang=zh-CN";
            var ipApi = GetJson(ipApiUrl, 6, null);
            return new GeoLocationResult
            {
                City = Convert.ToString(ipApi["city"]),
                Lat = Convert.ToDouble(ipApi["lat"], CultureInfo.InvariantCulture),
                Lon = Convert.ToDouble(ipApi["lon"], CultureInfo.InvariantCulture),
                Ip = ipApi.ContainsKey("query") ? Convert.ToString(ipApi["query"]) : realIp,
                Source = !string.IsNullOrEmpty(realIp) ? "自定义 IP 定位" : "ip-api"
            };
        }

        public static GeoLocationResult ResolveCity(string name, string qHost, string qKey)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            qHost = Regex.Replace(qHost ?? "", "^https?://", "").Trim().TrimEnd('/');
            qKey = (qKey ?? "").Trim();

            if (!string.IsNullOrEmpty(qHost) && !string.IsNullOrEmpty(qKey))
            {
                try
                {
                    var qw = LookupQWeather(name, qHost, qKey);
                    if (qw != null)
                    {
                        qw.Source = "和风天气";
                        return qw;
                    }
                }
                catch { }
            }

            string q = Uri.EscapeDataString(name);
            try
            {
                var om = GetJson("https://geocoding-api.open-meteo.com/v1/search?count=5&language=zh&name=" + q, 6, null);
                var results = om != null && om.ContainsKey("results") ? om["results"] as ArrayList : null;
                if (results != null && results.Count > 0)
                {
                    var hit = (Dictionary<string, object>)results[0];
                    return new GeoLocationResult
                    {
                        City = Convert.ToString(hit["name"]),
                        Lat = Convert.ToDouble(hit["latitude"], CultureInfo.InvariantCulture),
                        Lon = Convert.ToDouble(hit["longitude"], CultureInfo.InvariantCulture),
                        Source = "Open-Meteo"
                    };
                }
            }
            catch { }

            // 备用地理编码：OpenStreetMap Nominatim
            try
            {
                string raw = GetText("https://nominatim.openstreetmap.org/search?format=jsonv2&limit=3&accept-language=zh-CN&q=" + q, 8, Encoding.UTF8, "DeskWidgets/1.0 (personal desktop widget)");
                var arr = CreateSerializer().Deserialize<ArrayList>(raw);
                if (arr != null && arr.Count > 0)
                {
                    var hit = arr[0] as Dictionary<string, object>;
                    if (hit != null)
                    {
                        string cname = hit.ContainsKey("name") ? Convert.ToString(hit["name"]).Trim() : name;
                        if (string.IsNullOrEmpty(cname)) cname = name;
                        return new GeoLocationResult
                        {
                            City = cname,
                            Lat = Convert.ToDouble(hit["lat"], CultureInfo.InvariantCulture),
                            Lon = Convert.ToDouble(hit["lon"], CultureInfo.InvariantCulture),
                            Source = "Nominatim"
                        };
                    }
                }
            }
            catch { }

            throw new Exception("找不到城市：" + name);
        }

        private static GeoLocationResult LookupQWeather(string locationParam, string qHost, string qKey)
        {
            string q = Uri.EscapeDataString(locationParam);
            var g = GetJson("https://" + qHost + "/geo/v2/city/lookup?location=" + q + "&lang=zh", 6,
                new Dictionary<string, string> { { "X-QW-Api-Key", qKey } });
            if (g != null && Convert.ToString(g["code"]) == "200")
            {
                var locs = g.ContainsKey("location") ? g["location"] as ArrayList : null;
                if (locs != null && locs.Count > 0)
                {
                    var hit = (Dictionary<string, object>)locs[0];
                    return new GeoLocationResult
                    {
                        City = Convert.ToString(hit["name"]),
                        Lat = Convert.ToDouble(hit["lat"], CultureInfo.InvariantCulture),
                        Lon = Convert.ToDouble(hit["lon"], CultureInfo.InvariantCulture)
                    };
                }
            }
            return null;
        }

        private static string TryExtractString(Dictionary<string, object> d, params string[] keys)
        {
            if (d == null) return null;
            foreach (string k in keys)
            {
                foreach (var kv in d)
                {
                    if (string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                    {
                        string s = Convert.ToString(kv.Value, CultureInfo.InvariantCulture).Trim();
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
            }
            return null;
        }

        private static double? TryExtractDouble(Dictionary<string, object> d, params string[] keys)
        {
            string s = TryExtractString(d, keys);
            double v;
            if (!string.IsNullOrEmpty(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return null;
        }

        public static string TestConnectivity(string qHost, string qKey, string customIpUrl)
        {
            var lines = new List<string>();
            qHost = Regex.Replace(qHost ?? "", "^https?://", "").Trim().TrimEnd('/');
            qKey = (qKey ?? "").Trim();

            try
            {
                var loc = LocateByIp(qHost, qKey, customIpUrl);
                lines.Add(string.Format("✓ IP 定位成功：{0} ({1:0.####}, {2:0.####}) · 来源：{3}", loc.City, loc.Lat, loc.Lon, loc.Source));
                if (!string.IsNullOrEmpty(qHost) && !string.IsNullOrEmpty(qKey))
                {
                    string la = Math.Round(loc.Lat, 2).ToString(CultureInfo.InvariantCulture);
                    string lo = Math.Round(loc.Lon, 2).ToString(CultureInfo.InvariantCulture);
                    var cur = GetJson("https://" + qHost + "/weather/v1/current/" + la + "/" + lo + "?lang=zh&localTime=true", 8,
                        new Dictionary<string, string> { { "X-QW-Api-Key", qKey } });
                    var tempObj = cur != null && cur.ContainsKey("temperature") ? cur["temperature"] as Dictionary<string, object> : null;
                    var condObj = cur != null && cur.ContainsKey("condition") ? cur["condition"] as Dictionary<string, object> : null;
                    string tempStr = tempObj != null && tempObj.ContainsKey("value") ? Convert.ToString(tempObj["value"]) + "°C" : "OK";
                    string condStr = condObj != null && condObj.ContainsKey("text") ? Convert.ToString(condObj["text"]) : "";
                    lines.Add(string.Format("✓ 和风天气实况连通：{0} {1}", tempStr, condStr).Trim());
                }
                else
                {
                    lines.Add("ℹ 未填写和风 API Key，天气卡片将自动使用 Open-Meteo 免费数据");
                }
            }
            catch (Exception ex)
            {
                lines.Add("✗ 测试失败：" + ex.Message);
            }
            return string.Join("\n", lines);
        }

        private static string GetText(string url, int timeoutSec, Encoding enc, string userAgent)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            // 仅启用 GZip：.NET Framework 4.8 的 Deflate 解压不兼容部分服务端返回的 RFC-1950 zlib 头，会报 Block length 错误
            req.AutomaticDecompression = DecompressionMethods.GZip;
            req.UserAgent = string.IsNullOrEmpty(userAgent) ? "DeskWidgets/1.0" : userAgent;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), enc ?? Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private static Dictionary<string, object> GetJson(string url, int timeoutSec, Dictionary<string, string> headers)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            // 仅启用 GZip，避免 .NET 4.8 DeflateWrapperStream 解压 Open-Meteo 等接口时抛出 InvalidDataException
            req.AutomaticDecompression = DecompressionMethods.GZip;
            req.UserAgent = "DeskWidgets/1.0";
            if (headers != null)
            {
                foreach (var kv in headers) req.Headers.Add(kv.Key, kv.Value);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return CreateSerializer().Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
            }
        }
    }
}
