using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class NetAdapterInfo
    {
        public string Name;
        public bool AdminEnabled;
        public bool Connected;
        public string StateText;
        public bool IsWifi;
        public bool IsWired;
    }

    public static class SystemControlHelper
    {
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MONITORPOWER = 0xF170;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public static bool IsElevated()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 延迟 420ms 后关闭显示器，避免松开鼠标左键瞬间重新唤醒屏幕
        /// </summary>
        public static void TurnOffMonitorDelayed(Window hostWindow, Action onTriggered)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                IntPtr hwnd = IntPtr.Zero;
                if (hostWindow != null)
                {
                    try { hwnd = new WindowInteropHelper(hostWindow).Handle; } catch { }
                }
                if (hwnd == IntPtr.Zero) hwnd = HWND_BROADCAST;
                PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
                if (onTriggered != null) onTriggered();
            };
            t.Start();
        }

        private static readonly string[] IgnoredKeywords =
        {
            "bluetooth", "蓝牙", "vethernet", "vmware", "virtualbox", "hyper-v",
            "clash", "mihomo", "meta", "wintun", "sing-box", "zerotier", "tailscale",
            "wireguard", "openvpn", "tap-", "loopback", "radmin", "hamachi", "npcap"
        };

        /// <summary>
        /// 通过 WMI (Win32_NetworkAdapter) 读取全部物理网卡（原生 Unicode、含已禁用网卡、无需管理员权限）
        /// </summary>
        public static List<NetAdapterInfo> QueryAdapters()
        {
            var list = new List<NetAdapterInfo>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT NetConnectionID, Name, Description, NetEnabled, NetConnectionStatus, ConfigManagerErrorCode FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        string connId = Convert.ToString(mo["NetConnectionID"] ?? "").Trim();
                        if (string.IsNullOrEmpty(connId)) continue;

                        string desc = Convert.ToString(mo["Description"] ?? mo["Name"] ?? "").Trim();
                        string combined = (connId + " " + desc).ToLowerInvariant();
                        if (IgnoredKeywords.Any(k => combined.Contains(k))) continue;

                        uint errCode = mo["ConfigManagerErrorCode"] != null ? Convert.ToUInt32(mo["ConfigManagerErrorCode"]) : 0u;
                        bool enabled = errCode != 22u;
                        int connStatus = mo["NetConnectionStatus"] != null ? Convert.ToInt32(mo["NetConnectionStatus"]) : 0;
                        bool connected = enabled && connStatus == 2;

                        bool isWifi = combined.Contains("wi-fi") || combined.Contains("wifi") || combined.Contains("wlan")
                                   || combined.Contains("wireless") || combined.Contains("802.11") || combined.Contains("无线");
                        bool isWired = !isWifi && (combined.Contains("以太网") || combined.Contains("ethernet") || combined.Contains("gbe")
                                   || combined.Contains("gigabit") || combined.Contains("pcie") || combined.Contains("本地连接") || combined.Contains("lan"));

                        list.Add(new NetAdapterInfo
                        {
                            Name = connId,
                            AdminEnabled = enabled,
                            Connected = connected,
                            StateText = !enabled ? "已禁用" : (connected ? "已连接" : "未连接"),
                            IsWifi = isWifi,
                            IsWired = isWired
                        });
                    }
                }
            }
            catch { }
            return list;
        }

        public static void AutoPickAdapters(List<NetAdapterInfo> adapters, string cfgWired, string cfgWifi,
            out NetAdapterInfo wired, out NetAdapterInfo wifi)
        {
            wired = null;
            wifi = null;
            if (adapters == null || adapters.Count == 0) return;

            if (!string.IsNullOrWhiteSpace(cfgWired))
                wired = adapters.FirstOrDefault(a => string.Equals(a.Name, cfgWired, StringComparison.OrdinalIgnoreCase));
            if (wired == null)
                wired = adapters.FirstOrDefault(a => a.IsWired) ?? adapters.FirstOrDefault(a => !a.IsWifi);

            if (!string.IsNullOrWhiteSpace(cfgWifi))
                wifi = adapters.FirstOrDefault(a => string.Equals(a.Name, cfgWifi, StringComparison.OrdinalIgnoreCase));
            if (wifi == null)
                wifi = adapters.FirstOrDefault(a => a.IsWifi);
        }

        /// <summary>
        /// 切换网卡（彻底不调用 powershell.exe，永不弹出控制台黑框/蓝框）：
        /// - 已具管理员权限时：进程内静默调用 netsh / WMI（CreateNoWindow=true，零弹窗、零 UAC）
        /// - 普通权限时：通过自身 /target:winexe 的 --net-switch 子命令提权执行（无任何 PowerShell/CMD 窗口）
        /// </summary>
        public static Tuple<bool, string> SwitchAdapters(string wiredName, string wifiName, bool toWifi, string wifiSsid)
        {
            if (string.IsNullOrEmpty(wiredName) && string.IsNullOrEmpty(wifiName))
                return Tuple.Create(false, "未检测到可操作的物理网卡");

            if (IsElevated())
            {
                return ExecuteSwitchInProcess(wiredName, wifiName, toWifi, wifiSsid);
            }

            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string mode = toWifi ? "wifi" : "wired";
                string bWired = Convert.ToBase64String(Encoding.UTF8.GetBytes(wiredName ?? ""));
                string bWifi = Convert.ToBase64String(Encoding.UTF8.GetBytes(wifiName ?? ""));
                string bSsid = Convert.ToBase64String(Encoding.UTF8.GetBytes(wifiSsid ?? ""));
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = string.Format("--net-switch {0} {1} {2} {3}", mode, bWired, bWifi, bSsid),
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return Tuple.Create(false, "无法启动提权切换进程");
                    p.WaitForExit(15000);
                    return p.ExitCode == 0
                        ? Tuple.Create(true, "切换成功")
                        : Tuple.Create(false, "切换失败（错误码 " + p.ExitCode + "）");
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return Tuple.Create(false, "已取消管理员授权");
                return Tuple.Create(false, ex.Message);
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, ex.Message);
            }
        }

        public static Tuple<bool, string> ExecuteSwitchInProcess(string wiredName, string wifiName, bool toWifi, string wifiSsid)
        {
            bool anyOk = false;
            var errors = new List<string>();

            if (toWifi)
            {
                if (!string.IsNullOrEmpty(wiredName))
                {
                    if (SetAdapterAdminState(wiredName, false)) anyOk = true;
                    else errors.Add("关闭「" + wiredName + "」失败");
                }
                if (!string.IsNullOrEmpty(wifiName))
                {
                    if (SetAdapterAdminState(wifiName, true)) anyOk = true;
                    else errors.Add("开启「" + wifiName + "」失败");

                    if (!string.IsNullOrWhiteSpace(wifiSsid))
                    {
                        System.Threading.Thread.Sleep(1800);
                        RunHiddenExe("netsh.exe", string.Format("wlan connect name=\"{0}\" interface=\"{1}\"",
                            EscapeDoubleQuotes(wifiSsid), EscapeDoubleQuotes(wifiName)));
                    }
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(wiredName))
                {
                    if (SetAdapterAdminState(wiredName, true)) anyOk = true;
                    else errors.Add("开启「" + wiredName + "」失败");
                }
                if (!string.IsNullOrEmpty(wifiName))
                {
                    if (SetAdapterAdminState(wifiName, false)) anyOk = true;
                    else errors.Add("关闭「" + wifiName + "」失败");
                }
            }

            if (anyOk && errors.Count == 0) return Tuple.Create(true, "切换成功");
            if (anyOk) return Tuple.Create(true, string.Join("；", errors));
            return Tuple.Create(false, errors.Count > 0 ? string.Join("；", errors) : "网卡切换失败");
        }

        private static bool SetAdapterAdminState(string adapterName, bool enable)
        {
            // 1. 优先静默调用 netsh.exe（CreateNoWindow=true，UTF-16 参数，零窗口、兼容所有 Wi-Fi 6E / NetAdapterCx 驱动）
            string args = string.Format("interface set interface name=\"{0}\" admin={1}",
                EscapeDoubleQuotes(adapterName), enable ? "enabled" : "disabled");
            if (RunHiddenExe("netsh.exe", args)) return true;

            // 2. 备用：进程内 WMI Enable / Disable
            try
            {
                var scope = new ManagementScope(@"\\.\root\cimv2", new ConnectionOptions { EnablePrivileges = true });
                scope.Connect();
                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL")))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        string id = Convert.ToString(mo["NetConnectionID"] ?? "").Trim();
                        if (string.Equals(id, adapterName, StringComparison.OrdinalIgnoreCase))
                        {
                            uint r = Convert.ToUInt32(mo.InvokeMethod(enable ? "Enable" : "Disable", null));
                            if (r == 0) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool RunHiddenExe(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static string EscapeDoubleQuotes(string val)
        {
            return (val ?? "").Replace("\"", "");
        }
    }

    public class QuickControlsWidgetPlugin : IWidgetPlugin
    {
        public string TypeId { get { return "quick_controls"; } }
        public string DisplayName { get { return "快捷控制"; } }
        public string Description { get { return "仿 macOS 控制中心卡片，一键关闭显示器、一键关闭有线并开启无线网络（支持管理员模式免弹 UAC）"; } }
        public string Category { get { return "系统与控制"; } }
        public string AccentHex { get { return "#FF34C759"; } }
        public string DefaultSize { get { return "medium"; } }

        public IList<SizeOption> Sizes
        {
            get
            {
                return new List<SizeOption>
                {
                    new SizeOption("small", "紧凑尺寸 (292×146)"),
                    new SizeOption("medium", "标准尺寸 (336×158)"),
                    new SizeOption("large", "大尺寸 (384×174)")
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
            cfg.Set("Theme", "auto");     // auto | light | dark
            cfg.Set("WiredAdapter", "");  // 留空自动识别有线网卡
            cfg.Set("WifiAdapter", "");   // 留空自动识别无线网卡
            cfg.Set("WifiSsid", "");      // 可选：开启无线后优先连接的 Wi-Fi 名称
            cfg.Set("NotifyOnSwitch", true);
            return cfg;
        }

        public string GetInstanceTitle(WidgetInstanceConfig cfg)
        {
            return "快捷控制 · 熄屏与网络切换";
        }

        public IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings)
        {
            return new QuickControlsWidgetView(cfg);
        }

        public FrameworkElement CreateGalleryPreview()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Height = 96,
                Padding = new Thickness(10, 9, 10, 9),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FF1E293B"),
                    (Color)ColorConverter.ConvertFromString("#FF0F172A"),
                    135.0)
            };

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var t1 = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                Padding = new Thickness(10, 8, 10, 8)
            };
            var s1 = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var ic1 = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromRgb(88, 86, 214)), HorizontalAlignment = HorizontalAlignment.Left };
            var c1 = new Canvas { Width = 14, Height = 14 };
            var r1 = new Rectangle { Width = 10, Height = 7, RadiusX = 1.5, RadiusY = 1.5, Stroke = Brushes.White, StrokeThickness = 1.3 };
            Canvas.SetLeft(r1, 2); Canvas.SetTop(r1, 2); c1.Children.Add(r1);
            c1.Children.Add(new Line { X1 = 5, Y1 = 11.2, X2 = 9, Y2 = 11.2, Stroke = Brushes.White, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            ic1.Child = c1;
            s1.Children.Add(ic1);
            s1.Children.Add(new TextBlock { Text = "关闭显示器", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) });
            s1.Children.Add(new TextBlock { Text = "一键熄屏", Foreground = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), FontSize = 9.5 });
            t1.Child = s1;
            g.Children.Add(t1);

            var t2 = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(220, 0, 122, 255)),
                Padding = new Thickness(10, 8, 10, 8)
            };
            var s2 = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var ic2 = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Left };
            var c2 = new Canvas { Width = 14, Height = 14 };
            c2.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2,5.5 A 7,7 0 0,1 12,5.5"), Stroke = Brushes.White, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            c2.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 4.2,7.8 A 4.2,4.2 0 0,1 9.8,7.8"), Stroke = Brushes.White, StrokeThickness = 1.4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var d2 = new Ellipse { Width = 2.4, Height = 2.4, Fill = Brushes.White }; Canvas.SetLeft(d2, 5.8); Canvas.SetTop(d2, 9.6); c2.Children.Add(d2);
            ic2.Child = c2;
            s2.Children.Add(ic2);
            s2.Children.Add(new TextBlock { Text = "切到无线", Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) });
            s2.Children.Add(new TextBlock { Text = "关有线 · 开无线", Foreground = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255)), FontSize = 9.5 });
            t2.Child = s2;
            Grid.SetColumn(t2, 2);
            g.Children.Add(t2);

            b.Child = g;
            return b;
        }

        public bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "快捷控制设置",
                Width = 410,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var adapters = SystemControlHelper.QueryAdapters();
            var sp = new StackPanel { Margin = new Thickness(18) };

            // 权限状态提示（说明如何免除每次切换网络弹 UAC）
            bool elevated = SystemControlHelper.IsElevated();
            var permBanner = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(elevated ? Color.FromRgb(220, 252, 231) : Color.FromRgb(254, 243, 199)),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var permGrid = new Grid();
            permGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            permGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            permGrid.Children.Add(new TextBlock
            {
                Text = elevated
                    ? "✓ 当前已以管理员权限运行，切换网络毫秒级完成且不再弹出 UAC"
                    : "当前为普通权限，切换网络时会弹出 UAC；点击右侧以管理员重启即可免弹",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(elevated ? Color.FromRgb(22, 101, 52) : Color.FromRgb(146, 64, 14)),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            });
            if (!elevated)
            {
                var elevBtn = new Button { Content = "管理员重启", Padding = new Thickness(8, 4, 8, 4), FontSize = 11.5, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                elevBtn.Click += (s, e) =>
                {
                    dlg.Close();
                    if (WidgetHubApp.CurrentInstance != null) WidgetHubApp.CurrentInstance.RestartAsAdmin();
                };
                Grid.SetColumn(elevBtn, 1);
                permGrid.Children.Add(elevBtn);
            }
            permBanner.Child = permGrid;
            sp.Children.Add(permBanner);

            sp.Children.Add(new TextBlock { Text = "外观主题", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var themeBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            string[] tKeys = { "auto", "light", "dark" };
            string[] tNames = { "跟随系统深浅色", "浅色磨砂", "深色磨砂" };
            string curT = cfg.GetString("Theme", "auto");
            int tIdx = 0;
            for (int i = 0; i < tKeys.Length; i++) { themeBox.Items.Add(tNames[i]); if (tKeys[i] == curT) tIdx = i; }
            themeBox.SelectedIndex = tIdx;
            sp.Children.Add(themeBox);

            sp.Children.Add(new TextBlock { Text = "有线网卡（默认自动识别）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var wiredBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            wiredBox.Items.Add("自动识别");
            string curWired = cfg.GetString("WiredAdapter", "");
            int wIdx = 0;
            for (int i = 0; i < adapters.Count; i++)
            {
                wiredBox.Items.Add(adapters[i].Name);
                if (string.Equals(adapters[i].Name, curWired, StringComparison.OrdinalIgnoreCase)) wIdx = i + 1;
            }
            wiredBox.SelectedIndex = wIdx;
            sp.Children.Add(wiredBox);

            sp.Children.Add(new TextBlock { Text = "无线网卡（默认自动识别）", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var wifiBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            wifiBox.Items.Add("自动识别");
            string curWifi = cfg.GetString("WifiAdapter", "");
            int wfIdx = 0;
            for (int i = 0; i < adapters.Count; i++)
            {
                wifiBox.Items.Add(adapters[i].Name);
                if (string.Equals(adapters[i].Name, curWifi, StringComparison.OrdinalIgnoreCase)) wfIdx = i + 1;
            }
            wifiBox.SelectedIndex = wfIdx;
            sp.Children.Add(wifiBox);

            sp.Children.Add(new TextBlock { Text = "开启无线后优先连接的 Wi-Fi 名称（可选，留空由系统自动连接）", FontSize = 11.5, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            var ssidBox = new TextBox { Text = cfg.GetString("WifiSsid", ""), FontSize = 13, Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(ssidBox);

            var notifyChk = new CheckBox { Content = "切换网络完成后弹出 macOS 风格提示", IsChecked = cfg.GetBool("NotifyOnSwitch", true), Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(notifyChk);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            bool saved = false;
            var okBtn = new Button { Content = "保存", Width = 72, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                cfg.Set("Theme", tKeys[Math.Max(0, themeBox.SelectedIndex)]);
                cfg.Set("WiredAdapter", wiredBox.SelectedIndex <= 0 ? "" : Convert.ToString(wiredBox.SelectedItem));
                cfg.Set("WifiAdapter", wifiBox.SelectedIndex <= 0 ? "" : Convert.ToString(wifiBox.SelectedItem));
                cfg.Set("WifiSsid", ssidBox.Text.Trim());
                cfg.Set("NotifyOnSwitch", notifyChk.IsChecked == true);
                saved = true;
                dlg.DialogResult = true;
            };
            btnRow.Children.Add(okBtn);
            btnRow.Children.Add(new Button { Content = "取消", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsCancel = true });
            sp.Children.Add(btnRow);

            dlg.Content = sp;
            dlg.ShowDialog();
            return saved;
        }
    }

    internal class QuickControlsWidgetView : IWidgetView
    {
        private readonly WidgetInstanceConfig _cfg;
        private readonly Grid _root;
        private readonly Border _card, _monitorTile, _switchTile, _statusDot;
        private readonly TextBlock _headerTitle, _statusBadge, _monitorTitle, _monitorSub, _switchTitle, _switchSub;
        private readonly Canvas _monitorIconCanvas, _switchIconCanvas;
        private readonly DispatcherTimer _pollTimer;

        private NetAdapterInfo _wired;
        private NetAdapterInfo _wifi;
        private bool _busy;
        private bool _disposed;
        private string _status = "快捷控制";

        public FrameworkElement RootElement { get { return _root; } }
        public string StatusSummary { get { return _status; } }

        public QuickControlsWidgetView(WidgetInstanceConfig cfg)
        {
            _cfg = cfg;

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Width='360'>
  <Grid Margin='12'>
    <Border x:Name='Card' CornerRadius='24' Background='#F2FFFFFF' BorderThickness='1' BorderBrush='#18000000'>
      <Border.Effect>
        <DropShadowEffect BlurRadius='18' ShadowDepth='4' Direction='270' Opacity='0.24'/>
      </Border.Effect>
      <StackPanel Margin='15,13,15,15'>
        <Grid Margin='2,0,2,10'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='Auto'/>
          </Grid.ColumnDefinitions>
          <TextBlock x:Name='HeaderTitle' Text='快捷控制' FontSize='14' FontWeight='Bold' Foreground='#FF1A202C' VerticalAlignment='Center'/>
          <StackPanel Grid.Column='1' Orientation='Horizontal' VerticalAlignment='Center'>
            <Border x:Name='StatusDot' Width='7' Height='7' CornerRadius='3.5' Background='#FF34C759' Margin='0,0,5,0' VerticalAlignment='Center'/>
            <TextBlock x:Name='StatusBadge' Text='检测中…' FontSize='11' FontWeight='SemiBold' Foreground='#FF64748B' VerticalAlignment='Center'/>
          </StackPanel>
        </Grid>

        <Grid>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='10'/>
            <ColumnDefinition Width='*'/>
          </Grid.ColumnDefinitions>

          <Border x:Name='MonitorTile' Grid.Column='0' CornerRadius='16' Padding='13,12' Cursor='Hand' Background='#140F172A'>
            <StackPanel>
              <Border Width='34' Height='34' CornerRadius='17' Background='#FF5856D6' HorizontalAlignment='Left' Margin='0,0,0,9'>
                <Canvas x:Name='MonitorIconCanvas' Width='18' Height='18'/>
              </Border>
              <TextBlock x:Name='MonitorTitle' Text='关闭显示器' FontSize='13.5' FontWeight='Bold' Foreground='#FF0F172A'/>
              <TextBlock x:Name='MonitorSub' Text='点击熄屏' FontSize='11' Foreground='#FF64748B' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/>
            </StackPanel>
          </Border>

          <Border x:Name='SwitchTile' Grid.Column='2' CornerRadius='16' Padding='13,12' Cursor='Hand' Background='#FF007AFF'>
            <StackPanel>
              <Border Width='34' Height='34' CornerRadius='17' Background='#38FFFFFF' HorizontalAlignment='Left' Margin='0,0,0,9'>
                <Canvas x:Name='SwitchIconCanvas' Width='18' Height='18'/>
              </Border>
              <TextBlock x:Name='SwitchTitle' Text='切到无线' FontSize='13.5' FontWeight='Bold' Foreground='White'/>
              <TextBlock x:Name='SwitchSub' Text='关有线 · 开无线' FontSize='11' Foreground='#D8FFFFFF' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/>
            </StackPanel>
          </Border>
        </Grid>
      </StackPanel>
    </Border>
  </Grid>
</Grid>";

            _root = (Grid)XamlReader.Parse(xaml);
            _card = (Border)_root.FindName("Card");
            _headerTitle = (TextBlock)_root.FindName("HeaderTitle");
            _statusDot = (Border)_root.FindName("StatusDot");
            _statusBadge = (TextBlock)_root.FindName("StatusBadge");
            _monitorTile = (Border)_root.FindName("MonitorTile");
            _monitorIconCanvas = (Canvas)_root.FindName("MonitorIconCanvas");
            _monitorTitle = (TextBlock)_root.FindName("MonitorTitle");
            _monitorSub = (TextBlock)_root.FindName("MonitorSub");
            _switchTile = (Border)_root.FindName("SwitchTile");
            _switchIconCanvas = (Canvas)_root.FindName("SwitchIconCanvas");
            _switchTitle = (TextBlock)_root.FindName("SwitchTitle");
            _switchSub = (TextBlock)_root.FindName("SwitchSub");

            DrawMonitorIcon();
            DrawWifiIcon();

            _monitorTile.MouseLeftButtonDown += (s, e) => { e.Handled = true; TriggerMonitorOff(); };
            _switchTile.MouseLeftButtonDown += (s, e) => { e.Handled = true; TriggerSmartNetworkSwitch(); };

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _pollTimer.Tick += (s, e) => RefreshAdaptersAsync();
            _pollTimer.Start();

            ApplyConfig(cfg);
            RefreshAdaptersAsync();
        }

        private void DrawMonitorIcon()
        {
            _monitorIconCanvas.Children.Clear();
            var screen = new Rectangle { Width = 14, Height = 10, RadiusX = 2, RadiusY = 2, Stroke = Brushes.White, StrokeThickness = 1.6 };
            Canvas.SetLeft(screen, 2); Canvas.SetTop(screen, 2.5);
            _monitorIconCanvas.Children.Add(screen);
            _monitorIconCanvas.Children.Add(new Line { X1 = 9, Y1 = 12.5, X2 = 9, Y2 = 15.2, Stroke = Brushes.White, StrokeThickness = 1.6 });
            _monitorIconCanvas.Children.Add(new Line { X1 = 6, Y1 = 15.4, X2 = 12, Y2 = 15.4, Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }

        private void DrawWifiIcon()
        {
            _switchIconCanvas.Children.Clear();
            _switchIconCanvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2.5,6.8 A 9.2,9.2 0 0,1 15.5,6.8"), Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            _switchIconCanvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 5.0,9.8 A 5.8,5.8 0 0,1 13.0,9.8"), Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var dot = new Ellipse { Width = 3.2, Height = 3.2, Fill = Brushes.White };
            Canvas.SetLeft(dot, 7.4); Canvas.SetTop(dot, 12.4);
            _switchIconCanvas.Children.Add(dot);
        }

        private void TriggerMonitorOff()
        {
            _monitorSub.Text = "正在熄屏…";
            var host = Window.GetWindow(_root);
            SystemControlHelper.TurnOffMonitorDelayed(host, () =>
            {
                if (!_disposed) _monitorSub.Text = "点击熄屏";
            });
        }

        private void TriggerSmartNetworkSwitch()
        {
            if (_busy) return;
            bool switchToWifi = _wired == null || _wired.AdminEnabled;
            ExecuteNetworkSwitch(switchToWifi);
        }

        private void ExecuteNetworkSwitch(bool toWifi)
        {
            if (_busy) return;
            if (_wired == null && _wifi == null)
            {
                RefreshAdaptersAsync();
                return;
            }
            _busy = true;
            _switchSub.Text = toWifi ? "正在切换无线…" : "正在切回有线…";

            string wiredName = _wired != null ? _wired.Name : null;
            string wifiName = _wifi != null ? _wifi.Name : null;
            string ssid = _cfg.GetString("WifiSsid", "").Trim();
            bool notify = _cfg.GetBool("NotifyOnSwitch", true);

            Task.Run(() => SystemControlHelper.SwitchAdapters(wiredName, wifiName, toWifi, ssid)).ContinueWith(t =>
            {
                _root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _busy = false;
                    if (_disposed) return;
                    var r = t.IsFaulted ? Tuple.Create(false, t.Exception.GetBaseException().Message) : t.Result;
                    RefreshAdaptersAsync();

                    if (notify)
                    {
                        MacNotificationManager.Show(new MacNotificationRequest
                        {
                            AppTitle = "快捷控制",
                            Title = r.Item1 ? (toWifi ? "已切换到无线网络" : "已切回有线网络") : "网络切换未完成",
                            Subtitle = r.Item1
                                ? (toWifi
                                    ? string.Format("已关闭「{0}」并开启「{1}」", wiredName ?? "有线", wifiName ?? "无线")
                                    : string.Format("已开启「{0}」并关闭「{1}」", wiredName ?? "有线", wifiName ?? "无线"))
                                : r.Item2,
                            AccentHex = r.Item1 ? (toWifi ? "#FF007AFF" : "#FF34C759") : "#FFFF3B30",
                            PlaySound = true,
                            AutoCloseSeconds = 6
                        });
                    }
                }));
            });
        }

        private void RefreshAdaptersAsync()
        {
            if (_disposed) return;
            string cfgWired = _cfg.GetString("WiredAdapter", "");
            string cfgWifi = _cfg.GetString("WifiAdapter", "");
            Task.Run(() => SystemControlHelper.QueryAdapters()).ContinueWith(t =>
            {
                if (_disposed || t.IsFaulted) return;
                NetAdapterInfo wired, wifi;
                SystemControlHelper.AutoPickAdapters(t.Result, cfgWired, cfgWifi, out wired, out wifi);
                _root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed) return;
                    _wired = wired;
                    _wifi = wifi;
                    UpdateVisuals();
                }));
            });
        }

        private void UpdateVisuals()
        {
            string themeMode = _cfg.GetString("Theme", "auto");
            bool isDark = themeMode == "dark" || (themeMode == "auto" && !AutoThemeService.ReadSystemIsLight());

            _card.Background = new SolidColorBrush(isDark ? Color.FromArgb(242, 28, 28, 32) : Color.FromArgb(248, 255, 255, 255));
            _card.BorderBrush = new SolidColorBrush(isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));

            Color textMain = isDark ? Color.FromRgb(242, 244, 248) : Color.FromRgb(20, 24, 34);
            Color textMuted = isDark ? Color.FromRgb(152, 158, 172) : Color.FromRgb(100, 116, 139);
            Color tileBg = isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(14, 15, 23, 42);

            _headerTitle.Foreground = new SolidColorBrush(textMain);
            _statusBadge.Foreground = new SolidColorBrush(textMuted);
            _monitorTile.Background = new SolidColorBrush(tileBg);
            _monitorTitle.Foreground = new SolidColorBrush(textMain);
            _monitorSub.Foreground = new SolidColorBrush(textMuted);

            bool wiredOn = _wired != null && _wired.AdminEnabled;
            bool wiredConn = _wired != null && _wired.Connected;
            bool wifiOn = _wifi != null && _wifi.AdminEnabled;
            bool wifiConn = _wifi != null && _wifi.Connected;

            if (wiredConn && wifiConn)
            {
                _statusBadge.Text = "双网已连接";
                _statusDot.Background = new SolidColorBrush(Color.FromRgb(52, 199, 89));
            }
            else if (wiredConn)
            {
                _statusBadge.Text = "有线在线";
                _statusDot.Background = new SolidColorBrush(Color.FromRgb(52, 199, 89));
            }
            else if (wifiConn)
            {
                _statusBadge.Text = "无线在线";
                _statusDot.Background = new SolidColorBrush(Color.FromRgb(0, 122, 255));
            }
            else if (wiredOn || wifiOn)
            {
                _statusBadge.Text = "等待连接";
                _statusDot.Background = new SolidColorBrush(Color.FromRgb(255, 149, 0));
            }
            else
            {
                _statusBadge.Text = "网络已关闭";
                _statusDot.Background = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            }

            if (!_busy)
            {
                if (wiredOn)
                {
                    _switchTile.Background = new LinearGradientBrush(
                        (Color)ColorConverter.ConvertFromString("#FF0A84FF"),
                        (Color)ColorConverter.ConvertFromString("#FF0066D6"), 135.0);
                    _switchTitle.Text = "切到无线";
                    _switchSub.Text = "关有线 · 开无线";
                }
                else
                {
                    _switchTile.Background = new LinearGradientBrush(
                        (Color)ColorConverter.ConvertFromString("#FF30D158"),
                        (Color)ColorConverter.ConvertFromString("#FF1E9E46"), 135.0);
                    _switchTitle.Text = "切回有线";
                    _switchSub.Text = "开有线 · 关无线";
                }
            }

            _status = string.Format("有线：{0} | 无线：{1}{2}",
                _wired != null ? _wired.StateText : "无",
                _wifi != null ? _wifi.StateText : "无",
                SystemControlHelper.IsElevated() ? " · 免UAC" : "");
        }

        public void ApplyConfig(WidgetInstanceConfig cfg)
        {
            string sz = cfg.Size ?? "medium";
            if (sz == "small") _root.Width = 316;
            else if (sz == "large") _root.Width = 408;
            else _root.Width = 360;
            UpdateVisuals();
        }

        public void RefreshNow()
        {
            UpdateVisuals();
            RefreshAdaptersAsync();
        }

        public void AddCustomMenuItems(ContextMenu menu, Window ownerWindow)
        {
            var offMi = new MenuItem { Header = "立即关闭显示器" };
            offMi.Click += (s, e) => TriggerMonitorOff();
            menu.Items.Add(offMi);

            var toWifiMi = new MenuItem { Header = "关闭有线并开启无线" };
            toWifiMi.Click += (s, e) => ExecuteNetworkSwitch(true);
            menu.Items.Add(toWifiMi);

            var toWiredMi = new MenuItem { Header = "开启有线并关闭无线" };
            toWiredMi.Click += (s, e) => ExecuteNetworkSwitch(false);
            menu.Items.Add(toWiredMi);

            if (!SystemControlHelper.IsElevated())
            {
                var adminMi = new MenuItem { Header = "以管理员身份重启（切换网络免弹 UAC）" };
                adminMi.Click += (s, e) =>
                {
                    if (WidgetHubApp.CurrentInstance != null) WidgetHubApp.CurrentInstance.RestartAsAdmin();
                };
                menu.Items.Add(adminMi);
            }
        }

        public void OnHostDoubleClick() { RefreshAdaptersAsync(); }
        public void OnHostMouseWheel(int delta, bool shiftDown) { }
        public void Dispose() { _disposed = true; _pollTimer.Stop(); }
    }
}
