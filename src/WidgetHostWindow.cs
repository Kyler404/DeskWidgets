using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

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

        private void OnLeftDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                _view.OnHostDoubleClick();
                return;
            }
            var appCfg = _getAppCfg();
            if (_cfg.Locked || (appCfg != null && appCfg.LockAll)) return;

            try { DragMove(); } catch { }

            double left = Left;
            double top = Top;
            if (appCfg != null && appCfg.SnapToGrid)
            {
                const double grid = 8.0;
                left = Math.Round(left / grid) * grid;
                top = Math.Round(top / grid) * grid;
                Left = left;
                Top = top;
            }
            _cfg.Left = Math.Round(left);
            _cfg.Top = Math.Round(top);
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
