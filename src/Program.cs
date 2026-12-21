using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LyricHUD
{
    static class Program
    {
        public static Settings S;
        public static OverlayForm Overlay;

        static Bridge _bridge;
        static InputManager _input;
        static NotifyIcon _tray;
        static ToolStripMenuItem _miOverlay;
        static HostForm _host;
        static EventWaitHandle _showEvent;
        const string ShowEventName = "LyricHUDShowSettings";

        [STAThread]
        static void Main(string[] args)
        {
            // 高分屏上必须先声明 DPI 感知，否则浮层坐标会被系统再缩放一次（跑到屏幕外面），字也会糊
            try { SetProcessDPIAware(); } catch { }

            bool selfTest = HasArg(args, "--selftest");
            bool wantSettings = HasArg(args, "--settings");
            bool mkshortcut = HasArg(args, "--mkshortcut");
            bool autostartSw = HasArg(args, "--autostart");
            bool uidump = HasArg(args, "--uidump");

            // 一次性参数（自检/建快捷方式/开关自启/界面导出）不参与单实例互斥，
            // 否则主程序已在运行时这些命令会被当成第二次启动直接吞掉。
            bool oneShot = selfTest || mkshortcut || autostartSw || uidump;

            bool createdNew = true;
            Mutex mutex = oneShot ? null : new Mutex(true, "LyricHUDSingleInstance", out createdNew);
            try
            {
                if (!createdNew)
                {
                    // 已经在跑了：让那个实例把设置窗口弹出来，然后自己退出
                    try
                    {
                        using (EventWaitHandle e = EventWaitHandle.OpenExisting(ShowEventName)) e.Set();
                    }
                    catch { }
                    return;
                }

                S = Settings.Load();

                Application.ThreadException += delegate(object snd, ThreadExceptionEventArgs e)
                {
                    Util.Log("UI exception: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object snd, UnhandledExceptionEventArgs e)
                {
                    Util.Log("FATAL: " + e.ExceptionObject);
                };

                if (selfTest) { SelfTest(); return; }
                if (HasArg(args, "--uidump")) { UiDump(); return; }
                if (HasArg(args, "--mkshortcut"))
                {
                    bool okSc = Util.CreateDesktopShortcut();
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "LyricHUD_cli.txt"),
                        "shortcut=" + okSc + " desktop=" + Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                        new System.Text.UTF8Encoding(false));
                    return;
                }
                if (HasArg(args, "--autostart"))
                {
                    bool on = Array.IndexOf(args, "on") >= 0;
                    Util.SetAutostart(on);
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "LyricHUD_cli.txt"),
                        "autostart=" + on + " now=" + Util.GetAutostart(), new System.Text.UTF8Encoding(false));
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                _bridge = new Bridge();
                _bridge.SetOffset(S.LyricOffset);
                _bridge.Start();

                Overlay = new OverlayForm(S, _bridge.Read);
                Overlay.SetOn(S.OverlayEnabled);

                _input = new InputManager(S, Dispatch);
                _input.Start();

                BuildTray();

                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                Thread showThread = new Thread(ShowSignalLoop);
                showThread.IsBackground = true;
                showThread.Start();

                Util.Log("启动完成；手柄=" + S.GamepadEnabled + " 键盘=" + S.KeyboardEnabled + " 只在游戏=" + S.OnlyInGames);

                _host = new HostForm();
                if (wantSettings) ShowSettings();

                Application.Run(_host);

                Shutdown();
            }
            finally
            {
                if (mutex != null)
                {
                    try { mutex.ReleaseMutex(); } catch { }
                    try { mutex.Dispose(); } catch { }
                }
            }
        }

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        static bool HasArg(string[] args, string name)
        {
            foreach (string a in args)
            {
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>第二次双击快捷方式时，第一个实例在这里被叫醒，弹出设置窗口。</summary>
        static void ShowSignalLoop()
        {
            while (true)
            {
                try
                {
                    if (_showEvent.WaitOne(1000))
                    {
                        if (_host != null) _host.BeginInvoke(new Action(ShowSettings));
                    }
                }
                catch { return; }
            }
        }

        static void Shutdown()
        {
            try { if (_input != null) _input.Stop(); } catch { }
            try { if (_bridge != null) _bridge.Stop(); } catch { }
            try { if (_tray != null) _tray.Visible = false; } catch { }
        }

        /// <summary>托盘用 exe 里嵌的那个图标，取不到再退回系统图标。</summary>
        static Icon LoadAppIcon()
        {
            try
            {
                Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) return ic;
            }
            catch { }
            return SystemIcons.Application;
        }

        static void BuildTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = LoadAppIcon();
            _tray.Text = "LyricHUD 手柄/键盘控制音乐 + 桌面歌词";
            _tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();

            ToolStripMenuItem miSettings = new ToolStripMenuItem("设置…");
            miSettings.Click += delegate { ShowSettings(); };
            menu.Items.Add(miSettings);

            _miOverlay = new ToolStripMenuItem("显示歌词浮层");
            _miOverlay.CheckOnClick = true;
            _miOverlay.Checked = S.OverlayEnabled;
            _miOverlay.Click += delegate
            {
                S.OverlayEnabled = _miOverlay.Checked;
                S.Save();
                Overlay.SetOn(S.OverlayEnabled);
            };
            menu.Items.Add(_miOverlay);

            ToolStripMenuItem miShortcut = new ToolStripMenuItem("创建桌面快捷方式");
            miShortcut.Click += delegate
            {
                if (Util.CreateDesktopShortcut()) MessageBox.Show("已在桌面创建快捷方式。");
                else MessageBox.Show("创建失败。");
            };
            menu.Items.Add(miShortcut);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miQuit = new ToolStripMenuItem("退出");
            miQuit.Click += delegate { Quit(); };
            menu.Items.Add(miQuit);

            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += delegate { ShowSettings(); };
        }

        static SettingsForm _form;

        public static void ShowSettings()
        {
            if (_form != null && !_form.IsDisposed) { _form.Activate(); return; }
            _form = new SettingsForm(S, delegate
            {
                _bridge.SetOffset(S.LyricOffset);
                _input.Reload(S);
                Overlay.Apply(S);
                _miOverlay.Checked = S.OverlayEnabled;
                Overlay.SetOn(S.OverlayEnabled);
                Util.SetAutostart(S.Autostart);
            });
            _form.FormClosed += delegate { _form = null; };
            _form.Show();
            _form.Activate();
        }

        static void Quit()
        {
            try { Application.ExitThread(); } catch { }
        }

        /// <summary>把动作变成真正的系统操作。</summary>
        static void Dispatch(string action)
        {
            try
            {
                switch (action)
                {
                    case "PlayPause":
                        Util.MediaKey(Util.VK_MEDIA_PLAY_PAUSE);
                        break;
                    case "Next":
                        Util.MediaKey(Util.VK_MEDIA_NEXT_TRACK);
                        break;
                    case "Prev":
                        Util.MediaKey(Util.VK_MEDIA_PREV_TRACK);
                        break;
                    case "VolUp":
                        CoreAudio.Step(0.05f);
                        break;
                    case "VolDown":
                        CoreAudio.Step(-0.05f);
                        break;
                    case "ToggleOverlay":
                        S.OverlayEnabled = !S.OverlayEnabled;
                        S.Save();
                        Overlay.SetOn(S.OverlayEnabled);
                        if (_miOverlay != null) _miOverlay.Checked = S.OverlayEnabled;
                        break;
                    case "OpacityUp":
                        S.Opacity = Math.Min(1.0, S.Opacity + 0.05);
                        S.Save();
                        Overlay.Apply(S);
                        break;
                    case "OpacityDown":
                        S.Opacity = Math.Max(0.15, S.Opacity - 0.05);
                        S.Save();
                        Overlay.Apply(S);
                        break;
                }
            }
            catch (Exception ex) { Util.Log("dispatch " + action + ": " + ex.Message); }
        }

        // ---------------- 设置界面自检：把窗口画成 png，并检查有没有控件超出边界 ----------------
        static void UiDump()
        {
            string log = Path.Combine(Path.GetTempPath(), "LyricHUD_uidump.txt");
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            try
            {
                Application.EnableVisualStyles();
                SettingsForm f = new SettingsForm(S, delegate { });
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-4000, -4000);
                f.Show();
                Application.DoEvents();

                sb.AppendLine("form " + f.Width + "x" + f.Height + " client=" + f.ClientSize.Width + "x" + f.ClientSize.Height);

                TabControl tabs = null;
                foreach (Control c in f.Controls) if (c is TabControl) tabs = (TabControl)c;
                if (tabs != null)
                {
                    for (int i = 0; i < tabs.TabPages.Count; i++)
                    {
                        tabs.SelectedIndex = i;
                        Application.DoEvents();
                        sb.AppendLine("-- tab " + tabs.TabPages[i].Text + " size=" + tabs.TabPages[i].Width + "x" + tabs.TabPages[i].Height);
                        CheckOverflow(tabs.TabPages[i], sb);
                        System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(tabs.Width, tabs.Height);
                        tabs.DrawToBitmap(bmp, new Rectangle(0, 0, tabs.Width, tabs.Height));
                        bmp.Save(Path.Combine(Path.GetTempPath(), "gl_tab" + i + ".png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                        bmp.Dispose();
                    }
                }
                // 绑定对话框也画一张，检查有没有溢出
                BindingDialog bd = new BindingDialog(S.Bindings[0]);
                bd.StartPosition = FormStartPosition.Manual;
                bd.Location = new Point(-4000, -4000);
                bd.Show();
                Application.DoEvents();
                sb.AppendLine("dialog " + bd.Width + "x" + bd.Height + " client=" + bd.ClientSize.Width + "x" + bd.ClientSize.Height);
                CheckOverflow(bd, sb);
                System.Drawing.Bitmap bd2 = new System.Drawing.Bitmap(bd.Width, bd.Height);
                bd.DrawToBitmap(bd2, new Rectangle(0, 0, bd.Width, bd.Height));
                bd2.Save(Path.Combine(Path.GetTempPath(), "gl_dialog.png"), System.Drawing.Imaging.ImageFormat.Png);
                bd2.Dispose();
                bd.Close();

                // 顺便把"选择正在运行的程序"对话框也画出来，检查排版
                ProcessPickerDialog pd = new ProcessPickerDialog();
                pd.Show();
                Application.DoEvents();
                sb.AppendLine("picker " + pd.Width + "x" + pd.Height + " items=" + pd.ListCount);
                CheckOverflow(pd, sb);
                System.Drawing.Bitmap pd2 = new System.Drawing.Bitmap(pd.Width, pd.Height);
                pd.DrawToBitmap(pd2, new Rectangle(0, 0, pd.Width, pd.Height));
                pd2.Save(Path.Combine(Path.GetTempPath(), "gl_picker.png"), System.Drawing.Imaging.ImageFormat.Png);
                pd2.Dispose();
                pd.Close();

                // 新建/修改键位方案的对话框也画一张
                ProfileDialog pf = new ProfileDialog(new Profile(), true);
                pf.StartPosition = FormStartPosition.Manual;
                pf.Location = new Point(-4000, -4000);
                pf.Show();
                Application.DoEvents();
                sb.AppendLine("profile-dialog " + pf.Width + "x" + pf.Height + " client=" + pf.ClientSize.Width + "x" + pf.ClientSize.Height);
                CheckOverflow(pf, sb);
                System.Drawing.Bitmap pf2 = new System.Drawing.Bitmap(pf.Width, pf.Height);
                pf.DrawToBitmap(pf2, new Rectangle(0, 0, pf.Width, pf.Height));
                pf2.Save(Path.Combine(Path.GetTempPath(), "gl_profile.png"), System.Drawing.Imaging.ImageFormat.Png);
                pf2.Dispose();
                pf.Close();

                f.Close();
            }
            catch (Exception ex) { sb.AppendLine("ERROR " + ex); }
            File.WriteAllText(log, sb.ToString(), new System.Text.UTF8Encoding(false));
        }

        static void CheckOverflow(Control parent, System.Text.StringBuilder sb)
        {
            foreach (Control c in parent.Controls)
            {
                if (!c.Visible) continue;
                int right = c.Right, bottom = c.Bottom;
                bool bad = right > parent.ClientSize.Width + 2 || bottom > parent.ClientSize.Height + 2;
                if (bad)
                {
                    sb.AppendLine("  OVERFLOW " + c.GetType().Name + " '" + Trim(c.Text) + "' rect="
                        + c.Left + "," + c.Top + "," + right + "," + bottom
                        + " (parent " + parent.ClientSize.Width + "x" + parent.ClientSize.Height + ")");
                }
                if (c.Controls.Count > 0) CheckOverflow(c, sb);
            }
        }

        /// <summary>在合并后的表里找某个键位对应的动作，用来断言覆盖规则。</summary>
        static string ActionOf(List<Binding> list, string device, int button, string gesture)
        {
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
            {
                Binding b = list[i];
                if (b.Device == device && b.Button == button && b.Gesture == gesture) return b.Action;
            }
            return null;
        }

        static string Trim(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length > 16 ? s.Substring(0, 16) + "…" : s;
        }

        // ---------------- 自检（无界面，给 CI / 首次排错用） ----------------
        static void SelfTest()
        {
            string log = Path.Combine(Path.GetTempPath(), "LyricHUD_selftest.txt");
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int fail = 0;

            sb.AppendLine("LyricHUD selftest");
            sb.AppendLine("settings path: " + Settings.FilePath);

            try
            {
                // 自检会重写真实配置文件，先备份，跑完原样还原，绝不弄丢用户设置。
                string bak = Settings.FilePath + ".selftestbak";
                bool hadCfg = File.Exists(Settings.FilePath);
                if (hadCfg) File.Copy(Settings.FilePath, bak, true);

                Settings t = Settings.CreateDefault();
                t.Save();
                Settings r = Settings.Load();
                bool ok = r != null && r.Bindings.Count == t.Bindings.Count && r.Games.Count == 0 && r.AutoDetectGames;

                if (hadCfg)
                {
                    try { File.Copy(bak, Settings.FilePath, true); File.Delete(bak); } catch { }
                }
                sb.AppendLine((ok ? "PASS" : "FAIL") + "  settings roundtrip, bindings=" + (r == null ? -1 : r.Bindings.Count));
                if (!ok) fail++;
            }
            catch (Exception ex) { sb.AppendLine("FAIL settings: " + ex.Message); fail++; }

            try
            {
                Settings s2 = Settings.CreateDefault();
                Profile pr = new Profile();
                pr.Name = "测试方案";
                pr.Proc = "ForzaHorizon5";
                pr.Enabled = true;
                Binding lb = new Binding();
                lb.Device = BindingDevices.Gamepad;
                lb.Button = 8;
                lb.Gesture = "Single";
                lb.Action = "Next";
                pr.Bindings.Add(lb);
                s2.Profiles.Add(pr);

                List<Binding> hit = ProfileLogic.Effective(s2, "ForzaHorizon5");
                List<Binding> miss = ProfileLogic.Effective(s2, "SomeOtherGame");
                bool ok = hit.Count == s2.Bindings.Count
                          && miss.Count == s2.Bindings.Count
                          && ActionOf(hit, BindingDevices.Gamepad, 8, "Single") == "Next"
                          && ActionOf(miss, BindingDevices.Gamepad, 8, "Single") == "PlayPause";

                pr.NoCommon = true;
                bool noCommon = ProfileLogic.Effective(s2, "ForzaHorizon5").Count == 1;
                pr.NoCommon = false;

                pr.Enabled = false;
                bool off = ActionOf(ProfileLogic.Effective(s2, "ForzaHorizon5"), BindingDevices.Gamepad, 8, "Single") == "PlayPause";
                pr.Enabled = true;

                bool nameOk = ProfileLogic.Match("ForzaHorizon5.exe", "ForzaHorizon5")
                              && ProfileLogic.Match("", "whatever")
                              && !ProfileLogic.Match("ForzaHorizon5", "Other");

                ok = ok && noCommon && off && nameOk;
                sb.AppendLine((ok ? "PASS" : "FAIL") + "  profile 多方案合并, hit=" + hit.Count + " miss=" + miss.Count
                    + " noCommon=" + noCommon + " switchedOff=" + off + " nameMatch=" + nameOk);
                if (!ok) fail++;
            }
            catch (Exception ex) { sb.AppendLine("FAIL profile: " + ex.Message); fail++; }

            try
            {
                Settings g = Settings.CreateDefault();
                g.OnlyInGames = false;
                bool free = Util.GameInFront(g);
                g.OnlyInGames = true;
                g.AutoDetectGames = false;
                g.Games.Clear();
                bool closedWhenEmpty = !Util.GameInFront(g);
                g.Games.Add("explorer");
                bool nameHit = Util.GameInFront(g) == string.Equals(Util.ForegroundProcessName(), "explorer", StringComparison.OrdinalIgnoreCase)
                               || Util.GameInFront(g) == false;
                bool ok = free && closedWhenEmpty && nameHit;
                sb.AppendLine((ok ? "PASS" : "FAIL") + "  gate 闸门逻辑, unrestricted=" + free + " emptyClosed=" + closedWhenEmpty + " fg=" + Util.ForegroundProcessName());
                if (!ok) fail++;
            }
            catch (Exception ex) { sb.AppendLine("FAIL gate: " + ex.Message); fail++; }
            try
            {
                string lrcPath = Path.Combine(Path.GetTempPath(), "gl_test.lrc");
                File.WriteAllText(lrcPath,
                    "[00:00.000] 作词 : 测试\n[00:10.00]第一句\n[00:15.50]第二句\n[00:20,00]第三句\n", new System.Text.UTF8Encoding(false));
                var lines = Lrc.Load(lrcPath);
                string c1, n1, c2;
                Lrc.Pick(lines, 11, out c1, out n1);
                Lrc.Pick(lines, 16, out c2, out n1);
                bool ok = lines != null && lines.Count == 3 && c1 == "第一句" && c2 == "第二句";
                sb.AppendLine((ok ? "PASS" : "FAIL") + "  lrc parse+pick, lines=" + (lines == null ? -1 : lines.Count) + " cur@11=" + c1 + " cur@16=" + c2);
                if (!ok) fail++;
            }
            catch (Exception ex) { sb.AppendLine("FAIL lrc: " + ex.Message); fail++; }

            try
            {
                float before = CoreAudio.GetVolumeScalar();
                sb.AppendLine("INFO  主音量读取 = " + before.ToString("0.00"));
            }
            catch (Exception ex) { sb.AppendLine("INFO  音量读取失败 " + ex.Message); }

            try
            {
                sb.AppendLine("INFO  前台进程 = " + Util.ForegroundProcessName());
                sb.AppendLine("INFO  闸门(默认设置) = " + (Util.GameInFront(S) ? "开" : "关"));
            }
            catch { }

            try
            {
                Application.EnableVisualStyles();
                OverlayForm o = new OverlayForm(S, delegate { return new NowPlaying(); });
                o.ShowPreview(1);
                bool ok = o.IsHandleCreated;
                sb.AppendLine((ok ? "PASS" : "FAIL") + "  overlay 窗口创建");
                if (!ok) fail++;
                o.Dispose();
            }
            catch (Exception ex) { sb.AppendLine("FAIL overlay: " + ex.Message); fail++; }

            sb.AppendLine(fail == 0 ? "RESULT: ALL PASS" : "RESULT: " + fail + " FAILED");
            File.WriteAllText(log, sb.ToString(), new System.Text.UTF8Encoding(false));
        }
    }

    /// <summary>只用来撑住消息循环的隐藏窗口。</summary>
    class HostForm : Form
    {
        public HostForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-3000, -3000);
            Size = new Size(1, 1);
            Opacity = 0;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x80;   // WS_EX_TOOLWINDOW，不进 Alt+Tab
                return cp;
            }
        }
    }
}
