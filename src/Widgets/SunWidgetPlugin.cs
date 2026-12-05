using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class SunWidgetPlugin : IWidgetPlugin
    {
        public string TypeId { get { return "sun"; } }
        public string DisplayName { get { return "太阳位置（3D 光影）"; } }
        public string Description { get { return "Sunlitt 风格 3D 圆角白方块与实时物理投影，支持桌面固定朝向与滚轮预览全天光影"; } }
        public string Category { get { return "天文与光照"; } }
        public string AccentHex { get { return "#FFF5A623"; } }
        public string DefaultSize { get { return "medium"; } }

        public IList<SizeOption> Sizes
        {
            get
            {
                return new List<SizeOption>
                {
                    new SizeOption("small", "小尺寸 (276×296)"),
                    new SizeOption("medium", "标准尺寸 (344×372)"),
                    new SizeOption("large", "大尺寸 (420×454)")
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
            // 默认使用 IP 自动定位（启动后异步解析真实所在城市与坐标）
            cfg.Set("City", "");
            cfg.Set("Lat", 39.9042);
            cfg.Set("Lon", 116.4074);
            cfg.Set("Heading", 180.0);
            cfg.Set("ShowCompass", true);
            cfg.Set("AutoLocate", true);
            return cfg;
        }

        public string GetInstanceTitle(WidgetInstanceConfig cfg)
        {
            string city = cfg.GetBool("AutoLocate", false) ? (string.IsNullOrWhiteSpace(cfg.GetString("City")) ? "IP自动定位" : cfg.GetString("City") + " · 自动") : cfg.GetString("City", "北京");
            int hdg = (int)Math.Round(((cfg.GetDouble("Heading", 180.0) % 360.0) + 360.0) % 360.0);
            return string.Format("太阳位置 · {0} ({1}° {2})", city, hdg, SolarMath.CardinalName(hdg));
        }

        public IWidgetView CreateView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenManager, Action onOpenSettings)
        {
            return new SunWidgetView(cfg, onConfigChanged, onOpenSettings);
        }

        public FrameworkElement CreateGalleryPreview()
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(14),
                Height = 96,
                ClipToBounds = true,
                Background = new LinearGradientBrush(
                    (Color)ColorConverter.ConvertFromString("#FFFEAA2A"),
                    (Color)ColorConverter.ConvertFromString("#FFFFE33C"),
                    90.0)
            };
            b.SizeChanged += (s, e) =>
            {
                if (b.ActualWidth > 0 && b.ActualHeight > 0)
                    b.Clip = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), 14, 14);
            };
            var img = new Image { Stretch = Stretch.UniformToFill };
            byte[] px = SunSceneRenderer.Render(310, 96, 0.48, 225.0, 24.0, 180.0);
            var wb = new WriteableBitmap(310, 96, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, 310, 96), px, 310 * 4, 0);
            img.Source = wb;

            var g = new Grid();
            g.Children.Add(img);
            var pill = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 8, 8),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                Padding = new Thickness(7, 2, 7, 2),
                Child = new TextBlock { Text = "180° 南", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(40, 30, 10)) }
            };
            g.Children.Add(pill);
            b.Child = g;
            return b;
        }

        public bool ShowSettingsDialog(WidgetInstanceConfig cfg, Window owner)
        {
            var dlg = new Window
            {
                Title = "太阳位置设置",
                Width = 350,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                FontFamily = new FontFamily("Segoe UI Variable Text, Microsoft YaHei UI")
            };
            if (owner != null && owner.IsVisible) dlg.Owner = owner;

            var sp = new StackPanel { Margin = new Thickness(18) };
            sp.Children.Add(new TextBlock { Text = "城市名（输入城市后可点右侧「查坐标」，或用下方和风 IP 自动定位）", FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            var cityRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            cityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            cityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var cityBox = new TextBox { Text = cfg.GetString("City", ""), FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4) };
            cityRow.Children.Add(cityBox);
            var lookupBtn = new Button { Content = "查坐标", Padding = new Thickness(10, 4, 10, 4) };
            Grid.SetColumn(lookupBtn, 2);
            cityRow.Children.Add(lookupBtn);
            sp.Children.Add(cityRow);

            var coordGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            coordGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            coordGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            coordGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var latSp = new StackPanel();
            latSp.Children.Add(new TextBlock { Text = "纬度 (Lat)", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var latBox = new TextBox { Text = cfg.GetDouble("Lat", 39.9042).ToString("0.#####", CultureInfo.InvariantCulture), FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4) };
            latSp.Children.Add(latBox);
            coordGrid.Children.Add(latSp);

            var lonSp = new StackPanel();
            lonSp.Children.Add(new TextBlock { Text = "经度 (Lon)", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
            var lonBox = new TextBox { Text = cfg.GetDouble("Lon", 116.4074).ToString("0.#####", CultureInfo.InvariantCulture), FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4) };
            lonSp.Children.Add(lonBox);
            Grid.SetColumn(lonSp, 2);
            coordGrid.Children.Add(lonSp);
            sp.Children.Add(coordGrid);

            var autoChk = new CheckBox { Content = "启用和风 IP 自动定位（启动与刷新时自动获取真实所在城市）", IsChecked = cfg.GetBool("AutoLocate", false), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(autoChk);

            lookupBtn.Click += (s, e) =>
            {
                string name = cityBox.Text.Trim();
                if (string.IsNullOrEmpty(name)) return;
                lookupBtn.IsEnabled = false;
                lookupBtn.Content = "查询中…";
                var creds = GeoLocateService.ResolveQWeatherCreds(cfg);
                Task.Run(() => GeoLocateService.ResolveCity(name, creds.Item1, creds.Item2)).ContinueWith(t =>
                {
                    dlg.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        lookupBtn.IsEnabled = true;
                        lookupBtn.Content = "查坐标";
                        if (t.IsFaulted)
                        {
                            MessageBox.Show("查询失败：" + t.Exception.GetBaseException().Message, "提示");
                        }
                        else
                        {
                            cityBox.Text = t.Result.City;
                            latBox.Text = t.Result.Lat.ToString("0.#####", CultureInfo.InvariantCulture);
                            lonBox.Text = t.Result.Lon.ToString("0.#####", CultureInfo.InvariantCulture);
                            autoChk.IsChecked = false;
                        }
                    }));
                });
            };

            sp.Children.Add(new TextBlock { Text = "电脑屏幕朝向角度（0°=正北，90°=正东，180°=正南，270°=正西）", FontSize = 12, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            var hdgBox = new TextBox { Text = cfg.GetDouble("Heading", 180.0).ToString("0.#", CultureInfo.InvariantCulture), FontSize = 13.5, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
            sp.Children.Add(hdgBox);

            var compassChk = new CheckBox { Content = "显示方位标记（东 / 南 / 西 / 北）", IsChecked = cfg.GetBool("ShowCompass", true), Margin = new Thickness(0, 0, 0, 14) };
            sp.Children.Add(compassChk);

            var btnRow = new Grid();
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ipBtn = new Button { Content = "和风 IP 定位", Padding = new Thickness(10, 5, 10, 5) };
            ipBtn.Click += (s, e) =>
            {
                ipBtn.IsEnabled = false;
                ipBtn.Content = "定位中…";
                var creds = GeoLocateService.ResolveQWeatherCreds(cfg);
                Task.Run(() => GeoLocateService.LocateByIp(creds.Item1, creds.Item2)).ContinueWith(t =>
                {
                    dlg.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ipBtn.IsEnabled = true;
                        ipBtn.Content = "和风 IP 定位";
                        if (t.IsFaulted)
                        {
                            MessageBox.Show("定位失败：" + t.Exception.GetBaseException().Message, "提示");
                        }
                        else
                        {
                            cityBox.Text = t.Result.City;
                            latBox.Text = t.Result.Lat.ToString("0.#####", CultureInfo.InvariantCulture);
                            lonBox.Text = t.Result.Lon.ToString("0.#####", CultureInfo.InvariantCulture);
                            autoChk.IsChecked = true;
                        }
                    }));
                });
            };
            btnRow.Children.Add(ipBtn);

            bool saved = false;
            var okBtn = new Button { Content = "保存", Width = 68, Padding = new Thickness(0, 5, 0, 5), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            okBtn.Click += (s, e) =>
            {
                double latV, lonV, hdgV;
                if (!double.TryParse(latBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out latV) || latV < -90 || latV > 90)
                { MessageBox.Show("请输入有效纬度（-90 到 90）", "提示"); return; }
                if (!double.TryParse(lonBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lonV) || lonV < -180 || lonV > 180)
                { MessageBox.Show("请输入有效经度（-180 到 180）", "提示"); return; }
                if (!double.TryParse(hdgBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hdgV))
                { MessageBox.Show("请输入有效朝向角度（0 到 360）", "提示"); return; }

                cfg.Set("City", string.IsNullOrWhiteSpace(cityBox.Text) ? "北京" : cityBox.Text.Trim());
                cfg.Set("Lat", latV);
                cfg.Set("Lon", lonV);
                cfg.Set("Heading", ((hdgV % 360.0) + 360.0) % 360.0);
                cfg.Set("ShowCompass", compassChk.IsChecked == true);
                cfg.Set("AutoLocate", autoChk.IsChecked == true);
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

    internal struct SolarPos { public double AzimuthDeg, ElevationDeg, TrueElevDeg; }
    internal struct SolarDayEvents { public bool HasSunrise, HasSunset; public DateTime Sunrise, Sunset, SolarNoon; public double NoonElevationDeg; }
    internal struct Projected2D { public double X, Y; }

    internal static class SolarMath
    {
        private const double D2R = Math.PI / 180.0;
        private const double R2D = 180.0 / Math.PI;

        public static SolarPos Compute(DateTimeOffset dto, double latDeg, double lonDeg)
        {
            DateTime utc = dto.UtcDateTime;
            DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            double jd = (utc - epoch).TotalDays + 2440587.5;
            double T = (jd - 2451545.0) / 36525.0;

            double L0 = Mod360(280.46646 + T * (36000.76983 + T * 0.0003032));
            double M = 357.52911 + T * (35999.05029 - 0.0001537 * T);
            double Mr = M * D2R;
            double e = 0.016708634 - T * (0.000042037 + 0.0000001267 * T);

            double C = Math.Sin(Mr) * (1.914602 - T * (0.004817 + 0.000014 * T))
                     + Math.Sin(2.0 * Mr) * (0.019993 - 0.000101 * T)
                     + Math.Sin(3.0 * Mr) * 0.000289;

            double trueLon = L0 + C;
            double omega = (125.04 - 1934.136 * T) * D2R;
            double lambda = (trueLon - 0.00569 - 0.00478 * Math.Sin(omega)) * D2R;

            double eps0 = 23.0 + (26.0 + (21.448 - T * (46.815 + T * (0.00059 - T * 0.001813))) / 60.0) / 60.0;
            double eps = (eps0 + 0.00256 * Math.Cos(omega)) * D2R;
            double decl = Math.Asin(Clamp(Math.Sin(eps) * Math.Sin(lambda), -1.0, 1.0));

            double y = Math.Tan(eps * 0.5); y *= y;
            double L0r = L0 * D2R;
            double eot = 4.0 * R2D * (y * Math.Sin(2.0 * L0r) - 2.0 * e * Math.Sin(Mr) + 4.0 * e * y * Math.Sin(Mr) * Math.Cos(2.0 * L0r) - 0.5 * y * y * Math.Sin(4.0 * L0r) - 1.25 * e * e * Math.Sin(2.0 * Mr));

            double tst = ((utc.TimeOfDay.TotalMinutes + eot + 4.0 * lonDeg) % 1440.0 + 1440.0) % 1440.0;
            double ha = (tst * 0.25 - 180.0) * D2R;
            double lat = latDeg * D2R;

            double cosZ = Clamp(Math.Sin(lat) * Math.Sin(decl) + Math.Cos(lat) * Math.Cos(decl) * Math.Cos(ha), -1.0, 1.0);
            double trueElev = 90.0 - Math.Acos(cosZ) * R2D;

            double refr = 0.0;
            if (trueElev > 85.0) refr = 0.0;
            else if (trueElev > 5.0) { double te = Math.Tan(trueElev * D2R); refr = (58.1 / te - 0.07 / (te * te * te) + 0.000086 / Math.Pow(te, 5)) / 3600.0; }
            else if (trueElev > -0.575) refr = (1735.0 + trueElev * (-518.2 + trueElev * (103.4 + trueElev * (-12.79 + trueElev * 0.711)))) / 3600.0;
            else refr = -20.772 / Math.Tan(trueElev * D2R) / 3600.0;

            double azDeg = Mod360(Math.Atan2(Math.Sin(ha), Math.Cos(ha) * Math.Sin(lat) - Math.Tan(decl) * Math.Cos(lat)) * R2D + 180.0);
            return new SolarPos { AzimuthDeg = azDeg, ElevationDeg = trueElev + refr, TrueElevDeg = trueElev };
        }

        public static SolarDayEvents ComputeDayEvents(DateTime localDate, TimeSpan offset, double latDeg, double lonDeg)
        {
            DateTime dayStart = new DateTime(localDate.Year, localDate.Month, localDate.Day, 0, 0, 0);
            var ev = new SolarDayEvents();
            double bestEl = -999.0; int bestMin = 720;
            double prevEl = Compute(new DateTimeOffset(dayStart, offset), latDeg, lonDeg).TrueElevDeg + 0.833;
            for (int m = 2; m <= 1440; m += 2)
            {
                double el = Compute(new DateTimeOffset(dayStart.AddMinutes(m), offset), latDeg, lonDeg).TrueElevDeg;
                double elRise = el + 0.833;
                if (el > bestEl) { bestEl = el; bestMin = m; }
                if (!ev.HasSunrise && prevEl < 0.0 && elRise >= 0.0) { ev.HasSunrise = true; ev.Sunrise = dayStart.AddMinutes(m - 2 + 2.0 * (-prevEl / (elRise - prevEl))); }
                if (!ev.HasSunset && prevEl >= 0.0 && elRise < 0.0) { ev.HasSunset = true; ev.Sunset = dayStart.AddMinutes(m - 2 + 2.0 * (prevEl / (prevEl - elRise))); }
                prevEl = elRise;
            }
            ev.SolarNoon = dayStart.AddMinutes(bestMin);
            ev.NoonElevationDeg = bestEl;
            return ev;
        }

        public static string CardinalName(double deg)
        {
            string[] names = { "北", "东北", "东", "东南", "南", "西南", "西", "西北" };
            return names[(int)Math.Floor((Mod360(deg) + 22.5) / 45.0) % 8];
        }

        private static double Mod360(double x) { double r = x % 360.0; return r < 0 ? r + 360.0 : r; }
        private static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }

    internal static class SunSceneRenderer
    {
        private struct Vec3
        {
            public double X, Y, Z;
            public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static Vec3 operator *(Vec3 a, double s) { return new Vec3(a.X * s, a.Y * s, a.Z * s); }
            public static double Dot(Vec3 a, Vec3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
            public static Vec3 Cross(Vec3 a, Vec3 b) { return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
            public Vec3 Normalized() { double l = Math.Sqrt(X * X + Y * Y + Z * Z); return l > 1e-12 ? new Vec3(X / l, Y / l, Z / l) : new Vec3(0, 0, 1); }
        }

        private static readonly Vec3 CamPos = new Vec3(0.0, -2.05, 6.35);
        private static readonly Vec3 CamTarget = new Vec3(0.0, 0.0, 0.28);
        private const double FocalLen = 2.65;
        private const double BoxHalfXY = 0.44, BoxHalfZ = 0.44, BoxRadius = 0.21, BoxCenterZ = 0.44;

        private static void GetCameraBasis(out Vec3 fwd, out Vec3 right, out Vec3 up)
        {
            fwd = (CamTarget - CamPos).Normalized();
            right = Vec3.Cross(fwd, new Vec3(0.0, 1.0, 0.0)).Normalized();
            up = Vec3.Cross(right, fwd).Normalized();
        }

        public static Projected2D ProjectWorld(double wx, double wy, double wz, double width, double height, double centerYFrac)
        {
            Vec3 fwd, right, up;
            GetCameraBasis(out fwd, out right, out up);
            Vec3 rel = new Vec3(wx, wy, wz) - CamPos;
            double z = Vec3.Dot(rel, fwd);
            double sx = (Vec3.Dot(rel, right) / z) * FocalLen;
            double sy = (Vec3.Dot(rel, up) / z) * FocalLen;
            double scale = Math.Min(width, height) * 0.5;
            return new Projected2D { X = width * 0.5 + sx * scale, Y = height * centerYFrac - sy * scale };
        }

        private static double SdRoundBox(Vec3 p, double cosA, double sinA)
        {
            double lx = p.X * cosA - p.Y * sinA;
            double ly = p.X * sinA + p.Y * cosA;
            double lz = p.Z - BoxCenterZ;
            double b = BoxHalfXY - BoxRadius;
            double qx = Math.Abs(lx) - b, qy = Math.Abs(ly) - b, qz = Math.Abs(lz) - b;
            double ox = qx > 0 ? qx : 0, oy = qy > 0 ? qy : 0, oz = qz > 0 ? qz : 0;
            return Math.Sqrt(ox * ox + oy * oy + oz * oz) + Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0.0) - BoxRadius;
        }

        private static Vec3 CalcNormal(Vec3 p, double cosA, double sinA)
        {
            const double e = 0.0015;
            return new Vec3(
                SdRoundBox(new Vec3(p.X + e, p.Y, p.Z), cosA, sinA) - SdRoundBox(new Vec3(p.X - e, p.Y, p.Z), cosA, sinA),
                SdRoundBox(new Vec3(p.X, p.Y + e, p.Z), cosA, sinA) - SdRoundBox(new Vec3(p.X, p.Y - e, p.Z), cosA, sinA),
                SdRoundBox(new Vec3(p.X, p.Y, p.Z + e), cosA, sinA) - SdRoundBox(new Vec3(p.X, p.Y, p.Z - e), cosA, sinA)).Normalized();
        }

        private static double CastShadow(Vec3 ro, Vec3 rd, double cosA, double sinA)
        {
            double res = 1.0, t = 0.015;
            for (int i = 0; i < 42; i++)
            {
                Vec3 p = ro + rd * t;
                if (p.Z > BoxHalfZ * 2.0 + 0.12 && rd.Z > 0.0) break;
                double d = SdRoundBox(p, cosA, sinA);
                if (d < 0.0012) return 0.0;
                double pen = 28.0 * d / t;
                if (pen < res) res = pen;
                t += d < 0.02 ? 0.02 : d;
                if (t > 16.0) break;
            }
            return Clamp01(res);
        }

        private static bool HitSphere(Vec3 ro, Vec3 rd, double r)
        {
            Vec3 oc = new Vec3(ro.X, ro.Y, ro.Z - BoxCenterZ);
            double b = Vec3.Dot(oc, rd);
            return b * b - (Vec3.Dot(oc, oc) - r * r) >= 0.0;
        }

        private static void Lerp(double[] a, double[] b, double t, out double r, out double g, out double bl)
        {
            t = Clamp01(t);
            r = a[0] + (b[0] - a[0]) * t; g = a[1] + (b[1] - a[1]) * t; bl = a[2] + (b[2] - a[2]) * t;
        }

        private static void GetPalette(double elevDeg, out double[] topC, out double[] midC, out double[] botC, out double[] shTint, out double shAlpha, out double dayFactor, out double nightFactor)
        {
            double[] nightTop = { 0.045, 0.075, 0.155 }, nightMid = { 0.078, 0.125, 0.245 }, nightBot = { 0.120, 0.185, 0.340 };
            double[] twiTop = { 0.240, 0.205, 0.410 }, twiMid = { 0.630, 0.340, 0.380 }, twiBot = { 0.910, 0.540, 0.310 };
            double[] goldTop = { 0.935, 0.480, 0.165 }, goldMid = { 0.985, 0.675, 0.180 }, goldBot = { 1.000, 0.825, 0.275 };
            double[] sunTop = { 0.996, 0.665, 0.165 }, sunMid = { 1.000, 0.805, 0.175 }, sunBot = { 1.000, 0.892, 0.235 };
            double[] noonTop = { 0.992, 0.725, 0.215 }, noonMid = { 1.000, 0.845, 0.265 }, noonBot = { 1.000, 0.920, 0.380 };

            topC = new double[3]; midC = new double[3]; botC = new double[3];
            if (elevDeg <= -11.0) { topC = nightTop; midC = nightMid; botC = nightBot; }
            else if (elevDeg <= -3.0) { double t = SmoothStep(-11.0, -3.0, elevDeg); Lerp(nightTop, twiTop, t, out topC[0], out topC[1], out topC[2]); Lerp(nightMid, twiMid, t, out midC[0], out midC[1], out midC[2]); Lerp(nightBot, twiBot, t, out botC[0], out botC[1], out botC[2]); }
            else if (elevDeg <= 4.0) { double t = SmoothStep(-3.0, 4.0, elevDeg); Lerp(twiTop, goldTop, t, out topC[0], out topC[1], out topC[2]); Lerp(twiMid, goldMid, t, out midC[0], out midC[1], out midC[2]); Lerp(twiBot, goldBot, t, out botC[0], out botC[1], out botC[2]); }
            else if (elevDeg <= 22.0) { double t = SmoothStep(4.0, 22.0, elevDeg); Lerp(goldTop, sunTop, t, out topC[0], out topC[1], out topC[2]); Lerp(goldMid, sunMid, t, out midC[0], out midC[1], out midC[2]); Lerp(goldBot, sunBot, t, out botC[0], out botC[1], out botC[2]); }
            else { double t = SmoothStep(22.0, 68.0, elevDeg); Lerp(sunTop, noonTop, t, out topC[0], out topC[1], out topC[2]); Lerp(sunMid, noonMid, t, out midC[0], out midC[1], out midC[2]); Lerp(sunBot, noonBot, t, out botC[0], out botC[1], out botC[2]); }

            dayFactor = SmoothStep(-4.5, 2.0, elevDeg);
            nightFactor = 1.0 - SmoothStep(-9.0, -2.0, elevDeg);

            double[] shGold = { 0.490, 0.300, 0.080 }, shDay = { 0.545, 0.405, 0.075 }, shNight = { 0.040, 0.060, 0.130 };
            double sr, sg, sb;
            Lerp(shGold, shDay, SmoothStep(2.0, 20.0, elevDeg), out sr, out sg, out sb);
            Lerp(shNight, new[] { sr, sg, sb }, dayFactor, out sr, out sg, out sb);
            shTint = new[] { sr, sg, sb };
            shAlpha = 0.62 * SmoothStep(-1.5, 4.5, elevDeg);
        }

        public static byte[] Render(int width, int height, double centerYFrac, double sunAzDeg, double sunElevDeg, double headingDeg)
        {
            byte[] buf = new byte[width * height * 4];
            Vec3 fwd, right, up;
            GetCameraBasis(out fwd, out right, out up);

            double relAz = (sunAzDeg - headingDeg) * Math.PI / 180.0;
            double sunDirX = Math.Sin(relAz), sunDirY = Math.Cos(relAz);

            double lightEl = Math.Max(sunElevDeg, 6.0) * Math.PI / 180.0;
            Vec3 sunLightDir = new Vec3(Math.Cos(lightEl) * sunDirX, Math.Cos(lightEl) * sunDirY, Math.Sin(lightEl)).Normalized();

            double shadowEl = Math.Max(sunElevDeg, 8.5) * Math.PI / 180.0;
            Vec3 shadowRayDir = new Vec3(Math.Cos(shadowEl) * sunDirX, Math.Cos(shadowEl) * sunDirY, Math.Sin(shadowEl)).Normalized();

            double cubePhi = -headingDeg * Math.PI / 180.0;
            double cosA = Math.Cos(cubePhi), sinA = Math.Sin(cubePhi);

            double[] topC, midC, botC, shTint;
            double shAlpha, dayFactor, nightFactor;
            GetPalette(sunElevDeg, out topC, out midC, out botC, out shTint, out shAlpha, out dayFactor, out nightFactor);

            double scale = Math.Min(width, height) * 0.5, halfW = width * 0.5, centerY = height * centerYFrac;
            double[] subOx = { -0.25, 0.25, -0.25, 0.25 }, subOy = { -0.25, -0.25, 0.25, 0.25 };

            Parallel.For(0, height, py =>
            {
                int rowOff = py * width * 4;
                double vFrac = (double)py / (height - 1);
                double bgR, bgG, bgB;
                if (vFrac < 0.52) Lerp(topC, midC, vFrac / 0.52, out bgR, out bgG, out bgB);
                else Lerp(midC, botC, (vFrac - 0.52) / 0.48, out bgR, out bgG, out bgB);

                for (int px = 0; px < width; px++)
                {
                    double sx0 = (px + 0.5 - halfW) / scale, sy0 = (centerY - (py + 0.5)) / scale;
                    double glow = Clamp01((sx0 * sunDirX + sy0 * sunDirY) * 0.35 + 0.35) * 0.055 * dayFactor;
                    double baseR = Clamp01(bgR + glow), baseG = Clamp01(bgG + glow * 0.90), baseB = Clamp01(bgB + glow * 0.45);
                    if (nightFactor > 0.05)
                    {
                        double star = StarSparkle(px, py) * nightFactor;
                        baseR = Clamp01(baseR + star * 0.85); baseG = Clamp01(baseG + star * 0.90); baseB = Clamp01(baseB + star);
                    }

                    Vec3 centerRd = (fwd * FocalLen + right * sx0 + up * sy0).Normalized();
                    bool nearBox = HitSphere(CamPos, centerRd, 0.92);
                    int samples = nearBox ? 4 : 1;
                    double accR = 0, accG = 0, accB = 0;

                    for (int s = 0; s < samples; s++)
                    {
                        double sx = nearBox ? (px + 0.5 + subOx[s] - halfW) / scale : sx0;
                        double sy = nearBox ? (centerY - (py + 0.5 + subOy[s])) / scale : sy0;
                        Vec3 rd = nearBox ? (fwd * FocalLen + right * sx + up * sy).Normalized() : centerRd;
                        double tGround = -CamPos.Z / rd.Z;
                        bool hitCube = false; double tCube = tGround;

                        if (nearBox)
                        {
                            double t = 4.2;
                            for (int i = 0; i < 40; i++)
                            {
                                double d = SdRoundBox(CamPos + rd * t, cosA, sinA);
                                if (d < 0.0008) { hitCube = true; tCube = t; break; }
                                t += d; if (t > tGround) break;
                            }
                        }

                        double r, g, b;
                        if (hitCube)
                        {
                            Vec3 p = CamPos + rd * tCube;
                            Vec3 n = CalcNormal(p, cosA, sinA);
                            Vec3 viewDir = new Vec3(-rd.X, -rd.Y, -rd.Z);
                            double ndl = Vec3.Dot(n, sunLightDir);
                            double direct = Math.Pow(Clamp01((ndl + 0.28) / 1.28), 0.92);
                            double skyHemi = 0.5 + 0.5 * n.Z;
                            double spec = Math.Pow(Clamp01(Vec3.Dot(n, (sunLightDir + viewDir).Normalized())), 28.0) * 0.14 * dayFactor;
                            double gProx = 1.0 - SmoothStep(0.0, 0.26, p.Z);
                            double baseAO = 1.0 - 0.16 * gProx * (1.0 - Math.Max(n.Z, 0.0));
                            double bounce = gProx * (1.0 - Math.Max(n.Z, 0.0)) * 0.20 * dayFactor;

                            double nShade = (0.30 + 0.24 * skyHemi + 0.10 * Clamp01(ndl)) * baseAO;
                            double nR = nShade * 0.74, nG = nShade * 0.82, nB = nShade * 0.98;

                            if (dayFactor > 0.01)
                            {
                                double dShade = (0.62 + 0.36 * direct + 0.12 * skyHemi) * baseAO;
                                double dR = Math.Min(1.0, dShade * 0.995 + spec + bgR * bounce);
                                double dG = Math.Min(1.0, dShade * 0.995 + spec + bgG * bounce);
                                double dB = Math.Min(1.0, dShade * 1.005 + spec + bgB * bounce * 0.75);
                                r = Clamp01(nR + (dR - nR) * dayFactor);
                                g = Clamp01(nG + (dG - nG) * dayFactor);
                                b = Clamp01(nB + (dB - nB) * dayFactor);
                            }
                            else { r = Clamp01(nR); g = Clamp01(nG); b = Clamp01(nB); }
                        }
                        else
                        {
                            Vec3 gp = CamPos + rd * tGround; gp.Z = 0.001;
                            double distBox = SdRoundBox(gp, cosA, sinA);
                            double ao = 1.0 - 0.26 * Math.Exp(-Math.Max(distBox, 0.0) * 14.0);
                            double occ = 0.0;
                            if (shAlpha > 0.005 && (gp.X * sunDirX + gp.Y * sunDirY) < 0.72)
                            {
                                double vis = CastShadow(gp, shadowRayDir, cosA, sinA);
                                double dist = Math.Sqrt(gp.X * gp.X + gp.Y * gp.Y);
                                occ = (1.0 - vis) * shAlpha * (1.0 - 0.18 * SmoothStep(2.2, 5.2, dist));
                            }
                            r = baseR * ao; g = baseG * ao; b = baseB * ao;
                            if (occ > 0.001) { r = r * (1.0 - occ) + shTint[0] * occ; g = g * (1.0 - occ) + shTint[1] * occ; b = b * (1.0 - occ) + shTint[2] * occ; }
                        }
                        accR += r; accG += g; accB += b;
                    }
                    double inv = 1.0 / samples;
                    int idx = rowOff + px * 4;
                    buf[idx + 0] = (byte)Clamp255(accB * inv * 255.0);
                    buf[idx + 1] = (byte)Clamp255(accG * inv * 255.0);
                    buf[idx + 2] = (byte)Clamp255(accR * inv * 255.0);
                    buf[idx + 3] = 255;
                }
            });
            return buf;
        }

        private static double StarSparkle(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u; h ^= h >> 16;
            return (h & 4095u) > 3u ? 0.0 : 0.25 + 0.55 * ((h >> 12) & 255u) / 255.0;
        }

        private static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        private static int Clamp255(double v) { int i = (int)(v + 0.5); return i < 0 ? 0 : (i > 255 ? 255 : i); }
        private static double SmoothStep(double e0, double e1, double x) { double t = Clamp01((x - e0) / (e1 - e0)); return t * t * (3.0 - 2.0 * t); }
    }

    internal class SunWidgetView : IWidgetView
    {
        private class Preset { public int W, H, Corner; public double SunSize, PillFont, BottomFont, SubFont; }
        private static readonly Dictionary<string, Preset> Presets = new Dictionary<string, Preset>(StringComparer.OrdinalIgnoreCase)
        {
            { "small",  new Preset { W = 276, H = 296, Corner = 24, SunSize = 20, PillFont = 11.5, BottomFont = 12, SubFont = 9.5 } },
            { "medium", new Preset { W = 344, H = 372, Corner = 28, SunSize = 24, PillFont = 13.0, BottomFont = 13, SubFont = 10.5 } },
            { "large",  new Preset { W = 420, H = 454, Corner = 32, SunSize = 28, PillFont = 14.5, BottomFont = 14, SubFont = 11.5 } }
        };

        private readonly WidgetInstanceConfig _cfg;
        private readonly Action _onConfigChanged;
        private readonly Action _onOpenSettings;
        private readonly Grid _root;
        private readonly Border _cardShadow, _cardClip, _topBadge, _previewPill, _timePill, _bottomBar, _leftIconBtn, _moreBtn;
        private readonly Image _sceneImg;
        private readonly Canvas _overlayCanvas, _phaseIconCanvas;
        private readonly TextBlock _headingText, _previewLabel, _timeText, _locTitle, _subInfo;
        private readonly DispatcherTimer _timer;

        private WriteableBitmap _wb;
        private double _previewOffsetMin;
        private string _cachedDayKey;
        private SolarDayEvents _cachedEvents;
        private string _status = "";
        private bool _disposed;
        private int _geoGen;

        public FrameworkElement RootElement { get { return _root; } }
        public string StatusSummary { get { return _status; } }

        public SunWidgetView(WidgetInstanceConfig cfg, Action onConfigChanged, Action onOpenSettings)
        {
            _cfg = cfg;
            _onConfigChanged = onConfigChanged;
            _onOpenSettings = onOpenSettings;

            const string xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
      xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Margin='12'>
  <Border x:Name='CardShadow' CornerRadius='28' Background='#FFCC2D'>
    <Border.Effect>
      <DropShadowEffect BlurRadius='18' ShadowDepth='5' Direction='270' Opacity='0.32'/>
    </Border.Effect>
  </Border>
  <Border x:Name='CardClip' CornerRadius='28' ClipToBounds='True'>
    <Grid>
      <Image x:Name='SceneImg' Stretch='Fill' RenderOptions.BitmapScalingMode='HighQuality'/>
      <Canvas x:Name='OverlayCanvas' IsHitTestVisible='True'/>

      <Border x:Name='TopBadge' HorizontalAlignment='Center' VerticalAlignment='Top' Margin='0,14,0,0'
              Height='28' CornerRadius='14' Background='#66362300' Padding='10,0' Cursor='Hand'>
        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
          <Canvas Width='12' Height='12' Margin='0,0,5,0' VerticalAlignment='Center'>
            <Ellipse Width='12' Height='12' Stroke='#E6FFFFFF' StrokeThickness='1.3'/>
            <Polygon Points='6,2 8.2,6.5 6,5.3 3.8,6.5' Fill='White'/>
            <Polygon Points='6,10 7.8,6.5 6,7.4 4.2,6.5' Fill='#88FFFFFF'/>
          </Canvas>
          <TextBlock x:Name='HeadingText' Text='180° 南' FontSize='11.5' FontWeight='SemiBold'
                     Foreground='#F5FFFFFF' VerticalAlignment='Center'/>
        </StackPanel>
      </Border>

      <Border x:Name='PreviewPill' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='12,52,0,0'
              CornerRadius='12' Background='#F5FFFFFF' Padding='9,4' Cursor='Hand' Visibility='Collapsed'>
        <Border.Effect><DropShadowEffect BlurRadius='8' ShadowDepth='2' Opacity='0.16'/></Border.Effect>
        <StackPanel Orientation='Horizontal'>
          <TextBlock x:Name='PreviewLabel' Text='预览' FontSize='11.5' FontWeight='SemiBold' Foreground='#FF222222'/>
          <TextBlock Text=' · 回到现在' FontSize='11' Foreground='#FF7A5A10' Margin='2,0,0,0'/>
        </StackPanel>
      </Border>

      <Border x:Name='TimePill' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,14,12,0'
              CornerRadius='13' Background='#F6FFFFFF' Padding='10,4' Cursor='Hand'>
        <Border.Effect><DropShadowEffect BlurRadius='8' ShadowDepth='2' Opacity='0.16'/></Border.Effect>
        <TextBlock x:Name='TimeText' Text='14:46' FontFamily='Segoe UI Variable Display, Segoe UI'
                   FontSize='13.5' FontWeight='Bold' Foreground='#FF1E1E1E'/>
      </Border>

      <Border x:Name='BottomBar' HorizontalAlignment='Stretch' VerticalAlignment='Bottom'
              Margin='14,0,14,14' Height='52' CornerRadius='26' Background='#7A362502' Padding='8,0'>
        <Grid>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width='38'/>
            <ColumnDefinition Width='*'/>
            <ColumnDefinition Width='38'/>
          </Grid.ColumnDefinitions>
          <Border x:Name='LeftIconBtn' Grid.Column='0' Width='34' Height='34' CornerRadius='17'
                  Background='#30FFFFFF' HorizontalAlignment='Left' VerticalAlignment='Center' Cursor='Hand' ToolTip='点击回到当前时间'>
            <Canvas x:Name='PhaseIconCanvas' Width='18' Height='18'/>
          </Border>
          <StackPanel Grid.Column='1' VerticalAlignment='Center' HorizontalAlignment='Center'>
            <TextBlock x:Name='LocTitle' Text='正在定位…' FontSize='13' FontWeight='SemiBold' Foreground='White' HorizontalAlignment='Center' TextTrimming='CharacterEllipsis'/>
            <TextBlock x:Name='SubInfo' Text='日出 06:39 · 日落 17:07' FontSize='10.5' Foreground='#CCFFFFFF' HorizontalAlignment='Center' Margin='0,1,0,0' TextTrimming='CharacterEllipsis'/>
          </StackPanel>
          <Border x:Name='MoreBtn' Grid.Column='2' Width='34' Height='34' CornerRadius='17'
                  Background='#30FFFFFF' HorizontalAlignment='Right' VerticalAlignment='Center' Cursor='Hand' ToolTip='设置与菜单'>
            <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' VerticalAlignment='Center'>
              <Ellipse Width='3.5' Height='3.5' Fill='White' Margin='1.5,0'/>
              <Ellipse Width='3.5' Height='3.5' Fill='White' Margin='1.5,0'/>
              <Ellipse Width='3.5' Height='3.5' Fill='White' Margin='1.5,0'/>
            </StackPanel>
          </Border>
        </Grid>
      </Border>
    </Grid>
  </Border>
</Grid>";

            _root = (Grid)XamlReader.Parse(xaml);
            _cardShadow = (Border)_root.FindName("CardShadow");
            _cardClip = (Border)_root.FindName("CardClip");
            _sceneImg = (Image)_root.FindName("SceneImg");
            _overlayCanvas = (Canvas)_root.FindName("OverlayCanvas");
            _topBadge = (Border)_root.FindName("TopBadge");
            _headingText = (TextBlock)_root.FindName("HeadingText");
            _previewPill = (Border)_root.FindName("PreviewPill");
            _previewLabel = (TextBlock)_root.FindName("PreviewLabel");
            _timePill = (Border)_root.FindName("TimePill");
            _timeText = (TextBlock)_root.FindName("TimeText");
            _bottomBar = (Border)_root.FindName("BottomBar");
            _leftIconBtn = (Border)_root.FindName("LeftIconBtn");
            _phaseIconCanvas = (Canvas)_root.FindName("PhaseIconCanvas");
            _locTitle = (TextBlock)_root.FindName("LocTitle");
            _subInfo = (TextBlock)_root.FindName("SubInfo");
            _moreBtn = (Border)_root.FindName("MoreBtn");

            _topBadge.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (Math.Abs(_previewOffsetMin) > 0.01) ResetNow(); else if (_onOpenSettings != null) _onOpenSettings(); };
            _previewPill.MouseLeftButtonDown += (s, e) => { e.Handled = true; ResetNow(); };
            _leftIconBtn.MouseLeftButtonDown += (s, e) => { e.Handled = true; ResetNow(); };
            _timePill.MouseLeftButtonDown += (s, e) => { e.Handled = true; if (Math.Abs(_previewOffsetMin) > 0.01) ResetNow(); };
            _moreBtn.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                var host = Window.GetWindow(_root) as WidgetHostWindow;
                if (host != null) host.OpenContextMenuAt(_moreBtn);
            };

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _timer.Tick += (s, e) => { if (Math.Abs(_previewOffsetMin) < 0.01) Render(); };
            _timer.Start();

            ApplyConfig(cfg);
            if (_cfg.GetBool("AutoLocate", false)) StartAutoLocate();
        }

        private void StartAutoLocate()
        {
            int gen = ++_geoGen;
            var creds = GeoLocateService.ResolveQWeatherCreds(_cfg);
            Task.Run(() => GeoLocateService.LocateByIp(creds.Item1, creds.Item2)).ContinueWith(t =>
            {
                if (_disposed || gen != _geoGen || t.IsFaulted || t.Result == null) return;
                var loc = t.Result;
                _root.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_disposed || gen != _geoGen) return;
                    _cfg.Set("City", loc.City);
                    _cfg.Set("Lat", loc.Lat);
                    _cfg.Set("Lon", loc.Lon);
                    _cachedDayKey = null;
                    if (_onConfigChanged != null) _onConfigChanged();
                    Render();
                }));
            });
        }

        private Preset GetPreset()
        {
            Preset p;
            return Presets.TryGetValue(_cfg.Size ?? "medium", out p) ? p : Presets["medium"];
        }

        private void ResetNow() { _previewOffsetMin = 0; Render(); }

        public void ApplyConfig(WidgetInstanceConfig cfg)
        {
            var p = GetPreset();
            _root.Width = p.W;
            _root.Height = p.H;
            _cardShadow.CornerRadius = new CornerRadius(p.Corner);
            _cardClip.CornerRadius = new CornerRadius(p.Corner);
            _cardClip.Clip = new RectangleGeometry(new Rect(0, 0, p.W, p.H), p.Corner, p.Corner);
            _timeText.FontSize = p.PillFont;
            _locTitle.FontSize = p.BottomFont;
            _subInfo.FontSize = p.SubFont;
            _cachedDayKey = null;
            Render();
        }

        public void RefreshNow()
        {
            Render();
            if (_cfg.GetBool("AutoLocate", false)) StartAutoLocate();
        }

        public void AddCustomMenuItems(ContextMenu menu, Window ownerWindow)
        {
            var hint = new MenuItem { Header = "提示：滚轮预览全天光影，双击回到现在", IsEnabled = false };
            menu.Items.Add(hint);

            var nowItem = new MenuItem { Header = "回到当前实时时间" };
            nowItem.Click += (s, e) => ResetNow();
            menu.Items.Add(nowItem);

            var autoLocItem = new MenuItem { Header = "和风 IP 自动定位", IsCheckable = true };
            autoLocItem.Click += (s, e) =>
            {
                _cfg.Set("AutoLocate", autoLocItem.IsChecked);
                if (_onConfigChanged != null) _onConfigChanged();
                if (autoLocItem.IsChecked) StartAutoLocate();
            };
            menu.Items.Add(autoLocItem);

            var compassItem = new MenuItem { Header = "显示方位标记（东/南/西/北）", IsCheckable = true };
            compassItem.Click += (s, e) =>
            {
                _cfg.Set("ShowCompass", compassItem.IsChecked);
                if (_onConfigChanged != null) _onConfigChanged();
                Render();
            };
            menu.Items.Add(compassItem);

            menu.Opened += (s, e) =>
            {
                nowItem.Visibility = Math.Abs(_previewOffsetMin) > 0.01 ? Visibility.Visible : Visibility.Collapsed;
                autoLocItem.IsChecked = _cfg.GetBool("AutoLocate", false);
                compassItem.IsChecked = _cfg.GetBool("ShowCompass", true);
            };
        }

        public void OnHostDoubleClick() { ResetNow(); }

        public void OnHostMouseWheel(int delta, bool shiftDown)
        {
            double step = shiftDown ? 60.0 : 15.0;
            _previewOffsetMin += delta > 0 ? step : -step;
            if (_previewOffsetMin > 720) _previewOffsetMin -= 1440;
            if (_previewOffsetMin < -720) _previewOffsetMin += 1440;
            Render();
        }

        public void Dispose() { _disposed = true; _timer.Stop(); }

        private static Brush Brush(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        private void DrawPhaseIcon(double elevDeg)
        {
            _phaseIconCanvas.Children.Clear();
            if (elevDeg >= -1.0)
            {
                var c = new Ellipse { Width = 7, Height = 7, Fill = Brushes.White };
                Canvas.SetLeft(c, 5.5); Canvas.SetTop(c, 5.5);
                _phaseIconCanvas.Children.Add(c);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    _phaseIconCanvas.Children.Add(new Line
                    {
                        X1 = 9 + 5.2 * Math.Cos(a), Y1 = 9 + 5.2 * Math.Sin(a),
                        X2 = 9 + 7.4 * Math.Cos(a), Y2 = 9 + 7.4 * Math.Sin(a),
                        Stroke = Brushes.White, StrokeThickness = 1.4,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                    });
                }
            }
            else
            {
                _phaseIconCanvas.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 11.8,3.2 A 6.2,6.2 0 1,0 14.8,12.8 A 4.9,4.9 0 1,1 11.8,3.2 Z"),
                    Fill = Brushes.White
                });
            }
        }

        private static string PhaseName(double elev, DateTime t, SolarDayEvents ev)
        {
            if (elev < -12.0) return "夜间";
            if (elev < -6.0) return "航海曙暮光";
            if (elev < -0.8) return "蓝调时刻";
            if (elev < 10.0) return t.Hour < 12 ? "日出黄金时刻" : "日落黄金时刻";
            if (Math.Abs((t - ev.SolarNoon).TotalMinutes) <= 35) return "正午";
            return t.Hour < 12 ? "上午" : "下午";
        }

        private void Render()
        {
            var p = GetPreset();
            int w = p.W, h = p.H;
            const double centerYFrac = 0.455;

            DateTimeOffset dto = Math.Abs(_previewOffsetMin) > 0.01 ? DateTimeOffset.Now.AddMinutes(_previewOffsetMin) : DateTimeOffset.Now;
            double lat = _cfg.GetDouble("Lat", 39.9042);
            double lon = _cfg.GetDouble("Lon", 116.4074);
            double hdg = _cfg.GetDouble("Heading", 180.0);

            var pos = SolarMath.Compute(dto, lat, lon);
            string dayKey = string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd}_{1}_{2}", dto, lat, lon);
            if (_cachedDayKey != dayKey)
            {
                _cachedEvents = SolarMath.ComputeDayEvents(dto.DateTime, dto.Offset, lat, lon);
                _cachedDayKey = dayKey;
            }
            var ev = _cachedEvents;

            int rw = w * 2, rh = h * 2;
            byte[] pixels = SunSceneRenderer.Render(rw, rh, centerYFrac, pos.AzimuthDeg, pos.ElevationDeg, hdg);
            if (_wb == null || _wb.PixelWidth != rw || _wb.PixelHeight != rh)
            {
                _wb = new WriteableBitmap(rw, rh, 192, 192, PixelFormats.Bgra32, null);
                _sceneImg.Source = _wb;
            }
            _wb.WritePixels(new Int32Rect(0, 0, rw, rh), pixels, rw * 4, 0);

            bool isNight = pos.ElevationDeg < -1.5;
            bool isTwilight = !isNight && pos.ElevationDeg < 8.0;
            if (isNight)
            {
                _topBadge.Background = Brush("#660A1328"); _bottomBar.Background = Brush("#880A132A"); _cardShadow.Background = Brush("#FF131E3A");
            }
            else if (isTwilight)
            {
                _topBadge.Background = Brush("#66381A20"); _bottomBar.Background = Brush("#80381C18"); _cardShadow.Background = Brush("#FFE07A3A");
            }
            else
            {
                _topBadge.Background = Brush("#6B3D2804"); _bottomBar.Background = Brush("#82463004"); _cardShadow.Background = Brush("#FFCC2D");
            }

            _overlayCanvas.Children.Clear();
            _overlayCanvas.Width = w; _overlayCanvas.Height = h;

            double relAz = (pos.AzimuthDeg - hdg) * Math.PI / 180.0;
            double sunDirX = Math.Sin(relAz), sunDirY = Math.Cos(relAz);
            var sunPt = SunSceneRenderer.ProjectWorld(sunDirX * 1.22, sunDirY * 1.22, 0.10, w, h, centerYFrac);
            var chevPt = SunSceneRenderer.ProjectWorld(sunDirX * 0.88, sunDirY * 0.88, 0.10, w, h, centerYFrac);

            double sunX = Math.Max(24, Math.Min(w - 24, sunPt.X));
            double sunY = Math.Max(52, Math.Min(h - 82, sunPt.Y));
            Brush sunColor = isNight ? Brush("#99B8D0FF") : Brushes.White;
            double sRad = p.SunSize * 0.5;

            var sunCanvas = new Canvas { Width = p.SunSize, Height = p.SunSize };
            Canvas.SetLeft(sunCanvas, sunX - sRad); Canvas.SetTop(sunCanvas, sunY - sRad);

            if (!isNight)
            {
                double coreD = p.SunSize * 0.38;
                var core = new Ellipse { Width = coreD, Height = coreD, Fill = sunColor };
                Canvas.SetLeft(core, sRad - coreD * 0.5); Canvas.SetTop(core, sRad - coreD * 0.5);
                sunCanvas.Children.Add(core);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    sunCanvas.Children.Add(new Line
                    {
                        X1 = sRad + sRad * 0.58 * Math.Cos(a), Y1 = sRad + sRad * 0.58 * Math.Sin(a),
                        X2 = sRad + sRad * 0.92 * Math.Cos(a), Y2 = sRad + sRad * 0.92 * Math.Sin(a),
                        Stroke = sunColor, StrokeThickness = 1.65,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
                    });
                }
                sunCanvas.Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Color = Colors.White, Opacity = 0.55 };
            }
            else
            {
                double ringD = p.SunSize * 0.58;
                var ring = new Ellipse
                {
                    Width = ringD, Height = ringD, Stroke = sunColor, StrokeThickness = 1.5,
                    StrokeDashArray = new DoubleCollection { 2.0, 2.0 }
                };
                Canvas.SetLeft(ring, sRad - ringD * 0.5); Canvas.SetTop(ring, sRad - ringD * 0.5);
                sunCanvas.Children.Add(ring);
            }
            _overlayCanvas.Children.Add(sunCanvas);

            var centerPt = SunSceneRenderer.ProjectWorld(0, 0, 0.20, w, h, centerYFrac);
            double vx = centerPt.X - sunX, vy = centerPt.Y - sunY, vLen = Math.Sqrt(vx * vx + vy * vy);
            if (vLen > 1.0)
            {
                double ux = vx / vLen, uy = vy / vLen, pxv = -uy, pyv = ux, arm = 4.6;
                var poly = new Polyline
                {
                    Points = new PointCollection
                    {
                        new Point(chevPt.X - ux * arm + pxv * arm, chevPt.Y - uy * arm + pyv * arm),
                        new Point(chevPt.X, chevPt.Y),
                        new Point(chevPt.X - ux * arm - pxv * arm, chevPt.Y - uy * arm - pyv * arm)
                    },
                    Stroke = sunColor, StrokeThickness = 1.65,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Opacity = isNight ? 0.55 : 0.92
                };
                _overlayCanvas.Children.Add(poly);
            }

            if (_cfg.GetBool("ShowCompass", true))
            {
                var cardinals = new[] { Tuple.Create(0.0, "北"), Tuple.Create(90.0, "东"), Tuple.Create(180.0, "南"), Tuple.Create(270.0, "西") };
                double cx = w * 0.5, cy = h * centerYFrac, rx = w * 0.435, ry = h * 0.335;
                Brush lblBrush = isNight ? Brush("#78C8DCFF") : Brush("#70442B00");
                Brush dotBrush = isNight ? Brush("#55B8D0FF") : Brush("#663B2400");

                foreach (var cd in cardinals)
                {
                    double a = (cd.Item1 - hdg) * Math.PI / 180.0;
                    double tx = cx + rx * Math.Sin(a);
                    double ty = Math.Max(50, Math.Min(h - 76, cy - ry * Math.Cos(a)));
                    if (tx > w - 68 && Math.Abs(ty - (h * 0.5 + 14)) < 26) tx = w - 72;
                    var tb = new TextBlock { Text = cd.Item2, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = lblBrush };
                    tb.Measure(new Size(100, 100));
                    Canvas.SetLeft(tb, tx - tb.DesiredSize.Width * 0.5);
                    Canvas.SetTop(tb, ty - tb.DesiredSize.Height * 0.5);
                    _overlayCanvas.Children.Add(tb);
                }

                var dots = new[] { Tuple.Create(11.0, h * 0.21), Tuple.Create(w - 18.0, h * 0.21), Tuple.Create(w - 18.0, h * 0.72), Tuple.Create(11.0, h * 0.72) };
                foreach (var d in dots)
                {
                    var rect = new Rectangle { Width = 7, Height = 3.5, RadiusX = 1.75, RadiusY = 1.75, Fill = dotBrush };
                    Canvas.SetLeft(rect, d.Item1); Canvas.SetTop(rect, d.Item2);
                    _overlayCanvas.Children.Add(rect);
                }
            }

            int hdgRound = (int)Math.Round(((hdg % 360) + 360) % 360);
            string hdgDir = SolarMath.CardinalName(hdgRound);
            _headingText.Text = string.Format("{0}° {1}", hdgRound, hdgDir);
            _timeText.Text = dto.ToString("HH:mm");

            if (Math.Abs(_previewOffsetMin) > 0.01)
            {
                _previewPill.Visibility = Visibility.Visible;
                int diff = (int)Math.Round(_previewOffsetMin);
                string sign = diff > 0 ? "+" : "-";
                int absM = Math.Abs(diff);
                _previewLabel.Text = absM >= 60
                    ? (absM % 60 == 0 ? sign + (absM / 60) + "h" : sign + (absM / 60) + "h" + (absM % 60) + "m")
                    : sign + absM + "m";
            }
            else _previewPill.Visibility = Visibility.Collapsed;

            int azR = (int)Math.Round(pos.AzimuthDeg) % 360;
            int elR = (int)Math.Round(pos.ElevationDeg);
            string azDir = SolarMath.CardinalName(azR);
            string phase = PhaseName(pos.ElevationDeg, dto.DateTime, ev);
            string riseStr = ev.HasSunrise ? ev.Sunrise.ToString("HH:mm") : "--:--";
            string setStr = ev.HasSunset ? ev.Sunset.ToString("HH:mm") : "--:--";
            string city = _cfg.GetString("City", "");
            if (string.IsNullOrWhiteSpace(city)) city = _cfg.GetBool("AutoLocate", false) ? "正在定位…" : "北京";

            _locTitle.Text = string.Format("{0} · {1} {2}° · 仰角 {3}°", city, azDir, azR, elR);
            _subInfo.Text = string.Format("日出 {0}  ·  日落 {1}  ·  {2}", riseStr, setStr, phase);
            DrawPhaseIcon(pos.ElevationDeg);
            _status = string.Format("{0} | 太阳 {1} {2}° 仰角 {3}° | 朝向 {4}° {5}", city, azDir, azR, elR, hdgRound, hdgDir);
        }
    }
}
