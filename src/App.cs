using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace DeskWidgets
{
    public class WidgetHubApp
    {
        private const string MutexName = "Local\\DeskWidgetsHubSingleInstance";
        private const string WakeEventName = "Local\\DeskWidgetsHubWakeEvent";

        private Application _wpfApp;
        private Mutex _mutex;
        private EventWaitHandle _wakeEvent;
        private Thread _wakeThread;
        private Forms.NotifyIcon _trayIcon;
        private ManagerWindow _manager;
        private ControlCenterPopup _controlCenter;
        private AutoThemeService _autoTheme;
        private ReminderScheduler _reminderScheduler;
        private readonly Dictionary<string, WidgetHostWindow> _hosts = new Dictionary<string, WidgetHostWindow>();

        public static WidgetHubApp CurrentInstance { get; private set; }
        public AppConfig Config { get; private set; }
        public AutoThemeService AutoTheme { get { return _autoTheme; } }
        public bool IsExiting { get; private set; }

        [STAThread]
        public static void Main(string[] args)
        {
            // 无窗口静默提权子命令：彻底替代 powershell.exe，杜绝任何控制台弹窗闪现
            if (args != null && args.Length >= 5 && string.Equals(args[0], "--net-switch", StringComparison.OrdinalIgnoreCase))
            {
                bool toWifi = string.Equals(args[1], "wifi", StringComparison.OrdinalIgnoreCase);
                string wired = DecodeB64(args[2]);
                string wifi = DecodeB64(args[3]);
                string ssid = DecodeB64(args[4]);
                var res = SystemControlHelper.ExecuteSwitchInProcess(wired, wifi, toWifi, ssid);
                Environment.Exit(res.Item1 ? 0 : 1);
                return;
            }

            // 支持离线截图验证模式：DeskWidgets.exe --snapshot <manager|sun|weather> <pngPath>
            if (args != null && args.Length >= 3 && string.Equals(args[0], "--snapshot", StringComparison.OrdinalIgnoreCase))
            {
                RunSnapshot(args[1], args[2]);
                return;
            }

            bool silent = args != null && args.Any(a => string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase));
            var app = new WidgetHubApp();
            app.Run(silent);
        }

        private static string DecodeB64(string s)
        {
            try { return string.IsNullOrEmpty(s) ? "" : System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
            catch { return ""; }
        }

        private static void RegisterBuiltInPlugins()
        {
            WidgetRegistry.Register(new WeatherWidgetPlugin());
            WidgetRegistry.Register(new SunWidgetPlugin());
            WidgetRegistry.Register(new RemindersWidgetPlugin());
        }

        private void Run(bool silent)
        {
            CurrentInstance = this;
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                // 已有实例在运行：唤醒并打开「桌面小组件中心」，绝不无声消失！
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting(WakeEventName))
                    {
                        ev.Set();
                    }
                }
                catch { }
                return;
            }

            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, WakeEventName);

            RegisterBuiltInPlugins();
            Config = ConfigStore.LoadOrMigrate();

            _wpfApp = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError("Unhandled", e.ExceptionObject as Exception);
            _wpfApp.DispatcherUnhandledException += (s, e) => { LogError("Dispatcher", e.Exception); e.Handled = true; };
            _wpfApp.Startup += (s, e) =>
            {
                DesktopPinManager.Initialize();
                _autoTheme = new AutoThemeService(() => Config);
                _autoTheme.StateChanged += () =>
                {
                    NotifyManagerChanged();
                    // 系统深浅色变化时同步刷新跟随主题的提醒事项卡片
                    foreach (var host in _hosts.Values.ToList())
                    {
                        if (string.Equals(host.Config.Type, "reminders", StringComparison.OrdinalIgnoreCase))
                            host.WidgetView.RefreshNow();
                    }
                };
                _autoTheme.Start();

                _reminderScheduler = new ReminderScheduler(
                    () => Config,
                    SaveConfig,
                    id =>
                    {
                        WidgetHostWindow h;
                        if (_hosts.TryGetValue(id, out h)) h.WidgetView.RefreshNow();
                        NotifyManagerChanged();
                    });
                _reminderScheduler.Start();

                SetupTrayIcon();
                StartWakeListener();

                // 若当前已以管理员模式运行且用户之前开启了普通自启快捷方式，自动无感升级为免 UAC 的登录计划任务
                if (SystemControlHelper.IsElevated() && File.Exists(StartupShortcutPath))
                {
                    SetAutoStart(true);
                }

                // 启动所有已启用的桌面小组件
                foreach (var wCfg in Config.Widgets.ToList())
                {
                    if (wCfg.Enabled) LaunchHost(wCfg);
                }

                // 首次运行或双击打开时显示小组件中心；开机自启 (--silent) 时静默常驻托盘
                if (!silent)
                {
                    ShowManager();
                }
            };
            _wpfApp.Exit += (s, e) =>
            {
                if (_reminderScheduler != null) _reminderScheduler.Dispose();
                if (_autoTheme != null) _autoTheme.Dispose();
                DesktopPinManager.Shutdown();
                if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
                if (_wakeEvent != null) { _wakeEvent.Set(); _wakeEvent.Dispose(); }
                if (_mutex != null) { try { _mutex.ReleaseMutex(); } catch { } _mutex.Dispose(); }
            };

            _wpfApp.Run();
        }

        private static void LogError(string tag, Exception ex)
        {
            try
            {
                string logPath = Path.Combine(ConfigStore.BaseDir, "deskwidgets-error.log");
                File.AppendAllText(logPath, string.Format("[{0:yyyy-MM-dd HH:mm:ss}] [{1}] {2}\r\n\r\n", DateTime.Now, tag, ex));
            }
            catch { }
        }

        private void StartWakeListener()
        {
            _wakeThread = new Thread(() =>
            {
                while (!IsExiting)
                {
                    try
                    {
                        if (_wakeEvent.WaitOne() && !IsExiting)
                        {
                            _wpfApp.Dispatcher.BeginInvoke(new Action(ShowManager));
                        }
                    }
                    catch { break; }
                }
            }) { IsBackground = true };
            _wakeThread.Start();
        }

        private void SetupTrayIcon()
        {
            _trayIcon = new Forms.NotifyIcon
            {
                Text = "桌面小组件中心（左键打开控制中心 / 右键菜单）",
                Icon = CreateTrayIcon(),
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    _wpfApp.Dispatcher.BeginInvoke(new Action(ToggleControlCenter));
                }
            };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开控制中心（左键托盘图标）", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(ToggleControlCenter)));
            menu.Items.Add("打开小组件中心", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(ShowManager)));
            menu.Items.Add("全局 API 配置…", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => OpenGlobalApiSettings(_manager))));

            var addMenu = new Forms.ToolStripMenuItem("快速添加小组件");
            foreach (var p in WidgetRegistry.All)
            {
                var plugin = p;
                addMenu.DropDownItems.Add(plugin.DisplayName, null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => AddWidget(plugin.TypeId))));
            }
            menu.Items.Add(addMenu);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("刷新全部小组件", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(RefreshAllWidgets)));
            menu.Items.Add("全部显示", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(ShowAllWidgets)));

            var lockItem = new Forms.ToolStripMenuItem("锁定全部位置") { CheckOnClick = true };
            lockItem.Click += (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => SetLockAll(lockItem.Checked)));
            menu.Items.Add(lockItem);

            var themeAutoItem = new Forms.ToolStripMenuItem("日出日落自动深浅色") { CheckOnClick = true };
            themeAutoItem.Click += (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => SetAutoThemeEnabled(themeAutoItem.Checked)));
            menu.Items.Add(themeAutoItem);

            var themeQuick = new Forms.ToolStripMenuItem("手动切换系统主题");
            themeQuick.DropDownItems.Add("立即切换为浅色", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => SetManualTheme(true))));
            themeQuick.DropDownItems.Add("立即切换为深色", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => SetManualTheme(false))));
            menu.Items.Add(themeQuick);

            var autoItem = new Forms.ToolStripMenuItem("开机自启") { CheckOnClick = true };
            autoItem.Click += (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(() => SetAutoStart(autoItem.Checked)));
            menu.Items.Add(autoItem);

            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出全部小组件", null, (s, e) => _wpfApp.Dispatcher.BeginInvoke(new Action(ExitApplication)));

            menu.Opening += (s, e) =>
            {
                lockItem.Checked = Config.LockAll;
                themeAutoItem.Checked = Config.AutoThemeEnabled == true;
                autoItem.Checked = IsAutoStartEnabled();
            };

            _trayIcon.ContextMenuStrip = menu;
        }

        private static Icon CreateTrayIcon()
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(System.Drawing.Color.Transparent);

                // 四个圆角色块图标（象征桌面小组件集合）
                FillRoundRect(g, new RectangleF(2, 2, 12.5f, 12.5f), 3.5f, System.Drawing.Color.FromArgb(46, 134, 222));
                FillRoundRect(g, new RectangleF(17.5f, 2, 12.5f, 12.5f), 3.5f, System.Drawing.Color.FromArgb(254, 180, 42));
                FillRoundRect(g, new RectangleF(2, 17.5f, 12.5f, 12.5f), 3.5f, System.Drawing.Color.FromArgb(52, 199, 89));
                FillRoundRect(g, new RectangleF(17.5f, 17.5f, 12.5f, 12.5f), 3.5f, System.Drawing.Color.FromArgb(175, 82, 222));

                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
        }

        private static void FillRoundRect(Graphics g, RectangleF r, float radius, System.Drawing.Color color)
        {
            using (var path = new GraphicsPath())
            using (var br = new SolidBrush(color))
            {
                float d = radius * 2;
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(br, path);
            }
        }

        public void ToggleControlCenter()
        {
            if (_controlCenter == null)
            {
                _controlCenter = new ControlCenterPopup(this);
            }
            _controlCenter.ToggleNearTray();
        }

        public void QuickAddReminder()
        {
            var item = RemindersWidgetPlugin.ShowItemEditorDialog(null, null);
            if (item == null) return;

            var remCfg = Config.Widgets.FirstOrDefault(w => string.Equals(w.Type, "reminders", StringComparison.OrdinalIgnoreCase));
            if (remCfg == null)
            {
                var plugin = WidgetRegistry.Get("reminders");
                if (plugin == null) return;
                remCfg = plugin.CreateDefaultConfig("reminders-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                ReminderItem.SaveList(remCfg, new List<ReminderItem> { item });
                Config.Widgets.Add(remCfg);
                SaveConfig();
                LaunchHost(remCfg);
                FlashWidget(remCfg.Id);
            }
            else
            {
                var list = ReminderItem.LoadList(remCfg);
                list.Add(item);
                ReminderItem.SaveList(remCfg, list);
                SaveConfig();
                WidgetHostWindow host;
                if (_hosts.TryGetValue(remCfg.Id, out host)) host.WidgetView.RefreshNow();
            }
            NotifyManagerChanged();
        }

        public void ShowManager()
        {
            if (_manager == null)
            {
                _manager = new ManagerWindow(this);
            }
            _manager.RefreshState();
            if (!_manager.IsVisible) _manager.Show();
            if (_manager.WindowState == WindowState.Minimized) _manager.WindowState = WindowState.Normal;
            _manager.Activate();
            _manager.Topmost = true;
            _manager.Topmost = false;
        }

        private void NotifyManagerChanged()
        {
            if (_manager != null && _manager.IsVisible)
            {
                _manager.RefreshState();
            }
        }

        private void SaveConfig()
        {
            // 若任意天气卡片保存了和风 API Key，同步保存到全局配置，防止删光组件后丢失 Key
            if (Config != null && Config.Widgets != null)
            {
                foreach (var w in Config.Widgets)
                {
                    string h = w.GetString("QWeatherHost", "").Trim();
                    string k = w.GetString("QWeatherKey", "").Trim();
                    if (!string.IsNullOrEmpty(h) && !string.IsNullOrEmpty(k))
                    {
                        Config.QWeatherHost = h;
                        Config.QWeatherKey = k;
                        break;
                    }
                }
            }
            ConfigStore.Save(Config);
        }

        private void LaunchHost(WidgetInstanceConfig wCfg)
        {
            if (_hosts.ContainsKey(wCfg.Id)) return;
            var plugin = WidgetRegistry.Get(wCfg.Type);
            if (plugin == null) return;

            var host = new WidgetHostWindow(
                plugin, wCfg,
                () => Config,
                SaveConfig,
                ShowManager,
                RemoveWidget,
                NotifyManagerChanged);

            host.Closed += (s, e) => _hosts.Remove(wCfg.Id);
            _hosts[wCfg.Id] = host;
            host.Show();
        }

        public void AddWidget(string typeId)
        {
            var plugin = WidgetRegistry.Get(typeId);
            if (plugin == null) return;

            string id = typeId + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var wCfg = plugin.CreateDefaultConfig(id);

            // 稍微错开新添加组件的位置避免完全重叠
            var wa = SystemParameters.WorkArea;
            int count = Config.Widgets.Count;
            wCfg.Left = Math.Max(wa.Left + 40, wa.Right - 420 - (count % 4) * 36);
            wCfg.Top = Math.Min(wa.Bottom - 400, wa.Top + 32 + (count % 4) * 36);

            Config.Widgets.Add(wCfg);
            SaveConfig();
            LaunchHost(wCfg);
            FlashWidget(wCfg.Id);
            NotifyManagerChanged();
        }

        public void ToggleWidgetEnabled(WidgetInstanceConfig wCfg)
        {
            wCfg.Enabled = !wCfg.Enabled;
            SaveConfig();
            if (wCfg.Enabled)
            {
                LaunchHost(wCfg);
                FlashWidget(wCfg.Id);
            }
            else
            {
                WidgetHostWindow host;
                if (_hosts.TryGetValue(wCfg.Id, out host)) host.Close();
            }
            NotifyManagerChanged();
        }

        public void ToggleWidgetTopmost(WidgetInstanceConfig wCfg)
        {
            wCfg.Topmost = !wCfg.Topmost;
            SaveConfig();
            WidgetHostWindow host;
            if (_hosts.TryGetValue(wCfg.Id, out host)) host.ApplyHostConfig();
            NotifyManagerChanged();
        }

        public void FlashWidget(string id)
        {
            WidgetHostWindow host;
            if (_hosts.TryGetValue(id, out host))
            {
                DesktopPinManager.FlashToFront(host);
            }
        }

        public void OpenWidgetSettings(WidgetInstanceConfig wCfg, Window owner)
        {
            WidgetHostWindow host;
            if (_hosts.TryGetValue(wCfg.Id, out host))
            {
                var plugin = WidgetRegistry.Get(wCfg.Type);
                if (plugin != null && plugin.ShowSettingsDialog(wCfg, owner))
                {
                    host.ApplyHostConfig();
                    host.WidgetView.RefreshNow();
                    SaveConfig();
                    if (_autoTheme != null) _autoTheme.Evaluate(false);
                    NotifyManagerChanged();
                }
            }
            else
            {
                var plugin = WidgetRegistry.Get(wCfg.Type);
                if (plugin != null && plugin.ShowSettingsDialog(wCfg, owner))
                {
                    SaveConfig();
                    if (_autoTheme != null) _autoTheme.Evaluate(false);
                    NotifyManagerChanged();
                }
            }
        }

        public void RemoveWidget(WidgetInstanceConfig wCfg)
        {
            WidgetHostWindow host;
            if (_hosts.TryGetValue(wCfg.Id, out host)) host.Close();
            Config.Widgets.Remove(wCfg);
            SaveConfig();
            NotifyManagerChanged();
        }

        public void RefreshAllWidgets()
        {
            foreach (var host in _hosts.Values.ToList()) host.WidgetView.RefreshNow();
        }

        public void ShowAllWidgets()
        {
            foreach (var wCfg in Config.Widgets.ToList())
            {
                wCfg.Enabled = true;
                LaunchHost(wCfg);
                FlashWidget(wCfg.Id);
            }
            SaveConfig();
            NotifyManagerChanged();
        }

        public void SetLockAll(bool locked)
        {
            Config.LockAll = locked;
            SaveConfig();
            NotifyManagerChanged();
        }

        public void SetSnapToGrid(bool snap)
        {
            Config.SnapToGrid = snap;
            SaveConfig();
            NotifyManagerChanged();
        }

        public void SetAutoThemeEnabled(bool enabled)
        {
            Config.AutoThemeEnabled = enabled;
            SaveConfig();
            if (_autoTheme != null) _autoTheme.Evaluate(enabled);
            NotifyManagerChanged();
        }

        public void SetAutoThemeScope(bool apps, bool system)
        {
            Config.AutoThemeApps = apps;
            Config.AutoThemeSystem = system;
            SaveConfig();
            if (_autoTheme != null && Config.AutoThemeEnabled == true) _autoTheme.Evaluate(true);
            NotifyManagerChanged();
        }

        public void OpenGlobalApiSettings(Window owner)
        {
            if (ApiSettingsDialog.Show(Config, owner))
            {
                SaveConfig();
                RefreshAllWidgets();
                if (_autoTheme != null) _autoTheme.Evaluate(false);
                NotifyManagerChanged();
            }
        }

        public void SetManualTheme(bool light)
        {
            if (_autoTheme != null) _autoTheme.SetManualTheme(light);
            NotifyManagerChanged();
        }

        private const string AutoStartTaskName = "DeskWidgetsAutoStart";

        private string StartupShortcutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "桌面小组件中心.lnk"); }
        }

        public bool IsAutoStartEnabled()
        {
            if (File.Exists(StartupShortcutPath)) return true;
            return HasElevatedAutoStartTask();
        }

        private static bool HasElevatedAutoStartTask()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/Query /TN \"" + AutoStartTaskName + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.WaitForExit(2500);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        public void SetAutoStart(bool enable)
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                if (enable)
                {
                    if (SystemControlHelper.IsElevated())
                    {
                        // 管理员模式下注册官方登录计划任务（Highest 权限），开机静默启动且切换网络彻底免 UAC！
                        if (File.Exists(StartupShortcutPath)) File.Delete(StartupShortcutPath);
                        string args = string.Format("/Create /F /TN \"{0}\" /SC ONLOGON /RL HIGHEST /TR \"\\\"{1}\\\" --silent\"",
                            AutoStartTaskName, exePath);
                        var psi = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "schtasks.exe",
                            Arguments = args,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        using (var p = System.Diagnostics.Process.Start(psi)) { p.WaitForExit(4000); }
                    }
                    else
                    {
                        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                        dynamic shell = Activator.CreateInstance(shellType);
                        dynamic lnk = shell.CreateShortcut(StartupShortcutPath);
                        lnk.TargetPath = exePath;
                        lnk.Arguments = "--silent";
                        lnk.WorkingDirectory = Path.GetDirectoryName(exePath);
                        lnk.Description = "桌面小组件中心";
                        lnk.Save();
                        Marshal.ReleaseComObject(lnk);
                        Marshal.ReleaseComObject(shell);
                    }
                }
                else
                {
                    if (File.Exists(StartupShortcutPath)) File.Delete(StartupShortcutPath);
                    if (HasElevatedAutoStartTask())
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = "schtasks.exe",
                            Arguments = "/Delete /F /TN \"" + AutoStartTaskName + "\"",
                            UseShellExecute = !SystemControlHelper.IsElevated(),
                            CreateNoWindow = SystemControlHelper.IsElevated(),
                            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                        };
                        if (!SystemControlHelper.IsElevated()) psi.Verb = "runas";
                        using (var p = System.Diagnostics.Process.Start(psi)) { p.WaitForExit(4000); }
                    }
                }
            }
            catch { }
            NotifyManagerChanged();
        }

        /// <summary>
        /// 以管理员身份重启本程序（释放单实例锁后再提权启动，此后切换有线/无线网络零 UAC 弹窗）
        /// </summary>
        public void RestartAsAdmin()
        {
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                // 先释放互斥锁，让提权后的新实例能顺利接管
                if (_mutex != null)
                {
                    try { _mutex.ReleaseMutex(); } catch { }
                    _mutex.Dispose();
                    _mutex = null;
                }
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = Path.GetDirectoryName(exePath),
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(psi);
                ExitApplication();
            }
            catch
            {
                // 用户取消了 UAC，重新恢复互斥锁继续正常使用
                bool created;
                _mutex = new Mutex(true, MutexName, out created);
            }
        }

        public void ExitApplication()
        {
            IsExiting = true;
            foreach (var host in _hosts.Values.ToList())
            {
                try { host.Close(); } catch { }
            }
            if (_controlCenter != null)
            {
                try { _controlCenter.Close(); } catch { }
            }
            if (_manager != null)
            {
                try { _manager.Close(); } catch { }
            }
            _wpfApp.Shutdown();
        }

        // ---------- 离线截图测试模式 ----------
        private static void RunSnapshot(string target, string outPath)
        {
            RegisterBuiltInPlugins();
            var app = new WidgetHubApp { Config = ConfigStore.LoadOrMigrate(), IsExiting = true };
            app._autoTheme = new AutoThemeService(() => app.Config);
            var wpf = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            wpf.Startup += (s, e) =>
            {
                Window win = null;
                if (string.Equals(target, "manager", StringComparison.OrdinalIgnoreCase))
                {
                    win = new ManagerWindow(app);
                }
                else if (string.Equals(target, "control_center", StringComparison.OrdinalIgnoreCase))
                {
                    win = new ControlCenterPopup(app, true);
                }
                else if (string.Equals(target, "notify", StringComparison.OrdinalIgnoreCase))
                {
                    win = MacNotificationManager.CreatePreviewWindow(new MacNotificationRequest
                    {
                        AppTitle = "提醒事项",
                        Title = "下午 15:00 项目评审会议",
                        Subtitle = "今天 15:00 · 每天",
                        AccentHex = "#FF007AFF",
                        PlaySound = false,
                        AutoCloseSeconds = 0,
                        OnComplete = () => { },
                        OnSnooze = () => { }
                    });
                }
                else
                {
                    var plugin = WidgetRegistry.Get(target);
                    if (plugin == null) { wpf.Shutdown(1); return; }
                    var cfg = app.Config.Widgets.FirstOrDefault(w => string.Equals(w.Type, target, StringComparison.OrdinalIgnoreCase))
                              ?? plugin.CreateDefaultConfig("snap-1");
                    win = new WidgetHostWindow(plugin, cfg, () => app.Config, () => { }, () => { }, c => { }, () => { });
                }

                win.Loaded += (s2, e2) =>
                {
                    var timer = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromMilliseconds(target == "weather" ? 2600 : (target == "control_center" ? 900 : 350))
                    };
                    timer.Tick += (s3, e3) =>
                    {
                        timer.Stop();
                        win.UpdateLayout();
                        int pw = Math.Max(1, (int)(win.ActualWidth * 2));
                        int ph = Math.Max(1, (int)(win.ActualHeight * 2));
                        var bmp = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
                        bmp.Render(win);
                        var enc = new PngBitmapEncoder();
                        enc.Frames.Add(BitmapFrame.Create(bmp));
                        using (var fs = File.Create(outPath)) enc.Save(fs);
                        Console.WriteLine("SNAP_OK: " + target + " -> " + outPath);
                        win.Close();
                        wpf.Shutdown(0);
                    };
                    timer.Start();
                };
                win.Show();
            };
            wpf.Run();
        }
    }
}
