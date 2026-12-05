using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskWidgets
{
    /// <summary>
    /// 全局 API 配置中心对话框：统一管理天气 API（和风天气）与自定义 IP/地理定位 API，带实时连通性测试
    /// </summary>
    public static class ApiSettingsDialog
    {
        public static bool Show(AppConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "全局 API 配置中心",
                Width = 460,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var sp = new StackPanel { Margin = new Thickness(20) };

            sp.Children.Add(new TextBlock
            {
                Text = "和风天气 API（天气卡片与太阳位置全局共享）",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                Margin = new Thickness(0, 0, 0, 4)
            });
            sp.Children.Add(new TextBlock
            {
                Text = "留空也可正常使用，系统会自动回退到免费的 Open-Meteo 天气与国内直连定位。",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            });

            sp.Children.Add(new TextBlock { Text = "API Host（例如：xxx.re.qweatherapi.com）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var hostBox = new TextBox
            {
                Text = cfg.QWeatherHost ?? "",
                FontSize = 13,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 10)
            };
            sp.Children.Add(hostBox);

            sp.Children.Add(new TextBlock { Text = "API Key", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var keyBox = new TextBox
            {
                Text = cfg.QWeatherKey ?? "",
                FontSize = 13,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 14)
            };
            sp.Children.Add(keyBox);

            sp.Children.Add(new Separator { Margin = new Thickness(0, 0, 0, 12) });

            sp.Children.Add(new TextBlock
            {
                Text = "自定义 IP / 定位接口（可选）",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                Margin = new Thickness(0, 0, 0, 4)
            });
            sp.Children.Add(new TextBlock
            {
                Text = "可填写任意自建或第三方定位 URL（支持返回纯文本 IP，或含 ip / city / lat / lon 字段的 JSON）；留空则使用内置国内直连链路。",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            });

            var ipUrlBox = new TextBox
            {
                Text = cfg.CustomIpApiUrl ?? "",
                FontSize = 13,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 12)
            };
            sp.Children.Add(ipUrlBox);

            var testBox = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 14),
                Visibility = Visibility.Collapsed
            };
            var testText = new TextBlock
            {
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)),
                TextWrapping = TextWrapping.Wrap
            };
            testBox.Child = testText;
            sp.Children.Add(testBox);

            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var testBtn = new Button { Content = "测试连通性", Padding = new Thickness(12, 6, 12, 6) };
            testBtn.Click += (s, e) =>
            {
                testBtn.IsEnabled = false;
                testBtn.Content = "测试中…";
                testBox.Visibility = Visibility.Visible;
                testText.Text = "正在请求定位与天气接口…";
                string h = hostBox.Text.Trim(), k = keyBox.Text.Trim(), ipu = ipUrlBox.Text.Trim();
                Task.Run(() => GeoLocateService.TestConnectivity(h, k, ipu)).ContinueWith(t =>
                {
                    dlg.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        testBtn.IsEnabled = true;
                        testBtn.Content = "测试连通性";
                        string msg = t.IsFaulted ? ("✗ 异常：" + t.Exception.GetBaseException().Message) : t.Result;
                        testText.Text = msg;
                        bool ok = !msg.Contains("✗");
                        testBox.Background = ok
                            ? new SolidColorBrush(Color.FromRgb(220, 252, 231))
                            : new SolidColorBrush(Color.FromRgb(254, 226, 226));
                    }));
                });
            };
            btnRow.Children.Add(testBtn);

            bool saved = false;
            var okBtn = new Button { Content = "保存并应用", Padding = new Thickness(14, 6, 14, 6), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                cfg.QWeatherHost = hostBox.Text.Trim();
                cfg.QWeatherKey = keyBox.Text.Trim();
                cfg.CustomIpApiUrl = ipUrlBox.Text.Trim();
                // 同步更新已添加天气卡片里的 Key（避免旧卡片覆盖新全局设置）
                if (cfg.Widgets != null)
                {
                    foreach (var w in cfg.Widgets)
                    {
                        if (string.Equals(w.Type, "weather", StringComparison.OrdinalIgnoreCase))
                        {
                            w.Set("QWeatherHost", cfg.QWeatherHost);
                            w.Set("QWeatherKey", cfg.QWeatherKey);
                        }
                    }
                }
                saved = true;
                dlg.DialogResult = true;
            };
            Grid.SetColumn(okBtn, 2);
            btnRow.Children.Add(okBtn);

            var cancelBtn = new Button { Content = "取消", Width = 68, Padding = new Thickness(0, 6, 0, 6), IsCancel = true };
            Grid.SetColumn(cancelBtn, 3);
            btnRow.Children.Add(cancelBtn);

            sp.Children.Add(btnRow);
            dlg.Content = sp;
            dlg.ShowDialog();
            return saved;
        }
    }
}
