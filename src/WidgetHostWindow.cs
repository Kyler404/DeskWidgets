using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms = System.Windows.Forms;

namespace DeskWidgets
{
    public class WidgetHostWindow : Window
    {
        private readonly IWidgetPlugin _plugin;
        private readonly WidgetInstanceConfig _cfg;
        private readonly Func<AppConfig> _getAppCfg;
        private readonly Action _saveAppCfg;
        private readonly Action _openManager;
        private readonly Action<WidgetInstanceConfig> _removeSelf;
        private readonly Action _notifyChanged;
        private readonly IWidgetView _view;
        private readonly Grid _container;
        private readonly ContextMenu _menu;
        private readonly MenuItem _statusItem;
        private readonly MenuItem _topItem;
        private readonly MenuItem _lockItem;
        private readonly MenuItem _sizeRoot;

        private bool _isDragging;
        private bool _dragMoved;
        private Point _dragStartCursor;
        private Point _dragStartWin;

        public WidgetInstanceConfig Config { get { return _cfg; } }
        public IWidgetPlugin Plugin { get { return _plugin; } }
        public IWidgetView WidgetView { get { return _view; } }

        public WidgetHostWindow(
            IWidgetPlugin plugin,
            WidgetInstanceConfig cfg,
            Func<AppConfig> getAppCfg,
            Action saveAppCfg,
            Action openManager,
            Action<WidgetInstanceConfig> removeSelf,
            Action notifyChanged)
        {
            _plugin = plugin;
            _cfg = cfg;
            _getAppCfg = getAppCfg;
            _saveAppCfg = saveAppCfg;
            _openManager = openManager;
            _removeSelf = removeSelf;
            _notifyChanged = notifyChanged;

            Title = "DeskWidget - " + plugin.DisplayName;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
            Opacity = Math.Max(0.25, Math.Min(1.0, cfg.Opacity <= 0 ? 1.0 : cfg.Opacity));

            _container = new Grid();
            Content = _container;

            _view = _plugin.CreateView(_cfg, () =>
            {
                _saveAppCfg();
                _notifyChanged();
            }, _openManager, OpenSettings);

            _container.Children.Add(_view.RootElement);

            // 统一右键菜单
            _menu = new ContextMenu();
            _statusItem = new MenuItem { IsEnabled = false };
            _menu.Items.Add(_statusItem);
            _menu.Items.Add(new Separator());

            _view.AddCustomMenuItems(_menu, this);

            var cfgItem = new MenuItem { Header = "组件设置…" };
            cfgItem.Click += (s, e) => OpenSettings();
            _menu.Items.Add(cfgItem);

            _sizeRoot = new MenuItem { Header = "尺寸" };
            foreach (var sz in _plugin.Sizes)
            {
                var opt = sz;
                var mi = new MenuItem { Header = opt.Label, IsCheckable = true, Tag = opt.Key };
                mi.Click += (s, e) =>
                {
                    _cfg.Size = opt.Key;
                    _view.ApplyConfig(_cfg);
                    _saveAppCfg();
                    _notifyChanged();
                };
                _sizeRoot.Items.Add(mi);
            }
            if (_plugin.Sizes.Count > 1) _menu.Items.Add(_sizeRoot);

            _topItem = new MenuItem { Header = "置顶显示", IsCheckable = true };
            _topItem.Click += (s, e) =>
            {
                _cfg.Topmost = _topItem.IsChecked;
                DesktopPinManager.SetTopmost(this, _cfg.Topmost);
                _saveAppCfg();
                _notifyChanged();
            };
            _menu.Items.Add(_topItem);

            _lockItem = new MenuItem { Header = "锁定位置", IsCheckable = true };
            _lockItem.Click += (s, e) =>
            {
                _cfg.Locked = _lockItem.IsChecked;
                _saveAppCfg();
                _notifyChanged();
            };
            _menu.Items.Add(_lockItem);

            _menu.Items.Add(new Separator());

            var mgrItem = new MenuItem { Header = "打开小组件中心…" };
            mgrItem.Click += (s, e) => _openManager();
            _menu.Items.Add(mgrItem);

            var hideItem = new MenuItem { Header = "隐藏此小组件" };
            hideItem.Click += (s, e) =>
            {
                _cfg.Enabled = false;
                _saveAppCfg();
                Close();
                _notifyChanged();
            };
            _menu.Items.Add(hideItem);

            var delItem = new MenuItem { Header = "移除此小组件" };
            delItem.Click += (s, e) => _removeSelf(_cfg);
            _menu.Items.Add(delItem);

            _menu.Opened += (s, e) =>
            {
                _statusItem.Header = string.IsNullOrEmpty(_view.StatusSummary) ? _plugin.DisplayName : _view.StatusSummary;
                _topItem.IsChecked = _cfg.Topmost;
                _lockItem.IsChecked = _cfg.Locked;
                foreach (var obj in _sizeRoot.Items)
                {
                    var mi = obj as MenuItem;
                    if (mi != null) mi.IsChecked = string.Equals(mi.Tag as string, _cfg.Size, StringComparison.OrdinalIgnoreCase);
                }
            };
            ContextMenu = _menu;

            MouseLeftButtonDown += OnLeftDown;
            MouseMove += OnMouseMoveDrag;
            MouseLeftButtonUp += OnLeftUp;
            LostMouseCapture += OnLostCapture;
            MouseWheel += OnWheel;

            SourceInitialized += (s, e) =>
            {
                DesktopPinManager.Register(this, _cfg.Topmost);
            };

            Loaded += (s, e) =>
            {
                EnsureInitialPosition();
                _view.ApplyConfig(_cfg);
            };

            Closed += (s, e) =>
            {
                DesktopPinManager.Unregister(this);
                _view.Dispose();
            };
        }

