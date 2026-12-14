using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DeskWidgets
{
    public class ManagerWindow : Window
    {
        private readonly WidgetHubApp _app;
        private readonly System.Windows.Controls.Primitives.UniformGrid _galleryPanel;
        private readonly StackPanel _activeList;
        private readonly TextBlock _activeCountText;
        private readonly CheckBox _autoStartChk;
        private readonly CheckBox _lockAllChk;
        private readonly CheckBox _snapGridChk;
        private readonly CheckBox _themeAutoChk;
        private readonly CheckBox _themeAppsChk;
        private readonly CheckBox _themeSysChk;
        private readonly TextBlock _themeStatusText;
        private readonly Border _themeBadge;
        private readonly TextBlock _themeBadgeText;

        public ManagerWindow(WidgetHubApp app)
        {
            _app = app;

            Title = "桌面小组件中心";
            Width = 880;
            Height = 680;
            MinWidth = 760;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brush("#FFF4F6FA");
            FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI");
            UseLayoutRounding = true;

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---------- 顶部标题栏 ----------
            var header = new Border
            {
                Background = Brushes.White,
                BorderBrush = Brush("#FFE6EAF2"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(24, 16, 24, 16)
            };
            var hdrGrid = new Grid();
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = "桌面小组件中心",
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = Brush("#FF1A202C")
            });
            titleStack.Children.Add(new TextBlock
            {
                Text = "贴合桌面层（按 Win+D 不消失）· 左键单击右下角托盘图标呼出「macOS 控制中心」",
                FontSize = 12,
                Foreground = Brush("#FF64748B"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 3, 12, 0)
            });
            hdrGrid.Children.Add(titleStack);

            var topActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var apiBtn = MakePillButton("API 设置", "#FFEDE9FE", "#FF5B21B6");
            apiBtn.Margin = new Thickness(0, 0, 8, 0);
            apiBtn.Click += (s, e) => _app.OpenGlobalApiSettings(this);
            topActions.Children.Add(apiBtn);

            var refreshAllBtn = MakePillButton("刷新全部", "#FFF1F5F9", "#FF334155");
            refreshAllBtn.Margin = new Thickness(0, 0, 8, 0);
            refreshAllBtn.Click += (s, e) => _app.RefreshAllWidgets();
            topActions.Children.Add(refreshAllBtn);

            var showAllBtn = MakePillButton("全部显示", "#FF2563EB", "#FFFFFFFF");
            showAllBtn.Click += (s, e) => _app.ShowAllWidgets();
            topActions.Children.Add(showAllBtn);
            Grid.SetColumn(topActions, 1);
            hdrGrid.Children.Add(topActions);

            header.Child = hdrGrid;
            root.Children.Add(header);

            // ---------- 主内容滚动区 ----------
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(24, 18, 24, 18)
            };
            var mainStack = new StackPanel();

            // 1. 组件库
            var sec1Hdr = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            sec1Hdr.Children.Add(new TextBlock { Text = "小组件库", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brush("#FF1E293B") });
            sec1Hdr.Children.Add(new TextBlock { Text = "  点击添加到桌面（支持添加多个同类型组件，如不同城市天气）", FontSize = 12, Foreground = Brush("#FF64748B"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(4, 0, 0, 1) });
            mainStack.Children.Add(sec1Hdr);

            _galleryPanel = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -12, 16) };
            BuildGallery();
            mainStack.Children.Add(_galleryPanel);

            // 1.5 日出日落自动深浅色（仿 iOS 外观自动切换）
            var themeCard = new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = Brushes.White,
                BorderBrush = Brush("#FFE6EAF2"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 0, 0, 18),
                Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Direction = 270, Opacity = 0.05 }
            };
            var themeGrid = new Grid();
            themeGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            themeGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tTop = new Grid();
            tTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _themeBadge = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(10),
                Background = Brush("#FFFEF3C7"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            _themeBadgeText = new TextBlock
            {
                Text = "☀",
                FontSize = 18,
                Foreground = Brush("#FFD97706"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _themeBadge.Child = _themeBadgeText;
            tTop.Children.Add(_themeBadge);

            var tInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            tInfo.Children.Add(new TextBlock
            {
                Text = "自动深浅色主题（仿 iOS 日出日落）",
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Brush("#FF0F172A")
            });
            _themeStatusText = new TextBlock
            {
                Text = "正在计算今日日出日落时间…",
                FontSize = 11.5,
                Foreground = Brush("#FF64748B"),
                Margin = new Thickness(0, 2, 0, 0)
            };
            tInfo.Children.Add(_themeStatusText);
            Grid.SetColumn(tInfo, 1);
            tTop.Children.Add(tInfo);

            var tBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var lightBtn = MakePillButton("浅色", "#FFFEF3C7", "#FF92400E");
            lightBtn.Margin = new Thickness(0, 0, 6, 0);
            lightBtn.Click += (s, e) => _app.SetManualTheme(true);
            tBtns.Children.Add(lightBtn);

            var darkBtn = MakePillButton("深色", "#FF1E293B", "#FFF8FAFC");
            darkBtn.Click += (s, e) => _app.SetManualTheme(false);
            tBtns.Children.Add(darkBtn);
            Grid.SetColumn(tBtns, 2);
            tTop.Children.Add(tBtns);
            themeGrid.Children.Add(tTop);

            var tBot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(48, 10, 0, 0) };
            _themeAutoChk = new CheckBox { Content = "开启日出日落自动切换", Margin = new Thickness(0, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12, FontWeight = FontWeights.SemiBold };
            _themeAutoChk.Click += (s, e) => _app.SetAutoThemeEnabled(_themeAutoChk.IsChecked == true);
            tBot.Children.Add(_themeAutoChk);

            _themeAppsChk = new CheckBox { Content = "切换应用主题", Margin = new Thickness(0, 0, 16, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = Brush("#FF475569") };
            _themeAppsChk.Click += (s, e) => _app.SetAutoThemeScope(_themeAppsChk.IsChecked == true, _themeSysChk.IsChecked == true);
            tBot.Children.Add(_themeAppsChk);

            _themeSysChk = new CheckBox { Content = "切换系统与任务栏", VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12, Foreground = Brush("#FF475569") };
            _themeSysChk.Click += (s, e) => _app.SetAutoThemeScope(_themeAppsChk.IsChecked == true, _themeSysChk.IsChecked == true);
            tBot.Children.Add(_themeSysChk);
            Grid.SetRow(tBot, 1);
            themeGrid.Children.Add(tBot);

            themeCard.Child = themeGrid;
            mainStack.Children.Add(themeCard);

            // 2. 已添加的小组件列表
            var sec2Hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            sec2Hdr.Children.Add(new TextBlock { Text = "已添加的小组件", FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Brush("#FF1E293B") });
            _activeCountText = new TextBlock { FontSize = 12, Foreground = Brush("#FF64748B"), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(8, 0, 0, 1) };
            sec2Hdr.Children.Add(_activeCountText);
            mainStack.Children.Add(sec2Hdr);

            _activeList = new StackPanel();
            mainStack.Children.Add(_activeList);

            scroll.Content = mainStack;
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            // ---------- 底部全局设置栏 ----------
            var footer = new Border
            {
                Background = Brushes.White,
                BorderBrush = Brush("#FFE6EAF2"),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(24, 12, 24, 12)
            };
            var fGrid = new Grid();
            fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var opts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _autoStartChk = new CheckBox { Content = "开机自启", Margin = new Thickness(0, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            _autoStartChk.Click += (s, e) => _app.SetAutoStart(_autoStartChk.IsChecked == true);
            opts.Children.Add(_autoStartChk);

            _lockAllChk = new CheckBox { Content = "锁定全部位置", Margin = new Thickness(0, 0, 18, 0), VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            _lockAllChk.Click += (s, e) => _app.SetLockAll(_lockAllChk.IsChecked == true);
            opts.Children.Add(_lockAllChk);

            _snapGridChk = new CheckBox { Content = "拖动对齐网格", VerticalContentAlignment = VerticalAlignment.Center, FontSize = 12.5 };
            _snapGridChk.Click += (s, e) => _app.SetSnapToGrid(_snapGridChk.IsChecked == true);
            opts.Children.Add(_snapGridChk);
            fGrid.Children.Add(opts);

            var adminBtn = MakePillButton(
                SystemControlHelper.IsElevated() ? "✓ 管理员模式" : "管理员重启(免UAC)",
                SystemControlHelper.IsElevated() ? "#FFDCFCE7" : "#FFFEF3C7",
                SystemControlHelper.IsElevated() ? "#FF166534" : "#FF92400E");
            adminBtn.Margin = new Thickness(0, 0, 8, 0);
            adminBtn.IsEnabled = !SystemControlHelper.IsElevated();
            adminBtn.Click += (s, e) => _app.RestartAsAdmin();
            Grid.SetColumn(adminBtn, 1);

            var rightFooter = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rightFooter.Children.Add(adminBtn);

            var exitBtn = MakePillButton("退出全部小组件", "#FFFEE2E2", "#FFB91C1C");
            exitBtn.Click += (s, e) => _app.ExitApplication();
            rightFooter.Children.Add(exitBtn);
            Grid.SetColumn(rightFooter, 1);
            fGrid.Children.Add(rightFooter);

            footer.Child = fGrid;
            Grid.SetRow(footer, 2);
            root.Children.Add(footer);

            Content = root;

            Closing += (s, e) =>
            {
                if (!_app.IsExiting)
                {
                    e.Cancel = true;
                    Hide();
                }
            };

            RefreshState();
        }

        private void BuildGallery()
        {
            _galleryPanel.Children.Clear();
            foreach (var plugin in WidgetRegistry.All)
            {
                var p = plugin;
                var card = new Border
                {
                    Margin = new Thickness(0, 0, 12, 12),
                    CornerRadius = new CornerRadius(16),
                    Background = Brushes.White,
                    BorderBrush = Brush("#FFE6EAF2"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14),
                    Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Direction = 270, Opacity = 0.06 }
                };

                var sp = new StackPanel();
                var preview = p.CreateGalleryPreview();
                preview.Margin = new Thickness(0, 0, 0, 10);
                sp.Children.Add(preview);

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var meta = new StackPanel();
                meta.Children.Add(new TextBlock { Text = p.DisplayName, FontSize = 14.5, FontWeight = FontWeights.Bold, Foreground = Brush("#FF0F172A") });
                meta.Children.Add(new TextBlock { Text = p.Description, FontSize = 11.5, Foreground = Brush("#FF64748B"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 10, 0) });
                row.Children.Add(meta);

                var addBtn = MakePillButton("+ 添加", "#FF2563EB", "#FFFFFFFF");
                addBtn.VerticalAlignment = VerticalAlignment.Center;
                addBtn.Click += (s, e) => _app.AddWidget(p.TypeId);
                Grid.SetColumn(addBtn, 1);
                row.Children.Add(addBtn);

                sp.Children.Add(row);
                card.Child = sp;
                _galleryPanel.Children.Add(card);
            }
        }

        public void RefreshState()
        {
            var cfg = _app.Config;
            _autoStartChk.IsChecked = _app.IsAutoStartEnabled();
            _lockAllChk.IsChecked = cfg.LockAll;
            _snapGridChk.IsChecked = cfg.SnapToGrid;

            _themeAutoChk.IsChecked = cfg.AutoThemeEnabled == true;
            _themeAppsChk.IsChecked = cfg.AutoThemeApps != false;
            _themeSysChk.IsChecked = cfg.AutoThemeSystem != false;
            if (_app.AutoTheme != null)
            {
                var ts = _app.AutoTheme.GetStatus();
                _themeBadge.Background = ts.CurrentIsLight ? Brush("#FFFEF3C7") : Brush("#FF1E293B");
                _themeBadgeText.Text = ts.CurrentIsLight ? "☀" : "☾";
                _themeBadgeText.Foreground = ts.CurrentIsLight ? Brush("#FFD97706") : Brush("#FF93C5FD");
                string curName = ts.CurrentIsLight ? "浅色" : "深色";
                string extra = ts.IsManualOverride ? "（手动临时覆盖，下次日出/日落自动恢复）" : (ts.Enabled ? " · 下次：" + ts.NextSwitchText : " · 自动切换已关闭");
                _themeStatusText.Text = string.Format("当前系统：{0} · {1} 今日日出 {2} / 日落 {3}{4}",
                    curName, ts.City, ts.SunriseText, ts.SunsetText, extra);
            }

            _activeList.Children.Clear();
            int enabledCount = cfg.Widgets.Count(w => w.Enabled);
            _activeCountText.Text = string.Format("共 {0} 个（{1} 个显示中）", cfg.Widgets.Count, enabledCount);

            if (cfg.Widgets.Count == 0)
            {
                _activeList.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Background = Brushes.White,
                    BorderBrush = Brush("#FFE6EAF2"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(20),
                    Child = new TextBlock { Text = "还没有添加任何小组件，点击上方组件库的「+ 添加」即可放到桌面。", Foreground = Brush("#FF64748B"), HorizontalAlignment = HorizontalAlignment.Center }
                });
                return;
            }

            foreach (var item in cfg.Widgets.ToList())
            {
                var wCfg = item;
                var plugin = WidgetRegistry.Get(wCfg.Type);
                if (plugin == null) continue;

                var rowCard = new Border
                {
                    CornerRadius = new CornerRadius(12),
                    Background = Brushes.White,
                    BorderBrush = Brush("#FFE6EAF2"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 11, 14, 11),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var dot = new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(5),
                    Background = wCfg.Enabled ? Brush(plugin.AccentHex) : Brush("#FFCBD5E1"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                g.Children.Add(dot);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = plugin.GetInstanceTitle(wCfg),
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = wCfg.Enabled ? Brush("#FF0F172A") : Brush("#FF94A3B8")
                });
                string layerText = !wCfg.Enabled ? "已隐藏" : (wCfg.Topmost ? "置顶悬浮" : "贴合桌面层");
                string posText = (wCfg.Left.HasValue && wCfg.Top.HasValue) ? string.Format("位置 ({0:0}, {1:0})", wCfg.Left.Value, wCfg.Top.Value) : "默认位置";
                string lockText = wCfg.Locked ? " · 已锁定" : "";
                info.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} · {1}{2}", layerText, posText, lockText),
                    FontSize = 11.5,
                    Foreground = Brush("#FF64748B"),
                    Margin = new Thickness(0, 2, 0, 0)
                });
                Grid.SetColumn(info, 1);
                g.Children.Add(info);

                var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var toggleBtn = MakePillButton(wCfg.Enabled ? "隐藏" : "显示", wCfg.Enabled ? "#FFF1F5F9" : "#FFDCFCE7", wCfg.Enabled ? "#FF334155" : "#FF166534");
                toggleBtn.Margin = new Thickness(0, 0, 6, 0);
                toggleBtn.Click += (s, e) => _app.ToggleWidgetEnabled(wCfg);
                btns.Children.Add(toggleBtn);

                if (wCfg.Enabled)
                {
                    var locateBtn = MakePillButton("定位", "#FFEFF6FF", "#FF1D4ED8");
                    locateBtn.Margin = new Thickness(0, 0, 6, 0);
                    locateBtn.Click += (s, e) => _app.FlashWidget(wCfg.Id);
                    btns.Children.Add(locateBtn);
                }

                var topBtn = MakePillButton(wCfg.Topmost ? "取消置顶" : "置顶", wCfg.Topmost ? "#FFFEF3C7" : "#FFF1F5F9", wCfg.Topmost ? "#FF92400E" : "#FF475569");
                topBtn.Margin = new Thickness(0, 0, 6, 0);
                topBtn.Click += (s, e) => _app.ToggleWidgetTopmost(wCfg);
                btns.Children.Add(topBtn);

                var setBtn = MakePillButton("设置", "#FFF1F5F9", "#FF334155");
                setBtn.Margin = new Thickness(0, 0, 6, 0);
                setBtn.Click += (s, e) => _app.OpenWidgetSettings(wCfg, this);
                btns.Children.Add(setBtn);

                var delBtn = MakePillButton("删除", "#FFFEF2F2", "#FFB91C1C");
                delBtn.Click += (s, e) => _app.RemoveWidget(wCfg);
                btns.Children.Add(delBtn);

                Grid.SetColumn(btns, 2);
                g.Children.Add(btns);

                rowCard.Child = g;
                _activeList.Children.Add(rowCard);
            }
        }

        private static Button MakePillButton(string text, string bgHex, string fgHex)
        {
            var btn = new Button
            {
                Content = text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(fgHex),
                Background = Brush(bgHex),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(11, 5, 11, 5),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            var tpl = new ControlTemplate(typeof(Button));
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);
            tpl.VisualTree = border;
            btn.Template = tpl;
            return btn;
        }

        private static Brush Brush(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
    }
}
