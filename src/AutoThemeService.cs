using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskWidgets
{
    public class AutoThemeStatus
    {
        public bool Enabled;
        public bool CurrentIsLight;
        public bool ShouldBeLight;
        public bool IsManualOverride;
        public string City;
        public string SunriseText;
        public string SunsetText;
        public string NextSwitchText;
    }

    /// <summary>
    /// 仿 iOS 日出日落自动切换 Windows 10/11 系统与应用深浅色主题服务：
    /// - 基于本地经纬度精准计算每日日出、日落时刻
    /// - 通过官方 Personalize 注册表 + WM_SETTINGCHANGE("ImmersiveColorSet") 瞬时通知系统与任务栏切换
    /// - 监听系统休眠唤醒（PowerModeChanged）与时间变化，醒来后立刻校准主题
    /// - 支持手动临时切换（在下一个日出/日落节点前不会被定时器强行覆盖）
    /// </summary>
    public class AutoThemeService : IDisposable
    {
        private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        private const uint WM_SETTINGCHANGE = 0x001A;
        private const uint SMTO_ABORTIFHUNG = 0x0002;

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(
            IntPtr hWnd, uint msg, IntPtr wParam, string lParam,
            uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        private readonly Func<AppConfig> _getConfig;
        private readonly DispatcherTimer _timer;
        private bool? _lastSolarLightState;
        private bool _manualOverrideActive;
        private bool _disposed;

        public event Action StateChanged;

        public AutoThemeService(Func<AppConfig> getConfig)
        {
            _getConfig = getConfig;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _timer.Tick += (s, e) => Evaluate(false);
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            SystemEvents.TimeChanged += OnTimeChanged;
        }

        public void Start()
        {
            Evaluate(false);
            _timer.Start();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Stop();
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                _timer.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _manualOverrideActive = false;
                    Evaluate(true);
                }));
            }
        }

        private void OnTimeChanged(object sender, EventArgs e)
        {
            _timer.Dispatcher.BeginInvoke(new Action(() => Evaluate(false)));
        }

        private Tuple<double, double, string> ResolveLocation()
        {
            var cfg = _getConfig();
            if (cfg != null && cfg.Widgets != null)
            {
                // 优先取太阳位置组件的经纬度，其次取天气组件的经纬度
                var sun = cfg.Widgets.FirstOrDefault(w => string.Equals(w.Type, "sun", StringComparison.OrdinalIgnoreCase));
                if (sun != null)
                {
                    double? lat = sun.GetDoubleNullable("Lat");
                    double? lon = sun.GetDoubleNullable("Lon");
                    if (lat.HasValue && lon.HasValue)
                        return Tuple.Create(lat.Value, lon.Value, sun.GetString("City", "当前位置"));
                }
                var weather = cfg.Widgets.FirstOrDefault(w => string.Equals(w.Type, "weather", StringComparison.OrdinalIgnoreCase));
                if (weather != null)
                {
                    double? lat = weather.GetDoubleNullable("Lat");
                    double? lon = weather.GetDoubleNullable("Lon");
                    if (lat.HasValue && lon.HasValue)
                        return Tuple.Create(lat.Value, lon.Value, weather.GetString("City", "当前位置"));
                }
            }
            return Tuple.Create(39.9042, 116.4074, "北京");
        }

        public static bool ReadSystemIsLight()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, false))
                {
                    if (key != null)
                    {
                        object appVal = key.GetValue("AppsUseLightTheme");
                        if (appVal != null) return Convert.ToInt32(appVal) != 0;
                        object sysVal = key.GetValue("SystemUsesLightTheme");
                        if (sysVal != null) return Convert.ToInt32(sysVal) != 0;
                    }
                }
            }
            catch { }
            return true;
        }

        public AutoThemeStatus GetStatus()
        {
            var cfg = _getConfig();
            var loc = ResolveLocation();
            DateTimeOffset now = DateTimeOffset.Now;
            var todayEv = SolarMath.ComputeDayEvents(now.DateTime, now.Offset, loc.Item1, loc.Item2);
            var tomorrowEv = SolarMath.ComputeDayEvents(now.DateTime.AddDays(1), now.Offset, loc.Item1, loc.Item2);

            bool shouldLight;
            string nextSwitch;

            if (todayEv.HasSunrise && todayEv.HasSunset)
            {
                if (now.DateTime < todayEv.Sunrise)
                {
                    shouldLight = false;
                    nextSwitch = string.Format("今日 {0:HH:mm} 切浅色", todayEv.Sunrise);
                }
                else if (now.DateTime < todayEv.Sunset)
                {
                    shouldLight = true;
                    nextSwitch = string.Format("今日 {0:HH:mm} 切深色", todayEv.Sunset);
                }
                else
                {
                    shouldLight = false;
                    nextSwitch = tomorrowEv.HasSunrise
                        ? string.Format("明日 {0:HH:mm} 切浅色", tomorrowEv.Sunrise)
                        : "次日日出切浅色";
                }
            }
            else
            {
                var pos = SolarMath.Compute(now, loc.Item1, loc.Item2);
                shouldLight = pos.ElevationDeg >= -0.833;
                nextSwitch = "按太阳高度自动判断";
            }

            return new AutoThemeStatus
            {
                Enabled = cfg != null && cfg.AutoThemeEnabled == true,
                CurrentIsLight = ReadSystemIsLight(),
                ShouldBeLight = shouldLight,
                IsManualOverride = _manualOverrideActive,
                City = loc.Item3,
                SunriseText = todayEv.HasSunrise ? todayEv.Sunrise.ToString("HH:mm") : "--:--",
                SunsetText = todayEv.HasSunset ? todayEv.Sunset.ToString("HH:mm") : "--:--",
                NextSwitchText = nextSwitch
            };
        }

        public void Evaluate(bool forceSync)
        {
            if (_disposed) return;
            var cfg = _getConfig();
            var status = GetStatus();

            // 跨越日出或日落边界时，自动解除之前的临时手动覆盖
            if (_lastSolarLightState.HasValue && _lastSolarLightState.Value != status.ShouldBeLight)
            {
                _manualOverrideActive = false;
            }
            _lastSolarLightState = status.ShouldBeLight;

            if (cfg != null && cfg.AutoThemeEnabled == true && (forceSync || !_manualOverrideActive))
            {
                if (forceSync) _manualOverrideActive = false;
                ApplyWindowsTheme(
                    status.ShouldBeLight,
                    cfg.AutoThemeApps != false,
                    cfg.AutoThemeSystem != false);
            }

            if (StateChanged != null) StateChanged();
        }

        public void SetManualTheme(bool light)
        {
            var cfg = _getConfig();
            var status = GetStatus();
            _manualOverrideActive = (light != status.ShouldBeLight);
            ApplyWindowsTheme(
                light,
                cfg == null || cfg.AutoThemeApps != false,
                cfg == null || cfg.AutoThemeSystem != false);
            if (StateChanged != null) StateChanged();
        }

        private static void ApplyWindowsTheme(bool light, bool switchApps, bool switchSystem)
        {
            if (!switchApps && !switchSystem) return;
            int target = light ? 1 : 0;
            bool changed = false;

            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, true))
                {
                    if (key == null) return;
                    if (switchApps)
                    {
                        object cur = key.GetValue("AppsUseLightTheme");
                        if (cur == null || Convert.ToInt32(cur) != target)
                        {
                            key.SetValue("AppsUseLightTheme", target, RegistryValueKind.DWord);
                            changed = true;
                        }
                    }
                    if (switchSystem)
                    {
                        object cur = key.GetValue("SystemUsesLightTheme");
                        if (cur == null || Convert.ToInt32(cur) != target)
                        {
                            key.SetValue("SystemUsesLightTheme", target, RegistryValueKind.DWord);
                            changed = true;
                        }
                    }
                }
            }
            catch { return; }

            if (changed)
            {
                try
                {
                    UIntPtr res;
                    SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 1000, out res);
                }
                catch { }
            }
        }
    }
}