        public void OpenContextMenuAt(UIElement target)
        {
            _menu.PlacementTarget = target;
            _menu.IsOpen = true;
        }

        public void OpenSettings()
        {
            bool changed = _plugin.ShowSettingsDialog(_cfg, this);
            if (changed)
            {
                _view.ApplyConfig(_cfg);
                _view.RefreshNow();
                _saveAppCfg();
                _notifyChanged();
            }
        }

        public void ApplyHostConfig()
        {
            Opacity = Math.Max(0.25, Math.Min(1.0, _cfg.Opacity <= 0 ? 1.0 : _cfg.Opacity));
            DesktopPinManager.SetTopmost(this, _cfg.Topmost);
            _view.ApplyConfig(_cfg);
        }

        private void EnsureInitialPosition()
        {
            UpdateLayout();
            double w = ActualWidth > 20 ? ActualWidth : 360;
            double h = ActualHeight > 20 ? ActualHeight : 360;
            var wa = SystemParameters.WorkArea;

            if (_cfg.Left.HasValue && _cfg.Top.HasValue &&
                DesktopPinManager.IsPointOnAnyScreen(_cfg.Left.Value, _cfg.Top.Value, w, h))
            {
                Left = _cfg.Left.Value;
                Top = _cfg.Top.Value;
            }
            else
            {
                // 默认智能排布在右侧不重叠
                if (_cfg.Type == "weather")
                {
                    Left = wa.Right - w - 16;
                    Top = wa.Top + 16;
                }
                else
                {
                    Left = wa.Right - w - 16;
                    Top = Math.Min(wa.Bottom - h - 16, wa.Top + 420);
                }
                _cfg.Left = Math.Round(Left);
                _cfg.Top = Math.Round(Top);
                _saveAppCfg();
            }
        }

        private Point GetCursorDips()
        {
            var pt = Forms.Cursor.Position;
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                return src.CompositionTarget.TransformFromDevice.Transform(new Point(pt.X, pt.Y));
            }
            return new Point(pt.X, pt.Y);
        }

