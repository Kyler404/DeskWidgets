using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class CustomApiWidgetPlugin : IWidgetPlugin
    {
        public string TypeId { get { return "custom_api"; } }
        public string DisplayName { get { return "自定义 API 卡片"; } }
        public string Description { get { return "填入任意 HTTP 接口与 JSON 字段路径，将一言、汇率、仓库统计、监控数据等做成桌面卡片"; } }
        public string Category { get { return "效率与扩展"; } }
        public string AccentHex { get { return "#FF7C3AED"; } }
        public string DefaultSize { get { return "medium"; } }

        public IList<SizeOption> Sizes
        {
            get
            {
                return new List<SizeOption>
                {
                    new SizeOption("small", "小尺寸 (260×156)"),
                    new SizeOption("medium", "标准尺寸 (356×184)"),
                    new SizeOption("large", "大尺寸 (384×256)")
                };
            }
        }

        public WidgetInstanceConfig CreateDefaultConfig(string id)
        {
            var cfg = new WidgetInstanceConfig
            {
                Id = id,
                Type = TypeId,
                Enabled = true,
                Size = DefaultSize,
                Topmost = false,
                Opacity = 1.0
            };
            // 默认预置一个开箱即用的免费公开接口（每日一言），用户随时可在设置中改成任意 API
            cfg.Set("Title", "每日一言");
            cfg.Set("Url", "https://v1.hitokoto.cn/?encode=json");
            cfg.Set("Method", "GET");
            cfg.Set("Headers", "");
            cfg.Set("Body", "");
            cfg.Set("MainPath", "hitokoto");
            cfg.Set("Prefix", "");
            cfg.Set("Suffix", "");
            cfg.Set("SubPath", "—— {from}");
            cfg.Set("ExtraFields", "分类=type; 作者=from_who");
            cfg.Set("Theme", "aurora");
            cfg.Set("RefreshMin", 30.0);
            return cfg;
        }

        public string GetInstanceTitle(WidgetInstanceConfig cfg)
        {
            string title = cfg.GetString("Title", "自定义 API");
            if (string.IsNullOrWhiteSpace(title)) title = "自定义 API";
            return "API · " + title;
        }

        public IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings)
        {
            return new CustomApiWidgetView(cfg);
        }

        public FrameworkElement CreateGalleryPreview()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Height = 96,
                Padding = new Thickness(12, 10, 12, 10),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FF6D28D9"),
                    (Color)ColorConverter.ConvertFromString("#FF312E81"),
                    135.0)
            };
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var top = new DockPanel();
            top.Children.Add(new TextBlock { Text = "CUSTOM API", Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), FontSize = 10, FontWeight = FontWeights.Bold });
            var badge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)),
                Padding = new Thickness(5, 1, 5, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = "JSON", Foreground = Brushes.White, FontSize = 9, FontWeight = FontWeights.SemiBold }
            };
            DockPanel.SetDock(badge, Dock.Right);
            top.Children.Add(badge);
            sp.Children.Add(top);

            sp.Children.Add(new TextBlock
            {
                Text = "GET /api/data → 7.24",
                Foreground = Brushes.White,
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 5, 0, 4)
            });
            sp.Children.Add(new TextBlock
            {
                Text = "支持任意 GET/POST、请求头与字段提取",
                Foreground = new SolidColorBrush(Color.FromArgb(195, 255, 255, 255)),
                FontSize = 10.5
            });
            b.Child = sp;
            return b;
        }

        private class PresetTemplate
        {
            public string Name, Title, Url, Method, Headers, MainPath, Prefix, Suffix, SubPath, ExtraFields, Theme;
            public double RefreshMin;
        }

        private static readonly PresetTemplate[] Templates =
        {
            new PresetTemplate
            {
                Name = "预设：每日一言（Hitokoto）",
                Title = "每日一言", Url = "https://v1.hitokoto.cn/?encode=json", Method = "GET", Headers = "",
                MainPath = "hitokoto", Prefix = "", Suffix = "", SubPath = "—— {from}",
                ExtraFields = "作者=from_who; 编号=id", Theme = "aurora", RefreshMin = 30
            },
            new PresetTemplate
            {
                Name = "预设：美元兑人民币汇率（USD/CNY）",
                Title = "USD / CNY 汇率", Url = "https://open.er-api.com/v6/latest/USD", Method = "GET", Headers = "",
                MainPath = "rates.CNY", Prefix = "¥ ", Suffix = "", SubPath = "1 美元实时参考汇率",
                ExtraFields = "日元=rates.JPY; 欧元=rates.EUR; 港币=rates.HKD", Theme = "emerald", RefreshMin = 60
            },
            new PresetTemplate
            {
                Name = "预设：GitHub 仓库统计（DeskWidgets）",
                Title = "DeskWidgets", Url = "https://api.github.com/repos/Kyler404/DeskWidgets", Method = "GET", Headers = "",
                MainPath = "stargazers_count", Prefix = "★ ", Suffix = " Stars", SubPath = "description",
                ExtraFields = "Fork=forks_count; Issue=open_issues_count; 语言=language", Theme = "ocean", RefreshMin = 30
            },
            new PresetTemplate
            {
                Name = "预设：空白自定义 API",
                Title = "我的数据卡片", Url = "https://", Method = "GET", Headers = "",
                MainPath = "data.value", Prefix = "", Suffix = "", SubPath = "",
                ExtraFields = "", Theme = "graphite", RefreshMin = 10
            }
        };

        public bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "自定义 API 卡片设置",
                Width = 520,
                MaxHeight = 720,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var sp = new StackPanel { Margin = new Thickness(20) };

            // 快速预设下拉框
            var presetRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            presetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presetRow.Children.Add(new TextBlock { Text = "快速套用模板：", VerticalAlignment = VerticalAlignment.Center, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) });
            var presetBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            presetBox.Items.Add("— 保持当前配置 —");
            foreach (var t in Templates) presetBox.Items.Add(t.Name);
            presetBox.SelectedIndex = 0;
            Grid.SetColumn(presetBox, 1);
            presetRow.Children.Add(presetBox);
            sp.Children.Add(presetRow);

            // 标题 + 配色 + 刷新间隔
            var row1 = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });

            var titleBox = MakeLabeledBox(row1, 0, "卡片标题", cfg.GetString("Title", "每日一言"));

            var themeSp = new StackPanel();
            themeSp.Children.Add(new TextBlock { Text = "配色主题", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var themeBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            var themeKeys = new[] { "aurora", "ocean", "emerald", "sunset", "sky", "graphite" };
            var themeLabels = new[] { "极光紫", "深海蓝", "翡翠绿", "日落橙", "晴空蓝", "石墨黑" };
            string curTheme = cfg.GetString("Theme", "aurora");
            int selTheme = 0;
            for (int i = 0; i < themeKeys.Length; i++)
            {
                themeBox.Items.Add(themeLabels[i]);
                if (string.Equals(themeKeys[i], curTheme, StringComparison.OrdinalIgnoreCase)) selTheme = i;
            }
            themeBox.SelectedIndex = selTheme;
            themeSp.Children.Add(themeBox);
            Grid.SetColumn(themeSp, 2);
            row1.Children.Add(themeSp);

            var refBox = MakeLabeledBox(row1, 4, "刷新(分钟)", cfg.GetDouble("RefreshMin", 15).ToString("0", CultureInfo.InvariantCulture));
            sp.Children.Add(row1);

            // Method + URL
            var urlRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            urlRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var methSp = new StackPanel();
            methSp.Children.Add(new TextBlock { Text = "方法", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var methBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            methBox.Items.Add("GET"); methBox.Items.Add("POST");
            methBox.SelectedIndex = string.Equals(cfg.GetString("Method", "GET"), "POST", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            methSp.Children.Add(methBox);
            urlRow.Children.Add(methSp);

            var urlBox = MakeLabeledBox(urlRow, 2, "接口 URL（支持任意 HTTP / HTTPS 接口）", cfg.GetString("Url", ""));
            sp.Children.Add(urlRow);

            // 主内容路径 + 前缀 + 后缀
            var mainRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star) });
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.9, GridUnitType.Star) });

            var mainPathBox = MakeLabeledBox(mainRow, 0, "主内容 JSON 路径（支持 a.b[0] 或 {模板}，留空显示原文）", cfg.GetString("MainPath", ""));
            var prefixBox = MakeLabeledBox(mainRow, 2, "前缀", cfg.GetString("Prefix", ""));
            var suffixBox = MakeLabeledBox(mainRow, 4, "后缀", cfg.GetString("Suffix", ""));
            sp.Children.Add(mainRow);

            // 副标题路径
            sp.Children.Add(new TextBlock { Text = "副标题路径或模板（可选，例如 from 或 —— {from_who}《{from}》）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var subPathBox = new TextBox { Text = cfg.GetString("SubPath", ""), FontSize = 12.5, Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(subPathBox);

            // 扩展指标
            sp.Children.Add(new TextBlock { Text = "底部扩展指标（可选，格式：标签=路径; 标签2=路径2）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var extraBox = new TextBox { Text = cfg.GetString("ExtraFields", ""), FontSize = 12.5, Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(extraBox);

            // 自定义请求头
            sp.Children.Add(new TextBlock { Text = "自定义请求头（可选，每行一条 Key: Value，如 Authorization: Bearer xxx）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var headersBox = new TextBox
            {
                Text = cfg.GetString("Headers", ""),
                FontSize = 12,
                Padding = new Thickness(7, 5, 7, 5),
                Height = 52,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(headersBox);

            // POST Body
            sp.Children.Add(new TextBlock { Text = "POST 请求体（仅 POST 方法有效，可选 JSON）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var bodyBox = new TextBox
            {
                Text = cfg.GetString("Body", ""),
                FontSize = 12,
                Padding = new Thickness(7, 5, 7, 5),
                Height = 44,
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(bodyBox);

            // 预览框
            var previewBorder = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 12),
                Visibility = Visibility.Collapsed
            };
            var previewText = new TextBlock { FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)), TextWrapping = TextWrapping.Wrap };
            previewBorder.Child = previewText;
            sp.Children.Add(previewBorder);

            presetBox.SelectionChanged += (s, e) =>
            {
                int idx = presetBox.SelectedIndex - 1;
                if (idx < 0 || idx >= Templates.Length) return;
                var t = Templates[idx];
                titleBox.Text = t.Title;
                urlBox.Text = t.Url;
                methBox.SelectedIndex = t.Method == "POST" ? 1 : 0;
                headersBox.Text = t.Headers;
                mainPathBox.Text = t.MainPath;
                prefixBox.Text = t.Prefix;
                suffixBox.Text = t.Suffix;
                subPathBox.Text = t.SubPath;
                extraBox.Text = t.ExtraFields;
                refBox.Text = t.RefreshMin.ToString("0", CultureInfo.InvariantCulture);
                int ti = Array.IndexOf(themeKeys, t.Theme);
                if (ti >= 0) themeBox.SelectedIndex = ti;
            };

            // 按钮行
            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var testBtn = new Button { Content = "测试并预览解析", Padding = new Thickness(12, 6, 12, 6) };
            testBtn.Click += (s, e) =>
            {
                testBtn.IsEnabled = false;
                testBtn.Content = "请求中…";
                previewBorder.Visibility = Visibility.Visible;
                previewText.Text = "正在请求接口并解析字段…";

                var tmp = new WidgetInstanceConfig();
                tmp.Set("Url", urlBox.Text.Trim());
                tmp.Set("Method", methBox.SelectedItem as string ?? "GET");
                tmp.Set("Headers", headersBox.Text);
                tmp.Set("Body", bodyBox.Text);
                tmp.Set("MainPath", mainPathBox.Text.Trim());
                tmp.Set("Prefix", prefixBox.Text);
                tmp.Set("Suffix", suffixBox.Text);
                tmp.Set("SubPath", subPathBox.Text.Trim());
                tmp.Set("ExtraFields", extraBox.Text.Trim());

                Task.Run(() => CustomApiFetcher.Fetch(tmp)).ContinueWith(t =>
                {
                    dlg.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        testBtn.IsEnabled = true;
                        testBtn.Content = "测试并预览解析";
                        if (t.IsFaulted || !t.Result.Ok)
                        {
                            string err = t.IsFaulted ? t.Exception.GetBaseException().Message : t.Result.Error;
                            previewText.Text = "✗ 请求失败：" + err;
                            previewBorder.Background = new SolidColorBrush(Color.FromRgb(254, 226, 226));
                        }
                        else
                        {
                            var r = t.Result;
                            var sb = new StringBuilder();
                            sb.AppendLine("✓ 解析成功：");
                            sb.AppendLine("主内容：" + r.MainValue);
                            if (!string.IsNullOrEmpty(r.SubValue)) sb.AppendLine("副标题：" + r.SubValue);
                            if (r.Extras.Count > 0)
                            {
                                var pairs = new List<string>();
                                foreach (var kv in r.Extras) pairs.Add(kv.Key + "=" + kv.Value);
                                sb.Append("指标：" + string.Join("  |  ", pairs));
                            }
                            previewText.Text = sb.ToString().Trim();
                            previewBorder.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
                        }
                    }));
                });
            };
            btnRow.Children.Add(testBtn);

            bool saved = false;
            var okBtn = new Button { Content = "保存", Width = 72, Padding = new Thickness(0, 6, 0, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                string u = urlBox.Text.Trim();
                if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show("请输入以 http:// 或 https:// 开头的有效接口地址", "提示");
                    return;
                }
                double rMin = 15;
                if (!double.TryParse(refBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out rMin) || rMin < 1) rMin = 1;
                if (rMin > 1440) rMin = 1440;

                cfg.Set("Title", string.IsNullOrWhiteSpace(titleBox.Text) ? "自定义 API" : titleBox.Text.Trim());
                cfg.Set("Url", u);
                cfg.Set("Method", methBox.SelectedItem as string ?? "GET");
                cfg.Set("Headers", headersBox.Text);
                cfg.Set("Body", bodyBox.Text);
                cfg.Set("MainPath", mainPathBox.Text.Trim());
                cfg.Set("Prefix", prefixBox.Text);
                cfg.Set("Suffix", suffixBox.Text);
                cfg.Set("SubPath", subPathBox.Text.Trim());
                cfg.Set("ExtraFields", extraBox.Text.Trim());
                cfg.Set("Theme", themeKeys[Math.Max(0, themeBox.SelectedIndex)]);
                cfg.Set("RefreshMin", rMin);
                saved = true;
                dlg.DialogResult = true;
            };
            Grid.SetColumn(okBtn, 2);
            btnRow.Children.Add(okBtn);

            var cancelBtn = new Button { Content = "取消", Width = 68, Padding = new Thickness(0, 6, 0, 6), IsCancel = true };
            Grid.SetColumn(cancelBtn, 3);
            btnRow.Children.Add(cancelBtn);

            sp.Children.Add(btnRow);
            scroll.Content = sp;
            dlg.Content = scroll;
            dlg.ShowDialog();
            return saved;
        }

        private static TextBox MakeLabeledBox(Grid grid, int col, string label, string value)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis });
            var tb = new TextBox { Text = value ?? "", FontSize = 12.5, Padding = new Thickness(7, 5, 7, 5) };
            stack.Children.Add(tb);
            Grid.SetColumn(stack, col);
            grid.Children.Add(stack);
            return tb;
        }
    }

    internal class CustomApiResult
    {
        public bool Ok;
        public string Error;
        public string MainValue;
        public string SubValue;
        public List<KeyValuePair<string, string>> Extras = new List<KeyValuePair<string, string>>();
    }

    internal static class CustomApiFetcher
    {
        public static CustomApiResult Fetch(WidgetInstanceConfig cfg)
        {
            var res = new CustomApiResult();
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                string url = cfg.GetString("Url", "").Trim();
                if (string.IsNullOrEmpty(url)) throw new Exception("未配置 API URL");

                string method = cfg.GetString("Method", "GET").Trim().ToUpperInvariant();
                if (method != "POST") method = "GET";

                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = method;
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                req.AutomaticDecompression = DecompressionMethods.GZip;
                req.UserAgent = "DeskWidgets/1.1";
                req.Accept = "application/json, text/plain, */*";

                string headersRaw = cfg.GetString("Headers", "");
                if (!string.IsNullOrWhiteSpace(headersRaw))
                {
                    foreach (string line in headersRaw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int idx = line.IndexOf(':');
                        if (idx <= 0) continue;
                        string hk = line.Substring(0, idx).Trim();
                        string hv = line.Substring(idx + 1).Trim();
                        if (string.Equals(hk, "User-Agent", StringComparison.OrdinalIgnoreCase)) req.UserAgent = hv;
                        else if (string.Equals(hk, "Content-Type", StringComparison.OrdinalIgnoreCase)) req.ContentType = hv;
                        else if (string.Equals(hk, "Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = hv;
                        else req.Headers[hk] = hv;
                    }
                }

                if (method == "POST")
                {
                    byte[] bodyBytes = Encoding.UTF8.GetBytes(cfg.GetString("Body", ""));
                    if (string.IsNullOrEmpty(req.ContentType)) req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bodyBytes.Length;
                    using (var st = req.GetRequestStream()) st.Write(bodyBytes, 0, bodyBytes.Length);
                }

                string raw;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    raw = sr.ReadToEnd().Trim();
                }

                object rootObj = null;
                if (raw.StartsWith("{") || raw.StartsWith("["))
                {
                    try
                    {
                        var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                        rootObj = ser.DeserializeObject(raw);
                    }
                    catch { }
                }

                string mainExpr = cfg.GetString("MainPath", "").Trim();
                string mainVal = ResolveExpression(rootObj, raw, mainExpr);
                if (string.IsNullOrEmpty(mainVal)) mainVal = string.IsNullOrEmpty(raw) ? "—" : raw;
                res.MainValue = cfg.GetString("Prefix", "") + mainVal + cfg.GetString("Suffix", "");

                string subExpr = cfg.GetString("SubPath", "").Trim();
                if (!string.IsNullOrEmpty(subExpr))
                {
                    res.SubValue = ResolveExpression(rootObj, raw, subExpr);
                }

                string extraRaw = cfg.GetString("ExtraFields", "").Trim();
                if (!string.IsNullOrEmpty(extraRaw))
                {
                    foreach (string part in extraRaw.Split(new[] { ';', '；', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = part.IndexOf('=');
                        if (eq <= 0) continue;
                        string lbl = part.Substring(0, eq).Trim();
                        string pth = part.Substring(eq + 1).Trim();
                        string v = ResolveExpression(rootObj, raw, pth);
                        if (!string.IsNullOrEmpty(lbl) && !string.IsNullOrEmpty(v))
                            res.Extras.Add(new KeyValuePair<string, string>(lbl, v));
                    }
                }

                res.Ok = true;
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Error = ex.Message;
            }
            return res;
        }

        public static string ResolveExpression(object jsonRoot, string rawText, string expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return rawText;
            if (jsonRoot == null) return expr.Contains("{") ? rawText : rawText;

            // 支持模板插值，例如：—— {from_who}《{from}》
            if (expr.Contains("{") && expr.Contains("}"))
            {
                string replaced = Regex.Replace(expr, @"\{([^\{\}]+)\}", m =>
                {
                    string v = ExtractPath(jsonRoot, m.Groups[1].Value.Trim());
                    return v ?? "";
                });
                return replaced.Trim();
            }

            string direct = ExtractPath(jsonRoot, expr);
            // 若未匹配到字段且不含点号/括号，按字面常量展示（方便副标题直接写文字说明）
            if (direct == null && !expr.Contains(".") && !expr.Contains("[") && Regex.IsMatch(expr, @"[\u4e00-\u9fa5\s]"))
                return expr;
            return direct ?? "";
        }

        public static string ExtractPath(object current, string path)
        {
            if (current == null || string.IsNullOrWhiteSpace(path)) return null;
            object node = current;
            var tokens = Regex.Matches(path, @"([^\.\[\]]+)|\[(\d+)\]");
            foreach (Match tok in tokens)
            {
                if (node == null) return null;
                if (tok.Groups[2].Success)
                {
                    int idx = int.Parse(tok.Groups[2].Value, CultureInfo.InvariantCulture);
                    var arr = node as object[];
                    if (arr != null) { node = idx >= 0 && idx < arr.Length ? arr[idx] : null; continue; }
                    var list = node as IList;
                    if (list != null) { node = idx >= 0 && idx < list.Count ? list[idx] : null; continue; }
                    return null;
                }
                else
                {
                    string key = tok.Groups[1].Value;
                    var dict = node as IDictionary<string, object>;
                    if (dict != null)
                    {
                        object next;
                        if (dict.TryGetValue(key, out next)) { node = next; continue; }
                        bool found = false;
                        foreach (var kv in dict)
                        {
                            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                            { node = kv.Value; found = true; break; }
                        }
                        if (!found) return null;
                    }
                    else return null;
                }
            }
            if (node == null) return null;
            if (node is double || node is decimal || node is float)
            {
                double d = Convert.ToDouble(node, CultureInfo.InvariantCulture);
                return Math.Abs(d - Math.Round(d)) < 1e-6 ? Math.Round(d).ToString("0", CultureInfo.InvariantCulture) : d.ToString("0.####", CultureInfo.InvariantCulture);
            }
            return Convert.ToString(node, CultureInfo.InvariantCulture);
        }
    }

    internal class CustomApiWidgetView : IWidgetView
    {
        private readonly WidgetInstanceConfig _cfg;
        private readonly Grid _root;
        private readonly Border _card;
        private readonly TextBlock _titleText, _timeText, _mainText, _subText;
        private readonly WrapPanel _extrasPanel;
        private readonly DispatcherTimer _timer;
        private int _fetchGen;
        private bool _disposed;
        private string _status = "尚未更新";

        public FrameworkElement RootElement { get { return _root; } }
        public string StatusSummary { get { return _status; } }

        private static readonly Dictionary<string, Tuple<string, string>> Themes = new Dictionary<string, Tuple<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            { "aurora",   Tuple.Create("#FF6D28D9", "#FF312E81") },
            { "ocean",    Tuple.Create("#FF1E3A8A", "#FF0F172A") },
            { "emerald",  Tuple.Create("#FF059669", "#FF064E3B") },
            { "sunset",   Tuple.Create("#FFEA580C", "#FF9A3412") },
            { "sky",      Tuple.Create("#FF0284C7", "#FF1D4ED8") },
            { "graphite", Tuple.Create("#FF27272A", "#FF09090B") }
        };

        public CustomApiWidgetView(WidgetInstanceConfig cfg)
        {
            _cfg = cfg;

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Width='380'>
  <Grid Margin='12'>
    <Border x:Name='Card' CornerRadius='24' Background='#FF4C1D95'>
      <Border.Effect>
        <DropShadowEffect BlurRadius='16' ShadowDepth='4' Direction='270' Opacity='0.30'/>
      </Border.Effect>
      <Grid Margin='18,15,18,15'>
        <Grid.RowDefinitions>
          <RowDefinition Height='Auto'/>
          <RowDefinition Height='*'/>
          <RowDefinition Height='Auto'/>
          <RowDefinition Height='Auto'/>
        </Grid.RowDefinitions>

        <Grid Grid.Row='0'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='Auto'/>
          </Grid.ColumnDefinitions>
          <TextBlock x:Name='TitleText' Text='自定义 API' FontSize='13.5' FontWeight='Bold'
                     Foreground='#E6FFFFFF' TextTrimming='CharacterEllipsis'/>
          <Border Grid.Column='1' CornerRadius='8' Background='#28FFFFFF' Padding='7,2' VerticalAlignment='Center'>
            <TextBlock x:Name='TimeText' Text='--:--' FontSize='10.5' FontWeight='SemiBold' Foreground='#E6FFFFFF'/>
          </Border>
        </Grid>

        <TextBlock x:Name='MainText' Grid.Row='1' Text='正在加载…' FontFamily='Segoe UI Variable Display, Microsoft YaHei UI'
                   FontSize='22' FontWeight='SemiBold' Foreground='White' TextWrapping='Wrap'
                   VerticalAlignment='Center' Margin='0,10,0,8' TextTrimming='CharacterEllipsis'/>

        <TextBlock x:Name='SubText' Grid.Row='2' Text='' FontSize='12' Foreground='#CCFFFFFF'
                   TextWrapping='Wrap' MaxHeight='36' TextTrimming='CharacterEllipsis' Margin='0,0,0,6' Visibility='Collapsed'/>

        <WrapPanel x:Name='ExtrasPanel' Grid.Row='3' Orientation='Horizontal' Margin='0,2,0,0' Visibility='Collapsed'/>
      </Grid>
    </Border>
  </Grid>
</Grid>";

            _root = (Grid)XamlReader.Parse(xaml);
            _card = (Border)_root.FindName("Card");
            _titleText = (TextBlock)_root.FindName("TitleText");
            _timeText = (TextBlock)_root.FindName("TimeText");
            _mainText = (TextBlock)_root.FindName("MainText");
            _subText = (TextBlock)_root.FindName("SubText");
            _extrasPanel = (WrapPanel)_root.FindName("ExtrasPanel");

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _timer.Tick += (s, e) => StartFetch();
            _timer.Start();

            ApplyConfig(cfg);
            StartFetch();
        }

        public void ApplyConfig(WidgetInstanceConfig cfg)
        {
            string sz = cfg.Size ?? "medium";
            if (sz == "small") { _root.Width = 284; _card.MinHeight = 148; }
            else if (sz == "large") { _root.Width = 408; _card.MinHeight = 236; }
            else { _root.Width = 380; _card.MinHeight = 168; }

            _titleText.Text = cfg.GetString("Title", "自定义 API");

            Tuple<string, string> pair;
            if (!Themes.TryGetValue(cfg.GetString("Theme", "aurora"), out pair)) pair = Themes["aurora"];
            _card.Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(pair.Item1),
                (Color)ColorConverter.ConvertFromString(pair.Item2), 135.0);

            double rMin = Math.Max(1.0, Math.Min(1440.0, cfg.GetDouble("RefreshMin", 15)));
            _timer.Interval = TimeSpan.FromMinutes(rMin);
        }

        public void RefreshNow() { StartFetch(); }

        public void AddCustomMenuItems(ContextMenu menu, Window ownerWindow)
        {
            var refresh = new MenuItem { Header = "立即刷新数据" };
            refresh.Click += (s, e) => StartFetch();
            menu.Items.Add(refresh);
        }

        public void OnHostDoubleClick() { StartFetch(); }
        public void OnHostMouseWheel(int delta, bool shiftDown) { }
        public void Dispose() { _disposed = true; _timer.Stop(); }

        private void StartFetch()
        {
            int gen = ++_fetchGen;
            Task.Run(() => CustomApiFetcher.Fetch(_cfg)).ContinueWith(t =>
            {
                if (_disposed || gen != _fetchGen) return;
                var r = t.IsFaulted
                    ? new CustomApiResult { Ok = false, Error = t.Exception.GetBaseException().Message }
                    : t.Result;
                _root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed || gen != _fetchGen) return;
                    ApplyResult(r);
                }));
            });
        }

        private void ApplyResult(CustomApiResult r)
        {
            if (r.Ok)
            {
                string val = r.MainValue ?? "—";
                _mainText.Text = val;
                // 按内容长度智能调整字号：短数值大号醒目，长句子优雅清晰
                if (val.Length <= 10) { _mainText.FontSize = 36; _mainText.FontWeight = FontWeights.Light; }
                else if (val.Length <= 22) { _mainText.FontSize = 23; _mainText.FontWeight = FontWeights.SemiBold; }
                else if (val.Length <= 48) { _mainText.FontSize = 16.5; _mainText.FontWeight = FontWeights.SemiBold; }
                else { _mainText.FontSize = 14; _mainText.FontWeight = FontWeights.Normal; }

                if (!string.IsNullOrWhiteSpace(r.SubValue))
                {
                    _subText.Text = r.SubValue;
                    _subText.Visibility = Visibility.Visible;
                }
                else _subText.Visibility = Visibility.Collapsed;

                _extrasPanel.Children.Clear();
                if (r.Extras.Count > 0)
                {
                    foreach (var kv in r.Extras)
                    {
                        var pill = new Border
                        {
                            CornerRadius = new CornerRadius(8),
                            Background = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                            Padding = new Thickness(8, 3, 8, 3),
                            Margin = new Thickness(0, 4, 6, 0)
                        };
                        var sp = new StackPanel { Orientation = Orientation.Horizontal };
                        sp.Children.Add(new TextBlock { Text = kv.Key + " ", FontSize = 11, Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)) });
                        sp.Children.Add(new TextBlock { Text = kv.Value, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
                        pill.Child = sp;
                        _extrasPanel.Children.Add(pill);
                    }
                    _extrasPanel.Visibility = Visibility.Visible;
                }
                else _extrasPanel.Visibility = Visibility.Collapsed;

                _timeText.Text = DateTime.Now.ToString("HH:mm");
                _status = string.Format("更新于 {0:HH:mm} · {1}", DateTime.Now, _cfg.GetString("Url", ""));
                _root.ToolTip = null;
            }
            else
            {
                if (_mainText.Text == "正在加载…")
                {
                    _mainText.Text = "请求失败";
                    _mainText.FontSize = 22;
                }
                _subText.Text = r.Error;
                _subText.Visibility = Visibility.Visible;
                _status = "失败：" + r.Error;
                _root.ToolTip = "API 请求失败：\n" + r.Error;
            }
        }
    }
}
