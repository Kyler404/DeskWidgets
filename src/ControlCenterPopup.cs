using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace DeskWidgets
{
    /// <summary>
    /// 仿 macOS 系统托盘控制中心浮层：
    /// - 左键单击托盘图标在屏幕右下角任务栏上方优雅弹出，点击空白处或执行操作后自动收起
    /// - 不占用任何桌面壁纸空间，全屏/最大化应用下随时可用
    /// - 包含：关闭显示器、一键切换有线/无线、一键切深浅色、快捷新建提醒、打开小组件中心
    /// </summary>
    public class ControlCenterPopup : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly WidgetHubApp _app;
        private readonly bool _snapshotMode;
        private readonly TranslateTransform _slide;
        private readonly Border _card, _monitorTile, _switchTile, _themeTile, _remindTile, _adminPill, _hubBtn, _statusDot;
        private readonly TextBlock _headerTitle, _statusBadge, _adminText, _hubBtnText;
        private readonly TextBlock _monitorTitle, _monitorSub, _switchTitle, _switchSub;
        private readonly TextBlock _themeTitle, _themeSub, _remindTitle, _remindSub;
        private readonly Canvas _monitorIconCanvas, _switchIconCanvas, _themeIconCanvas, _remindIconCanvas;

        private NetAdapterInfo _wired;
        private NetAdapterInfo _wifi;
        private bool _busy;
        private DateTime _lastHiddenUtc = DateTime.MinValue;

        public ControlCenterPopup(WidgetHubApp app, bool snapshotMode = false)
        {
            _app = app;
            _snapshotMode = snapshotMode;

            Title = "DeskWidgets 控制中心";
            Width = 368;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' x:Name='OuterGrid' Margin='12'>
  <Border x:Name='Card' CornerRadius='22' Background='#F4FFFFFF' BorderThickness='1' BorderBrush='#22000000'>
    <Border.Effect>
      <DropShadowEffect BlurRadius='24' ShadowDepth='6' Direction='270' Opacity='0.28'/>
    </Border.Effect>
    <StackPanel Margin='15,13,15,15'>
      <!-- 顶部栏：控制中心标题 + 网络在线状态 + 小组件中心入口 -->
      <Grid Margin='2,0,2,11'>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='Auto'/>
          <ColumnDefinition Width='Auto'/>
        </Grid.ColumnDefinitions>

        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
          <TextBlock x:Name='HeaderTitle' Text='控制中心' FontSize='14.5' FontWeight='Bold' Foreground='#FF0F172A' VerticalAlignment='Center'/>
          <Border x:Name='StatusDot' Width='7' Height='7' CornerRadius='3.5' Background='#FF34C759' Margin='8,1,4,0' VerticalAlignment='Center'/>
          <TextBlock x:Name='StatusBadge' Text='检测中…' FontSize='11' FontWeight='SemiBold' Foreground='#FF64748B' VerticalAlignment='Center'/>
        </StackPanel>

        <Border x:Name='AdminPill' Grid.Column='1' CornerRadius='9' Padding='7,3' Margin='0,0,6,0' Cursor='Hand' Background='#FFFEF3C7' VerticalAlignment='Center'>
          <TextBlock x:Name='AdminText' Text='提权免UAC' FontSize='10.5' FontWeight='SemiBold' Foreground='#FF92400E'/>
        </Border>

        <Border x:Name='HubBtn' Grid.Column='2' CornerRadius='9' Padding='8,3' Cursor='Hand' Background='#140F172A' VerticalAlignment='Center' ToolTip='打开桌面小组件中心'>
          <TextBlock x:Name='HubBtnText' Text='组件中心' FontSize='10.5' FontWeight='SemiBold' Foreground='#FF334155'/>
        </Border>
      </Grid>

      <!-- 主操作区：关闭显示器 + 一键切换有线/无线 -->
      <Grid>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='10'/>
          <ColumnDefinition Width='*'/>
        </Grid.ColumnDefinitions>

        <Border x:Name='MonitorTile' Grid.Column='0' CornerRadius='16' Padding='13,12' Cursor='Hand' Background='#120F172A'>
          <StackPanel>
            <Border Width='34' Height='34' CornerRadius='17' Background='#FF5856D6' HorizontalAlignment='Left' Margin='0,0,0,9'>
              <Canvas x:Name='MonitorIconCanvas' Width='18' Height='18'/>
            </Border>
            <TextBlock x:Name='MonitorTitle' Text='关闭显示器' FontSize='13.5' FontWeight='Bold' Foreground='#FF0F172A'/>
            <TextBlock x:Name='MonitorSub' Text='点击立即熄屏' FontSize='11' Foreground='#FF64748B' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/>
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

      <!-- 次级快捷栏：深浅色外观一键切换 + 快捷新建提醒 -->
      <Grid Margin='0,10,0,0'>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='10'/>
          <ColumnDefinition Width='*'/>
        </Grid.ColumnDefinitions>

        <Border x:Name='ThemeTile' Grid.Column='0' CornerRadius='14' Padding='11,9' Cursor='Hand' Background='#120F172A'>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width='Auto'/>
              <ColumnDefinition Width='*'/>
            </Grid.ColumnDefinitions>
            <Border Width='28' Height='28' CornerRadius='14' Background='#FFFEF3C7' VerticalAlignment='Center' Margin='0,0,9,0'>
              <Canvas x:Name='ThemeIconCanvas' Width='16' Height='16'/>
            </Border>
            <StackPanel Grid.Column='1' VerticalAlignment='Center'>
              <TextBlock x:Name='ThemeTitle' Text='外观模式' FontSize='12' FontWeight='SemiBold' Foreground='#FF0F172A'/>
              <TextBlock x:Name='ThemeSub' Text='当前浅色' FontSize='10.5' Foreground='#FF64748B'/>
            </StackPanel>
          </Grid>
        </Border>

        <Border x:Name='RemindTile' Grid.Column='2' CornerRadius='14' Padding='11,9' Cursor='Hand' Background='#120F172A'>
          <Grid>
            <Grid.ColumnDefinitions>
              <ColumnDefinition Width='Auto'/>
              <ColumnDefinition Width='*'/>
            </Grid.ColumnDefinitions>
            <Border Width='28' Height='28' CornerRadius='14' Background='#24007AFF' VerticalAlignment='Center' Margin='0,0,9,0'>
              <Canvas x:Name='RemindIconCanvas' Width='16' Height='16'/>
            </Border>
            <StackPanel Grid.Column='1' VerticalAlignment='Center'>
              <TextBlock x:Name='RemindTitle' Text='新建提醒' FontSize='12' FontWeight='SemiBold' Foreground='#FF0F172A'/>
              <TextBlock x:Name='RemindSub' Text='快速添加待办' FontSize='10.5' Foreground='#FF64748B'/>
            </StackPanel>
          </Grid>
        </Border>
      </Grid>
    </StackPanel>
  </Border>
</Grid>";

            var outer = (Grid)XamlReader.Parse(xaml);
            _slide = new TranslateTransform(0, 0);
            outer.RenderTransform = _slide;
            Content = outer;

            _card = (Border)outer.FindName("Card");
            _headerTitle = (TextBlock)outer.FindName("HeaderTitle");
            _statusDot = (Border)outer.FindName("StatusDot");
            _statusBadge = (TextBlock)outer.FindName("StatusBadge");
            _adminPill = (Border)outer.FindName("AdminPill");
            _adminText = (TextBlock)outer.FindName("AdminText");
            _hubBtn = (Border)outer.FindName("HubBtn");
            _hubBtnText = (TextBlock)outer.FindName("HubBtnText");
            _monitorTile = (Border)outer.FindName("MonitorTile");
            _monitorIconCanvas = (Canvas)outer.FindName("MonitorIconCanvas");
            _monitorTitle = (TextBlock)outer.FindName("MonitorTitle");
            _monitorSub = (TextBlock)outer.FindName("MonitorSub");
            _switchTile = (Border)outer.FindName("SwitchTile");
            _switchIconCanvas = (Canvas)outer.FindName("SwitchIconCanvas");
            _switchTitle = (TextBlock)outer.FindName("SwitchTitle");
            _switchSub = (TextBlock)outer.FindName("SwitchSub");
            _themeTile = (Border)outer.FindName("ThemeTile");
            _themeIconCanvas = (Canvas)outer.FindName("ThemeIconCanvas");
            _themeTitle = (TextBlock)outer.FindName("ThemeTitle");
            _themeSub = (TextBlock)outer.FindName("ThemeSub");
            _remindTile = (Border)outer.FindName("RemindTile");
            _remindIconCanvas = (Canvas)outer.FindName("RemindIconCanvas");
            _remindTitle = (TextBlock)outer.FindName("RemindTitle");
            _remindSub = (TextBlock)outer.FindName("RemindSub");

            DrawIcons();

            _adminPill.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (!SystemControlHelper.IsElevated())
                {
                    HidePopup();
                    _app.RestartAsAdmin();
                }
            };
            _hubBtn.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                HidePopup();
                _app.ShowManager();
            };
            _monitorTile.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                HidePopup();
                SystemControlHelper.TurnOffMonitorDelayed(this, null);
            };
            _switchTile.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                TriggerNetworkSwitch();
            };
            _themeTile.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                bool isLight = AutoThemeService.ReadSystemIsLight();
                _app.SetManualTheme(!isLight);
                ApplyVisualState();
            };
            _remindTile.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                HidePopup();
                _app.QuickAddReminder();
            };

            KeyDown += (s, e) => { if (e.Key == Key.Escape) HidePopup(); };
            Deactivated += (s, e) => { if (!_snapshotMode) HidePopup(); };

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    long ex = IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64() : GetWindowLong32(hwnd, GWL_EXSTYLE);
                    ex |= WS_EX_TOOLWINDOW;
                    if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(ex));
                    else SetWindowLong32(hwnd, GWL_EXSTYLE, (int)ex);
                }
            };

            ApplyVisualState();
            RefreshAdaptersAsync();
        }

        public void ToggleNearTray()
        {
            if (IsVisible)
            {
                HidePopup();
                return;
            }
            // 防抖：点击托盘图标时 Deactivated 刚关闭浮层（<220ms）则不再立刻重开
            if ((DateTime.UtcNow - _lastHiddenUtc).TotalMilliseconds < 220) return;

            ApplyVisualState();
            RefreshAdaptersAsync();

            var wa = SystemParameters.WorkArea;
            Opacity = 0;
            Show();
            UpdateLayout();

            double w = ActualWidth > 20 ? ActualWidth : 368;
            double h = ActualHeight > 20 ? ActualHeight : 230;
            Left = wa.Right - w - 8;
            Top = wa.Bottom - h - 6;

            Activate();

            var slideIn = new DoubleAnimation(14, 0, new Duration(TimeSpan.FromMilliseconds(180)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeIn = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(150)));
            _slide.BeginAnimation(TranslateTransform.YProperty, slideIn);
            BeginAnimation(OpacityProperty, fadeIn);
        }

        public void HidePopup()
        {
            if (!IsVisible) return;
            _lastHiddenUtc = DateTime.UtcNow;
            Hide();
        }

        private void DrawIcons()
        {
            // 显示器图标
            _monitorIconCanvas.Children.Clear();
            var screen = new Rectangle { Width = 14, Height = 10, RadiusX = 2, RadiusY = 2, Stroke = Brushes.White, StrokeThickness = 1.6 };
            Canvas.SetLeft(screen, 2); Canvas.SetTop(screen, 2.5);
            _monitorIconCanvas.Children.Add(screen);
            _monitorIconCanvas.Children.Add(new Line { X1 = 9, Y1 = 12.5, X2 = 9, Y2 = 15.2, Stroke = Brushes.White, StrokeThickness = 1.6 });
            _monitorIconCanvas.Children.Add(new Line { X1 = 6, Y1 = 15.4, X2 = 12, Y2 = 15.4, Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });

            // Wi-Fi 图标
            _switchIconCanvas.Children.Clear();
            _switchIconCanvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 2.5,6.8 A 9.2,9.2 0 0,1 15.5,6.8"), Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            _switchIconCanvas.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M 5.0,9.8 A 5.8,5.8 0 0,1 13.0,9.8"), Stroke = Brushes.White, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            var dot = new Ellipse { Width = 3.2, Height = 3.2, Fill = Brushes.White };
            Canvas.SetLeft(dot, 7.4); Canvas.SetTop(dot, 12.4);
            _switchIconCanvas.Children.Add(dot);

            // 新建提醒 + 图标
            _remindIconCanvas.Children.Clear();
            var blue = new SolidColorBrush(Color.FromRgb(0, 122, 255));
            _remindIconCanvas.Children.Add(new Line { X1 = 8, Y1 = 3.5, X2 = 8, Y2 = 12.5, Stroke = blue, StrokeThickness = 1.9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            _remindIconCanvas.Children.Add(new Line { X1 = 3.5, Y1 = 8, X2 = 12.5, Y2 = 8, Stroke = blue, StrokeThickness = 1.9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        }

        private void DrawThemeIcon(bool isLight)
        {
            _themeIconCanvas.Children.Clear();
            if (isLight)
            {
                var amber = new SolidColorBrush(Color.FromRgb(217, 119, 6));
                var c = new Ellipse { Width = 6, Height = 6, Fill = amber };
                Canvas.SetLeft(c, 5); Canvas.SetTop(c, 5);
                _themeIconCanvas.Children.Add(c);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    _themeIconCanvas.Children.Add(new Line
                    {
                        X1 = 8 + 4.4 * Math.Cos(a), Y1 = 8 + 4.4 * Math.Sin(a),
                        X2 = 8 + 6.4 * Math.Cos(a), Y2 = 8 + 6.4 * Math.Sin(a),
                        Stroke = amber, StrokeThickness = 1.35, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                    });
                }
            }
            else
            {
                _themeIconCanvas.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 10.6,2.8 A 5.5,5.5 0 1,0 13.4,11.4 A 4.4,4.4 0 1,1 10.6,2.8 Z"),
                    Fill = new SolidColorBrush(Color.FromRgb(147, 197, 253))
                });
            }
        }

        private void RefreshAdaptersAsync()
        {
            Task.Run(() => SystemControlHelper.QueryAdapters()).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                NetAdapterInfo wired, wifi;
                SystemControlHelper.AutoPickAdapters(t.Result, "", "", out wired, out wifi);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _wired = wired;
                    _wifi = wifi;
                    ApplyVisualState();
                }));
            });
        }

        private void TriggerNetworkSwitch()
        {
            if (_busy) return;
            bool toWifi = _wired == null || _wired.AdminEnabled;
            _busy = true;
            _switchSub.Text = toWifi ? "正在切到无线…" : "正在切回有线…";

            string wiredName = _wired != null ? _wired.Name : null;
            string wifiName = _wifi != null ? _wifi.Name : null;

            HidePopup();

            Task.Run(() => SystemControlHelper.SwitchAdapters(wiredName, wifiName, toWifi, "")).ContinueWith(t =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _busy = false;
                    var r = t.IsFaulted ? Tuple.Create(false, t.Exception.GetBaseException().Message) : t.Result;
                    RefreshAdaptersAsync();
                    MacNotificationManager.Show(new MacNotificationRequest
                    {
                        AppTitle = "控制中心",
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
                }));
            });
        }

        private void ApplyVisualState()
        {
            bool isLight = AutoThemeService.ReadSystemIsLight();
            bool isDark = !isLight;

            _card.Background = new SolidColorBrush(isDark ? Color.FromArgb(244, 30, 30, 34) : Color.FromArgb(246, 252, 252, 254));
            _card.BorderBrush = new SolidColorBrush(isDark ? Color.FromArgb(42, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0));

            Color textMain = isDark ? Color.FromRgb(242, 244, 248) : Color.FromRgb(18, 22, 32);
            Color textMuted = isDark ? Color.FromRgb(152, 158, 172) : Color.FromRgb(100, 116, 139);
            Color tileBg = isDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(14, 15, 23, 42);

            _headerTitle.Foreground = new SolidColorBrush(textMain);
            _statusBadge.Foreground = new SolidColorBrush(textMuted);
            _hubBtn.Background = new SolidColorBrush(tileBg);
            _hubBtnText.Foreground = new SolidColorBrush(textMain);

            _monitorTile.Background = new SolidColorBrush(tileBg);
            _monitorTitle.Foreground = new SolidColorBrush(textMain);
            _monitorSub.Foreground = new SolidColorBrush(textMuted);

            _themeTile.Background = new SolidColorBrush(tileBg);
            _themeTitle.Foreground = new SolidColorBrush(textMain);
            _themeSub.Foreground = new SolidColorBrush(textMuted);
            _themeSub.Text = isLight ? "当前浅色 · 点切深色" : "当前深色 · 点切浅色";
            DrawThemeIcon(isLight);

            _remindTile.Background = new SolidColorBrush(tileBg);
            _remindTitle.Foreground = new SolidColorBrush(textMain);
            _remindSub.Foreground = new SolidColorBrush(textMuted);

            bool elevated = SystemControlHelper.IsElevated();
            _adminPill.Background = new SolidColorBrush(elevated
                ? (isDark ? Color.FromArgb(48, 52, 199, 89) : Color.FromRgb(220, 252, 231))
                : (isDark ? Color.FromArgb(56, 255, 149, 0) : Color.FromRgb(254, 243, 199)));
            _adminText.Text = elevated ? "✓ 免UAC" : "提权免UAC";
            _adminText.Foreground = new SolidColorBrush(elevated
                ? (isDark ? Color.FromRgb(134, 239, 172) : Color.FromRgb(22, 101, 52))
                : (isDark ? Color.FromRgb(253, 224, 71) : Color.FromRgb(146, 64, 14)));

            bool wiredOn = _wired != null && _wired.AdminEnabled;
            bool wiredConn = _wired != null && _wired.Connected;
            bool wifiConn = _wifi != null && _wifi.Connected;

            if (wiredConn && wifiConn) { _statusBadge.Text = "双网在线"; _statusDot.Background = new SolidColorBrush(Color.FromRgb(52, 199, 89)); }
            else if (wiredConn) { _statusBadge.Text = "有线在线"; _statusDot.Background = new SolidColorBrush(Color.FromRgb(52, 199, 89)); }
            else if (wifiConn) { _statusBadge.Text = "无线在线"; _statusDot.Background = new SolidColorBrush(Color.FromRgb(0, 122, 255)); }
            else { _statusBadge.Text = "未连接"; _statusDot.Background = new SolidColorBrush(Color.FromRgb(148, 163, 184)); }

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
        }
    }
}