        private Rect GetWorkAreaDipsForPoint(System.Drawing.Point screenPx)
        {
            var scr = Forms.Screen.FromPoint(screenPx);
            var wa = scr.WorkingArea;
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                var m = src.CompositionTarget.TransformFromDevice;
                var tl = m.Transform(new Point(wa.Left, wa.Top));
                var br = m.Transform(new Point(wa.Right, wa.Bottom));
                return new Rect(tl, br);
            }
            return new Rect(wa.Left, wa.Top, wa.Width, wa.Height);
        }

        private void GetClampBounds(System.Drawing.Point cursorPx, out double minL, out double maxL, out double minT, out double maxT,
            out bool clampLeft, out bool clampRight, out bool clampTop, out bool clampBottom)
        {
            var curScreen = Forms.Screen.FromPoint(cursorPx);
            var wa = GetWorkAreaDipsForPoint(cursorPx);

            // 卡片外圈有 12px 阴影留白，允许贴近屏幕四边约 6px 视觉边距，手感统一
            const double shadowPad = 6.0;
            double w = ActualWidth > 20 ? ActualWidth : 360;
            double h = ActualHeight > 20 ? ActualHeight : 360;

            minL = wa.Left - shadowPad;
            maxL = Math.Max(minL, wa.Right - w + shadowPad);
            minT = wa.Top - shadowPad;
            maxT = Math.Max(minT, wa.Bottom - h + shadowPad);

            // 多显示器时仅对没有相邻屏幕的外边缘启用阻尼回弹，允许自由跨屏拖动
            clampLeft = true; clampRight = true; clampTop = true; clampBottom = true;
            var cb = curScreen.Bounds;
            foreach (var s in Forms.Screen.AllScreens)
            {
                if (s.DeviceName == curScreen.DeviceName) continue;
                var ob = s.Bounds;
                bool vOverlap = ob.Bottom > cb.Top && ob.Top < cb.Bottom;
                bool hOverlap = ob.Right > cb.Left && ob.Left < cb.Right;
                if (vOverlap && Math.Abs(ob.Right - cb.Left) <= 2) clampLeft = false;
                if (vOverlap && Math.Abs(ob.Left - cb.Right) <= 2) clampRight = false;
                if (hOverlap && Math.Abs(ob.Bottom - cb.Top) <= 2) clampTop = false;
                if (hOverlap && Math.Abs(ob.Top - cb.Bottom) <= 2) clampBottom = false;
            }
        }

        private static double ApplyRubberBand(double val, double min, double max, bool clampMin, bool clampMax)
        {
            const double factor = 0.28;
            const double maxOvershoot = 48.0;
            if (clampMin && val < min)
            {
                double over = Math.Min(maxOvershoot, (min - val) * factor);
                return min - over;
            }
            if (clampMax && val > max)
            {
                double over = Math.Min(maxOvershoot, (val - max) * factor);
                return max + over;
            }
            return val;
        }

        private void AnimateTo(double targetLeft, double targetTop)
        {
            double fromLeft = Left;
            double fromTop = Top;
            bool moveX = Math.Abs(targetLeft - fromLeft) > 0.5;
            bool moveY = Math.Abs(targetTop - fromTop) > 0.5;
            if (!moveX && !moveY) return;

            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.26 };
            var dur = new Duration(TimeSpan.FromMilliseconds(240));

            if (moveX)
            {
                Left = targetLeft;
                var animX = new DoubleAnimation(fromLeft, targetLeft, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                BeginAnimation(LeftProperty, animX);
            }
            if (moveY)
            {
                Top = targetTop;
                var animY = new DoubleAnimation(fromTop, targetTop, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
                BeginAnimation(TopProperty, animY);
            }
        }

        private void OnLeftDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                _view.OnHostDoubleClick();
                return;
            }
            var appCfg = _getAppCfg();
            if (_cfg.Locked || (appCfg != null && appCfg.LockAll)) return;

            // 中止任何未结束的回弹动画，立刻接管拖动
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);

            _isDragging = true;
            _dragMoved = false;
            _dragStartCursor = GetCursorDips();
            _dragStartWin = new Point(Left, Top);
            CaptureMouse();
            e.Handled = true;
        }

        private void OnMouseMoveDrag(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                FinishDrag();
                return;
            }

            var cur = GetCursorDips();
            double dx = cur.X - _dragStartCursor.X;
            double dy = cur.Y - _dragStartCursor.Y;
            if (!_dragMoved && Math.Abs(dx) < 2.5 && Math.Abs(dy) < 2.5) return;
            _dragMoved = true;

            double rawL = _dragStartWin.X + dx;
            double rawT = _dragStartWin.Y + dy;

            double minL, maxL, minT, maxT;
            bool cL, cR, cT, cB;
            GetClampBounds(Forms.Cursor.Position, out minL, out maxL, out minT, out maxT, out cL, out cR, out cT, out cB);

            // 上、下、左、右四边统一的橡皮筋阻尼手感
            Left = ApplyRubberBand(rawL, minL, maxL, cL, cR);
            Top = ApplyRubberBand(rawT, minT, maxT, cT, cB);
        }

        private void OnLeftUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            FinishDrag();
            e.Handled = true;
        }

        private void OnLostCapture(object sender, MouseEventArgs e)
        {
            if (_isDragging) FinishDrag();
        }

        private void FinishDrag()
        {
            _isDragging = false;
            if (IsMouseCaptured) ReleaseMouseCapture();
            if (!_dragMoved) return;

            double minL, maxL, minT, maxT;
            bool cL, cR, cT, cB;
            GetClampBounds(Forms.Cursor.Position, out minL, out maxL, out minT, out maxT, out cL, out cR, out cT, out cB);

            double targetL = Left;
            double targetT = Top;
            if (cL && targetL < minL) targetL = minL;
            if (cR && targetL > maxL) targetL = maxL;
            if (cT && targetT < minT) targetT = minT;
            if (cB && targetT > maxT) targetT = maxT;

            var appCfg = _getAppCfg();
            if (appCfg != null && appCfg.SnapToGrid)
            {
                const double grid = 8.0;
                targetL = Math.Round(targetL / grid) * grid;
                targetT = Math.Round(targetT / grid) * grid;
                if (cL && targetL < minL) targetL = Math.Ceiling(minL / grid) * grid;
                if (cR && targetL > maxL) targetL = Math.Floor(maxL / grid) * grid;
                if (cT && targetT < minT) targetT = Math.Ceiling(minT / grid) * grid;
                if (cB && targetT > maxT) targetT = Math.Floor(maxT / grid) * grid;
            }

            AnimateTo(targetL, targetT);

            _cfg.Left = Math.Round(targetL);
            _cfg.Top = Math.Round(targetT);
            _saveAppCfg();
            _notifyChanged();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            _view.OnHostMouseWheel(e.Delta, shift);
        }
    }
}
