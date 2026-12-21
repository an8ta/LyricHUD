using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace LyricHUD
{
    public class NowPlaying
    {
        public string Title = "";
        public string Artist = "";
        public string Cur = "";
        public string Next = "";
        public string Status = "";
        public string LrcPath = "";
        public double Anchor = -1;
        public long AWall = 0;
        public double Offset = 0;
        public bool Ok = false;
    }

    /// <summary>
    /// 后台桥：用 PowerShell 读 Windows 媒体会话（SMTC）+ 在线取歌词，
    /// 把结果写进 state.txt，本进程只负责读。这样 C# 侧不依赖 WinRT。
    /// </summary>
    public class Bridge
    {
        readonly string _script;
        readonly string _state;
        readonly string _cfg;
        Process _proc;

        public Bridge()
        {
            _script = Path.Combine(Util.AppDir, "assets", "bridge.ps1");
            _state = Path.Combine(Settings.Folder, "state.txt");
            _cfg = Path.Combine(Settings.Folder, "bridge.cfg");
        }

        public void SetOffset(double offset)
        {
            try
            {
                File.WriteAllText(_cfg,
                    "offset=" + offset.ToString("0.##", CultureInfo.InvariantCulture) + Environment.NewLine,
                    new UTF8Encoding(false));
            }
            catch { }
        }

        public void Start()
        {
            try
            {
                if (!File.Exists(_script)) { Util.Log("bridge.ps1 不存在: " + _script); return; }
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "powershell.exe";
                psi.Arguments = "-NoProfile -STA -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + _script + "\" -ParentPid " + Process.GetCurrentProcess().Id + " -Root \"" + Settings.Folder + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                _proc = Process.Start(psi);
                Util.Log("bridge 已启动 pid=" + (_proc == null ? 0 : _proc.Id));
            }
            catch (Exception ex) { Util.Log("bridge 启动失败: " + ex.Message); }
        }

        public void Stop()
        {
            try { if (_proc != null && !_proc.HasExited) _proc.Kill(); } catch { }
            // 再按 bridge.pid 兜底杀一次（防止对象丢失或端口上的野进程）
            try
            {
                string pf = Path.Combine(Settings.Folder, "bridge.pid");
                if (File.Exists(pf))
                {
                    int pid2 = 0;
                    int.TryParse(File.ReadAllText(pf).Trim(), out pid2);
                    if (pid2 > 0) { try { Process.GetProcessById(pid2).Kill(); } catch { } }
                }
            }
            catch { }
            // 兜底：按命令行精确杀掉本目录的 bridge.ps1
            try
            {
                foreach (Process p in Process.GetProcessesByName("powershell"))
                {
                    try
                    {
                        string cmd = p.StartInfo.Arguments;
                        if (cmd != null && cmd.IndexOf("bridge.ps1", StringComparison.OrdinalIgnoreCase) >= 0) p.Kill();
                    }
                    catch { }
                }
            }
            catch { }
        }

        public NowPlaying Read()
        {
            NowPlaying np = new NowPlaying();
            try
            {
                if (!File.Exists(_state)) return np;
                FileInfo fi = new FileInfo(_state);
                if ((DateTime.Now - fi.LastWriteTime).TotalSeconds > 6) return np;  // 桥没在更新
                string[] lines = File.ReadAllLines(_state, Encoding.UTF8);
                foreach (string line in lines)
                {
                    int p = line.IndexOf('=');
                    if (p <= 0) continue;
                    string k = line.Substring(0, p).Trim();
                    string v = line.Substring(p + 1).Trim();
                    switch (k)
                    {
                        case "title": np.Title = v; break;
                        case "artist": np.Artist = v; break;
                        case "cur": np.Cur = v; break;
                        case "next": np.Next = v; break;
                        case "status": np.Status = v; break;
                        case "lrc": np.LrcPath = v; break;
                        case "anchor": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out np.Anchor); break;
                        case "awall": long.TryParse(v, out np.AWall); break;
                        case "offset": double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out np.Offset); break;
                    }
                }
                np.Ok = np.Title.Length > 0;
            }
            catch { }
            return np;
        }
    }
}
