using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeskWidgets
{
    public class NetAdapterInfo
    {
        public string Name;
        public bool AdminEnabled;
        public bool Connected;
        public string StateText;
        public bool IsWifi;
        public bool IsWired;
    }

    public static class SystemControlHelper
    {
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MONITORPOWER = 0xF170;
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        public static bool IsElevated()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        /// <summary>
        /// 延迟 420ms 后关闭显示器，避免松开鼠标左键瞬间重新唤醒屏幕
        /// </summary>
        public static void TurnOffMonitorDelayed(Window hostWindow, Action onTriggered)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(420) };
            t.Tick += (s, e) =>
            {
                t.Stop();
                IntPtr hwnd = IntPtr.Zero;
                if (hostWindow != null)
                {
                    try { hwnd = new WindowInteropHelper(hostWindow).Handle; } catch { }
                }
                if (hwnd == IntPtr.Zero) hwnd = HWND_BROADCAST;
                PostMessage(hwnd, WM_SYSCOMMAND, new IntPtr(SC_MONITORPOWER), new IntPtr(2));
                if (onTriggered != null) onTriggered();
            };
            t.Start();
        }

        private static readonly string[] IgnoredKeywords =
        {
            "bluetooth", "蓝牙", "vethernet", "vmware", "virtualbox", "hyper-v",
            "clash", "mihomo", "meta", "wintun", "sing-box", "zerotier", "tailscale",
            "wireguard", "openvpn", "tap-", "loopback", "radmin", "hamachi", "npcap"
        };

        /// <summary>
        /// 通过 WMI (Win32_NetworkAdapter) 读取全部物理网卡（原生 Unicode、含已禁用网卡、无需管理员权限）
        /// </summary>
        public static List<NetAdapterInfo> QueryAdapters()
        {
            var list = new List<NetAdapterInfo>();
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT NetConnectionID, Name, Description, NetEnabled, NetConnectionStatus, ConfigManagerErrorCode FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        string connId = Convert.ToString(mo["NetConnectionID"] ?? "").Trim();
                        if (string.IsNullOrEmpty(connId)) continue;

                        string desc = Convert.ToString(mo["Description"] ?? mo["Name"] ?? "").Trim();
                        string combined = (connId + " " + desc).ToLowerInvariant();
                        if (IgnoredKeywords.Any(k => combined.Contains(k))) continue;

                        uint errCode = mo["ConfigManagerErrorCode"] != null ? Convert.ToUInt32(mo["ConfigManagerErrorCode"]) : 0u;
                        bool enabled = errCode != 22u;
                        int connStatus = mo["NetConnectionStatus"] != null ? Convert.ToInt32(mo["NetConnectionStatus"]) : 0;
                        bool connected = enabled && connStatus == 2;

                        bool isWifi = combined.Contains("wi-fi") || combined.Contains("wifi") || combined.Contains("wlan")
                                   || combined.Contains("wireless") || combined.Contains("802.11") || combined.Contains("无线");
                        bool isWired = !isWifi && (combined.Contains("以太网") || combined.Contains("ethernet") || combined.Contains("gbe")
                                   || combined.Contains("gigabit") || combined.Contains("pcie") || combined.Contains("本地连接") || combined.Contains("lan"));

                        list.Add(new NetAdapterInfo
                        {
                            Name = connId,
                            AdminEnabled = enabled,
                            Connected = connected,
                            StateText = !enabled ? "已禁用" : (connected ? "已连接" : "未连接"),
                            IsWifi = isWifi,
                            IsWired = isWired
                        });
                    }
                }
            }
            catch { }
            return list;
        }

        public static void AutoPickAdapters(List<NetAdapterInfo> adapters, string cfgWired, string cfgWifi,
            out NetAdapterInfo wired, out NetAdapterInfo wifi)
        {
            wired = null;
            wifi = null;
            if (adapters == null || adapters.Count == 0) return;

            if (!string.IsNullOrWhiteSpace(cfgWired))
                wired = adapters.FirstOrDefault(a => string.Equals(a.Name, cfgWired, StringComparison.OrdinalIgnoreCase));
            if (wired == null)
                wired = adapters.FirstOrDefault(a => a.IsWired) ?? adapters.FirstOrDefault(a => !a.IsWifi);

            if (!string.IsNullOrWhiteSpace(cfgWifi))
                wifi = adapters.FirstOrDefault(a => string.Equals(a.Name, cfgWifi, StringComparison.OrdinalIgnoreCase));
            if (wifi == null)
                wifi = adapters.FirstOrDefault(a => a.IsWifi);
        }

        /// <summary>
        /// 切换网卡（零控制台弹窗）：管理员模式下静默执行 netsh/WMI，普通模式下通过自身 GUI 子命令提权执行
        /// </summary>
        public static Tuple<bool, string> SwitchAdapters(string wiredName, string wifiName, bool toWifi, string wifiSsid)
        {
            if (string.IsNullOrEmpty(wiredName) && string.IsNullOrEmpty(wifiName))
                return Tuple.Create(false, "未检测到可操作的物理网卡");

            if (IsElevated())
            {
                return ExecuteSwitchInProcess(wiredName, wifiName, toWifi, wifiSsid);
            }

            try
            {
                string exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                string mode = toWifi ? "wifi" : "wired";
                string bWired = Convert.ToBase64String(Encoding.UTF8.GetBytes(wiredName ?? ""));
                string bWifi = Convert.ToBase64String(Encoding.UTF8.GetBytes(wifiName ?? ""));
                string bSsid = Convert.ToBase64String(Encoding.UTF8.GetBytes(wifiSsid ?? ""));
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = string.Format("--net-switch {0} {1} {2} {3}", mode, bWired, bWifi, bSsid),
                    UseShellExecute = true,
                    Verb = "runas"
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return Tuple.Create(false, "无法启动提权切换进程");
                    p.WaitForExit(15000);
                    return p.ExitCode == 0
                        ? Tuple.Create(true, "切换成功")
                        : Tuple.Create(false, "切换失败（错误码 " + p.ExitCode + "）");
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return Tuple.Create(false, "已取消管理员授权");
                return Tuple.Create(false, ex.Message);
            }
            catch (Exception ex)
            {
                return Tuple.Create(false, ex.Message);
            }
        }

        public static Tuple<bool, string> ExecuteSwitchInProcess(string wiredName, string wifiName, bool toWifi, string wifiSsid)
        {
            bool anyOk = false;
            var errors = new List<string>();

            if (toWifi)
            {
                if (!string.IsNullOrEmpty(wiredName))
                {
                    if (SetAdapterAdminState(wiredName, false)) anyOk = true;
                    else errors.Add("关闭「" + wiredName + "」失败");
                }
                if (!string.IsNullOrEmpty(wifiName))
                {
                    if (SetAdapterAdminState(wifiName, true)) anyOk = true;
                    else errors.Add("开启「" + wifiName + "」失败");

                    if (!string.IsNullOrWhiteSpace(wifiSsid))
                    {
                        System.Threading.Thread.Sleep(1800);
                        RunHiddenExe("netsh.exe", string.Format("wlan connect name=\"{0}\" interface=\"{1}\"",
                            EscapeDoubleQuotes(wifiSsid), EscapeDoubleQuotes(wifiName)));
                    }
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(wiredName))
                {
                    if (SetAdapterAdminState(wiredName, true)) anyOk = true;
                    else errors.Add("开启「" + wiredName + "」失败");
                }
                if (!string.IsNullOrEmpty(wifiName))
                {
                    if (SetAdapterAdminState(wifiName, false)) anyOk = true;
                    else errors.Add("关闭「" + wifiName + "」失败");
                }
            }

            if (anyOk && errors.Count == 0) return Tuple.Create(true, "切换成功");
            if (anyOk) return Tuple.Create(true, string.Join("；", errors));
            return Tuple.Create(false, errors.Count > 0 ? string.Join("；", errors) : "网卡切换失败");
        }

        private static bool SetAdapterAdminState(string adapterName, bool enable)
        {
            string args = string.Format("interface set interface name=\"{0}\" admin={1}",
                EscapeDoubleQuotes(adapterName), enable ? "enabled" : "disabled");
            if (RunHiddenExe("netsh.exe", args)) return true;

            try
            {
                var scope = new ManagementScope(@"\\.\root\cimv2", new ConnectionOptions { EnablePrivileges = true });
                scope.Connect();
                using (var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_NetworkAdapter WHERE NetConnectionID IS NOT NULL")))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        string id = Convert.ToString(mo["NetConnectionID"] ?? "").Trim();
                        if (string.Equals(id, adapterName, StringComparison.OrdinalIgnoreCase))
                        {
                            uint r = Convert.ToUInt32(mo.InvokeMethod(enable ? "Enable" : "Disable", null));
                            if (r == 0) return true;
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool RunHiddenExe(string fileName, string arguments)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit(10000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static string EscapeDoubleQuotes(string val)
        {
            return (val ?? "").Replace("\"", "");
        }
    }
}
