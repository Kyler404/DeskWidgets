using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class WeatherWidgetPlugin : IWidgetPlugin
    {
        public string TypeId { get { return "weather"; } }
        public string DisplayName { get { return "Mac 天气卡片"; } }
        public string Description { get { return "实时温度、逐时预报与 5 日气温范围条，支持和风天气与自动回退"; } }
        public string Category { get { return "天气与气象"; } }
        public string AccentHex { get { return "#FF2E86DE"; } }
        public string DefaultSize { get { return "large"; } }

        public IList<SizeOption> Sizes
        {
            get
            {
                return new List<SizeOption>
                {
                    new SizeOption("medium", "中尺寸（仅逐时）"),
                    new SizeOption("large", "大尺寸（逐时 + 5 日预报）")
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
            // 默认使用和风 IP 自动定位（留空城市与经纬度）
            cfg.Set("City", "");
            cfg.Set("Lat", null);
            cfg.Set("Lon", null);
            var creds = GeoLocateService.ResolveQWeatherCreds(null);
            if (!string.IsNullOrEmpty(creds.Item1)) cfg.Set("QWeatherHost", creds.Item1);
            if (!string.IsNullOrEmpty(creds.Item2)) cfg.Set("QWeatherKey", creds.Item2);
            return cfg;
        }

        public string GetInstanceTitle(WidgetInstanceConfig cfg)
        {
            string city = cfg.GetString("City", "自动定位");
            if (string.IsNullOrWhiteSpace(city)) city = "自动定位";
            string sz = cfg.Size == "medium" ? "中" : "大";
            return string.Format("天气 · {0} ({1})", city, sz);
        }

        public IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings)
        {
            return new WeatherWidgetView(cfg, onConfigChanged);
        }

        public FrameworkElement CreateGalleryPreview()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Height = 96,
                Padding = new Thickness(12, 10, 12, 10),
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FF4AA3F0"),
                    (Color)ColorConverter.ConvertFromString("#FF2468C6"),
                    90.0)
            };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            left.Children.Add(new TextBlock { Text = "北京", Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold });
            left.Children.Add(new TextBlock { Text = "18°", Foreground = Brushes.White, FontSize = 30, FontWeight = FontWeights.Light, Margin = new Thickness(-1, -4, 0, 0) });
            g.Children.Add(left);

            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(WeatherIcons.Create("partly", true, 26));
            right.Children.Add(new TextBlock { Text = "晴转多云", Foreground = Brushes.White, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) });
            right.Children.Add(new TextBlock { Text = "最高21° 最低10°", Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right });
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            b.Child = g;
            return b;
        }

        public bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "天气卡片设置",
                Width = 360,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "城市名（留空则按 IP 自动定位）", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var cityBox = new TextBox { Text = cfg.GetString("City", ""), FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(cityBox);

            sp.Children.Add(new TextBlock { Text = "和风天气 Host（可选，留空自动沿用全局 API 设置）", FontSize = 11.5, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 4) });
            var hostBox = new TextBox { Text = cfg.GetString("QWeatherHost", ""), FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8) };
            sp.Children.Add(hostBox);

            string existingKey = cfg.GetString("QWeatherKey", "").Trim();
            string keyMask = string.IsNullOrEmpty(existingKey) ? "未单独配置" : ("当前：" + SecretStore.MaskHint(existingKey));
            var keyHdr = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            keyHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            keyHdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            keyHdr.Children.Add(new TextBlock { Text = "和风 API Key（留空保持不变）", FontSize = 11.5, Foreground = Brushes.DimGray });
            var keyBadge = new TextBlock { Text = keyMask, FontSize = 11, Foreground = string.IsNullOrEmpty(existingKey) ? Brushes.SlateGray : Brushes.ForestGreen, FontFamily = new FontFamily("Consolas, Segoe UI Variable Text") };
            Grid.SetColumn(keyBadge, 1);
            keyHdr.Children.Add(keyBadge);
            sp.Children.Add(keyHdr);

            var keyBox = new PasswordBox { FontSize = 12.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(keyBox);

            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bool saved = false;
            var autoBtn = new Button { Content = "IP 自动定位", Padding = new Thickness(10, 5, 10, 5) };
            autoBtn.Click += (s, e) =>
            {
                cfg.Set("City", "");
                cfg.Set("Lat", null);
                cfg.Set("Lon", null);
                cfg.Set("QWeatherHost", hostBox.Text.Trim());
                string typedKey = keyBox.Password.Trim();
                if (!string.IsNullOrEmpty(typedKey)) cfg.Set("QWeatherKey", typedKey);
                saved = true;
                dlg.DialogResult = true;
            };
            Grid.SetColumn(autoBtn, 0);
            btnRow.Children.Add(autoBtn);

            var okBtn = new Button { Content = "保存", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                string newCity = cityBox.Text.Trim();
                if (!string.Equals(newCity, cfg.GetString("City", ""), StringComparison.Ordinal))
                {
                    cfg.Set("Lat", null);
                    cfg.Set("Lon", null);
                }
                cfg.Set("City", newCity);
                cfg.Set("QWeatherHost", hostBox.Text.Trim());
                string typedKey = keyBox.Password.Trim();
                if (!string.IsNullOrEmpty(typedKey)) cfg.Set("QWeatherKey", typedKey);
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
    }

    internal static class WeatherIcons
    {
        private const string XamlNs = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"";
        private const string Yellow = "#FFFFD60A";
        private const string CloudD = "M7,19 H17 A4,4 0 0 0 17.6,11.05 A6,6 0 1 0 6.2,11.1 A4,4 0 0 0 7,19 Z";
        private const string Round = "StrokeStartLineCap=\"Round\" StrokeEndLineCap=\"Round\"";
        private const string ISun =
            "<Ellipse Canvas.Left=\"7\" Canvas.Top=\"7\" Width=\"10\" Height=\"10\" Fill=\"" + Yellow + "\"/>" +
            "<Path Stroke=\"" + Yellow + "\" StrokeThickness=\"2\" " + Round +
            " Data=\"M12,1.5 V4 M12,20 V22.5 M1.5,12 H4 M20,12 H22.5 M4.6,4.6 L6.3,6.3 M17.7,17.7 L19.4,19.4 M4.6,19.4 L6.3,17.7 M17.7,6.3 L19.4,4.6\"/>";
        private const string IMoon =
            "<Path Fill=\"#FFF2F2F7\"><Path.Data><CombinedGeometry GeometryCombineMode=\"Exclude\">" +
            "<CombinedGeometry.Geometry1><EllipseGeometry Center=\"11,13\" RadiusX=\"8.5\" RadiusY=\"8.5\"/></CombinedGeometry.Geometry1>" +
            "<CombinedGeometry.Geometry2><EllipseGeometry Center=\"17.5,7.5\" RadiusX=\"7.5\" RadiusY=\"7.5\"/></CombinedGeometry.Geometry2>" +
            "</CombinedGeometry></Path.Data></Path>";

        private static string Cloud(string m) { return "<Path Fill=\"White\" Data=\"" + CloudD + "\" RenderTransform=\"" + m + "\"/>"; }
        private static readonly string CloudUp = Cloud("0.85,0,0,0.85,1.8,-3.3");

        public static FrameworkElement Create(string kind, bool isDay, double size)
        {
            string body = isDay ? ISun : IMoon;
            string parts;
            switch (kind)
            {
                case "clear": parts = body; break;
                case "partly": parts = "<Canvas RenderTransform=\"0.6,0,0,0.6,9.5,0\">" + body + "</Canvas>" + Cloud("0.8,0,0,0.8,0,4.6"); break;
                case "fog": parts = CloudUp + "<Path Stroke=\"White\" Opacity=\"0.9\" StrokeThickness=\"1.8\" " + Round + " Data=\"M4.5,16 H19.5 M6.5,19.5 H17.5\"/>"; break;
                case "drizzle": parts = CloudUp + "<Path Stroke=\"#FF5AC8FA\" StrokeThickness=\"1.8\" " + Round + " Data=\"M8.5,15.5 L7.7,17.5 M12.5,15.5 L11.7,17.5 M16.5,15.5 L15.7,17.5\"/>"; break;
                case "rain": parts = CloudUp + "<Path Stroke=\"#FF5AC8FA\" StrokeThickness=\"2\" " + Round + " Data=\"M8,15 L6.8,18 M12.5,15 L11.3,18 M17,15 L15.8,18 M10.2,19.8 L9.4,21.8 M14.7,19.8 L13.9,21.8\"/>"; break;
                case "snow":
                    parts = CloudUp
                        + "<Ellipse Canvas.Left=\"6.5\" Canvas.Top=\"15.0\" Width=\"2.6\" Height=\"2.6\" Fill=\"White\"/>"
                        + "<Ellipse Canvas.Left=\"10.7\" Canvas.Top=\"15.0\" Width=\"2.6\" Height=\"2.6\" Fill=\"White\"/>"
                        + "<Ellipse Canvas.Left=\"14.9\" Canvas.Top=\"15.0\" Width=\"2.6\" Height=\"2.6\" Fill=\"White\"/>"
                        + "<Ellipse Canvas.Left=\"8.6\" Canvas.Top=\"19.0\" Width=\"2.6\" Height=\"2.6\" Fill=\"White\"/>"
                        + "<Ellipse Canvas.Left=\"12.8\" Canvas.Top=\"19.0\" Width=\"2.6\" Height=\"2.6\" Fill=\"White\"/>";
                    break;
                case "thunder":
                    parts = CloudUp + "<Polygon Fill=\"" + Yellow + "\" Points=\"12.6,12.5 8.6,18.4 11.6,18.4 10.4,23.5 15.6,16.4 12.5,16.4 14.2,12.5\"/>";
                    break;
                default:
                    parts = Cloud("1,0,0,1,0,-1");
                    break;
            }
            string xaml = string.Format(CultureInfo.InvariantCulture,
                "<Viewbox {0} Width=\"{1}\" Height=\"{1}\"><Canvas Width=\"24\" Height=\"24\">{2}</Canvas></Viewbox>",
                XamlNs, size, parts);
            return (FrameworkElement)XamlReader.Parse(xaml);
        }
    }

    internal class WeatherData
    {
        public bool Ok;
        public string Error;
        public string Source;
        public string City;
        public bool Auto;
        public double? ResolvedLat;
        public double? ResolvedLon;
        public string ResolvedCity;
        public int Temp, Hi, Lo;
        public string Kind, Text;
        public bool IsDay;
        public List<HourItem> Hours = new List<HourItem>();
        public List<DayItem> Days = new List<DayItem>();
    }

    internal class HourItem { public string Label, Kind; public bool IsDay; public int Temp; }
    internal class DayItem { public string Label, Kind; public int Lo, Hi; }

    internal class WeatherWidgetView : IWidgetView
    {
        private readonly WidgetInstanceConfig _cfg;
        private readonly Action _onConfigChanged;
        private readonly Grid _root;
        private readonly Border _card;
        private readonly TextBlock _cityText, _locArrow, _tempText, _condText, _hiText, _loText;
        private readonly Border _iconHost;
        private readonly StackPanel _hiLoPanel, _dailySection, _dayList;
        private readonly UniformGrid _hourGrid;
        private readonly DispatcherTimer _refreshTimer;
        private int _fetchGen;
        private bool _disposed;
        private string _lastStatus = "尚未更新";

        public FrameworkElement RootElement { get { return _root; } }
        public string StatusSummary { get { return _lastStatus; } }

        private static readonly string[] WeekNames = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };

        public WeatherWidgetView(WidgetInstanceConfig cfg, Action onConfigChanged)
        {
            _cfg = cfg;
            _onConfigChanged = onConfigChanged;

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
      Width='384' Margin='0'>
  <Grid Margin='12'>
    <Border x:Name='Card' CornerRadius='24' Background='#FF2468C6'>
      <Border.Effect>
        <DropShadowEffect BlurRadius='16' ShadowDepth='4' Direction='270' Opacity='0.30'/>
      </Border.Effect>
    </Border>
    <StackPanel Margin='18,14,18,14'>
      <Grid>
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width='*'/>
          <ColumnDefinition Width='Auto'/>
        </Grid.ColumnDefinitions>
        <StackPanel>
          <StackPanel Orientation='Horizontal'>
            <TextBlock x:Name='CityText' Text='正在获取天气…' FontSize='16' FontWeight='SemiBold' Foreground='White'
                       TextTrimming='CharacterEllipsis' MaxWidth='190'/>
            <TextBlock x:Name='LocArrow' Text='➤' FontSize='10' Foreground='White' Margin='5,1,0,0'
                       VerticalAlignment='Center' RenderTransformOrigin='0.5,0.5' Visibility='Collapsed'>
              <TextBlock.RenderTransform><RotateTransform Angle='-45'/></TextBlock.RenderTransform>
            </TextBlock>
          </StackPanel>
          <TextBlock x:Name='TempText' Text='--°' FontFamily='Segoe UI Variable Display, Segoe UI' FontWeight='Light'
                     FontSize='54' Foreground='White' Margin='-3,-6,0,0'/>
        </StackPanel>
        <StackPanel Grid.Column='1' HorizontalAlignment='Right' VerticalAlignment='Top'>
          <Border x:Name='IconHost' HorizontalAlignment='Right' Height='26' Margin='0,2,0,0'/>
          <TextBlock x:Name='CondText' FontSize='14' FontWeight='SemiBold' Foreground='White' HorizontalAlignment='Right' Margin='0,4,0,0'/>
          <StackPanel x:Name='HiLoPanel' Orientation='Horizontal' HorizontalAlignment='Right' Visibility='Hidden'>
            <TextBlock FontSize='9' FontWeight='SemiBold' Foreground='White' VerticalAlignment='Center'
                       LineHeight='10' LineStackingStrategy='BlockLineHeight'>最<LineBreak/>高</TextBlock>
            <TextBlock x:Name='HiText' FontFamily='Segoe UI Variable Display, Segoe UI' FontSize='26' FontWeight='Light'
                       Foreground='White' Margin='2,0,10,0'/>
            <TextBlock FontSize='9' FontWeight='SemiBold' Foreground='White' VerticalAlignment='Center'
                       LineHeight='10' LineStackingStrategy='BlockLineHeight'>最<LineBreak/>低</TextBlock>
            <TextBlock x:Name='LoText' FontFamily='Segoe UI Variable Display, Segoe UI' FontSize='26' FontWeight='Light'
                       Foreground='White' Margin='2,0,0,0'/>
          </StackPanel>
        </StackPanel>
      </Grid>
      <Border Height='1' Background='#40FFFFFF' Margin='0,8,0,10'/>
      <UniformGrid x:Name='HourGrid' Rows='1' Columns='6' MinHeight='70'/>
      <StackPanel x:Name='DailySection'>
        <Border Height='1' Background='#40FFFFFF' Margin='0,10,0,6'/>
        <StackPanel x:Name='DayList'/>
      </StackPanel>
    </StackPanel>
  </Grid>
</Grid>";

            _root = (Grid)XamlReader.Parse(xaml);
            _card = (Border)_root.FindName("Card");
            _cityText = (TextBlock)_root.FindName("CityText");
            _locArrow = (TextBlock)_root.FindName("LocArrow");
            _tempText = (TextBlock)_root.FindName("TempText");
            _iconHost = (Border)_root.FindName("IconHost");
            _condText = (TextBlock)_root.FindName("CondText");
            _hiLoPanel = (StackPanel)_root.FindName("HiLoPanel");
            _hiText = (TextBlock)_root.FindName("HiText");
            _loText = (TextBlock)_root.FindName("LoText");
            _hourGrid = (UniformGrid)_root.FindName("HourGrid");
            _dailySection = (StackPanel)_root.FindName("DailySection");
            _dayList = (StackPanel)_root.FindName("DayList");

            int hr = DateTime.Now.Hour;
            SetBg("clear", hr >= 6 && hr < 18);

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
            _refreshTimer.Tick += (s, e) => StartFetch();
            _refreshTimer.Start();

            StartFetch();
        }

        public void ApplyConfig(WidgetInstanceConfig cfg)
        {
            ApplySize();
        }

        public void RefreshNow()
        {
            StartFetch();
        }

        public void AddCustomMenuItems(ContextMenu menu, Window ownerWindow)
        {
            var refresh = new MenuItem { Header = "刷新天气" };
            refresh.Click += (s, e) => StartFetch();
            menu.Items.Add(refresh);
        }

        public void OnHostDoubleClick() { StartFetch(); }
        public void OnHostMouseWheel(int delta, bool shiftDown) { }

        public void Dispose()
        {
            _disposed = true;
            _refreshTimer.Stop();
        }

        private void ApplySize()
        {
            bool show = _cfg.Size != "medium" && _dayList.Children.Count > 0;
            _dailySection.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SetBg(string kind, bool isDay)
        {
            string c1, c2;
            if (isDay)
            {
                switch (kind)
                {
                    case "clear": c1 = "#FF4AA3F0"; c2 = "#FF2468C6"; break;
                    case "partly": c1 = "#FF5C9AD8"; c2 = "#FF3569A8"; break;
                    case "cloudy": c1 = "#FF6E788A"; c2 = "#FF4D5566"; break;
                    case "fog": c1 = "#FF7D8796"; c2 = "#FF555E6C"; break;
                    case "snow": c1 = "#FF94ABC4"; c2 = "#FF607A97"; break;
                    default: c1 = "#FF5F6E82"; c2 = "#FF39465A"; break;
                }
            }
            else if (kind == "clear" || kind == "partly")
            {
                c1 = "#FF26355A"; c2 = "#FF0C1531";
            }
            else
            {
                c1 = "#FF333E52"; c2 = "#FF161C27";
            }
            _card.Background = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(c1),
                (Color)ColorConverter.ConvertFromString(c2), 90.0);
        }

        private static readonly Tuple<double, Color>[] TempStops =
        {
            Tuple.Create(-10.0, (Color)ColorConverter.ConvertFromString("#FF5E8BFF")),
            Tuple.Create(0.0,   (Color)ColorConverter.ConvertFromString("#FF5AB4F5")),
            Tuple.Create(8.0,   (Color)ColorConverter.ConvertFromString("#FF5ACFD8")),
            Tuple.Create(16.0,  (Color)ColorConverter.ConvertFromString("#FF94D68A")),
            Tuple.Create(23.0,  (Color)ColorConverter.ConvertFromString("#FFF5D04A")),
            Tuple.Create(30.0,  (Color)ColorConverter.ConvertFromString("#FFF59A3B")),
            Tuple.Create(38.0,  (Color)ColorConverter.ConvertFromString("#FFE8503A"))
        };

        private static Color GetTempColor(double t)
        {
            if (t <= TempStops[0].Item1) return TempStops[0].Item2;
            for (int i = 1; i < TempStops.Length; i++)
            {
                if (t <= TempStops[i].Item1)
                {
                    Color a = TempStops[i - 1].Item2, b = TempStops[i].Item2;
                    double f = (t - TempStops[i - 1].Item1) / (TempStops[i].Item1 - TempStops[i - 1].Item1);
                    return Color.FromArgb(255,
                        (byte)(a.R + (b.R - a.R) * f),
                        (byte)(a.G + (b.G - a.G) * f),
                        (byte)(a.B + (b.B - a.B) * f));
                }
            }
            return TempStops[TempStops.Length - 1].Item2;
        }

        private static TextBlock MakeText(string text, double size, double opacity = 1.0)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                Opacity = opacity,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static Grid MakeDayRow(DayItem d, int min, int max)
        {
            var g = new Grid { Height = 31 };
            double[] widths = { 50, 40, 40, -1, 38 };
            foreach (double w in widths)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });

            var lbl = MakeText(d.Label, 15); lbl.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumn(lbl, 0); g.Children.Add(lbl);

            var ic = WeatherIcons.Create(d.Kind, true, 22); ic.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetColumn(ic, 1); g.Children.Add(ic);

            var lo = MakeText(d.Lo + "°", 15, 0.55); lo.HorizontalAlignment = HorizontalAlignment.Right; lo.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(lo, 2); g.Children.Add(lo);

            var bar = new Grid { Height = 5, VerticalAlignment = VerticalAlignment.Center };
            double range = Math.Max(1.0, max - min);
            double[] segs = { Math.Max(0.0, d.Lo - min), Math.Max(0.4, d.Hi - d.Lo), Math.Max(0.0, max - d.Hi) };
            foreach (double v in segs)
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(v / range, GridUnitType.Star) });

            var track = new Border { CornerRadius = new CornerRadius(2.5), Background = new SolidColorBrush(Color.FromArgb(48, 0, 0, 0)) };
            Grid.SetColumnSpan(track, 3); bar.Children.Add(track);

            var gs = new GradientStopCollection
            {
                new GradientStop(GetTempColor(d.Lo), 0.0),
                new GradientStop(GetTempColor((d.Lo + d.Hi) * 0.5), 0.5),
                new GradientStop(GetTempColor(d.Hi), 1.0)
            };
            var seg = new Border { CornerRadius = new CornerRadius(2.5), Background = new LinearGradientBrush(gs, 0.0) };
            Grid.SetColumn(seg, 1); bar.Children.Add(seg);
            Grid.SetColumn(bar, 3); g.Children.Add(bar);

            var hi = MakeText(d.Hi + "°", 15); hi.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(hi, 4); g.Children.Add(hi);

            return g;
        }

        private void StartFetch()
        {
            int gen = ++_fetchGen;
            string city = _cfg.GetString("City", "");
            double? lat = _cfg.GetDoubleNullable("Lat");
            double? lon = _cfg.GetDoubleNullable("Lon");
            var creds = GeoLocateService.ResolveQWeatherCreds(_cfg);
            string qHost = creds.Item1;
            string qKey = creds.Item2;

            Task.Run(() => FetchWeather(city, lat, lon, qHost, qKey)).ContinueWith(t =>
            {
                if (_disposed || gen != _fetchGen) return;
                WeatherData r = t.IsFaulted
                    ? new WeatherData { Ok = false, Error = t.Exception != null ? t.Exception.GetBaseException().Message : "请求失败" }
                    : t.Result;

                _root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed || gen != _fetchGen) return;
                    UpdateUI(r);
                }));
            });
        }

        private void UpdateUI(WeatherData r)
        {
            if (r.Ok)
            {
                if (r.ResolvedLat.HasValue && r.ResolvedLon.HasValue)
                {
                    _cfg.Set("City", r.ResolvedCity);
                    _cfg.Set("Lat", r.ResolvedLat.Value);
                    _cfg.Set("Lon", r.ResolvedLon.Value);
                    if (_onConfigChanged != null) _onConfigChanged();
                }

                _cityText.Text = string.IsNullOrEmpty(r.City) ? "当前位置" : r.City;
                _locArrow.Visibility = r.Auto ? Visibility.Visible : Visibility.Collapsed;
                _tempText.Text = r.Temp + "°";
                _iconHost.Child = WeatherIcons.Create(r.Kind, r.IsDay, 26);
                _condText.Text = r.Text;
                _hiText.Text = r.Hi + "°";
                _loText.Text = r.Lo + "°";
                _hiLoPanel.Visibility = Visibility.Visible;
                SetBg(r.Kind, r.IsDay);

                _hourGrid.Children.Clear();
                foreach (var h in r.Hours)
                {
                    var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    sp.Children.Add(MakeText(h.Label, 12, 0.75));
                    var ic = WeatherIcons.Create(h.Kind, h.IsDay, 24);
                    ic.Margin = new Thickness(0, 6, 0, 6);
                    sp.Children.Add(ic);
                    sp.Children.Add(MakeText(h.Temp + "°", 15));
                    _hourGrid.Children.Add(sp);
                }

                _dayList.Children.Clear();
                if (r.Days.Count > 0)
                {
                    int min = r.Days.Min(d => d.Lo);
                    int max = r.Days.Max(d => d.Hi);
                    foreach (var d in r.Days) _dayList.Children.Add(MakeDayRow(d, min, max));
                }
                ApplySize();

                _lastStatus = string.Format("数据：{0} · 更新于 {1:HH:mm}", r.Source, DateTime.Now);
                _root.ToolTip = null;
                _refreshTimer.Interval = TimeSpan.FromMinutes(15);
            }
            else
            {
                if (_tempText.Text == "--°")
                {
                    _cityText.Text = "天气获取失败";
                    _locArrow.Visibility = Visibility.Collapsed;
                }
                _root.ToolTip = "获取失败（2 分钟后重试）：\n" + r.Error;
                _lastStatus = "失败：" + r.Error;
                _refreshTimer.Interval = TimeSpan.FromMinutes(2);
            }
        }

        // ---------- 后台 HTTP 数据拉取（和风天气优先 -> Open-Meteo 回退） ----------
        private static WeatherData FetchWeather(string city, double? lat, double? lon, string qHost, string qKey)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            qHost = Regex.Replace(qHost ?? "", "^https?://", "").Trim().TrimEnd('/');
            qKey = (qKey ?? "").Trim();

            var res = new WeatherData();
            try
            {
                bool auto = false;
                if (!lat.HasValue || !lon.HasValue)
                {
                    if (!string.IsNullOrWhiteSpace(city))
                    {
                        var loc = GeoLocateService.ResolveCity(city, qHost, qKey);
                        city = loc.City; lat = loc.Lat; lon = loc.Lon;
                        res.ResolvedCity = city; res.ResolvedLat = lat; res.ResolvedLon = lon;
                    }
                    else
                    {
                        var loc = GeoLocateService.LocateByIp(qHost, qKey);
                        lat = loc.Lat; lon = loc.Lon; city = loc.City;
                        auto = true;
                    }
                }

                var errs = new List<string>();
                WeatherData w = null;
                if (!string.IsNullOrEmpty(qHost) && !string.IsNullOrEmpty(qKey))
                {
                    try { w = FetchQWeather(lat.Value, lon.Value, qHost, qKey); }
                    catch (Exception ex) { errs.Add("和风天气: " + ex.Message); }
                }
                if (w == null)
                {
                    try { w = FetchOpenMeteo(lat.Value, lon.Value); }
                    catch (Exception ex) { errs.Add("Open-Meteo: " + ex.Message); }
                }
                if (w == null) throw new Exception(string.Join("\n", errs));

                w.City = city;
                w.Auto = auto;
                w.ResolvedCity = res.ResolvedCity;
                w.ResolvedLat = res.ResolvedLat;
                w.ResolvedLon = res.ResolvedLon;
                w.Ok = true;
                return w;
            }
            catch (Exception ex)
            {
                res.Ok = false;
                res.Error = ex.Message;
                return res;
            }
        }

        private static Dictionary<string, object> GetJson(string url, int timeoutSec, Dictionary<string, string> headers)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = timeoutSec * 1000;
            req.ReadWriteTimeout = timeoutSec * 1000;
            req.AutomaticDecompression = DecompressionMethods.GZip;
            req.UserAgent = "DeskWidgets/1.0 (Windows desktop widget)";
            if (headers != null)
            {
                foreach (var kv in headers) req.Headers.Add(kv.Key, kv.Value);
            }
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
                return ser.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
            }
        }

        private static int RoundI(object v) { return (int)Math.Round(Convert.ToDouble(v, CultureInfo.InvariantCulture), MidpointRounding.AwayFromZero); }

        private static Tuple<string, string> MapQWeather(string code, string text)
        {
            string kind;
            if (code == "100" || code == "150" || code == "900") kind = "clear";
            else if (code == "101" || code == "102" || code == "103" || code == "151" || code == "152" || code == "153") kind = "partly";
            else if (code == "104" || code == "154") kind = "cloudy";
            else if (code == "302" || code == "303" || code == "304") kind = "thunder";
            else if (code == "309") kind = "drizzle";
            else if (Regex.IsMatch(code, "^3\\d\\d$")) kind = "rain";
            else if (Regex.IsMatch(code, "^4\\d\\d$")) kind = "snow";
            else if (Regex.IsMatch(code, "^5\\d\\d$")) kind = "fog";
            else kind = "cloudy";
            return Tuple.Create(kind, string.IsNullOrEmpty(text) ? "—" : text);
        }

        private static Tuple<string, string> MapWmo(int code)
        {
            switch (code)
            {
                case 0: return Tuple.Create("clear", "晴");
                case 1: return Tuple.Create("clear", "大部晴朗");
                case 2: return Tuple.Create("partly", "局部多云");
                case 3: return Tuple.Create("cloudy", "阴");
                case 45: return Tuple.Create("fog", "雾");
                case 48: return Tuple.Create("fog", "雾凇");
                case 51: case 53: case 55: case 56: case 57: return Tuple.Create("drizzle", "毛毛雨");
                case 61: case 80: return Tuple.Create("rain", "小雨");
                case 63: case 81: return Tuple.Create("rain", "中雨");
                case 65: case 66: case 67: case 82: return Tuple.Create("rain", "大雨");
                case 71: case 73: case 75: case 77: case 85: case 86: return Tuple.Create("snow", "雪");
                case 95: case 96: case 99: return Tuple.Create("thunder", "雷阵雨");
                default: return Tuple.Create("cloudy", "多云");
            }
        }

        private static WeatherData FetchQWeather(double lat, double lon, string qHost, string qKey)
        {
            string la = Math.Round(lat, 2).ToString(CultureInfo.InvariantCulture);
            string lo = Math.Round(lon, 2).ToString(CultureInfo.InvariantCulture);
            var hdr = new Dictionary<string, string> { { "X-QW-Api-Key", qKey } };
            string b = "https://" + qHost + "/weather/v1";

            var cur = GetJson(b + "/current/" + la + "/" + lo + "?lang=zh&localTime=true", 10, hdr);
            var hr = GetJson(b + "/hourly/" + la + "/" + lo + "?hours=24&lang=zh&localTime=true", 10, hdr);
            var dy = GetJson(b + "/daily/" + la + "/" + lo + "?days=7&lang=zh&localTime=true", 10, hdr);

            var dayList = (dy["days"] as ArrayList ?? new ArrayList()).OfType<Dictionary<string, object>>().ToList();
            var sunMap = new Dictionary<string, Tuple<DateTimeOffset, DateTimeOffset>>();
            foreach (var d in dayList)
            {
                var astro = d.ContainsKey("astro") ? d["astro"] as Dictionary<string, object> : null;
                if (astro != null && astro.ContainsKey("sunrise") && astro.ContainsKey("sunset") && astro["sunrise"] != null && astro["sunset"] != null)
                {
                    var rise = DateTimeOffset.Parse(Convert.ToString(astro["sunrise"]), CultureInfo.InvariantCulture);
                    var set = DateTimeOffset.Parse(Convert.ToString(astro["sunset"]), CultureInfo.InvariantCulture);
                    sunMap[rise.DateTime.ToString("yyyy-MM-dd")] = Tuple.Create(rise, set);
                }
            }

            Func<DateTimeOffset, bool> isDayFn = t =>
            {
                Tuple<DateTimeOffset, DateTimeOffset> s;
                if (sunMap.TryGetValue(t.DateTime.ToString("yyyy-MM-dd"), out s))
                    return t >= s.Item1 && t < s.Item2;
                return t.DateTime.Hour >= 6 && t.DateTime.Hour < 18;
            };

            var curTime = DateTimeOffset.Parse(Convert.ToString(cur["validTime"]), CultureInfo.InvariantCulture);
            string todayKey = curTime.DateTime.ToString("yyyy-MM-dd");
            var curCond = (Dictionary<string, object>)cur["condition"];
            var cm = MapQWeather(Convert.ToString(curCond["code"]), Convert.ToString(curCond["text"]));
            var curTemp = ((Dictionary<string, object>)cur["temperature"])["value"];

            var todayObj = dayList.FirstOrDefault(d => DateTimeOffset.Parse(Convert.ToString(d["forecastStartTime"]), CultureInfo.InvariantCulture).DateTime.ToString("yyyy-MM-dd") == todayKey)
                           ?? dayList.FirstOrDefault();

            var res = new WeatherData
            {
                Temp = RoundI(curTemp),
                Kind = cm.Item1,
                Text = cm.Item2,
                IsDay = isDayFn(curTime),
                Hi = todayObj != null ? RoundI(((Dictionary<string, object>)todayObj["temperatureMax"])["value"]) : RoundI(curTemp),
                Lo = todayObj != null ? RoundI(((Dictionary<string, object>)todayObj["temperatureMin"])["value"]) : RoundI(curTemp),
                Source = "和风天气"
            };

            res.Hours.Add(new HourItem { Label = "现在", Kind = res.Kind, IsDay = res.IsDay, Temp = res.Temp });
            foreach (var h in (hr["hours"] as ArrayList ?? new ArrayList()).OfType<Dictionary<string, object>>())
            {
                if (res.Hours.Count >= 6) break;
                var ht = DateTimeOffset.Parse(Convert.ToString(h["forecastTime"]), CultureInfo.InvariantCulture);
                if (ht <= curTime) continue;
                var hc = (Dictionary<string, object>)h["condition"];
                var hm = MapQWeather(Convert.ToString(hc["code"]), Convert.ToString(hc["text"]));
                res.Hours.Add(new HourItem
                {
                    Label = ht.DateTime.Hour + "时",
                    Kind = hm.Item1,
                    IsDay = isDayFn(ht),
                    Temp = RoundI(((Dictionary<string, object>)h["temperature"])["value"])
                });
            }

            foreach (var d in dayList)
            {
                if (res.Days.Count >= 5) break;
                var dt = DateTimeOffset.Parse(Convert.ToString(d["forecastStartTime"]), CultureInfo.InvariantCulture).DateTime;
                if (string.CompareOrdinal(dt.ToString("yyyy-MM-dd"), todayKey) <= 0) continue;
                string code = "101";
                var daytime = d.ContainsKey("daytime") ? d["daytime"] as Dictionary<string, object> : null;
                if (daytime != null && daytime.ContainsKey("condition") && daytime["condition"] is Dictionary<string, object>)
                    code = Convert.ToString(((Dictionary<string, object>)daytime["condition"])["code"]);
                var dm = MapQWeather(code, "");
                res.Days.Add(new DayItem
                {
                    Label = WeekNames[(int)dt.DayOfWeek],
                    Kind = dm.Item1,
                    Lo = RoundI(((Dictionary<string, object>)d["temperatureMin"])["value"]),
                    Hi = RoundI(((Dictionary<string, object>)d["temperatureMax"])["value"])
                });
            }

            return res;
        }

        private static WeatherData FetchOpenMeteo(double lat, double lon)
        {
            string url = string.Format(CultureInfo.InvariantCulture,
                "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}" +
                "&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day" +
                "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=7",
                lat, lon);
            var d = GetJson(url, 8, null);
            var cur = (Dictionary<string, object>)d["current"];
            var hourly = (Dictionary<string, object>)d["hourly"];
            var daily = (Dictionary<string, object>)d["daily"];

            var cm = MapWmo(Convert.ToInt32(cur["weather_code"]));
            var dMax = (ArrayList)daily["temperature_2m_max"];
            var dMin = (ArrayList)daily["temperature_2m_min"];
            var dCode = (ArrayList)daily["weather_code"];
            var dTime = (ArrayList)daily["time"];

            var res = new WeatherData
            {
                Temp = RoundI(cur["temperature_2m"]),
                Kind = cm.Item1,
                Text = cm.Item2,
                IsDay = Convert.ToInt32(cur["is_day"]) == 1,
                Hi = RoundI(dMax[0]),
                Lo = RoundI(dMin[0]),
                Source = "Open-Meteo"
            };

            res.Hours.Add(new HourItem { Label = "现在", Kind = res.Kind, IsDay = res.IsDay, Temp = res.Temp });
            var hTime = (ArrayList)hourly["time"];
            var hTemp = (ArrayList)hourly["temperature_2m"];
            var hCode = (ArrayList)hourly["weather_code"];
            var hDay = (ArrayList)hourly["is_day"];
            string curT = Convert.ToString(cur["time"]);

            int start = hTime.Count;
            for (int i = 0; i < hTime.Count; i++)
            {
                if (string.CompareOrdinal(Convert.ToString(hTime[i]), curT) > 0) { start = i; break; }
            }
            for (int i = start; i < Math.Min(start + 5, hTime.Count); i++)
            {
                var hm = MapWmo(Convert.ToInt32(hCode[i]));
                int hrNum = int.Parse(Convert.ToString(hTime[i]).Substring(11, 2));
                res.Hours.Add(new HourItem
                {
                    Label = hrNum + "时",
                    Kind = hm.Item1,
                    IsDay = Convert.ToInt32(hDay[i]) == 1,
                    Temp = RoundI(hTemp[i])
                });
            }

            for (int i = 1; i < Math.Min(6, dTime.Count); i++)
            {
                var date = DateTime.ParseExact(Convert.ToString(dTime[i]).Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var dm = MapWmo(Convert.ToInt32(dCode[i]));
                res.Days.Add(new DayItem
                {
                    Label = WeekNames[(int)date.DayOfWeek],
                    Kind = dm.Item1,
                    Lo = RoundI(dMin[i]),
                    Hi = RoundI(dMax[i])
                });
            }

            return res;
        }
    }
}
