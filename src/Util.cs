using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace LyricHUD
{
    /// <summary>零碎的系统能力：前台进程、媒体键、开机自启、桌面快捷方式、日志。</summary>
    public static class Util
    {
        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")]
        public static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int index);
        public const int SM_CXSCREEN = 0;
        public const int SM_CYSCREEN = 1;

        public const byte VK_MEDIA_NEXT_TRACK = 0xB0;
        public const byte VK_MEDIA_PREV_TRACK = 0xB1;
        public const byte VK_MEDIA_PLAY_PAUSE = 0xB3;

        public static string AppDir
        {
            get { return Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath); }
        }

        /// <summary>当前前台窗口所属的进程名（不带 .exe）。</summary>
        public static string ForegroundProcessName()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return "";
                return Process.GetProcessById((int)pid).ProcessName;
            }
            catch { return ""; }
        }

        /// <summary>
        /// 前台窗口是不是"像在玩游戏"：铺满整个屏幕（含无边框全屏），且不是桌面壳、不是自己。
        /// 普通最大化窗口只铺满工作区（除去任务栏），所以不会被误判。
        /// </summary>
        public static bool ForegroundIsFullscreenGame()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return false;

                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return false;
                if (pid == (uint)Process.GetCurrentProcess().Id) return false;

                RECT r;
                if (!GetWindowRect(h, out r)) return false;
                int w = r.Right - r.Left;
                int hgt = r.Bottom - r.Top;
                int sw = GetSystemMetrics(SM_CXSCREEN);
                int sh = GetSystemMetrics(SM_CYSCREEN);
                if (sw <= 0 || sh <= 0) return false;
                // 容差 8 像素：独占全屏偶尔报出比屏幕略大/略小的矩形
                if (w < sw - 8 || hgt < sh - 8) return false;
                if (r.Left > 8 || r.Top > 8) return false;

                string name = Process.GetProcessById((int)pid).ProcessName;
                if (name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return false;   // 桌面本身
                if (name.Equals("Progman", StringComparison.OrdinalIgnoreCase)) return false;
                if (name.Equals("LyricHUD", StringComparison.OrdinalIgnoreCase)) return false;
                return true;
            }
            catch { return false; }
        }

        /// <summary>当前是否该响应：名单命中 / 自动识别为全屏游戏 / 不限制。</summary>
        public static bool GameInFront(Settings s)
        {
            if (!s.OnlyInGames) return true;
            string name = ForegroundProcessName();
            if (name.Length > 0)
            {
                foreach (string g in s.Games)
                {
                    if (string.IsNullOrEmpty(g)) continue;
                    string gg = g.Trim();
                    if (gg.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) gg = gg.Substring(0, gg.Length - 4);
                    if (string.Equals(gg, name, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            if (s.AutoDetectGames && ForegroundIsFullscreenGame()) return true;
            return false;
        }

        /// <summary>给设置页用的说明文字：现在的前台程序与判定结果。</summary>
        public static string GateStatus(Settings s, out bool active)
        {
            if (!s.OnlyInGames) { active = true; return "未限制范围：任何程序在前台都会响应"; }
            if (s.Games.Count == 0 && !s.AutoDetectGames) { active = false; return "没开自动识别，名单又是空的：不会有任何程序触发"; }
            string name = ForegroundProcessName();
            active = GameInFront(s);
            string shown = name.Length == 0 ? "（取不到前台程序）" : name;
            return "当前前台：" + shown + "  →  " + (active ? "会响应" : "不会响应");
        }


        public static bool KeyDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        public static void MediaKey(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            System.Threading.Thread.Sleep(20);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        // ---- 开机自启 ----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "LyricHUD";

        public static void SetAutostart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunName, "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray");
                    else k.DeleteValue(RunName, false);
                }
            }
            catch { }
        }

        public static bool GetAutostart()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    return k.GetValue(RunName) != null;
                }
            }
            catch { return false; }
        }

        // ---- 桌面快捷方式（走 WScript.Shell，不引 COM 互操作程序集）----
        public static bool CreateDesktopShortcut()
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string lnk = Path.Combine(desktop, "LyricHUD 歌词.lnk");
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type sct = sc.GetType();
                sct.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { System.Windows.Forms.Application.ExecutablePath });
                sct.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { AppDir });
                sct.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "LyricHUD · 手柄/键盘切歌 + 游戏内歌词 HUD" });
                sct.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { System.Windows.Forms.Application.ExecutablePath + ",0" });
                sct.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                return true;
            }
            catch { return false; }
        }

        // ---- 日志 ----
        public static void Log(string msg)
        {
            try
            {
                string p = Path.Combine(Settings.Folder, "app.log");
                FileInfo fi = new FileInfo(p);
                if (fi.Exists && fi.Length > 300000) fi.Delete();
                File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }
    }
}
