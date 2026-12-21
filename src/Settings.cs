using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace LyricHUD
{
    /// <summary>一条输入绑定：某个输入（键盘按键 / 手柄按钮）的某个手势触发某个动作。</summary>
    [DataContract]
    public class Binding
    {
        [DataMember(Name = "action")] public string Action = "PlayPause";
        [DataMember(Name = "device")] public string Device = "Gamepad";   // Gamepad | Keyboard
        [DataMember(Name = "button")] public int Button = -1;             // XInput 按钮序号（0..15）
        [DataMember(Name = "key")] public int Key = 0;                    // 虚拟键码
        [DataMember(Name = "ctrl")] public bool Ctrl = false;
        [DataMember(Name = "alt")] public bool Alt = false;
        [DataMember(Name = "shift")] public bool Shift = false;
        [DataMember(Name = "gesture")] public string Gesture = "Single";  // Single | Double | Hold | LongHold
    }

    /// <summary>
    /// 一套"给某个游戏用"的键位方案。通用方案不在这里，它就是 Settings.Bindings 本身（永远生效）。
    /// 生效方式：通用打底，命中的游戏方案叠在上面；同键位（同设备+同按钮/按键+同手势）以游戏方案为准。
    /// </summary>
    [DataContract]
    public class Profile
    {
        [DataMember(Name = "name")] public string Name = "新方案";
        [DataMember(Name = "proc")] public string Proc = "";           // 程序名（可多个，逗号分隔）。留空 = 任何游戏都叠加
        [DataMember(Name = "on")] public bool Enabled = true;          // 勾选了才生效
        [DataMember(Name = "noCommon")] public bool NoCommon = false;  // 不继承通用键位（这套完全自己说了算）
        [DataMember(Name = "bindings")] public List<Binding> Bindings = new List<Binding>();
    }

    [DataContract]
    public class Settings
    {
        // ---- 输入 ----
        [DataMember(Name = "gamepadEnabled")] public bool GamepadEnabled = true;
        [DataMember(Name = "keyboardEnabled")] public bool KeyboardEnabled = true;
        [DataMember(Name = "bindings")] public List<Binding> Bindings = new List<Binding>();
        [DataMember(Name = "profiles")] public List<Profile> Profiles = new List<Profile>();   // 各游戏自己的键位方案

        // ---- 作用范围 ----
        [DataMember(Name = "onlyInGames")] public bool OnlyInGames = true;
        [DataMember(Name = "games")] public List<string> Games = new List<string>();
        [DataMember(Name = "autoGame")] public bool AutoDetectGames = true;   // 全屏游戏自动识别，无需填进程名

        // ---- 外观 ----
        [DataMember(Name = "opacity")] public double Opacity = 0.95;
        [DataMember(Name = "lyricSize")] public int LyricSize = 34;
        [DataMember(Name = "titleSize")] public int TitleSize = 24;
        [DataMember(Name = "lyricColor")] public string LyricColor = "#FFF0C8";
        [DataMember(Name = "titleColor")] public string TitleColor = "#FFFFFF";
        [DataMember(Name = "artistColor")] public string ArtistColor = "#F59AB0";
        [DataMember(Name = "nextColor")] public string NextColor = "#B4B4B4";
        [DataMember(Name = "showNextLine")] public bool ShowNextLine = true;
        [DataMember(Name = "width")] public int Width = 1100;
        [DataMember(Name = "anchor")] public string Anchor = "BottomCenter";
        [DataMember(Name = "offsetX")] public int OffsetX = 0;
        [DataMember(Name = "offsetY")] public int OffsetY = 0;

        // ---- 行为 ----
        [DataMember(Name = "lyricOffset")] public double LyricOffset = 0.0;   // 正数 = 歌词提前
        [DataMember(Name = "overlayEnabled")] public bool OverlayEnabled = true;
        [DataMember(Name = "autostart")] public bool Autostart = false;

        public static string Folder
        {
            get
            {
                // 便携模式：exe 旁边有 data 文件夹 → 配置、日志、歌词缓存全存那儿，
                // 不碰 C 盘用户目录；整个文件夹搬盘 / 拷到另一台机器，键位照样在。
                try
                {
                    string portable = Path.Combine(Util.AppDir, "data");
                    if (Directory.Exists(portable)) return portable;
                }
                catch { }

                string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string d = Path.Combine(root, "LyricHUD");
                if (!Directory.Exists(d))
                {
                    // 老版本叫 GamepadLyrics：第一次启动新版本时，把旧配置（含歌词缓存）整份搬过来，
                    // 用户不用重新设一遍键位。
                    try
                    {
                        string old = Path.Combine(root, "GamepadLyrics");
                        if (Directory.Exists(old)) CopyTree(old, d);
                    }
                    catch (Exception ex) { Util.Log("迁移旧配置失败：" + ex.Message); }
                    if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                }
                return d;
            }
        }

        /// <summary>递归复制一个目录（迁移旧配置用）。</summary>
        static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from))
            {
                try { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true); } catch { }
            }
            foreach (string sub in Directory.GetDirectories(from))
            {
                try { CopyTree(sub, Path.Combine(to, Path.GetFileName(sub))); } catch { }
            }
        }

        public static string FilePath { get { return Path.Combine(Folder, "settings.json"); } }

        public static Settings Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return CreateDefault();

                // 有的编辑器会写 UTF-8 BOM，DataContractJsonSerializer 见到 BOM 会直接报错，
                // 所以先把 BOM 剥掉再解析。
                byte[] bytes = File.ReadAllBytes(FilePath);
                int skip = 0;
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) skip = 3;
                if (bytes.Length > skip)
                {
                    string raw = Encoding.UTF8.GetString(bytes, skip, bytes.Length - skip);
                    // 老配置里没有 autoGame 这个键。DataContract 反序列化不执行字段初始化器，
                    // 缺键会被读成 false，所以这里显式补成"默认开启"，避免升级后自动识别被静默关掉。
                    bool hasAutoKey = raw.IndexOf("\"autoGame\"", StringComparison.Ordinal) >= 0;
                    using (MemoryStream ms = new MemoryStream(bytes, skip, bytes.Length - skip))
                    {
                        DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(Settings));
                        Settings s = (Settings)ser.ReadObject(ms);
                        if (s != null)
                        {
                            if (!hasAutoKey) s.AutoDetectGames = true;
                            s.Normalize();
                            return s;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // 配置文件坏了：备份一份 .bad 再从默认值开始，绝不再静默覆盖用户的文件
                try
                {
                    string bad = FilePath + ".bad";
                    if (File.Exists(FilePath)) File.Copy(FilePath, bad, true);
                    Util.Log("settings.json 解析失败，已备份为 " + bad + "：" + ex.Message);
                }
                catch { }
            }
            return CreateDefault();
        }

        public void Save()
        {
            try
            {
                using (FileStream fs = File.Create(FilePath))
                {
                    DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(Settings));
                    ser.WriteObject(fs, this);
                }
            }
            catch { }
        }

        void Normalize()
        {
            if (Bindings == null) Bindings = new List<Binding>();
            if (Profiles == null) Profiles = new List<Profile>();
            for (int i = Profiles.Count - 1; i >= 0; i--)
            {
                if (Profiles[i] == null) { Profiles.RemoveAt(i); continue; }
                if (Profiles[i].Bindings == null) Profiles[i].Bindings = new List<Binding>();
                if (string.IsNullOrEmpty(Profiles[i].Name)) Profiles[i].Name = "方案 " + (i + 1);
            }
            if (Games == null) Games = new List<string>();
            if (string.IsNullOrEmpty(Anchor)) Anchor = "BottomCenter";
            if (Opacity < 0.15) Opacity = 0.15;
            if (Opacity > 1.0) Opacity = 1.0;
            if (LyricSize < 12) LyricSize = 12;
            if (TitleSize < 10) TitleSize = 10;
            if (Width < 300) Width = 300;
        }

        public static Settings CreateDefault()
        {
            Settings s = new Settings();
            // 默认不塞任何进程名：全屏游戏靠自动识别；窗口化游戏用设置页的"添加正在运行的程序"。
            // 手柄：LB 一键四手势（单击播放暂停 / 双击下一首 / 长按上一首 / 超长按开关浮层）
            s.Bindings.Add(Make(BindingDevices.Gamepad, 8, "Single", "PlayPause"));
            s.Bindings.Add(Make(BindingDevices.Gamepad, 8, "Double", "Next"));
            s.Bindings.Add(Make(BindingDevices.Gamepad, 8, "Hold", "Prev"));
            s.Bindings.Add(Make(BindingDevices.Gamepad, 8, "LongHold", "ToggleOverlay"));
            // 键盘：Ctrl+Alt+方向键 / 空格 / L / [ ]
            s.Bindings.Add(Key(0x25, "Ctrl,Alt", "Prev"));
            s.Bindings.Add(Key(0x27, "Ctrl,Alt", "Next"));
            s.Bindings.Add(Key(0x20, "Ctrl,Alt", "PlayPause"));
            s.Bindings.Add(Key(0x4C, "Ctrl,Alt", "ToggleOverlay"));
            s.Bindings.Add(Key(0x26, "Ctrl,Alt", "VolUp"));
            s.Bindings.Add(Key(0x28, "Ctrl,Alt", "VolDown"));
            s.Bindings.Add(Key(0xDB, "Ctrl,Alt", "OpacityDown"));
            s.Bindings.Add(Key(0xDD, "Ctrl,Alt", "OpacityUp"));
            return s;
        }

        static Binding Make(string device, int button, string gesture, string action)
        {
            Binding b = new Binding();
            b.Device = device; b.Button = button; b.Gesture = gesture; b.Action = action;
            return b;
        }

        static Binding Key(int vk, string mods, string action)
        {
            Binding b = new Binding();
            b.Device = BindingDevices.Keyboard; b.Key = vk; b.Action = action; b.Gesture = "Single";
            b.Ctrl = mods.IndexOf("Ctrl") >= 0;
            b.Alt = mods.IndexOf("Alt") >= 0;
            b.Shift = mods.IndexOf("Shift") >= 0;
            return b;
        }
    }

    /// <summary>
    /// 多方案合并规则：通用打底，命中的游戏方案叠上去。
    /// 同一个键位（同设备 + 同按钮或同按键 + 同手势）只留一条，后者覆盖前者。
    /// </summary>
    public static class ProfileLogic
    {
        /// <summary>程序名是否命中当前前台。留空 = 任何游戏都命中。</summary>
        public static bool Match(string procField, string fgProc)
        {
            if (string.IsNullOrEmpty(procField)) return true;
            if (string.IsNullOrEmpty(fgProc)) return false;
            string[] parts = procField.Split(new char[] { ',', ';', '|', '，', '；' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 4);
                if (p.Length == 0) continue;
                if (string.Equals(p, fgProc, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static List<Profile> Hits(Settings s, string fgProc)
        {
            List<Profile> hit = new List<Profile>();
            if (s == null || s.Profiles == null) return hit;
            for (int i = 0; i < s.Profiles.Count; i++)
            {
                Profile p = s.Profiles[i];
                if (p != null && p.Enabled && Match(p.Proc, fgProc)) hit.Add(p);
            }
            return hit;
        }

        /// <summary>输入线程真正要循环的那份绑定表。</summary>
        public static List<Binding> Effective(Settings s, string fgProc)
        {
            List<Binding> list = new List<Binding>();
            if (s == null) return list;
            List<Profile> hit = Hits(s, fgProc);
            bool noCommon = false;
            for (int i = 0; i < hit.Count; i++) if (hit[i].NoCommon) noCommon = true;
            if (!noCommon && s.Bindings != null)
            {
                for (int i = 0; i < s.Bindings.Count; i++) AddOrReplace(list, s.Bindings[i]);
            }
            for (int i = 0; i < hit.Count; i++)
            {
                List<Binding> bs = hit[i].Bindings;
                if (bs == null) continue;
                for (int j = 0; j < bs.Count; j++) AddOrReplace(list, bs[j]);
            }
            return list;
        }

        static void AddOrReplace(List<Binding> list, Binding b)
        {
            if (b == null || b.Device == null) return;
            string id = Identity(b);
            for (int i = 0; i < list.Count; i++)
            {
                if (Identity(list[i]) == id) { list[i] = b; return; }
            }
            list.Add(b);
        }

        static string Identity(Binding b)
        {
            if (b.Device == BindingDevices.Gamepad) return "P|" + b.Button + "|" + b.Gesture;
            return "K|" + b.Key + "|" + (b.Ctrl ? 1 : 0) + (b.Alt ? 1 : 0) + (b.Shift ? 1 : 0) + "|" + b.Gesture;
        }

        /// <summary>给界面显示：现在生效的是哪几套。</summary>
        public static string ActiveNames(Settings s, string fgProc)
        {
            List<Profile> hit = Hits(s, fgProc);
            string r = "通用";
            for (int i = 0; i < hit.Count; i++) r += " + " + hit[i].Name;
            return r;
        }
    }

    public static class BindingDevices
    {
        public const string Gamepad = "Gamepad";
        public const string Keyboard = "Keyboard";
    }

    /// <summary>动作定义 + 中文名。</summary>
    public static class Actions
    {
        public static readonly string[] All = new string[]
        {
            "PlayPause", "Next", "Prev", "VolUp", "VolDown",
            "ToggleOverlay", "OpacityUp", "OpacityDown"
        };

        public static string Name(string action)
        {
            switch (action)
            {
                case "PlayPause": return "播放 / 暂停";
                case "Next": return "下一首";
                case "Prev": return "上一首";
                case "VolUp": return "音量 +";
                case "VolDown": return "音量 -";
                case "ToggleOverlay": return "开关歌词浮层";
                case "OpacityUp": return "浮层更不透明";
                case "OpacityDown": return "浮层更透明";
            }
            return action;
        }
    }

    public static class Gestures
    {
        public static readonly string[] All = new string[] { "Single", "Double", "Hold", "LongHold" };

        public static string Name(string g)
        {
            switch (g)
            {
                case "Single": return "单击";
                case "Double": return "双击";
                case "Hold": return "长按(0.6~1.2秒松手)";
                case "LongHold": return "超长按(按满1.2秒)";
            }
            return g;
        }
    }

    /// <summary>XInput 按钮序号 → 显示名。</summary>
    public static class Buttons
    {
        public static readonly string[] Names = new string[]
        {
            "十字键 上", "十字键 下", "十字键 左", "十字键 右",
            "Start", "Back", "左摇杆按下", "右摇杆按下",
            "LB", "RB", "A", "B", "X", "Y", "LT", "RT"
        };

        public static string Name(int index)
        {
            if (index >= 0 && index < Names.Length) return Names[index];
            return "按钮 #" + index;
        }
    }
}
