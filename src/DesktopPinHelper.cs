using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace DeskWidgets
{
    /// <summary>
    /// Windows 10 / 11 (含 24H2) 桌面层贴合引擎：
    /// - 设为 WS_EX_TOOLWINDOW（不进任务栏与 Alt+Tab，不响应最小化）
    /// - 桌面层模式下始终位于普通软件下方，不挡正常工作
    /// - 监听系统前景窗口切换事件（EVENT_SYSTEM_FOREGROUND），当用户按 Win+D 显示桌面或点击桌面时，
    ///   瞬时将所有桌面层小组件稳稳保持在壁纸上方、绝不消失！
    /// </summary>
    public static class DesktopPinManager
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_APPWINDOW = 0x00040000;

        private const int WM_WINDOWPOSCHANGING = 0x0046;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MINIMIZE = 0xF020;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;

        private static readonly IntPtr HWND_TOP = new IntPtr(0);
        private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd;
            public IntPtr hwndInsertAfter;
            public int x;
            public int y;
            public int cx;
            public int cy;
            public uint flags;
        }

        private delegate void WinEventDelegate(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        private static long GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex).ToInt64() : GetWindowLong32(hWnd, nIndex);
        }

        private static void SetWindowLongPtr(IntPtr hWnd, int nIndex, long value)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(hWnd, nIndex, new IntPtr(value));
            else SetWindowLong32(hWnd, nIndex, (int)value);
        }

        private class TrackedWidget
        {
            public Window Window;
            public IntPtr Handle;
            public HwndSource Source;
            public bool IsTopmost;
            public bool AllowTemporaryRaise;
        }

        private static readonly List<TrackedWidget> Tracked = new List<TrackedWidget>();
        private static IntPtr _hook = IntPtr.Zero;
        private static WinEventDelegate _hookDelegate;
        private static readonly uint MyPid = (uint)Process.GetCurrentProcess().Id;
        private static bool _desktopIsForeground;

        public static void Initialize()
        {
            if (_hook != IntPtr.Zero) return;
            _hookDelegate = OnForegroundChanged;
            _hook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _hookDelegate, 0, 0, WINEVENT_OUTOFCONTEXT);
            _desktopIsForeground = IsDesktopShellWindow(GetForegroundWindow());
        }

        public static void Shutdown()
        {
            if (_hook != IntPtr.Zero)
            {
                UnhookWinEvent(_hook);
                _hook = IntPtr.Zero;
            }
            Tracked.Clear();
        }

        public static void Register(Window window, bool isTopmost)
        {
            Initialize();
            var helper = new WindowInteropHelper(window);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero) return;

            // 设为工具窗口：不占任务栏、不进 Alt+Tab
            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            exStyle = (exStyle | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
            SetWindowLongPtr(hwnd, GWL_EXSTYLE, exStyle);

            var source = HwndSource.FromHwnd(hwnd);
            var item = new TrackedWidget
            {
                Window = window,
                Handle = hwnd,
                Source = source,
                IsTopmost = isTopmost
            };

            if (source != null)
            {
                source.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                    WndProc(item, msg, wParam, lParam, ref handled));
            }

            Tracked.Add(item);
            ApplyLayer(item);
        }

        public static void Unregister(Window window)
        {
            Tracked.RemoveAll(t => ReferenceEquals(t.Window, window));
        }

        public static void SetTopmost(Window window, bool isTopmost)
        {
            var item = Tracked.Find(t => ReferenceEquals(t.Window, window));
            if (item == null)
            {
                window.Topmost = isTopmost;
                return;
            }
            item.IsTopmost = isTopmost;
            ApplyLayer(item);
        }

        /// <summary>
        /// 临时闪现到最前（供组件中心点击「定位」按钮使用）
        /// </summary>
        public static void FlashToFront(Window window)
        {
            var item = Tracked.Find(t => ReferenceEquals(t.Window, window));
            if (item == null || item.Handle == IntPtr.Zero) return;
            item.AllowTemporaryRaise = true;
            try
            {
                SetWindowPos(item.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                if (!item.IsTopmost)
                {
                    SetWindowPos(item.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                }
            }
            finally
            {
                item.AllowTemporaryRaise = false;
            }
        }

        private static void ApplyLayer(TrackedWidget item)
        {
            if (item.Handle == IntPtr.Zero) return;
            item.AllowTemporaryRaise = true;
            try
            {
                if (item.IsTopmost)
                {
                    item.Window.Topmost = true;
                    SetWindowPos(item.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                }
                else
                {
                    item.Window.Topmost = false;
                    if (_desktopIsForeground)
                    {
                        RaiseAboveDesktop(item);
                    }
                    else
                    {
                        SetWindowPos(item.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                        SetWindowPos(item.Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
                    }
                }
            }
            finally
            {
                item.AllowTemporaryRaise = false;
            }
        }

        private static void RaiseAboveDesktop(TrackedWidget item)
        {
            // 先短暂切到 TOPMOST 再切回 NOTOPMOST，确保位于 Win+D 升起的 WorkerW/Progman 桌面壳之上
            SetWindowPos(item.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            SetWindowPos(item.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }

        private static void OnForegroundChanged(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (hwnd == IntPtr.Zero) return;

            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == MyPid) return; // 点击自己的卡片或管理器时忽略

            bool isDesktop = IsDesktopShellWindow(hwnd);
            _desktopIsForeground = isDesktop;

            foreach (var item in Tracked.ToArray())
            {
                if (item.IsTopmost || item.Handle == IntPtr.Zero) continue;
                if (!item.Window.IsVisible) continue;

                item.AllowTemporaryRaise = true;
                try
                {
                    if (isDesktop)
                    {
                        RaiseAboveDesktop(item);
                    }
                    else
                    {
                        SetWindowPos(item.Handle, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    }
                }
                finally
                {
                    item.AllowTemporaryRaise = false;
                }
            }
        }

        private static IntPtr WndProc(TrackedWidget item, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND)
            {
                int cmd = wParam.ToInt32() & 0xFFF0;
                if (cmd == SC_MINIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
            }
            else if (msg == WM_WINDOWPOSCHANGING && !item.IsTopmost && !item.AllowTemporaryRaise && !_desktopIsForeground)
            {
                var wp = (WINDOWPOS)Marshal.PtrToStructure(lParam, typeof(WINDOWPOS));
                if ((wp.flags & SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = HWND_BOTTOM;
                    Marshal.StructureToPtr(wp, lParam, true);
                }
            }
            return IntPtr.Zero;
        }

        private static bool IsDesktopShellWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            var sb = new StringBuilder(128);
            GetClassName(hwnd, sb, sb.Capacity);
            string cls = sb.ToString();
            return string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsPointOnAnyScreen(double left, double top, double width, double height)
        {
            double vl = SystemParameters.VirtualScreenLeft;
            double vt = SystemParameters.VirtualScreenTop;
            double vr = vl + SystemParameters.VirtualScreenWidth;
            double vb = vt + SystemParameters.VirtualScreenHeight;
            return left + width > vl + 60 && left < vr - 60 && top + height > vt + 60 && top < vb - 60;
        }
    }
}
