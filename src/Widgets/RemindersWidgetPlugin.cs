using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class ReminderItem
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public string DueIso { get; set; }      // "yyyy-MM-dd HH:mm" 或空
        public string Repeat { get; set; }      // none | daily | weekdays | weekly | monthly
        public bool Completed { get; set; }
        public string NotifiedFor { get; set; } // 已弹窗提醒过的 DueIso，防重复弹窗

        public DateTime? GetDueTime()
        {
            if (string.IsNullOrWhiteSpace(DueIso)) return null;
            DateTime dt;
            if (DateTime.TryParseExact(DueIso.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return dt;
            if (DateTime.TryParse(DueIso, out dt)) return dt;
            return null;
        }

        public static List<ReminderItem> LoadList(WidgetInstanceConfig cfg)
        {
            var result = new List<ReminderItem>();
            if (cfg == null || cfg.Settings == null) return result;
            object raw;
            if (!cfg.Settings.TryGetValue("Items", out raw) || raw == null) return result;

            var list = raw as IEnumerable;
            if (list == null) return result;
            foreach (var elem in list)
            {
                var d = elem as IDictionary<string, object>;
                if (d == null) continue;
                var item = new ReminderItem
                {
                    Id = GetS(d, "Id", Guid.NewGuid().ToString("N").Substring(0, 8)),
                    Text = GetS(d, "Text", ""),
                    DueIso = GetS(d, "DueIso", ""),
                    Repeat = GetS(d, "Repeat", "none"),
                    Completed = GetB(d, "Completed", false),
                    NotifiedFor = GetS(d, "NotifiedFor", "")
                };
                if (!string.IsNullOrWhiteSpace(item.Text)) result.Add(item);
            }
            return result;
        }

        public static void SaveList(WidgetInstanceConfig cfg, List<ReminderItem> items)
        {
            var serialized = new List<Dictionary<string, object>>();
            foreach (var it in items)
            {
                serialized.Add(new Dictionary<string, object>
                {
                    { "Id", string.IsNullOrEmpty(it.Id) ? Guid.NewGuid().ToString("N").Substring(0, 8) : it.Id },
                    { "Text", it.Text ?? "" },
                    { "DueIso", it.DueIso ?? "" },
                    { "Repeat", string.IsNullOrEmpty(it.Repeat) ? "none" : it.Repeat },
                    { "Completed", it.Completed },
                    { "NotifiedFor", it.NotifiedFor ?? "" }
                });
            }
            cfg.Set("Items", serialized);
        }

        public static string RepeatLabel(string repeat)
        {
            switch ((repeat ?? "none").ToLowerInvariant())
            {
                case "daily": return "每天";
                case "weekdays": return "工作日";
                case "weekly": return "每周";
                case "monthly": return "每月";
                default: return "";
            }
        }

        public static DateTime? ComputeNextOccurrence(DateTime currentDue, string repeat)
        {
            switch ((repeat ?? "none").ToLowerInvariant())
            {
                case "daily": return currentDue.AddDays(1);
                case "weekdays":
                    DateTime d = currentDue.AddDays(1);
                    while (d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday) d = d.AddDays(1);
                    return d;
                case "weekly": return currentDue.AddDays(7);
                case "monthly": return currentDue.AddMonths(1);
                default: return null;
            }
        }

        public static string FormatDueDisplay(DateTime due, DateTime now)
        {
            if (due.Date == now.Date) return "今天 " + due.ToString("HH:mm");
            if (due.Date == now.Date.AddDays(1)) return "明天 " + due.ToString("HH:mm");
            if (due.Date == now.Date.AddDays(-1)) return "昨天 " + due.ToString("HH:mm");
            if (due.Year == now.Year) return due.ToString("M月d日 HH:mm");
            return due.ToString("yyyy/M/d HH:mm");
        }

        private static string GetS(IDictionary<string, object> d, string k, string fb)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : fb;
        }
        private static bool GetB(IDictionary<string, object> d, string k, bool fb)
        {
            object v; if (d.TryGetValue(k, out v) && v != null) { try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { } }
            return fb;
        }
    }

    public class RemindersWidgetPlugin : IWidgetPlugin
    {
        public string TypeId { get { return "reminders"; } }
        public string DisplayName { get { return "提醒事项"; } }
        public string Description { get { return "仿 Apple 提醒事项桌面清单，支持定时重复提醒与仿 macOS 右上角滑入消息弹窗"; } }
        public string Category { get { return "效率与日程"; } }
        public string AccentHex { get { return "#FFFF9500"; } }
        public string DefaultSize { get { return "medium"; } }

        public IList<SizeOption> Sizes
        {
            get
            {
                return new List<SizeOption>
                {
                    new SizeOption("small", "小尺寸 (276×224)"),
                    new SizeOption("medium", "标准尺寸 (344×286)"),
                    new SizeOption("large", "大尺寸 (384×390)")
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
            cfg.Set("Title", "提醒事项");
            cfg.Set("Theme", "auto");         // auto | light | dark
            cfg.Set("Accent", "#FF007AFF");
            cfg.Set("ShowCompleted", false);
            cfg.Set("NotifySound", true);
            cfg.Set("NotifySeconds", 12.0);
            ReminderItem.SaveList(cfg, new List<ReminderItem>
            {
                new ReminderItem { Id = "demo-1", Text = "点右上角 + 新建定时提醒", DueIso = "", Repeat = "none", Completed = false },
                new ReminderItem { Id = "demo-2", Text = "右键卡片可测试 macOS 弹窗效果", DueIso = "", Repeat = "none", Completed = false }
            });
            return cfg;
        }

        public string GetInstanceTitle(WidgetInstanceConfig cfg)
        {
            string title = cfg.GetString("Title", "提醒事项");
            var items = ReminderItem.LoadList(cfg);
            int pending = items.Count(i => !i.Completed);
            return string.Format("{0}（{1} 项待办）", string.IsNullOrWhiteSpace(title) ? "提醒事项" : title, pending);
        }

        public IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings)
        {
            return new RemindersWidgetView(cfg, onConfigChanged);
        }

        public FrameworkElement CreateGalleryPreview()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Height = 96,
                Padding = new Thickness(12, 9, 12, 9),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderThickness = new Thickness(1)
            };
            var sp = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(new TextBlock { Text = "提醒事项", Foreground = new SolidColorBrush(Color.FromRgb(0, 122, 255)), FontSize = 13, FontWeight = FontWeights.Bold });
            var cnt = new TextBlock { Text = "2", Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42)), FontSize = 16, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(cnt, Dock.Right);
            top.Children.Add(cnt);
            sp.Children.Add(top);

            sp.Children.Add(MakePreviewRow("下午 15:00 项目评审", "#FF007AFF"));
            sp.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(241, 245, 249)), Margin = new Thickness(16, 4, 0, 4) });
            sp.Children.Add(MakePreviewRow("喝水休息一下 · 每天", "#FFFF9500"));

            b.Child = sp;
            return b;
        }

        private static UIElement MakePreviewRow(string text, string dotHex)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(new Ellipse
            {
                Width = 11, Height = 11,
                Stroke = (Brush)new BrushConverter().ConvertFromString(dotHex),
                StrokeThickness = 1.6,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            });
            p.Children.Add(new TextBlock
            {
                Text = text, FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            return p;
        }

        public bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "提醒事项设置",
                Width = 380,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var sp = new StackPanel { Margin = new Thickness(18) };

            sp.Children.Add(new TextBlock { Text = "列表标题", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var titleBox = new TextBox { Text = cfg.GetString("Title", "提醒事项"), FontSize = 13, Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(titleBox);

            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var themeSp = new StackPanel();
            themeSp.Children.Add(new TextBlock { Text = "外观主题", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var themeBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            string[] themeKeys = { "auto", "light", "dark" };
            string[] themeNames = { "跟随系统深浅色", "浅色纯白", "深色磨砂" };
            string curT = cfg.GetString("Theme", "auto");
            int tIdx = 0;
            for (int i = 0; i < themeKeys.Length; i++) { themeBox.Items.Add(themeNames[i]); if (themeKeys[i] == curT) tIdx = i; }
            themeBox.SelectedIndex = tIdx;
            themeSp.Children.Add(themeBox);
            row.Children.Add(themeSp);

            var accSp = new StackPanel();
            accSp.Children.Add(new TextBlock { Text = "强调色", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var accBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            string[] accHex = { "#FF007AFF", "#FFFF9500", "#FFFF3B30", "#FF34C759", "#FFAF52DE" };
            string[] accNames = { "苹果蓝", "活力橙", "番茄红", "清新绿", "优雅紫" };
            string curA = cfg.GetString("Accent", "#FF007AFF");
            int aIdx = 0;
            for (int i = 0; i < accHex.Length; i++) { accBox.Items.Add(accNames[i]); if (string.Equals(accHex[i], curA, StringComparison.OrdinalIgnoreCase)) aIdx = i; }
            accBox.SelectedIndex = aIdx;
            accSp.Children.Add(accBox);
            Grid.SetColumn(accSp, 2);
            row.Children.Add(accSp);
            sp.Children.Add(row);

            sp.Children.Add(new TextBlock { Text = "macOS 弹窗停留时长", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var durBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            int[] durVals = { 8, 12, 20, 0 };
            string[] durNames = { "8 秒后自动收起", "12 秒后自动收起（推荐）", "20 秒后自动收起", "持续显示（直到手动关闭）" };
            int curD = (int)Math.Round(cfg.GetDouble("NotifySeconds", 12));
            int dIdx = 1;
            for (int i = 0; i < durVals.Length; i++) { durBox.Items.Add(durNames[i]); if (durVals[i] == curD) dIdx = i; }
            durBox.SelectedIndex = dIdx;
            sp.Children.Add(durBox);

            var soundChk = new CheckBox { Content = "弹出提醒时播放系统提示音", IsChecked = cfg.GetBool("NotifySound", true), Margin = new Thickness(0, 0, 0, 6) };
            sp.Children.Add(soundChk);

            var doneChk = new CheckBox { Content = "在卡片中显示已完成事项", IsChecked = cfg.GetBool("ShowCompleted", false), Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(doneChk);

            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var testBtn = new Button { Content = "测试通知弹窗", Padding = new Thickness(10, 5, 10, 5) };
            testBtn.Click += (s, e) =>
            {
                MacNotificationManager.Show(new MacNotificationRequest
                {
                    AppTitle = string.IsNullOrWhiteSpace(titleBox.Text) ? "提醒事项" : titleBox.Text.Trim(),
                    Title = "这是一条仿 macOS 通知弹窗示例",
                    Subtitle = "悬停可暂停收起 · 点击下方按钮可执行快捷操作",
                    AccentHex = accHex[Math.Max(0, accBox.SelectedIndex)],
                    PlaySound = soundChk.IsChecked == true,
                    AutoCloseSeconds = durVals[Math.Max(0, durBox.SelectedIndex)],
                    OnComplete = () => { },
                    OnSnooze = () => { }
                });
            };
            btnRow.Children.Add(testBtn);

            bool saved = false;
            var okBtn = new Button { Content = "保存", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                cfg.Set("Title", string.IsNullOrWhiteSpace(titleBox.Text) ? "提醒事项" : titleBox.Text.Trim());
                cfg.Set("Theme", themeKeys[Math.Max(0, themeBox.SelectedIndex)]);
                cfg.Set("Accent", accHex[Math.Max(0, accBox.SelectedIndex)]);
                cfg.Set("NotifySeconds", (double)durVals[Math.Max(0, durBox.SelectedIndex)]);
                cfg.Set("NotifySound", soundChk.IsChecked == true);
                cfg.Set("ShowCompleted", doneChk.IsChecked == true);
                saved = true;
                dlg.DialogResult = true;
            };
            Grid.SetColumn(okBtn, 2);
            btnRow.Children.Add(okBtn);

            var cancelBtn = new Button { Content = "取消", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsCancel = true };
            Grid.SetColumn(cancelBtn, 3);
            btnRow.Children.Add(cancelBtn);

            sp.Children.Add(btnRow);
            dlg.Content = sp;
            dlg.ShowDialog();
            return saved;
        }

        public static ReminderItem ShowItemEditorDialog(ReminderItem existing, Window owner)
        {
            bool isNew = existing == null;
            var dlg = new Window
            {
                Title = isNew ? "新建提醒事项" : "编辑提醒事项",
                Width = 380,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "提醒内容", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var textBox = new TextBox
            {
                Text = existing != null ? existing.Text : "",
                FontSize = 13.5,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(0, 0, 0, 12)
            };
            sp.Children.Add(textBox);

            DateTime? curDue = existing != null ? existing.GetDueTime() : null;
            var enableTimeChk = new CheckBox
            {
                Content = "开启定时弹窗提醒",
                IsChecked = isNew || curDue.HasValue,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            sp.Children.Add(enableTimeChk);

            var timePanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };

            // 快捷时间预设按钮
            var quickRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var datePicker = new DatePicker
            {
                SelectedDate = (curDue ?? DateTime.Now.AddMinutes(30)).Date,
                FontSize = 12.5
            };
            var timeBox = new TextBox
            {
                Text = (curDue ?? DateTime.Now.AddMinutes(30)).ToString("HH:mm"),
                FontSize = 13,
                Padding = new Thickness(8, 4, 8, 4),
                Width = 86
            };

            Action<string, Func<DateTime>> addQuick = (lbl, fn) =>
            {
                var b = new Button { Content = lbl, FontSize = 11, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 6, 4) };
                b.Click += (s, e) => { var t = fn(); datePicker.SelectedDate = t.Date; timeBox.Text = t.ToString("HH:mm"); enableTimeChk.IsChecked = true; };
                quickRow.Children.Add(b);
            };
            addQuick("5分钟后", () => DateTime.Now.AddMinutes(5));
            addQuick("15分钟后", () => DateTime.Now.AddMinutes(15));
            addQuick("1小时后", () => DateTime.Now.AddHours(1));
            addQuick("明天 09:00", () => DateTime.Today.AddDays(1).AddHours(9));
            timePanel.Children.Add(quickRow);

            var dtRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            dtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            dtRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            dtRow.Children.Add(datePicker);
            Grid.SetColumn(timeBox, 2);
            dtRow.Children.Add(timeBox);
            timePanel.Children.Add(dtRow);

            var repRow = new Grid();
            repRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            repRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            repRow.Children.Add(new TextBlock { Text = "重复周期：", VerticalAlignment = VerticalAlignment.Center, FontSize = 12, Margin = new Thickness(0, 0, 8, 0) });
            var repBox = new ComboBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4) };
            string[] repKeys = { "none", "daily", "weekdays", "weekly", "monthly" };
            string[] repNames = { "不重复", "每天", "工作日（周一至周五）", "每周", "每月" };
            string curRep = existing != null ? (existing.Repeat ?? "none") : "none";
            int rIdx = 0;
            for (int i = 0; i < repKeys.Length; i++) { repBox.Items.Add(repNames[i]); if (repKeys[i] == curRep) rIdx = i; }
            repBox.SelectedIndex = rIdx;
            Grid.SetColumn(repBox, 1);
            repRow.Children.Add(repBox);
            timePanel.Children.Add(repRow);

            sp.Children.Add(timePanel);

            Action syncTimeVis = () => timePanel.IsEnabled = enableTimeChk.IsChecked == true;
            enableTimeChk.Click += (s, e) => syncTimeVis();
            syncTimeVis();

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            ReminderItem result = null;
            var okBtn = new Button { Content = isNew ? "添加" : "保存", Width = 72, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                string txt = textBox.Text.Trim();
                if (string.IsNullOrEmpty(txt)) { MessageBox.Show("请输入提醒内容", "提示"); return; }

                string dueIso = "";
                string rep = "none";
                if (enableTimeChk.IsChecked == true)
                {
                    DateTime d = datePicker.SelectedDate ?? DateTime.Today;
                    TimeSpan ts;
                    if (!TimeSpan.TryParseExact(timeBox.Text.Trim(), new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out ts))
                    {
                        MessageBox.Show("时间格式请填写 HH:mm（例如 09:30 或 14:45）", "提示");
                        return;
                    }
                    dueIso = d.Date.Add(ts).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    rep = repKeys[Math.Max(0, repBox.SelectedIndex)];
                }

                result = new ReminderItem
                {
                    Id = existing != null ? existing.Id : Guid.NewGuid().ToString("N").Substring(0, 8),
                    Text = txt,
                    DueIso = dueIso,
                    Repeat = rep,
                    Completed = existing != null && existing.Completed,
                    NotifiedFor = (existing != null && existing.DueIso == dueIso) ? existing.NotifiedFor : ""
                };
                dlg.DialogResult = true;
            };
            btnRow.Children.Add(okBtn);
            btnRow.Children.Add(new Button { Content = "取消", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsCancel = true });
            sp.Children.Add(btnRow);

            dlg.Content = sp;
            dlg.Loaded += (s, e) => { textBox.Focus(); textBox.SelectAll(); };
            dlg.ShowDialog();
            return result;
        }
    }

    internal class RemindersWidgetView : IWidgetView
    {
        private readonly WidgetInstanceConfig _cfg;
        private readonly Action _onConfigChanged;
        private readonly Grid _root;
        private readonly Border _card, _addBtn;
        private readonly TextBlock _titleText, _countText, _addPlus, _emptyHint;
        private readonly StackPanel _listPanel;
        private readonly ScrollViewer _scroll;
        private readonly DispatcherTimer _uiRefreshTimer;

        public FrameworkElement RootElement { get { return _root; } }
        public string StatusSummary
        {
            get
            {
                var items = ReminderItem.LoadList(_cfg);
                int pending = items.Count(i => !i.Completed);
                return string.Format("{0} · {1} 项待办", _cfg.GetString("Title", "提醒事项"), pending);
            }
        }

        public RemindersWidgetView(WidgetInstanceConfig cfg, Action onConfigChanged)
        {
            _cfg = cfg;
            _onConfigChanged = onConfigChanged;

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Width='368' Height='310'>
  <Grid Margin='12'>
    <Border x:Name='Card' CornerRadius='24' Background='#FAFFFFFF' BorderThickness='1' BorderBrush='#18000000'>
      <Border.Effect>
        <DropShadowEffect BlurRadius='18' ShadowDepth='4' Direction='270' Opacity='0.24'/>
      </Border.Effect>
      <Grid Margin='18,14,18,14'>
        <Grid.RowDefinitions>
          <RowDefinition Height='Auto'/>
          <RowDefinition Height='*'/>
        </Grid.RowDefinitions>

        <Grid Grid.Row='0' Margin='0,0,0,8'>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='Auto'/>
            <ColumnDefinition Width='Auto'/>
          </Grid.ColumnDefinitions>
          <TextBlock x:Name='TitleText' Text='提醒事项' FontSize='17' FontWeight='Bold'
                     Foreground='#FF007AFF' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
          <TextBlock x:Name='CountText' Grid.Column='1' Text='0' FontFamily='Segoe UI Variable Display, Segoe UI'
                     FontSize='24' FontWeight='Light' Foreground='#FF1A202C' VerticalAlignment='Center' Margin='8,0,10,0'/>
          <Border x:Name='AddBtn' Grid.Column='2' Width='26' Height='26' CornerRadius='13'
                  Background='#18007AFF' Cursor='Hand' VerticalAlignment='Center' ToolTip='新建提醒'>
            <TextBlock x:Name='AddPlus' Text='+' FontSize='17' FontWeight='SemiBold' Foreground='#FF007AFF'
                       HorizontalAlignment='Center' VerticalAlignment='Center' Margin='0,-2,0,0'/>
          </Border>
        </Grid>

        <ScrollViewer x:Name='Scroll' Grid.Row='1' VerticalScrollBarVisibility='Auto'>
          <StackPanel>
            <StackPanel x:Name='ListPanel'/>
            <TextBlock x:Name='EmptyHint' Text='全部完成 ✓' FontSize='13' Foreground='#FF94A3B8'
                       HorizontalAlignment='Center' Margin='0,36,0,0' Visibility='Collapsed'/>
          </StackPanel>
        </ScrollViewer>
      </Grid>
    </Border>
  </Grid>
</Grid>";

            _root = (Grid)XamlReader.Parse(xaml);
            _card = (Border)_root.FindName("Card");
            _titleText = (TextBlock)_root.FindName("TitleText");
            _countText = (TextBlock)_root.FindName("CountText");
            _addBtn = (Border)_root.FindName("AddBtn");
            _addPlus = (TextBlock)_root.FindName("AddPlus");
            _scroll = (ScrollViewer)_root.FindName("Scroll");
            _listPanel = (StackPanel)_root.FindName("ListPanel");
            _emptyHint = (TextBlock)_root.FindName("EmptyHint");

            _addBtn.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                AddNewReminder();
            };

            _uiRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _uiRefreshTimer.Tick += (s, e) => RenderList();
            _uiRefreshTimer.Start();

            ApplyConfig(cfg);
        }

        private void AddNewReminder()
        {
            var owner = Window.GetWindow(_root);
            var item = RemindersWidgetPlugin.ShowItemEditorDialog(null, owner);
            if (item == null) return;
            var items = ReminderItem.LoadList(_cfg);
            items.Add(item);
            ReminderItem.SaveList(_cfg, items);
            if (_onConfigChanged != null) _onConfigChanged();
            RenderList();
        }

        private void EditReminder(ReminderItem target)
        {
            var owner = Window.GetWindow(_root);
            var edited = RemindersWidgetPlugin.ShowItemEditorDialog(target, owner);
            if (edited == null) return;
            var items = ReminderItem.LoadList(_cfg);
            int idx = items.FindIndex(i => i.Id == target.Id);
            if (idx >= 0) items[idx] = edited;
            ReminderItem.SaveList(_cfg, items);
            if (_onConfigChanged != null) _onConfigChanged();
            RenderList();
        }

        private void ToggleComplete(ReminderItem target)
        {
            var items = ReminderItem.LoadList(_cfg);
            var found = items.Find(i => i.Id == target.Id);
            if (found == null) return;

            DateTime? due = found.GetDueTime();
            if (!found.Completed && due.HasValue && !string.Equals(found.Repeat, "none", StringComparison.OrdinalIgnoreCase))
            {
                // 重复提醒：点完成直接顺延到下一次周期
                DateTime? next = ReminderItem.ComputeNextOccurrence(due.Value, found.Repeat);
                if (next.HasValue)
                {
                    while (next.Value <= DateTime.Now)
                    {
                        var adv = ReminderItem.ComputeNextOccurrence(next.Value, found.Repeat);
                        if (!adv.HasValue) break;
                        next = adv;
                    }
                    found.DueIso = next.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    found.NotifiedFor = "";
                    found.Completed = false;
                }
            }
            else
            {
                found.Completed = !found.Completed;
            }

            ReminderItem.SaveList(_cfg, items);
            if (_onConfigChanged != null) _onConfigChanged();
            RenderList();
        }

        private void DeleteReminder(ReminderItem target)
        {
            var items = ReminderItem.LoadList(_cfg);
            items.RemoveAll(i => i.Id == target.Id);
            ReminderItem.SaveList(_cfg, items);
            if (_onConfigChanged != null) _onConfigChanged();
            RenderList();
        }

        public void ApplyConfig(WidgetInstanceConfig cfg)
        {
            string sz = cfg.Size ?? "medium";
            if (sz == "small") { _root.Width = 300; _root.Height = 248; }
            else if (sz == "large") { _root.Width = 408; _root.Height = 414; }
            else { _root.Width = 368; _root.Height = 310; }
            RenderList();
        }

        public void RefreshNow() { RenderList(); }

        public void AddCustomMenuItems(ContextMenu menu, Window ownerWindow)
        {
            var addMi = new MenuItem { Header = "＋ 新建提醒事项…" };
            addMi.Click += (s, e) => AddNewReminder();
            menu.Items.Add(addMi);

            var testMi = new MenuItem { Header = "测试 macOS 通知弹窗" };
            testMi.Click += (s, e) =>
            {
                MacNotificationManager.Show(new MacNotificationRequest
                {
                    AppTitle = _cfg.GetString("Title", "提醒事项"),
                    Title = "测试提醒：喝杯水休息一下",
                    Subtitle = "今天 " + DateTime.Now.ToString("HH:mm") + " · 仿 macOS 通知样式",
                    AccentHex = _cfg.GetString("Accent", "#FF007AFF"),
                    PlaySound = _cfg.GetBool("NotifySound", true),
                    AutoCloseSeconds = (int)Math.Round(_cfg.GetDouble("NotifySeconds", 12)),
                    OnComplete = () => { },
                    OnSnooze = () => { }
                });
            };
            menu.Items.Add(testMi);

            var showDoneMi = new MenuItem { Header = "显示已完成项", IsCheckable = true };
            showDoneMi.Click += (s, e) =>
            {
                _cfg.Set("ShowCompleted", showDoneMi.IsChecked);
                if (_onConfigChanged != null) _onConfigChanged();
                RenderList();
            };
            menu.Items.Add(showDoneMi);

            var clearDoneMi = new MenuItem { Header = "清除已完成项" };
            clearDoneMi.Click += (s, e) =>
            {
                var items = ReminderItem.LoadList(_cfg);
                items.RemoveAll(i => i.Completed);
                ReminderItem.SaveList(_cfg, items);
                if (_onConfigChanged != null) _onConfigChanged();
                RenderList();
            };
            menu.Items.Add(clearDoneMi);

            menu.Opened += (s, e) =>
            {
                showDoneMi.IsChecked = _cfg.GetBool("ShowCompleted", false);
            };
        }

        public void OnHostDoubleClick() { AddNewReminder(); }
        public void OnHostMouseWheel(int delta, bool shiftDown) { }
        public void Dispose() { _uiRefreshTimer.Stop(); }

        private void RenderList()
        {
            string themeMode = _cfg.GetString("Theme", "auto");
            bool isDark = themeMode == "dark" || (themeMode == "auto" && !AutoThemeService.ReadSystemIsLight());
            Color accent = ParseColor(_cfg.GetString("Accent", "#FF007AFF"), Color.FromRgb(0, 122, 255));

            _card.Background = new SolidColorBrush(isDark ? Color.FromArgb(242, 28, 28, 32) : Color.FromArgb(250, 255, 255, 255));
            _card.BorderBrush = new SolidColorBrush(isDark ? Color.FromArgb(38, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));
            _titleText.Text = _cfg.GetString("Title", "提醒事项");
            _titleText.Foreground = new SolidColorBrush(accent);
            _countText.Foreground = new SolidColorBrush(isDark ? Color.FromRgb(245, 246, 250) : Color.FromRgb(24, 28, 36));
            _addBtn.Background = new SolidColorBrush(Color.FromArgb(30, accent.R, accent.G, accent.B));
            _addPlus.Foreground = new SolidColorBrush(accent);

            Color textMain = isDark ? Color.FromRgb(240, 242, 248) : Color.FromRgb(24, 28, 36);
            Color textMuted = isDark ? Color.FromRgb(148, 154, 168) : Color.FromRgb(120, 130, 146);
            Color sepColor = isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(22, 0, 0, 0);
            Color redAlert = Color.FromRgb(255, 59, 48);

            var allItems = ReminderItem.LoadList(_cfg);
            bool showCompleted = _cfg.GetBool("ShowCompleted", false);
            int pendingCount = allItems.Count(i => !i.Completed);
            _countText.Text = pendingCount.ToString(CultureInfo.InvariantCulture);

            var visible = allItems
                .Where(i => showCompleted || !i.Completed)
                .OrderBy(i => i.Completed ? 1 : 0)
                .ThenBy(i => i.GetDueTime().HasValue ? 0 : 1)
                .ThenBy(i => i.GetDueTime() ?? DateTime.MaxValue)
                .ToList();

            _listPanel.Children.Clear();
            if (visible.Count == 0)
            {
                _emptyHint.Text = allItems.Count == 0 ? "点右上角 + 新建提醒事项" : "全部完成 ✓";
                _emptyHint.Foreground = new SolidColorBrush(textMuted);
                _emptyHint.Visibility = Visibility.Visible;
                return;
            }
            _emptyHint.Visibility = Visibility.Collapsed;

            DateTime now = DateTime.Now;
            for (int i = 0; i < visible.Count; i++)
            {
                var item = visible[i];
                if (i > 0)
                {
                    _listPanel.Children.Add(new Border
                    {
                        Height = 1,
                        Background = new SolidColorBrush(sepColor),
                        Margin = new Thickness(28, 5, 0, 5)
                    });
                }

                var row = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                // 圆形 Apple 勾选框
                var chkHost = new Border
                {
                    Width = 20, Height = 20,
                    CornerRadius = new CornerRadius(10),
                    BorderBrush = new SolidColorBrush(item.Completed ? accent : (isDark ? Color.FromRgb(108, 114, 128) : Color.FromRgb(190, 198, 210))),
                    BorderThickness = new Thickness(1.8),
                    Background = item.Completed ? new SolidColorBrush(accent) : Brushes.Transparent,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 10, 0),
                    Cursor = Cursors.Hand,
                    ToolTip = item.Completed ? "取消完成" : "标记完成"
                };
                if (item.Completed)
                {
                    chkHost.Child = new TextBlock
                    {
                        Text = "✓", FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    };
                }
                chkHost.MouseLeftButtonDown += (s, e) => { e.Handled = true; ToggleComplete(item); };
                row.Children.Add(chkHost);

                var info = new StackPanel();
                var titleTb = new TextBlock
                {
                    Text = item.Text,
                    FontSize = 13.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = new SolidColorBrush(item.Completed ? textMuted : textMain),
                    TextWrapping = TextWrapping.Wrap,
                    TextDecorations = item.Completed ? TextDecorations.Strikethrough : null
                };
                info.Children.Add(titleTb);

                DateTime? due = item.GetDueTime();
                if (due.HasValue)
                {
                    bool overdue = !item.Completed && due.Value < now;
                    string dueStr = ReminderItem.FormatDueDisplay(due.Value, now);
                    string repLbl = ReminderItem.RepeatLabel(item.Repeat);
                    if (!string.IsNullOrEmpty(repLbl)) dueStr += " · " + repLbl;
                    if (overdue) dueStr = "已逾期 · " + dueStr;

                    info.Children.Add(new TextBlock
                    {
                        Text = dueStr,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(overdue ? redAlert : textMuted),
                        Margin = new Thickness(0, 1.5, 0, 0)
                    });
                }

                // 点击文本区编辑该条提醒
                info.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount == 1) { e.Handled = true; EditReminder(item); }
                };

                // 单条右键菜单（编辑 / 完成 / 推迟 10 分钟 / 删除）
                var itemMenu = new ContextMenu();
                var miEdit = new MenuItem { Header = "编辑提醒…" };
                miEdit.Click += (s, e) => EditReminder(item);
                itemMenu.Items.Add(miEdit);

                var miDone = new MenuItem { Header = item.Completed ? "标为未完成" : "标记完成" };
                miDone.Click += (s, e) => ToggleComplete(item);
                itemMenu.Items.Add(miDone);

                var miSnooze = new MenuItem { Header = "推迟到 10 分钟后" };
                miSnooze.Click += (s, e) =>
                {
                    var list = ReminderItem.LoadList(_cfg);
                    var f = list.Find(x => x.Id == item.Id);
                    if (f != null)
                    {
                        f.DueIso = DateTime.Now.AddMinutes(10).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                        f.NotifiedFor = "";
                        f.Completed = false;
                        ReminderItem.SaveList(_cfg, list);
                        if (_onConfigChanged != null) _onConfigChanged();
                        RenderList();
                    }
                };
                itemMenu.Items.Add(miSnooze);

                itemMenu.Items.Add(new Separator());
                var miDel = new MenuItem { Header = "删除此条" };
                miDel.Click += (s, e) => DeleteReminder(item);
                itemMenu.Items.Add(miDel);
                row.ContextMenu = itemMenu;

                Grid.SetColumn(info, 1);
                row.Children.Add(info);
                _listPanel.Children.Add(row);
            }
        }

        private static Color ParseColor(string hex, Color fallback)
        {
            try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
        }
    }

    /// <summary>
    /// 全局后台提醒调度器：即使提醒卡片被隐藏，到达设定时间也会准时弹出 macOS 风格消息弹窗
    /// </summary>
    public class ReminderScheduler : IDisposable
    {
        private readonly Func<AppConfig> _getConfig;
        private readonly Action _saveConfig;
        private readonly Action<string> _refreshWidgetById;
        private readonly DispatcherTimer _timer;

        public ReminderScheduler(Func<AppConfig> getConfig, Action saveConfig, Action<string> refreshWidgetById)
        {
            _getConfig = getConfig;
            _saveConfig = saveConfig;
            _refreshWidgetById = refreshWidgetById;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _timer.Tick += (s, e) => CheckDueReminders();
        }

        public void Start()
        {
            CheckDueReminders();
            _timer.Start();
        }

        public void Dispose() { _timer.Stop(); }

        public void CheckDueReminders()
        {
            var cfg = _getConfig();
            if (cfg == null || cfg.Widgets == null) return;
            DateTime now = DateTime.Now;
            bool dirty = false;

            foreach (var w in cfg.Widgets.ToList())
            {
                if (!string.Equals(w.Type, "reminders", StringComparison.OrdinalIgnoreCase)) continue;
                var items = ReminderItem.LoadList(w);
                bool wDirty = false;

                foreach (var item in items)
                {
                    if (item.Completed) continue;
                    DateTime? due = item.GetDueTime();
                    if (!due.HasValue) continue;
                    // 到点且尚未为此 DueIso 弹过通知（同时忽略超过 24 小时的陈旧逾期条目以免刷屏）
                    if (due.Value <= now && (now - due.Value).TotalHours < 24.0 && item.NotifiedFor != item.DueIso)
                    {
                        item.NotifiedFor = item.DueIso;
                        wDirty = true;
                        dirty = true;

                        var capturedWidget = w;
                        var capturedId = item.Id;
                        string repLbl = ReminderItem.RepeatLabel(item.Repeat);
                        string sub = ReminderItem.FormatDueDisplay(due.Value, now)
                                   + (string.IsNullOrEmpty(repLbl) ? " · 定时提醒" : " · " + repLbl);

                        MacNotificationManager.Show(new MacNotificationRequest
                        {
                            AppTitle = capturedWidget.GetString("Title", "提醒事项"),
                            Title = item.Text,
                            Subtitle = sub,
                            AccentHex = capturedWidget.GetString("Accent", "#FF007AFF"),
                            PlaySound = capturedWidget.GetBool("NotifySound", true),
                            AutoCloseSeconds = (int)Math.Round(capturedWidget.GetDouble("NotifySeconds", 12)),
                            OnComplete = () => HandleAction(capturedWidget, capturedId, true),
                            OnSnooze = () => HandleAction(capturedWidget, capturedId, false)
                        });
                    }
                }

                if (wDirty)
                {
                    ReminderItem.SaveList(w, items);
                    if (_refreshWidgetById != null) _refreshWidgetById(w.Id);
                }
            }

            if (dirty && _saveConfig != null) _saveConfig();
        }

        private void HandleAction(WidgetInstanceConfig wCfg, string itemId, bool markComplete)
        {
            var items = ReminderItem.LoadList(wCfg);
            var item = items.Find(i => i.Id == itemId);
            if (item == null) return;

            if (markComplete)
            {
                DateTime? due = item.GetDueTime();
                if (due.HasValue && !string.Equals(item.Repeat, "none", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime? next = ReminderItem.ComputeNextOccurrence(due.Value, item.Repeat);
                    while (next.HasValue && next.Value <= DateTime.Now)
                        next = ReminderItem.ComputeNextOccurrence(next.Value, item.Repeat);
                    if (next.HasValue)
                    {
                        item.DueIso = next.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                        item.NotifiedFor = "";
                        item.Completed = false;
                    }
                }
                else
                {
                    item.Completed = true;
                }
            }
            else
            {
                // 稍后 10 分钟提醒
                item.DueIso = DateTime.Now.AddMinutes(10).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                item.NotifiedFor = "";
                item.Completed = false;
            }

            ReminderItem.SaveList(wCfg, items);
            if (_saveConfig != null) _saveConfig();
            if (_refreshWidgetById != null) _refreshWidgetById(wCfg.Id);
        }
    }
}
