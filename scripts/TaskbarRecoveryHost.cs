using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("Desktop Taskbar Recovery Host")]
[assembly: AssemblyDescription("Restores Windows taskbar and desktop state if host exits unexpectedly")]
[assembly: AssemblyProduct("TaskbarRecoveryHost")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace TaskbarRecovery
{
    internal sealed class RestorePayload
    {
        public long IconHandle;
        public bool IconsVisible, IconsChanged;
        public int TaskbarProcessId;
        public string TaskbarPath;
        public bool TopTaskbarHidden;
        public bool WindowsHidesAtStart;
    }

    internal static class Program
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] struct APPBARDATA { public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
        delegate bool EnumProc(IntPtr h, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr handle, uint ms);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SpiRect(uint action, uint param, ref RECT r, uint flags);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h, IntPtr rgn, bool redraw);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h, IntPtr rgn);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr h, IntPtr rect, IntPtr rgn, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SendNotifyMessageW(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn, IntPtr lParam);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("shell32.dll")] static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);

        const uint SYNCHRONIZE = 0x00100000;
        const uint INFINITE = 0xFFFFFFFF;
        const uint SPI_SETWORKAREA = 0x002F;
        const uint WM_SETTINGCHANGE = 0x001A;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);

        [STAThread]
        static void Main(string[] args)
        {
            if (args == null || args.Length < 2) return;
            int pid;
            if (!int.TryParse(args[0], out pid) || pid <= 0) return;
            string recoveryPath = args[1];

            WaitForProcessExit(pid);
            Thread.Sleep(80);

            bool hasFile = File.Exists(recoveryPath);
            bool trayClipped = !AnyMainClearDeskAlive(pid) && AnyTrayHasRegion();
            if (!hasFile && !trayClipped) return;

            RestorePayload payload = null;
            if (hasFile)
            {
                try { payload = new JavaScriptSerializer().Deserialize<RestorePayload>(File.ReadAllText(recoveryPath, Encoding.UTF8)); }
                catch { }
            }

            if ((payload != null && payload.TopTaskbarHidden) || trayClipped)
                RestoreTaskbars();

            HealOverflowFlyout();

            if (payload != null)
            {
                if (payload.IconsChanged)
                {
                    RestoreDesktopIcons(payload.WindowsHidesAtStart);
                    try
                    {
                        string marker = Path.Combine(Path.GetDirectoryName(recoveryPath) ?? "", "desktop-icons-state.json");
                        if (File.Exists(marker)) File.Delete(marker);
                    }
                    catch { }
                }
                if (payload.TaskbarProcessId > 0 && !string.IsNullOrEmpty(payload.TaskbarPath))
                {
                    try
                    {
                        using (var p = Process.GetProcessById(payload.TaskbarProcessId))
                            if (!p.HasExited && p.ProcessName.IndexOf("TranslucentTB", StringComparison.OrdinalIgnoreCase) >= 0)
                                p.Kill();
                    }
                    catch { }
                }
            }

            try { if (File.Exists(recoveryPath)) File.Delete(recoveryPath); } catch { }
        }

        static void WaitForProcessExit(int pid)
        {
            IntPtr h = OpenProcess(SYNCHRONIZE, false, pid);
            if (h != IntPtr.Zero)
            {
                try { WaitForSingleObject(h, INFINITE); return; }
                finally { CloseHandle(h); }
            }
            try
            {
                using (var p = Process.GetProcessById(pid))
                    p.WaitForExit();
            }
            catch { }
        }

        static bool AnyMainClearDeskAlive(int deadPid)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("ClearDesk"))
                {
                    using (p)
                    {
                        if (p.Id != deadPid && !p.HasExited)
                            return true;
                    }
                }
            }
            catch { }
            return false;
        }

        static List<IntPtr> Trays()
        {
            var list = new List<IntPtr>();
            IntPtr main = FindWindowW("Shell_TrayWnd", null);
            if (main != IntPtr.Zero) list.Add(main);
            IntPtr sub = IntPtr.Zero;
            while ((sub = FindWindowExW(IntPtr.Zero, sub, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                list.Add(sub);
            return list;
        }

        static bool AnyTrayHasRegion()
        {
            IntPtr probe = CreateRectRgn(0, 0, 0, 0);
            try
            {
                foreach (var t in Trays())
                {
                    int res = GetWindowRgn(t, probe);
                    if (res == 1 || res == 2 || res == 3) return true;
                }
            }
            catch { }
            finally { if (probe != IntPtr.Zero) DeleteObject(probe); }
            return false;
        }

        static bool WindowsAutoHide()
        {
            try
            {
                var d = new APPBARDATA { cbSize = (uint)Marshal.SizeOf(typeof(APPBARDATA)) };
                return (((ulong)SHAppBarMessage(4, ref d)) & 1) != 0;
            }
            catch { return false; }
        }

        enum Edge { None, Left, Top, Right, Bottom }

        static Edge EdgeOf(RECT r, RECT mon)
        {
            int w = r.R - r.L, h = r.B - r.T, mw = mon.R - mon.L, mh = mon.B - mon.T;
            if (w <= 0 || h <= 0 || mw <= 0 || mh <= 0) return Edge.None;
            if (w > h * 3 && h < mh / 3)
            {
                if (Math.Abs(r.T - mon.T) <= h) return Edge.Top;
                if (Math.Abs(r.B - mon.B) <= h) return Edge.Bottom;
            }
            else if (h > w * 3 && w < mw / 3)
            {
                if (Math.Abs(r.L - mon.L) <= w) return Edge.Left;
                if (Math.Abs(r.R - mon.R) <= w) return Edge.Right;
            }
            return Edge.None;
        }

        static void RestoreTaskbars()
        {
            IntPtr oldDpi = IntPtr.Zero;
            try { oldDpi = SetThreadDpiAwarenessContext(new IntPtr(-4)); } catch { }
            try
            {
                bool autoHide = WindowsAutoHide();
                foreach (var t in Trays())
                {
                    SetWindowRgn(t, IntPtr.Zero, true);
                    IntPtr monHandle = MonitorFromWindow(t, 2);
                    var mi = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
                    bool hasMon = monHandle != IntPtr.Zero && GetMonitorInfoW(monHandle, ref mi);
                    RECT r;
                    if (hasMon && !autoHide && GetWindowRect(t, out r))
                    {
                        int w = r.R - r.L, h = r.B - r.T;
                        if (w > h * 3 && r.T < mi.Monitor.T)
                            SetWindowPos(t, IntPtr.Zero, r.L, mi.Monitor.T, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x0200);
                        else if (w > h * 3 && r.B > mi.Monitor.B)
                            SetWindowPos(t, IntPtr.Zero, r.L, mi.Monitor.B - h, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x0200);
                    }
                    ShowWindow(t, 8); // SW_SHOWNA
                    SetWindowPos(t, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0020 | 0x0040 | 0x0200);
                    RedrawWindow(t, IntPtr.Zero, IntPtr.Zero, 0x0001 | 0x0004 | 0x0080 | 0x0100 | 0x0400);

                    if (!hasMon || autoHide || !GetWindowRect(t, out r)) continue;
                    Edge edge = EdgeOf(r, mi.Monitor);
                    if (edge == Edge.None) continue;
                    RECT work = mi.Work;
                    switch (edge)
                    {
                        case Edge.Top: if (work.T < r.B) work.T = r.B; break;
                        case Edge.Bottom: if (work.B > r.T) work.B = r.T; break;
                        case Edge.Left: if (work.L < r.R) work.L = r.R; break;
                        case Edge.Right: if (work.R > r.L) work.R = r.L; break;
                    }
                    if (work.T != mi.Work.T || work.B != mi.Work.B || work.L != mi.Work.L || work.R != mi.Work.R)
                    {
                        if (SpiRect(SPI_SETWORKAREA, 0, ref work, 0))
                            ShiftMaximized(monHandle, edge, mi.Work, work);
                    }
                }
                SendNotifyMessageW(HWND_BROADCAST, WM_SETTINGCHANGE, new IntPtr(SPI_SETWORKAREA), IntPtr.Zero);
            }
            catch { }
            finally { if (oldDpi != IntPtr.Zero) try { SetThreadDpiAwarenessContext(oldDpi); } catch { } }
        }

        static void ShiftMaximized(IntPtr monitor, Edge edge, RECT oldWork, RECT newWork)
        {
            EnumWindows(delegate (IntPtr h, IntPtr p)
            {
                RECT r;
                if (!IsWindowVisible(h) || !IsZoomed(h) || MonitorFromWindow(h, 2) != monitor || !GetWindowRect(h, out r))
                    return true;
                bool match = false;
                switch (edge)
                {
                    case Edge.Top: if (newWork.T != oldWork.T && r.T >= oldWork.T - 32 && r.T <= oldWork.T + 4) { r.T += newWork.T - oldWork.T; match = true; } break;
                    case Edge.Bottom: if (newWork.B != oldWork.B && r.B <= oldWork.B + 32 && r.B >= oldWork.B - 4) { r.B += newWork.B - oldWork.B; match = true; } break;
                    case Edge.Left: if (newWork.L != oldWork.L && r.L >= oldWork.L - 32 && r.L <= oldWork.L + 4) { r.L += newWork.L - oldWork.L; match = true; } break;
                    case Edge.Right: if (newWork.R != oldWork.R && r.R <= oldWork.R + 32 && r.R >= oldWork.R - 4) { r.R += newWork.R - oldWork.R; match = true; } break;
                }
                if (match)
                    SetWindowPos(h, IntPtr.Zero, r.L, r.T, r.R - r.L, r.B - r.T, 0x4000 | 0x0200 | 0x0010 | 0x0004);
                return true;
            }, IntPtr.Zero);
        }

        static void HealOverflowFlyout()
        {
            IntPtr probe = CreateRectRgn(0, 0, 0, 0);
            try
            {
                IntPtr h = IntPtr.Zero;
                while ((h = FindWindowExW(IntPtr.Zero, h, "TopLevelWindowForOverflowXamlIsland", null)) != IntPtr.Zero)
                    if (GetWindowRgn(h, probe) == 1)
                        SetWindowRgn(h, IntPtr.Zero, true);
            }
            catch { }
            finally { if (probe != IntPtr.Zero) DeleteObject(probe); }
        }

        static IntPtr DefView()
        {
            IntPtr dv = FindWindowExW(FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
            if (dv != IntPtr.Zero) return dv;
            IntPtr w = IntPtr.Zero;
            while ((w = FindWindowExW(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
            {
                dv = FindWindowExW(w, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero) return dv;
            }
            return IntPtr.Zero;
        }

        static bool WindowsHidesIcons()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"))
                {
                    var v = k == null ? null : k.GetValue("HideIcons");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        static void RestoreDesktopIcons(bool startedHidden)
        {
            try
            {
                IntPtr dv = DefView();
                if (!startedHidden && WindowsHidesIcons() && dv != IntPtr.Zero)
                {
                    PostMessageW(dv, 0x0111, new IntPtr(0x7402), IntPtr.Zero);
                    for (int i = 0; i < 20 && WindowsHidesIcons(); i++) Thread.Sleep(80);
                }
                IntPtr list = dv == IntPtr.Zero ? IntPtr.Zero : FindWindowExW(dv, IntPtr.Zero, "SysListView32", null);
                if (list != IntPtr.Zero) ShowWindow(list, startedHidden ? 0 : 5);
            }
            catch { }
        }
    }
}
