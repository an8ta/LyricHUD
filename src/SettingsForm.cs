using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LyricHUD
{
    /// <summary>设置窗口：输入绑定 / 外观 / 行为。</summary>
    public class SettingsForm : Form
    {
        Settings _s;
        Action _onSave;

        CheckBox _chkPad, _chkKb;
        ListView _lvPad, _lvKb;
        ListView _lvPlanPad, _lvPlanKb;      // 键位方案列表（第 0 行永远是"通用"）
        Label _lblCurPad, _lblCurKb;
        int _planIdx = 0;                    // 0 = 通用，1..N = 第几套游戏方案
        bool _planSync;                      // 两个页签互相同步时别再触发事件
        TrackBar _tbOpacity;
        Label _lbOpacity;
        NumericUpDown _numLyric, _numTitle, _numWidth, _numOffX, _numOffY, _numLyricOffset;
        ComboBox _cbAnchor;
        CheckBox _chkNext, _chkOnlyGame, _chkAutostart, _chkAuto;
        Label _lblGate;
        Timer _gateTimer;
        TextBox _txtGames;
        Button _bLyricColor, _bTitleColor, _bArtistColor, _bNextColor;

        public SettingsForm(Settings s, Action onSave)
        {
            _s = s;
            _onSave = onSave;

            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = "LyricHUD 设置";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(780, 640);
            Font = new Font("微软雅黑", 9f);

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Padding = new Point(14, 6);

            TabPage p1 = new TabPage("手柄");
            TabPage p2 = new TabPage("键盘");
            TabPage p3 = new TabPage("外观");
            TabPage p4 = new TabPage("行为");
            tabs.TabPages.Add(p1);
            tabs.TabPages.Add(p2);
            tabs.TabPages.Add(p3);
            tabs.TabPages.Add(p4);

            BuildPadTab(p1);
            BuildKbTab(p2);
            BuildLookTab(p3);
            BuildBehaviorTab(p4);

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 52;

            Button ok = new Button();
            ok.Text = "保存并应用";
            ok.Size = new Size(120, 32);
            ok.Location = new Point(560, 10);
            ok.Click += delegate { SaveAll(); };
            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Size = new Size(80, 32);
            cancel.Location = new Point(470, 10);
            cancel.Click += delegate { Close(); };
            bottom.Controls.Add(ok);
            bottom.Controls.Add(cancel);

            Controls.Add(tabs);
            Controls.Add(bottom);

            LoadFromSettings();
            ScaleToDpi();
        }

        /// <summary>按当前 DPI 等比放大整个窗口，150% 缩放下文字才不会被挤爆。</summary>
        void ScaleToDpi()
        {
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    float f = g.DpiX / 96f;
                    if (f > 1.01f) Scale(new SizeF(f, f));
                }
            }
            catch { }
        }

        // ---------------- 手柄页 ----------------
        void BuildPadTab(TabPage p)
        {
            _chkPad = new CheckBox();
            _chkPad.Text = "使用手柄（XInput，Xbox 手柄即插即用）";
            _chkPad.Location = new Point(16, 8);
            _chkPad.AutoSize = true;
            p.Controls.Add(_chkPad);

            _lvPlanPad = MakePlanBar(p);
            _lblCurPad = MakeCurLabel(p);
            _lvPad = MakeBindingList(p, 166, 250);
            _lvPad.Columns.Add("动作", 200);
            _lvPad.Columns.Add("手柄按钮", 250);
            _lvPad.Columns.Add("手势", 290);
            _lvPad.DoubleClick += delegate { EditBinding(_lvPad); };

            p.Controls.Add(MakeSmallButton("添加", 16, 424, delegate { AddBinding(BindingDevices.Gamepad); }));
            p.Controls.Add(MakeSmallButton("修改", 114, 424, delegate { EditBinding(_lvPad); }));
            p.Controls.Add(MakeSmallButton("删除", 212, 424, delegate { DeleteBinding(_lvPad); }));

            Label tip = new Label();
            tip.AutoSize = false;
            tip.Location = new Point(16, 462);
            tip.Size = new Size(740, 90);
            tip.ForeColor = Color.DimGray;
            tip.Text = "同一个手柄按钮可以绑四种手势：单击 / 双击 / 长按(0.6~1.2 秒松手) / 超长按(按满 1.2 秒)。"
                + "上面选「通用」时改的是所有游戏都生效的那套；选某个游戏方案时，只改那个游戏的。"
                + "两边同一个键位的绑定，以游戏方案为准（游戏方案盖住通用）。";
            p.Controls.Add(tip);
        }

        // ---------------- 键盘页 ----------------
        void BuildKbTab(TabPage p)
        {
            _chkKb = new CheckBox();
            _chkKb.Text = "使用键盘快捷键（不玩手柄时用这套）";
            _chkKb.Location = new Point(16, 8);
            _chkKb.AutoSize = true;
            p.Controls.Add(_chkKb);

            _lvPlanKb = MakePlanBar(p);
            _lblCurKb = MakeCurLabel(p);
            _lvKb = MakeBindingList(p, 166, 250);
            _lvKb.Columns.Add("动作", 240);
            _lvKb.Columns.Add("快捷键", 500);
            _lvKb.DoubleClick += delegate { EditBinding(_lvKb); };

            p.Controls.Add(MakeSmallButton("添加", 16, 424, delegate { AddBinding(BindingDevices.Keyboard); }));
            p.Controls.Add(MakeSmallButton("修改", 114, 424, delegate { EditBinding(_lvKb); }));
            p.Controls.Add(MakeSmallButton("删除", 212, 424, delegate { DeleteBinding(_lvKb); }));

            Label tip = new Label();
            tip.AutoSize = false;
            tip.Location = new Point(16, 462);
            tip.Size = new Size(740, 90);
            tip.ForeColor = Color.DimGray;
            tip.Text = "键盘绑定不分手势，按下就触发。建议带 Ctrl+Alt 之类的修饰键，免得和游戏按键冲突。"
                + "上面的方案列表和手柄页是同一份数据：在第 0 行「通用」里改，所有游戏都受影响；"
                + "在某个游戏方案里改，只影响那个游戏。";
            p.Controls.Add(tip);
        }

        // ---------------- 方案条（手柄页 / 键盘页共用） ----------------
        ListView MakePlanBar(TabPage p)
        {
            Label lb = new Label();
            lb.AutoSize = true;
            lb.Location = new Point(16, 32);
            lb.Text = "键位方案（勾上才生效；第 0 行「通用」永远生效）";
            p.Controls.Add(lb);

            ListView lv = new ListView();
            lv.Location = new Point(16, 52);
            lv.Size = new Size(520, 86);
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.MultiSelect = false;
            lv.CheckBoxes = true;
            lv.Columns.Add("方案", 140);
            lv.Columns.Add("生效条件", 350);
            lv.ItemCheck += PlanCheck;
            lv.SelectedIndexChanged += PlanSelect;
            lv.DoubleClick += delegate { EditProfile(); };
            p.Controls.Add(lv);

            Button nb = new Button();
            nb.Text = "新建方案";
            nb.Location = new Point(548, 52);
            nb.Size = new Size(104, 26);
            nb.Click += delegate { NewProfile(); };
            p.Controls.Add(nb);

            Button eb = new Button();
            eb.Text = "修改方案";
            eb.Location = new Point(548, 82);
            eb.Size = new Size(104, 26);
            eb.Click += delegate { EditProfile(); };
            p.Controls.Add(eb);

            Button db = new Button();
            db.Text = "删除方案";
            db.Location = new Point(548, 112);
            db.Size = new Size(104, 26);
            db.Click += delegate { DeleteProfile(); };
            p.Controls.Add(db);

            return lv;
        }

        Label MakeCurLabel(TabPage p)
        {
            Label l = new Label();
            l.AutoSize = false;
            l.Location = new Point(16, 142);
            l.Size = new Size(740, 20);
            l.ForeColor = Color.SteelBlue;
            p.Controls.Add(l);
            return l;
        }

        ListView MakeBindingList(TabPage p, int y, int h)
        {
            ListView lv = new ListView();
            lv.Location = new Point(16, y);
            lv.Size = new Size(740, h);
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.GridLines = true;
            lv.MultiSelect = false;
            p.Controls.Add(lv);
            return lv;
        }

        // ---------------- 方案：数据 ----------------
        List<Binding> CurrentBindings()
        {
            if (_planIdx <= 0 || _planIdx > _s.Profiles.Count) return _s.Bindings;
            return _s.Profiles[_planIdx - 1].Bindings;
        }

        string CurrentPlanName()
        {
            if (_planIdx <= 0 || _planIdx > _s.Profiles.Count) return "通用（所有游戏都生效）";
            Profile pr = _s.Profiles[_planIdx - 1];
            string cond = string.IsNullOrEmpty(pr.Proc) ? "任何游戏都叠加" : "仅 " + pr.Proc;
            return pr.Name + "（" + cond + (pr.Enabled ? "，已勾选" : "，没勾选") + "）";
        }

        void UpdatePlanLabels()
        {
            string t = "正在编辑：" + CurrentPlanName() + "    ↓ 下面这张表只属于它";
            if (_lblCurPad != null) _lblCurPad.Text = t;
            if (_lblCurKb != null) _lblCurKb.Text = t;
        }

        void FillPlanLists()
        {
            _planSync = true;
            try
            {
                FillPlan(_lvPlanPad);
                FillPlan(_lvPlanKb);
            }
            finally { _planSync = false; }
            UpdatePlanLabels();
        }

        void FillPlan(ListView lv)
        {
            if (lv == null) return;
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                ListViewItem c = new ListViewItem("通用");
                c.SubItems.Add("所有游戏 + 桌面，永远生效（底层）");
                c.Checked = true;
                lv.Items.Add(c);
                for (int i = 0; i < _s.Profiles.Count; i++)
                {
                    Profile pr = _s.Profiles[i];
                    ListViewItem it = new ListViewItem(string.IsNullOrEmpty(pr.Name) ? "（未命名）" : pr.Name);
                    string cond = string.IsNullOrEmpty(pr.Proc) ? "任何游戏都叠加" : pr.Proc;
                    if (pr.NoCommon) cond += " · 不继承通用";
                    it.SubItems.Add(cond);
                    it.Checked = pr.Enabled;
                    lv.Items.Add(it);
                }
                if (_planIdx >= lv.Items.Count) _planIdx = 0;
                if (lv.Items.Count > 0) lv.Items[_planIdx].Selected = true;
            }
            finally { lv.EndUpdate(); }
        }

        void PlanCheck(object sender, ItemCheckEventArgs e)
        {
            if (_planSync) return;
            if (e.Index <= 0) { e.NewValue = CheckState.Checked; return; }   // 通用不许关
            int i = e.Index - 1;
            if (i < 0 || i >= _s.Profiles.Count) return;
            _s.Profiles[i].Enabled = (e.NewValue == CheckState.Checked);
            _planSync = true;
            try
            {
                ListView other = (sender == _lvPlanPad) ? _lvPlanKb : _lvPlanPad;
                if (other != null)
                {
                    for (int k = 1; k < other.Items.Count && k <= _s.Profiles.Count; k++)
                        other.Items[k].Checked = _s.Profiles[k - 1].Enabled;
                }
            }
            finally { _planSync = false; }
            UpdatePlanLabels();
        }

        void PlanSelect(object sender, EventArgs e)
        {
            if (_planSync) return;
            ListView lv = sender as ListView;
            if (lv == null || lv.SelectedIndices.Count == 0) return;
            int idx = lv.SelectedIndices[0];
            if (idx == _planIdx) return;
            _planIdx = idx;
            _planSync = true;
            try
            {
                ListView other = (lv == _lvPlanPad) ? _lvPlanKb : _lvPlanPad;
                if (other != null && idx < other.Items.Count) other.Items[idx].Selected = true;
            }
            finally { _planSync = false; }
            RefreshList();
            UpdatePlanLabels();
        }

        void NewProfile()
        {
            Profile pr = new Profile();
            pr.Name = "新方案 " + (_s.Profiles.Count + 1);
            ProfileDialog d = new ProfileDialog(pr, true);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            _s.Profiles.Add(d.Result);
            _planIdx = _s.Profiles.Count;
            FillPlanLists();
            RefreshList();
        }

        void EditProfile()
        {
            if (_planIdx <= 0 || _planIdx > _s.Profiles.Count)
            {
                MessageBox.Show("「通用」就是下面那张表，直接增删改条目即可，它没有名字可以改。");
                return;
            }
            Profile pr = _s.Profiles[_planIdx - 1];
            ProfileDialog d = new ProfileDialog(pr, false);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            pr.Name = d.Result.Name;
            pr.Proc = d.Result.Proc;
            pr.Enabled = d.Result.Enabled;
            pr.NoCommon = d.Result.NoCommon;
            FillPlanLists();
            RefreshList();
        }

        void DeleteProfile()
        {
            if (_planIdx <= 0 || _planIdx > _s.Profiles.Count)
            {
                MessageBox.Show("「通用」不能删除。");
                return;
            }
            Profile pr = _s.Profiles[_planIdx - 1];
            if (MessageBox.Show("删除方案「" + pr.Name + "」？它里面的键位会一起删掉。", "确认删除",
                MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            _s.Profiles.RemoveAt(_planIdx - 1);
            _planIdx = 0;
            FillPlanLists();
            RefreshList();
        }
        Button MakeSmallButton(string text, int x, int y, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(90, 30);
            b.Click += onClick;
            return b;
        }

        // ---------------- 外观页 ----------------
        void BuildLookTab(TabPage p)
        {
            int y = 16;
            p.Controls.Add(MakeLabel("浮层不透明度", 16, y + 4));
            _tbOpacity = new TrackBar();
            _tbOpacity.Minimum = 15;
            _tbOpacity.Maximum = 100;
            _tbOpacity.TickFrequency = 10;
            _tbOpacity.Location = new Point(130, y);
            _tbOpacity.Size = new Size(420, 45);
            _tbOpacity.ValueChanged += delegate { _lbOpacity.Text = _tbOpacity.Value + "%"; };
            p.Controls.Add(_tbOpacity);
            _lbOpacity = MakeLabel("95%", 560, y + 10);
            p.Controls.Add(_lbOpacity);
            y += 56;

            p.Controls.Add(MakeLabel("歌词字号", 16, y + 4));
            _numLyric = MakeNum(130, y, 70, 12, 96);
            p.Controls.Add(_numLyric);
            p.Controls.Add(MakeLabel("歌名字号", 220, y + 4));
            _numTitle = MakeNum(300, y, 70, 10, 72);
            p.Controls.Add(_numTitle);
            p.Controls.Add(MakeLabel("浮层宽度", 390, y + 4));
            _numWidth = MakeNum(470, y, 90, 300, 2400);
            _numWidth.Increment = 50;
            p.Controls.Add(_numWidth);
            y += 44;

            p.Controls.Add(MakeLabel("歌词颜色", 16, y + 4));
            _bLyricColor = MakeColorButton(130, y);
            p.Controls.Add(_bLyricColor);
            p.Controls.Add(MakeLabel("歌名颜色", 220, y + 4));
            _bTitleColor = MakeColorButton(300, y);
            p.Controls.Add(_bTitleColor);
            p.Controls.Add(MakeLabel("歌手颜色", 390, y + 4));
            _bArtistColor = MakeColorButton(470, y);
            p.Controls.Add(_bArtistColor);
            p.Controls.Add(MakeLabel("下一句颜色", 560, y + 4));
            _bNextColor = MakeColorButton(640, y);
            p.Controls.Add(_bNextColor);
            y += 50;

            p.Controls.Add(MakeLabel("屏幕位置", 16, y + 4));
            _cbAnchor = new ComboBox();
            _cbAnchor.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbAnchor.Location = new Point(130, y);
            _cbAnchor.Size = new Size(160, 26);
            string[] anchors = new string[] { "TopLeft", "TopCenter", "TopRight", "MiddleLeft", "Center", "MiddleRight", "BottomLeft", "BottomCenter", "BottomRight" };
            string[] anchorNames = new string[] { "左上", "上中", "右上", "左中", "正中", "右中", "左下", "下中", "右下" };
            _cbAnchor.Items.AddRange(anchorNames);
            _cbAnchor.Tag = anchors;
            p.Controls.Add(_cbAnchor);

            p.Controls.Add(MakeLabel("横向微调", 320, y + 4));
            _numOffX = MakeNum(400, y, 80, -2000, 2000);
            p.Controls.Add(_numOffX);
            p.Controls.Add(MakeLabel("纵向微调", 500, y + 4));
            _numOffY = MakeNum(580, y, 80, -2000, 2000);
            p.Controls.Add(_numOffY);
            y += 48;

            _chkNext = new CheckBox();
            _chkNext.Text = "显示下一句（可以提前知道要唱什么）";
            _chkNext.Location = new Point(16, y);
            _chkNext.AutoSize = true;
            p.Controls.Add(_chkNext);
            y += 40;

            Button preview = new Button();
            preview.Text = "预览 5 秒";
            preview.Location = new Point(16, y);
            preview.Size = new Size(120, 32);
            preview.Click += delegate
            {
                SaveLook();
                if (Program.Overlay != null) Program.Overlay.ShowPreview(5);
            };
            p.Controls.Add(preview);

            Label tip = new Label();
            tip.Location = new Point(16, y + 44);
            tip.Size = new Size(730, 60);
            tip.ForeColor = Color.DimGray;
            tip.Text = "预览会无视「只在游戏里显示」，直接在桌面上显示 5 秒示例歌词，方便调位置和颜色。";
            p.Controls.Add(tip);
        }

        // ---------------- 行为页 ----------------
        void BuildBehaviorTab(TabPage p)
        {
            _chkOnlyGame = new CheckBox();
            _chkOnlyGame.Text = "只在游戏里响应（推荐：不勾的话，桌面、浏览器里按也会切歌）";
            _chkOnlyGame.Location = new Point(16, 14);
            _chkOnlyGame.AutoSize = true;
            p.Controls.Add(_chkOnlyGame);

            _chkAuto = new CheckBox();
            _chkAuto.Text = "自动识别游戏（全屏时自动生效，不用填任何名字）";
            _chkAuto.Location = new Point(36, 44);
            _chkAuto.AutoSize = true;
            p.Controls.Add(_chkAuto);

            Label l1 = MakeLabel("窗口化的游戏识别不到时，在这里单独加（可留空）：", 36, 74);
            p.Controls.Add(l1);

            _txtGames = new TextBox();
            _txtGames.Multiline = true;
            _txtGames.ScrollBars = ScrollBars.Vertical;
            _txtGames.Location = new Point(36, 100);
            _txtGames.Size = new Size(340, 120);
            p.Controls.Add(_txtGames);

            Button pick = new Button();
            pick.Text = "添加正在运行的程序…";
            pick.Location = new Point(36, 228);
            pick.Size = new Size(200, 32);
            pick.Click += delegate
            {
                using (ProcessPickerDialog d = new ProcessPickerDialog())
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string name = d.SelectedName;
                    if (string.IsNullOrEmpty(name)) return;
                    List<string> lines = new List<string>(_txtGames.Text.Split('\n'));
                    for (int i = 0; i < lines.Count; i++) lines[i] = lines[i].Trim();
                    lines.RemoveAll(delegate (string s) { return s.Length == 0; });
                    for (int i = 0; i < lines.Count; i++)
                    {
                        if (string.Equals(lines[i], name, StringComparison.OrdinalIgnoreCase)) return;
                    }
                    lines.Add(name);
                    _txtGames.Text = string.Join(Environment.NewLine, lines.ToArray());
                }
            };
            p.Controls.Add(pick);

            _lblGate = new Label();
            _lblGate.Location = new Point(36, 268);
            _lblGate.Size = new Size(340, 40);
            _lblGate.ForeColor = Color.DimGray;
            p.Controls.Add(_lblGate);

            _gateTimer = new Timer();
            _gateTimer.Interval = 1000;
            _gateTimer.Tick += delegate { RefreshGateLabel(); };
            _gateTimer.Start();
            _chkAuto.CheckedChanged += delegate { RefreshGateLabel(); };
            _chkOnlyGame.CheckedChanged += delegate { RefreshGateLabel(); };
            _txtGames.TextChanged += delegate { RefreshGateLabel(); };
            FormClosed += delegate { try { _gateTimer.Stop(); _gateTimer.Dispose(); } catch { } };

            Label l2 = MakeLabel("歌词整体偏移（秒）：正数 = 歌词提前出现，负数 = 推后", 400, 74);
            p.Controls.Add(l2);
            _numLyricOffset = MakeNum(400, 100, 90, -5, 5);
            _numLyricOffset.DecimalPlaces = 1;
            _numLyricOffset.Increment = 0.1M;
            p.Controls.Add(_numLyricOffset);

            Label l3 = new Label();
            l3.Location = new Point(400, 140);
            l3.Size = new Size(360, 90);
            l3.ForeColor = Color.DimGray;
            l3.Text = "各家音乐 App 的进度上报精度不同，歌词整体偏早/偏晚时用这个微调，±0.3 秒通常就够。";
            p.Controls.Add(l3);

            _chkAutostart = new CheckBox();
            _chkAutostart.Text = "开机自动启动（每次登录后静默驻留托盘）";
            _chkAutostart.Location = new Point(400, 240);
            _chkAutostart.AutoSize = true;
            p.Controls.Add(_chkAutostart);

            Button mk = new Button();
            mk.Text = "创建桌面快捷方式";
            mk.Location = new Point(16, 310);
            mk.Size = new Size(170, 32);
            mk.Click += delegate
            {
                if (Util.CreateDesktopShortcut()) MessageBox.Show("已在桌面创建「LyricHUD 歌词」快捷方式。");
                else MessageBox.Show("创建失败，可能被安全软件拦了。");
            };
            p.Controls.Add(mk);

            Button open = new Button();
            open.Text = "打开配置文件目录";
            open.Location = new Point(196, 310);
            open.Size = new Size(170, 32);
            open.Click += delegate
            {
                try { System.Diagnostics.Process.Start("explorer.exe", Settings.Folder); } catch { }
            };
            p.Controls.Add(open);

            Label tip = new Label();
            tip.Location = new Point(16, 356);
            tip.Size = new Size(740, 80);
            tip.ForeColor = Color.DimGray;
            tip.Text = "提示：本程序不启动、不控制音乐 App，只发送系统媒体键。所以 Apple Music / Spotify / "
                + "网易云正在播什么，它就显示什么；没有音乐在放时，按快捷键不会有反应。";
            p.Controls.Add(tip);
        }

        // ---------------- 小工具 ----------------
        Label MakeLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.AutoSize = true;
            return l;
        }

        NumericUpDown MakeNum(int x, int y, int w, int min, int max)
        {
            NumericUpDown n = new NumericUpDown();
            n.Location = new Point(x, y);
            n.Size = new Size(w, 26);
            n.Minimum = min;
            n.Maximum = max;
            return n;
        }

        Button MakeColorButton(int x, int y)
        {
            Button b = new Button();
            b.Location = new Point(x, y);
            b.Size = new Size(70, 28);
            b.Click += delegate
            {
                using (ColorDialog cd = new ColorDialog())
                {
                    cd.FullOpen = true;
                    cd.Color = b.BackColor;
                    if (cd.ShowDialog() == DialogResult.OK)
                    {
                        b.BackColor = cd.Color;
                        b.Text = ColorTranslator.ToHtml(cd.Color);
                        b.ForeColor = cd.Color.GetBrightness() > 0.6 ? Color.Black : Color.White;
                    }
                }
            };
            return b;
        }

        void SetColor(Button b, string hex, Color fallback)
        {
            Color c;
            try { c = ColorTranslator.FromHtml(hex); } catch { c = fallback; }
            b.BackColor = c;
            b.Text = ColorTranslator.ToHtml(c);
            b.ForeColor = c.GetBrightness() > 0.6 ? Color.Black : Color.White;
        }

        static string HexOf(Button b)
        {
            return ColorTranslator.ToHtml(b.BackColor);
        }

        // ---------------- 数据同步 ----------------
        void LoadFromSettings()
        {
            _chkPad.Checked = _s.GamepadEnabled;
            _chkKb.Checked = _s.KeyboardEnabled;
            _tbOpacity.Value = (int)Math.Round(_s.Opacity * 100);
            _lbOpacity.Text = _tbOpacity.Value + "%";
            _numLyric.Value = _s.LyricSize;
            _numTitle.Value = _s.TitleSize;
            _numWidth.Value = _s.Width;
            _numOffX.Value = _s.OffsetX;
            _numOffY.Value = _s.OffsetY;
            SetColor(_bLyricColor, _s.LyricColor, Color.FromArgb(255, 240, 200));
            SetColor(_bTitleColor, _s.TitleColor, Color.White);
            SetColor(_bArtistColor, _s.ArtistColor, Color.FromArgb(245, 154, 176));
            SetColor(_bNextColor, _s.NextColor, Color.Gray);
            string[] anchors = (string[])_cbAnchor.Tag;
            int idx = 7;
            for (int i = 0; i < anchors.Length; i++) if (anchors[i] == _s.Anchor) idx = i;
            _cbAnchor.SelectedIndex = idx;
            _chkNext.Checked = _s.ShowNextLine;
            _chkOnlyGame.Checked = _s.OnlyInGames;
            _chkAuto.Checked = _s.AutoDetectGames;
            RefreshGateLabel();
            _txtGames.Text = string.Join(Environment.NewLine, _s.Games.ToArray());
            _numLyricOffset.Value = (decimal)_s.LyricOffset;
            _chkAutostart.Checked = _s.Autostart;
            FillPlanLists();
            RefreshList();
        }

        /// <summary>实时显示"现在前台是谁、会不会响应"，让用户不用猜。</summary>
        void RefreshGateLabel()
        {
            try
            {
                if (_lblGate == null || _lblGate.IsDisposed) return;
                Settings probe = new Settings();
                probe.OnlyInGames = _chkOnlyGame.Checked;
                probe.AutoDetectGames = _chkAuto.Checked;
                foreach (string line in _txtGames.Text.Split('\n'))
                {
                    string v = line.Trim();
                    if (v.Length > 0) probe.Games.Add(v);
                }
                bool active;
                _lblGate.Text = Util.GateStatus(probe, out active);
                _lblGate.ForeColor = active ? Color.SeaGreen : Color.DimGray;
            }
            catch { }
        }

        void RefreshList()
        {
            _lvPad.BeginUpdate();
            _lvKb.BeginUpdate();
            try
            {
                _lvPad.Items.Clear();
                _lvKb.Items.Clear();
                List<Binding> cur = CurrentBindings();
                for (int i = 0; i < cur.Count; i++)
                {
                    Binding b = cur[i];
                    if (b.Device == BindingDevices.Gamepad)
                    {
                        ListViewItem it = new ListViewItem(Actions.Name(b.Action));
                        it.SubItems.Add(Buttons.Name(b.Button));
                        it.SubItems.Add(Gestures.Name(b.Gesture));
                        it.Tag = b;
                        _lvPad.Items.Add(it);
                    }
                    else
                    {
                        ListViewItem it = new ListViewItem(Actions.Name(b.Action));
                        it.SubItems.Add(Describe(b));
                        it.Tag = b;
                        _lvKb.Items.Add(it);
                    }
                }
            }
            finally
            {
                _lvPad.EndUpdate();
                _lvKb.EndUpdate();
            }
        }

        static string Describe(Binding b)
        {
            if (b.Device == BindingDevices.Gamepad) return Buttons.Name(b.Button);
            string s = "";
            if (b.Ctrl) s += "Ctrl+";
            if (b.Alt) s += "Alt+";
            if (b.Shift) s += "Shift+";
            s += KeyName(b.Key);
            return s;
        }

        /// <summary>把虚拟键码说成人话。</summary>
        public static string KeyName(int vk)
        {
            switch (vk)
            {
                case 0x08: return "退格";
                case 0x09: return "Tab";
                case 0x0D: return "回车";
                case 0x1B: return "Esc";
                case 0x20: return "空格";
                case 0x21: return "PageUp";
                case 0x22: return "PageDown";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "←";
                case 0x26: return "↑";
                case 0x27: return "→";
                case 0x28: return "↓";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0xBA: return ";";
                case 0xBB: return "=";
                case 0xBC: return ",";
                case 0xBD: return "-";
                case 0xBE: return ".";
                case 0xBF: return "/";
                case 0xC0: return "`";
                case 0xDB: return "[";
                case 0xDC: return "\\";
                case 0xDD: return "]";
                case 0xDE: return "'";
            }
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            if (vk >= 0x60 && vk <= 0x69) return "小键盘 " + (vk - 0x60);
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            return "按键 #" + vk;
        }

        void AddBinding(string device)
        {
            Binding seed = new Binding();
            seed.Device = device;
            seed.Action = "PlayPause";
            seed.Gesture = "Single";
            BindingDialog d = new BindingDialog(seed, device);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            CurrentBindings().Add(d.Result);
            RefreshList();
        }

        void EditBinding(ListView lv)
        {
            if (lv == null || lv.SelectedItems.Count == 0) return;
            Binding b = (Binding)lv.SelectedItems[0].Tag;
            BindingDialog d = new BindingDialog(b, b.Device);
            if (d.ShowDialog(this) != DialogResult.OK) return;
            b.Action = d.Result.Action;
            b.Device = d.Result.Device;
            b.Button = d.Result.Button;
            b.Key = d.Result.Key;
            b.Ctrl = d.Result.Ctrl;
            b.Alt = d.Result.Alt;
            b.Shift = d.Result.Shift;
            b.Gesture = d.Result.Gesture;
            RefreshList();
        }

        void DeleteBinding(ListView lv)
        {
            if (lv == null || lv.SelectedItems.Count == 0) return;
            Binding b = (Binding)lv.SelectedItems[0].Tag;
            CurrentBindings().Remove(b);
            RefreshList();
        }

        void SaveLook()
        {
            _s.Opacity = _tbOpacity.Value / 100.0;
            _s.LyricSize = (int)_numLyric.Value;
            _s.TitleSize = (int)_numTitle.Value;
            _s.Width = (int)_numWidth.Value;
            _s.OffsetX = (int)_numOffX.Value;
            _s.OffsetY = (int)_numOffY.Value;
            _s.LyricColor = HexOf(_bLyricColor);
            _s.TitleColor = HexOf(_bTitleColor);
            _s.ArtistColor = HexOf(_bArtistColor);
            _s.NextColor = HexOf(_bNextColor);
            string[] anchors = (string[])_cbAnchor.Tag;
            _s.Anchor = anchors[Math.Max(0, _cbAnchor.SelectedIndex)];
            _s.ShowNextLine = _chkNext.Checked;
            if (Program.Overlay != null) Program.Overlay.Apply(_s);
        }

        void SaveAll()
        {
            _s.GamepadEnabled = _chkPad.Checked;
            _s.KeyboardEnabled = _chkKb.Checked;
            SaveLook();
            _s.OnlyInGames = _chkOnlyGame.Checked;
            _s.AutoDetectGames = _chkAuto.Checked;
            _s.Games.Clear();
            foreach (string line in _txtGames.Text.Split('\n'))
            {
                string t = line.Trim();
                if (t.Length > 0) _s.Games.Add(t);
            }
            // 配了程序名的方案，自动把程序加进响应名单：
            // 否则会出现"方案明明配好了却不响应"——因为名单里没它、又不是全屏。
            for (int i = 0; i < _s.Profiles.Count; i++)
            {
                Profile pr = _s.Profiles[i];
                if (string.IsNullOrEmpty(pr.Proc)) continue;
                string[] parts = pr.Proc.Split(new char[] { ',', ';', '，', '；' }, StringSplitOptions.RemoveEmptyEntries);
                for (int k = 0; k < parts.Length; k++)
                {
                    string v = parts[k].Trim();
                    if (v.Length == 0) continue;
                    bool has = false;
                    for (int j = 0; j < _s.Games.Count; j++)
                        if (string.Equals(_s.Games[j], v, StringComparison.OrdinalIgnoreCase)) { has = true; break; }
                    if (!has) _s.Games.Add(v);
                }
            }
            _s.LyricOffset = (double)_numLyricOffset.Value;
            _s.Autostart = _chkAutostart.Checked;
            _s.Save();
            if (_onSave != null) _onSave();
            MessageBox.Show("已保存并生效。");
            Close();
        }
    }

    /// <summary>绑定编辑对话框：捕获按键 / 手柄按钮 + 选动作和手势。</summary>
    public class BindingDialog : Form
    {
        public Binding Result;

        ComboBox _cbAction, _cbDevice, _cbGesture;
        Label _lbCaptured;
        Button _bCapture;
        Timer _tm;
        bool _listening;
        int _vk = 0, _btn = -1;
        bool _ctrl, _alt, _shift;

        [DllImport("user32.dll")]
        static extern short GetAsyncKeyState(int vKey);

        string _forceDevice;

        public BindingDialog(Binding src) : this(src, null) { }

        public BindingDialog(Binding src, string forceDevice)
        {
            _forceDevice = forceDevice;
            Result = new Binding();
            Result.Action = src.Action;
            Result.Device = src.Device;
            Result.Button = src.Button;
            Result.Key = src.Key;
            Result.Ctrl = src.Ctrl;
            Result.Alt = src.Alt;
            Result.Shift = src.Shift;
            Result.Gesture = src.Gesture;
            _vk = src.Key;
            _btn = src.Button;

            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = "设置绑定";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(420, 300);
            Font = new Font("微软雅黑", 9f);

            Label l1 = new Label(); l1.Text = "动作"; l1.Location = new Point(18, 22); l1.AutoSize = true;
            Controls.Add(l1);
            _cbAction = new ComboBox();
            _cbAction.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbAction.Location = new Point(110, 18);
            _cbAction.Size = new Size(280, 26);
            foreach (string a in Actions.All) _cbAction.Items.Add(Actions.Name(a));
            Controls.Add(_cbAction);

            Label l2 = new Label(); l2.Text = "设备"; l2.Location = new Point(18, 62); l2.AutoSize = true;
            Controls.Add(l2);
            _cbDevice = new ComboBox();
            _cbDevice.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbDevice.Location = new Point(110, 58);
            _cbDevice.Size = new Size(160, 26);
            _cbDevice.Items.Add("手柄");
            _cbDevice.Items.Add("键盘");
            _cbDevice.SelectedIndexChanged += delegate { SyncGestureEnabled(); };
            Controls.Add(_cbDevice);

            Label l3 = new Label(); l3.Text = "手势"; l3.Location = new Point(18, 102); l3.AutoSize = true;
            Controls.Add(l3);
            _cbGesture = new ComboBox();
            _cbGesture.DropDownStyle = ComboBoxStyle.DropDownList;
            _cbGesture.Location = new Point(110, 98);
            _cbGesture.Size = new Size(280, 26);
            foreach (string g in Gestures.All) _cbGesture.Items.Add(Gestures.Name(g));
            Controls.Add(_cbGesture);

            _lbCaptured = new Label();
            _lbCaptured.Location = new Point(110, 140);
            _lbCaptured.Size = new Size(280, 40);
            _lbCaptured.BorderStyle = BorderStyle.FixedSingle;
            _lbCaptured.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(_lbCaptured);

            _bCapture = new Button();
            _bCapture.Text = "点这里，然后按键 / 按手柄";
            _bCapture.Location = new Point(110, 188);
            _bCapture.Size = new Size(280, 34);
            _bCapture.Click += delegate { StartListen(); };
            Controls.Add(_bCapture);

            Button ok = new Button();
            ok.Text = "确定";
            ok.Location = new Point(210, 244);
            ok.Size = new Size(90, 30);
            ok.DialogResult = DialogResult.None;
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Location = new Point(310, 244);
            cancel.Size = new Size(90, 30);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            _cbDevice.SelectedIndex = Result.Device == BindingDevices.Gamepad ? 0 : 1;
            if (_forceDevice != null)
            {
                _cbDevice.SelectedIndex = _forceDevice == BindingDevices.Gamepad ? 0 : 1;
                _cbDevice.Enabled = false;   // 从"手柄"或"键盘"页进来，设备已定，不让改串页
            }
            _cbAction.SelectedIndex = IndexOfAction(Result.Action);
            int gi = 0;
            for (int i = 0; i < Gestures.All.Length; i++) if (Gestures.All[i] == Result.Gesture) gi = i;
            _cbGesture.SelectedIndex = gi;

            _tm = new Timer();
            _tm.Interval = 40;
            _tm.Tick += delegate { Poll(); };
            ShowCaptured();
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    float f = g.DpiX / 96f;
                    if (f > 1.01f) Scale(new SizeF(f, f));
                }
            }
            catch { }
        }

        int IndexOfAction(string a)
        {
            for (int i = 0; i < Actions.All.Length; i++) if (Actions.All[i] == a) return i;
            return 0;
        }

        void SyncGestureEnabled()
        {
            _cbGesture.Enabled = _cbDevice.SelectedIndex == 0;
        }

        void ShowCaptured()
        {
            if (_cbDevice.SelectedIndex == 0)
                _lbCaptured.Text = _btn >= 0 ? Buttons.Name(_btn) : "（还没捕获）";
            else
            {
                string s = "";
                if (_ctrl) s += "Ctrl+";
                if (_alt) s += "Alt+";
                if (_shift) s += "Shift+";
                s += _vk > 0 ? SettingsForm.KeyName(_vk) : "（还没捕获）";
                _lbCaptured.Text = s;
            }
        }

        void StartListen()
        {
            _listening = true;
            _bCapture.Text = "请按键 / 按手柄按钮…（5 秒内）";
            _tm.Start();
            _listenStart = Environment.TickCount;
        }

        int _listenStart;

        void Poll()
        {
            if (!_listening) return;
            if (Environment.TickCount - _listenStart > 5000) { StopListen(); return; }

            if (_cbDevice.SelectedIndex == 0)
            {
                for (int b = 0; b < 16; b++)
                {
                    if (PadCapture.Down(b)) { _btn = b; StopListen(); ShowCaptured(); return; }
                }
            }
            else
            {
                for (int vk = 8; vk < 255; vk++)
                {
                    if (vk == 16 || vk == 17 || vk == 18) continue;      // 修饰键本身不算
                    if ((GetAsyncKeyState(vk) & 1) == 0) continue;
                    _vk = vk;
                    _ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
                    _alt = (GetAsyncKeyState(0x12) & 0x8000) != 0;
                    _shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
                    StopListen();
                    ShowCaptured();
                    return;
                }
            }
        }

        void StopListen()
        {
            _listening = false;
            _tm.Stop();
            _bCapture.Text = "点这里，然后按键 / 按手柄";
        }

        static bool IsShellNoise(string name)
        {
            string[] noise = new string[]
            {
                "TextInputHost", "ApplicationFrameHost", "SystemSettings", "ShellExperienceHost",
                "SearchHost", "StartMenuExperienceHost", "LockApp", "SystemApps",
                "steamwebhelper", "pip_main", "NVIDIA Overlay", "WindowsInternal"
            };
            for (int i = 0; i < noise.Length; i++)
            {
                if (string.Equals(name, noise[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        void Accept()
        {
            Result.Action = Actions.All[Math.Max(0, _cbAction.SelectedIndex)];
            bool isPad = _forceDevice != null ? (_forceDevice == BindingDevices.Gamepad) : (_cbDevice.SelectedIndex == 0);
            Result.Device = isPad ? BindingDevices.Gamepad : BindingDevices.Keyboard;
            Result.Gesture = isPad ? Gestures.All[Math.Max(0, _cbGesture.SelectedIndex)] : "Single";
            if (isPad)
            {
                if (_btn < 0) { MessageBox.Show("先捕获一个手柄按钮。"); return; }
                Result.Button = _btn;
                Result.Key = 0;
            }
            else
            {
                if (_vk <= 0) { MessageBox.Show("先捕获一个按键。"); return; }
                Result.Key = _vk;
                Result.Button = -1;
                Result.Ctrl = _ctrl; Result.Alt = _alt; Result.Shift = _shift;
                Result.Gesture = "Single";
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>设置界面用来"捕获手柄按钮"的小探针（和主轮询分开，避免互相影响）。</summary>
    public static class PadCapture
    {
        [StructLayout(LayoutKind.Sequential)]
        struct XINPUT_GAMEPAD
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct XINPUT_STATE
        {
            public uint dwPacketNumber;
            public XINPUT_GAMEPAD Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        static extern int XInputGetState(int slot, ref XINPUT_STATE state);

        public static bool Down(int button)
        {
            XINPUT_STATE st = new XINPUT_STATE();
            try
            {
                if (XInputGetState(0, ref st) != 0) return false;
            }
            catch { return false; }

            ushort bit = 0;
            switch (button)
            {
                case 0: bit = 0x0001; break;
                case 1: bit = 0x0002; break;
                case 2: bit = 0x0004; break;
                case 3: bit = 0x0008; break;
                case 4: bit = 0x0010; break;
                case 5: bit = 0x0020; break;
                case 6: bit = 0x0040; break;
                case 7: bit = 0x0080; break;
                case 8: bit = 0x0100; break;
                case 9: bit = 0x0200; break;
                case 10: bit = 0x1000; break;
                case 11: bit = 0x2000; break;
                case 12: bit = 0x4000; break;
                case 13: bit = 0x8000; break;
                case 14: return st.Gamepad.bLeftTrigger > 60;
                case 15: return st.Gamepad.bRightTrigger > 60;
            }
            return bit != 0 && (st.Gamepad.wButtons & bit) != 0;
        }
    }
    /// <summary>从正在运行的程序里点选一个，避免让用户自己去查 exe 名。</summary>
    public class ProcessPickerDialog : Form
    {
        ListView _lv;
        public string SelectedName = "";
        public int ListCount { get { return _lv == null ? 0 : _lv.Items.Count; } }

        public ProcessPickerDialog()
        {
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = "选择要添加的程序";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(560, 420);
            Font = new Font("微软雅黑", 9f);

            Label tip = new Label();
            tip.Location = new Point(14, 12);
            tip.Size = new Size(530, 40);
            tip.ForeColor = Color.DimGray;
            tip.Text = "下面列出当前所有有可见窗口的程序。想让某个游戏在窗口模式下也生效，就先把它打开、Alt+Tab 切回来，再在这里选中它。";
            Controls.Add(tip);

            _lv = new ListView();
            _lv.Location = new Point(14, 56);
            _lv.Size = new Size(530, 308);
            _lv.View = View.Details;
            _lv.FullRowSelect = true;
            _lv.MultiSelect = false;
            _lv.HideSelection = false;
            _lv.Columns.Add("程序", 170);
            _lv.Columns.Add("窗口标题", 340);
            _lv.DoubleClick += delegate { Accept(); };
            Controls.Add(_lv);
            Fill();

            Button refresh = new Button();
            refresh.Text = "刷新";
            refresh.Location = new Point(14, 374);
            refresh.Size = new Size(90, 30);
            refresh.Click += delegate { Fill(); };
            Controls.Add(refresh);

            Button ok = new Button();
            ok.Text = "添加";
            ok.Location = new Point(364, 374);
            ok.Size = new Size(90, 30);
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Location = new Point(464, 374);
            cancel.Size = new Size(80, 30);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;

            try
            {
                float k = CreateGraphics().DpiX / 96f;
                if (k > 1.05f) Scale(new SizeF(k, k));
            }
            catch { }
        }

        void Fill()
        {
            string keep = _lv.SelectedItems.Count > 0 ? (string)_lv.SelectedItems[0].Tag : "";
            _lv.BeginUpdate();
            _lv.Items.Clear();
            try
            {
                foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
                {
                    try
                    {
                        if (p.Id == System.Diagnostics.Process.GetCurrentProcess().Id) continue;
                        if (p.MainWindowHandle == IntPtr.Zero) continue;
                        string title = p.MainWindowTitle;
                        if (string.IsNullOrEmpty(title)) continue;
                        if (IsShellNoise(p.ProcessName)) continue;   // 过滤系统壳/幽灵窗口，别让用户面对一堆看不懂的东西
                        ListViewItem it = new ListViewItem(p.ProcessName);
                        it.SubItems.Add(title);
                        it.Tag = p.ProcessName;
                        _lv.Items.Add(it);
                        if (p.ProcessName == keep) it.Selected = true;
                    }
                    catch { }
                }
            }
            catch { }
            _lv.Sort();
            _lv.EndUpdate();
        }

        static bool IsShellNoise(string name)
        {
            string[] noise = new string[]
            {
                "TextInputHost", "ApplicationFrameHost", "SystemSettings", "ShellExperienceHost",
                "SearchHost", "StartMenuExperienceHost", "LockApp", "SystemApps",
                "steamwebhelper", "pip_main", "NVIDIA Overlay", "WindowsInternal"
            };
            for (int i = 0; i < noise.Length; i++)
            {
                if (string.Equals(name, noise[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        void Accept()
        {
            if (_lv.SelectedItems.Count == 0)
            {
                MessageBox.Show("先在上面选一个程序。");
                return;
            }
            SelectedName = (string)_lv.SelectedItems[0].Tag;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    /// <summary>新建 / 修改一套游戏键位方案。</summary>
    public class ProfileDialog : Form
    {
        TextBox _txtName, _txtProc;
        CheckBox _chkOn, _chkNoCommon;
        public Profile Result;

        public ProfileDialog(Profile src, bool isNew)
        {
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;

            Text = isNew ? "新建键位方案" : "修改键位方案";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(480, 258);
            Font = new Font("微软雅黑", 9f);

            Label l1 = new Label();
            l1.Text = "方案名称";
            l1.AutoSize = true;
            l1.Location = new Point(20, 24);
            Controls.Add(l1);

            _txtName = new TextBox();
            _txtName.Location = new Point(110, 20);
            _txtName.Size = new Size(340, 26);
            _txtName.Text = src.Name;
            Controls.Add(_txtName);

            Label l2 = new Label();
            l2.Text = "游戏程序名";
            l2.AutoSize = true;
            l2.Location = new Point(20, 66);
            Controls.Add(l2);

            _txtProc = new TextBox();
            _txtProc.Location = new Point(110, 62);
            _txtProc.Size = new Size(230, 26);
            _txtProc.Text = src.Proc;
            Controls.Add(_txtProc);

            Button pick = new Button();
            pick.Text = "选择…";
            pick.Location = new Point(348, 60);
            pick.Size = new Size(102, 30);
            pick.Click += delegate { PickProc(); };
            Controls.Add(pick);

            Label hint = new Label();
            hint.AutoSize = false;
            hint.Location = new Point(110, 94);
            hint.Size = new Size(340, 36);
            hint.ForeColor = Color.DimGray;
            hint.Text = "填游戏 exe 的名字（写不写 .exe 都行）。留空 = 这套在任何游戏里都叠加。";
            Controls.Add(hint);

            _chkOn = new CheckBox();
            _chkOn.Text = "启用这套键位";
            _chkOn.AutoSize = true;
            _chkOn.Location = new Point(110, 138);
            _chkOn.Checked = src.Enabled;
            Controls.Add(_chkOn);

            _chkNoCommon = new CheckBox();
            _chkNoCommon.Text = "不继承通用键位（这套完全自己说了算）";
            _chkNoCommon.AutoSize = true;
            _chkNoCommon.Location = new Point(110, 168);
            _chkNoCommon.Checked = src.NoCommon;
            Controls.Add(_chkNoCommon);

            Button ok = new Button();
            ok.Text = "确定";
            ok.Location = new Point(250, 208);
            ok.Size = new Size(96, 32);
            ok.Click += delegate { Accept(); };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.Location = new Point(356, 208);
            cancel.Size = new Size(96, 32);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;

            Result = new Profile();
            Result.Name = src.Name;
            Result.Proc = src.Proc;
            Result.Enabled = src.Enabled;
            Result.NoCommon = src.NoCommon;
            Result.Bindings = src.Bindings;

            try
            {
                using (Graphics g = CreateGraphics())
                {
                    float f = g.DpiX / 96f;
                    if (f > 1.01f) Scale(new SizeF(f, f));
                }
            }
            catch { }
        }

        void PickProc()
        {
            ProcessPickerDialog d = new ProcessPickerDialog();
            if (d.ShowDialog(this) != DialogResult.OK) return;
            string p = d.SelectedName;
            if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 4);
            _txtProc.Text = p;
            string cur = _txtName.Text.Trim();
            if (cur.Length == 0 || cur.StartsWith("新方案") || cur.StartsWith("方案")) _txtName.Text = p;
        }

        void Accept()
        {
            string name = _txtName.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show("给这套方案起个名字，比如「地平线5」。");
                _txtName.Focus();
                return;
            }
            Result.Name = name;
            string proc = _txtProc.Text.Trim();
            if (proc.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) proc = proc.Substring(0, proc.Length - 4);
            Result.Proc = proc;
            Result.Enabled = _chkOn.Checked;
            Result.NoCommon = _chkNoCommon.Checked;
            DialogResult = DialogResult.OK;
        }
    }
}
