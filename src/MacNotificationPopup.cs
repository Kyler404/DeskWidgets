using System;
using System.Collections.Generic;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class MacNotificationRequest
    {
        public string AppTitle;
        public string Title;
        public string Subtitle;
        public string AccentHex;
        public bool PlaySound;
        public int AutoCloseSeconds; // 0 = 不自动关闭（持续提示）
        public Action OnComplete;
        public Action OnSnooze;
        public Action OnClick;

        public MacNotificationRequest()
        {
            AppTitle = "提醒事项";
            AccentHex = "#FF007AFF";
            PlaySound = true;
            AutoCloseSeconds = 12;
        }
    }

    /// <summary>
    /// 仿 macOS 右上角毛玻璃滑入通知弹窗管理器：
    /// - 永不抢占输入焦点（ShowActivated=false + WS_EX_NOACTIVATE + WS_EX_TOOLWINDOW）
    /// - 自动跟随 Windows 当前深浅色主题
    /// - 支持多条通知垂直堆叠、悬停暂停自动消失、快捷操作（完成 / 稍后 10 分钟 / 关闭）
    /// </summary>
    public static class MacNotificationManager
    {
        private static readonly List<MacNotificationWindow> Active = new List<MacNotificationWindow>();

        public static void Show(MacNotificationRequest req)
        {
            if (req == null) return;
            var app = Application.Current;
            if (app == null) return;

            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                var win = new MacNotificationWindow(req, OnWindowClosed);
                Active.Insert(0, win);
                if (req.PlaySound)
                {
                    try { SystemSounds.Asterisk.Play(); } catch { }
                }
                win.Show();
                RepositionAll();
            }));
        }

        private static void OnWindowClosed(MacNotificationWindow win)
        {
            Active.Remove(win);
            RepositionAll();
        }

        private static void RepositionAll()
        {
            var wa = SystemParameters.WorkArea;
            double top = wa.Top + 14;
            const double gap = 8.0;

            foreach (var w in Active.ToArray())
            {
                w.UpdateLayout();
                double h = w.ActualHeight > 20 ? w.ActualHeight : 96;
                double targetLeft = wa.Right - (w.ActualWidth > 20 ? w.ActualWidth : 368) - 10;
                w.MoveToSlot(targetLeft, top);
                top += h + gap;
            }
        }

        public static MacNotificationWindow CreatePreviewWindow(MacNotificationRequest req)
        {
            return new MacNotificationWindow(req, w => { }, true);
        }
    }

    public class MacNotificationWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly MacNotificationRequest _req;
        private readonly Action<MacNotificationWindow> _onClosed;
        private readonly TranslateTransform _slideTransform;
        private readonly DispatcherTimer _autoCloseTimer;
        private bool _closing;
        private bool _hasShown;

        public MacNotificationWindow(MacNotificationRequest req, Action<MacNotificationWindow> onClosed, bool snapshotMode = false)
        {
            _req = req;
            _onClosed = onClosed;

            bool isLight = AutoThemeService.ReadSystemIsLight();

            Title = "DeskWidgets Notification";
            Width = 372;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");

            Color bgColor = isLight ? Color.FromArgb(245, 252, 252, 254) : Color.FromArgb(242, 34, 34, 38);
            Color borderColor = isLight ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(42, 255, 255, 255);
            Color titleColor = isLight ? Color.FromRgb(18, 22, 30) : Color.FromRgb(245, 246, 250);
            Color subColor = isLight ? Color.FromRgb(90, 100, 118) : Color.FromRgb(176, 182, 196);
            Color mutedColor = isLight ? Color.FromRgb(135, 145, 162) : Color.FromRgb(132, 138, 152);
            Color pillBg = isLight ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(32, 255, 255, 255);
            Color accentColor = ParseColor(req.AccentHex, Color.FromRgb(0, 122, 255));

            _slideTransform = new TranslateTransform(snapshotMode ? 0 : 390, 0);

            var outer = new Grid { Margin = new Thickness(12, 8, 12, 14), RenderTransform = _slideTransform };

            var card = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(bgColor),
                BorderBrush = new SolidColorBrush(borderColor),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 12),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 20,
                    ShadowDepth = 5,
                    Direction = 270,
                    Opacity = isLight ? 0.22 : 0.42
                }
            };

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 主内容区（左侧图标 + 右侧文字 + 关闭按钮）
            var mainRow = new Grid();
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mainRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 仿 Apple 提醒事项图标（圆角小方块 + 彩色圆点与横线）
            var iconBox = new Border
            {
                Width = 38,
                Height = 38,
                CornerRadius = new CornerRadius(10),
                Background = isLight ? Brushes.White : new SolidColorBrush(Color.FromRgb(48, 48, 54)),
                BorderBrush = new SolidColorBrush(borderColor),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 12, 0),
                Child = BuildRemindersIcon(isLight)
            };
            mainRow.Children.Add(iconBox);

            var textStack = new StackPanel();
            var topLine = new Grid();
            topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            topLine.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(req.AppTitle) ? "提醒事项" : req.AppTitle,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(accentColor)
            });

            var timeLbl = new TextBlock
            {
                Text = "现在",
                FontSize = 11,
                Foreground = new SolidColorBrush(mutedColor),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(timeLbl, 1);
            topLine.Children.Add(timeLbl);

            var closeBtn = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(pillBg),
                Cursor = Cursors.Hand,
                ToolTip = "关闭",
                Child = new TextBlock
                {
                    Text = "×",
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(subColor),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, -1, 0, 0)
                }
            };
            closeBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; Dismiss(); };
            Grid.SetColumn(closeBtn, 2);
            topLine.Children.Add(closeBtn);

            textStack.Children.Add(topLine);

            textStack.Children.Add(new TextBlock
            {
                Text = req.Title ?? "待办提醒",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(titleColor),
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 42,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 0, 0)
            });

            if (!string.IsNullOrWhiteSpace(req.Subtitle))
            {
                textStack.Children.Add(new TextBlock
                {
                    Text = req.Subtitle,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(subColor),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });
            }

            Grid.SetColumn(textStack, 1);
            mainRow.Children.Add(textStack);
            rootGrid.Children.Add(mainRow);

            // 底部仿 macOS 快捷操作按钮行（完成 / 稍后 10 分钟）
            if (req.OnComplete != null || req.OnSnooze != null)
            {
                var actions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 10, 0, 0)
                };

                if (req.OnSnooze != null)
                {
                    var snoozeBtn = MakeActionPill("稍后 10 分钟", pillBg, titleColor);
                    snoozeBtn.Margin = new Thickness(0, 0, 8, 0);
                    snoozeBtn.MouseLeftButtonDown += (s, e) =>
                    {
                        e.Handled = true;
                        try { req.OnSnooze(); } catch { }
                        Dismiss();
                    };
                    actions.Children.Add(snoozeBtn);
                }

                if (req.OnComplete != null)
                {
                    var doneBtn = MakeActionPill("标记完成", accentColor, Colors.White);
                    doneBtn.MouseLeftButtonDown += (s, e) =>
                    {
                        e.Handled = true;
                        try { req.OnComplete(); } catch { }
                        Dismiss();
                    };
                    actions.Children.Add(doneBtn);
                }

                Grid.SetRow(actions, 1);
                rootGrid.Children.Add(actions);
            }

            card.Child = rootGrid;
            outer.Children.Add(card);
            Content = outer;

            card.MouseLeftButtonDown += (s, e) =>
            {
                if (req.OnClick != null) { try { req.OnClick(); } catch { } }
                Dismiss();
            };

            if (!snapshotMode && req.AutoCloseSeconds > 0)
            {
                _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(req.AutoCloseSeconds) };
                _autoCloseTimer.Tick += (s, e) => { _autoCloseTimer.Stop(); Dismiss(); };
                MouseEnter += (s, e) => { if (_autoCloseTimer != null) _autoCloseTimer.Stop(); };
                MouseLeave += (s, e) => { if (_autoCloseTimer != null && !_closing) _autoCloseTimer.Start(); };
            }

            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    long ex = IntPtr.Size == 8 ? GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64() : GetWindowLong32(hwnd, GWL_EXSTYLE);
                    ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                    if (IntPtr.Size == 8) SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(ex));
                    else SetWindowLong32(hwnd, GWL_EXSTYLE, (int)ex);
                }
            };

            Loaded += (s, e) =>
            {
                if (snapshotMode) return;
                _hasShown = true;
                Opacity = 0;
                var slideIn = new DoubleAnimation(390, 0, new Duration(TimeSpan.FromMilliseconds(320)))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                var fadeIn = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(220)));
                _slideTransform.BeginAnimation(TranslateTransform.XProperty, slideIn);
                BeginAnimation(OpacityProperty, fadeIn);
                if (_autoCloseTimer != null) _autoCloseTimer.Start();
            };
        }

        public void MoveToSlot(double left, double top)
        {
            Left = left;
            if (!_hasShown || Math.Abs(Top - top) < 1)
            {
                Top = top;
                return;
            }
            double fromTop = Top;
            Top = top;
            var anim = new DoubleAnimation(fromTop, top, new Duration(TimeSpan.FromMilliseconds(220)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            BeginAnimation(TopProperty, anim);
        }

        public void Dismiss()
        {
            if (_closing) return;
            _closing = true;
            if (_autoCloseTimer != null) _autoCloseTimer.Stop();

            var slideOut = new DoubleAnimation(0, 390, new Duration(TimeSpan.FromMilliseconds(230)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            var fadeOut = new DoubleAnimation(Opacity, 0, new Duration(TimeSpan.FromMilliseconds(200)));
            slideOut.Completed += (s, e) =>
            {
                try { Close(); } catch { }
                if (_onClosed != null) _onClosed(this);
            };
            _slideTransform.BeginAnimation(TranslateTransform.XProperty, slideOut);
            BeginAnimation(OpacityProperty, fadeOut);
        }

        private static UIElement BuildRemindersIcon(bool isLight)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            Color lineC = isLight ? Color.FromRgb(185, 192, 204) : Color.FromRgb(125, 130, 142);
            var dots = new[] { Color.FromRgb(0, 122, 255), Color.FromRgb(255, 59, 48), Color.FromRgb(255, 149, 0) };
            for (int i = 0; i < 3; i++)
            {
                double y = 4.5 + i * 6.2;
                var dot = new Ellipse { Width = 4.5, Height = 4.5, Fill = new SolidColorBrush(dots[i]) };
                Canvas.SetLeft(dot, 2.5); Canvas.SetTop(dot, y);
                c.Children.Add(dot);

                var line = new Rectangle { Width = 12.5, Height = 2.2, RadiusX = 1.1, RadiusY = 1.1, Fill = new SolidColorBrush(lineC) };
                Canvas.SetLeft(line, 9.2); Canvas.SetTop(line, y + 1.1);
                c.Children.Add(line);
            }
            return c;
        }

        private static Border MakeActionPill(string text, Color bg, Color fg)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(bg),
                Padding = new Thickness(11, 4.5, 11, 4.5),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 11.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(fg)
                }
            };
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }
    }
}
