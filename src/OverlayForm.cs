using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LyricHUD
{
    /// <summary>
    /// 桌面歌词浮层：逐像素透明（UpdateLayeredWindow），只有字没有底。
    /// 数据来自 Bridge（后台 PowerShell 读 SMTC），歌词按"锚点 + 真实时间"本地插值。
    /// </summary>
    public class OverlayForm : Form
    {
        // ---------------- Win32 ----------------
        const int WS_EX_LAYERED = 0x80000;
        const int WS_EX_TRANSPARENT = 0x20;
        const int WS_EX_TOOLWINDOW = 0x80;
        const int WS_EX_NOACTIVATE = 0x08000000;
        const int ULW_ALPHA = 0x02;
        const byte AC_SRC_OVER = 0x00;
        const byte AC_SRC_ALPHA = 0x01;
        static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        const uint SWP_NOACTIVATE = 0x0010;
        const uint SWP_SHOWWINDOW = 0x0040;

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx; public int cy; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct BLENDFUNCTION { public byte Op; public byte Flags; public byte Alpha; public byte Format; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        // ---------------- 状态 ----------------
        readonly Func<NowPlaying> _read;
        Settings _s;
        bool _on = true;
        bool _preview;
        DateTime _previewUntil = DateTime.MinValue;

        int _w = 1100, _h = 200;
        int _dbg = 0;
        Font _fTitle, _fLyric, _fNext;
        System.Windows.Forms.Timer _timer;

        public OverlayForm(Settings s, Func<NowPlaying> reader)
        {
            _s = s;
            _read = reader;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.Black;
            Name = "LyricHUDOverlay";
            Text = "LyricHUDOverlay";

            BuildFonts();
            IntPtr forceHandle = Handle;   // 立刻创建窗口句柄，这样不用 Show 也能 ULW 绘制

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 33;
            _timer.Tick += delegate { Render(); };
            _timer.Start();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                return cp;
            }
        }

        void BuildFonts()
        {
            string family = "微软雅黑";
            _fTitle = new Font(family, Math.Max(10, _s.TitleSize), FontStyle.Bold, GraphicsUnit.Pixel);
            _fLyric = new Font(family, Math.Max(12, _s.LyricSize), FontStyle.Bold, GraphicsUnit.Pixel);
            _fNext = new Font(family, Math.Max(9, (int)(_s.LyricSize * 0.62)), FontStyle.Regular, GraphicsUnit.Pixel);
        }

        public void Apply(Settings s)
        {
            _s = s;
            BuildFonts();
            Render();
        }

        public void SetOn(bool on)
        {
            _on = on;
            if (!on) { if (Visible) Hide(); }
            else Render();
        }

        public bool IsOn { get { return _on; } }

        public void ShowPreview(int seconds)
        {
            _preview = true;
            _previewUntil = DateTime.Now.AddSeconds(seconds);
            Render();
        }

        static Color Parse(string hex, Color fallback)
        {
            try { return ColorTranslator.FromHtml(hex); }
            catch { return fallback; }
        }

        int Alpha(int baseAlpha)
        {
            double a = baseAlpha * _s.Opacity;
            if (_preview) a = baseAlpha;
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            return (int)a;
        }

        // ---------------- 渲染 ----------------
        void Render()
        {
            if (!IsHandleCreated) return;

            bool allowed = !_s.OnlyInGames || Util.GameInFront(_s);
            if (_preview && DateTime.Now > _previewUntil) _preview = false;
            if (!_on || (!allowed && !_preview))
            {
                if (Visible) Hide();
                return;
            }

            NowPlaying np = _preview ? PreviewData() : _read();

            string title = np.Title;
            string artist = np.Artist;
            string cur = "";
            string next = "";

            if (np.Ok)
            {
                List<LrcLine> lines = Lrc.Load(np.LrcPath);
                if (lines != null && lines.Count > 0 && np.Anchor >= 0)
                {
                    double pos = np.Anchor + _s.LyricOffset;
                    if (np.Status == "Playing" && np.AWall > 0)
                    {
                        double dt = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - np.AWall) / 1000.0;
                        if (dt > 3.0) dt = 0;      // 后台没在更新了就别无限外推
                        if (dt > 0) pos += dt;
                    }
                    Lrc.Pick(lines, pos, out cur, out next);
                }
                else
                {
                    cur = np.Cur;
                    next = np.Next;
                }
            }

            if (title.Length == 0)
            {
                title = "（没有在播放的歌）";
                artist = "";
            }

            int w = _s.Width;
            int titleH = _s.TitleSize + 12;
            int lyricH = _s.LyricSize + 16;
            int nextH = _s.ShowNextLine ? (int)(_s.LyricSize * 0.62) + 12 : 0;
            int h = 10 + titleH + 6 + lyricH + (nextH > 0 ? 4 + nextH : 0) + 10;
            _w = w; _h = h;

            Color cTitle = Parse(_s.TitleColor, Color.White);
            Color cArtist = Parse(_s.ArtistColor, Color.Pink);
            Color cLyric = Parse(_s.LyricColor, Color.FromArgb(255, 240, 200));
            Color cNext = Parse(_s.NextColor, Color.Gray);

            using (Bitmap bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    StringFormat center = new StringFormat();
                    center.Alignment = StringAlignment.Center;
                    center.LineAlignment = StringAlignment.Center;
                    center.Trimming = StringTrimming.EllipsisCharacter;
                    center.FormatFlags = StringFormatFlags.NoWrap;

                    int y = 10;
                    string head = title;
                    if (artist.Length > 0) head = title + "   ·   " + artist;
                    DrawShadow(g, head, _fTitle, new Rectangle(20, y, w - 40, titleH), center,
                        Color.FromArgb(Alpha(cTitle.A), cTitle), Color.FromArgb(Alpha(cTitle.A), cArtist), 2);
                    y += titleH + 6;

                    if (cur.Length > 0)
                        DrawShadow(g, cur, _fLyric, new Rectangle(16, y, w - 32, lyricH), center,
                            Color.FromArgb(Alpha(cLyric.A), cLyric), Color.FromArgb(Alpha(cLyric.A), cLyric), 2);
                    y += lyricH + 4;

                    if (nextH > 0 && next.Length > 0)
                        DrawShadow(g, next, _fNext, new Rectangle(24, y, w - 48, nextH), center,
                            Color.FromArgb(Alpha(cNext.A), cNext), Color.FromArgb(Alpha(cNext.A), cNext), 1);
                }

                IntPtr screenDc = GetDC(IntPtr.Zero);
                IntPtr memDc = CreateCompatibleDC(screenDc);
                IntPtr bits = IntPtr.Zero;
                BITMAPINFOHEADER bmi = new BITMAPINFOHEADER();
                bmi.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.biWidth = w;
                bmi.biHeight = -h;          // 负数 = 自上而下
                bmi.biPlanes = 1;
                bmi.biBitCount = 32;
                bmi.biCompression = 0;      // BI_RGB
                IntPtr hBmp = CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
                IntPtr oldBmp = SelectObject(memDc, hBmp);

                CopyPremultiplied(bmp, w, h, bits);

                POINT src = new POINT(); src.X = 0; src.Y = 0;
                SIZE size = new SIZE(); size.cx = w; size.cy = h;
                POINT dst = Position(w, h);
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.Op = AC_SRC_OVER; blend.Flags = 0; blend.Alpha = 255; blend.Format = AC_SRC_ALPHA;

                if (!Visible) { ShowWindow(Handle, 4); Show(); }
                SetWindowPos(Handle, HWND_TOPMOST, dst.X, dst.Y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
                bool ulwOk = UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, ULW_ALPHA);
                if (_dbg < 6)
                {
                    _dbg++;
                    Util.Log("render#" + _dbg + " size=" + w + "x" + h + " dst=" + dst.X + "," + dst.Y
                        + " ulw=" + ulwOk + " err=" + Marshal.GetLastWin32Error()
                        + " text='" + title + "' cur='" + cur + "' visible=" + Visible);
                }

                SelectObject(memDc, oldBmp);
                DeleteObject(hBmp);
                DeleteDC(memDc);
                ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>
        /// 把 32bpp 位图拷进 DIB 段，顺便预乘 alpha。
        /// 注意：绝对不能用 Bitmap.GetHbitmap()——它会丢掉 alpha 通道，ULW 画出来是全透明的。
        /// </summary>
        static void CopyPremultiplied(Bitmap bmp, int w, int h, IntPtr bits)
        {
            if (bits == IntPtr.Zero) return;
            System.Drawing.Imaging.BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h),
                System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                byte[] row = new byte[w * 4];
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row, 0, w * 4);
                    for (int i = 0; i < row.Length; i += 4)
                    {
                        int a = row[i + 3];
                        if (a == 255) continue;
                        if (a == 0) { row[i] = 0; row[i + 1] = 0; row[i + 2] = 0; continue; }
                        row[i] = (byte)(row[i] * a / 255);
                        row[i + 1] = (byte)(row[i + 1] * a / 255);
                        row[i + 2] = (byte)(row[i + 2] * a / 255);
                    }
                    Marshal.Copy(row, 0, new IntPtr(bits.ToInt64() + (long)y * w * 4), w * 4);
                }
            }
            finally { bmp.UnlockBits(bd); }
        }

        NowPlaying PreviewData()
        {
            NowPlaying np = new NowPlaying();
            np.Ok = false;
            np.Title = "示例：夜曲";
            np.Artist = "周杰伦";
            np.Cur = "为你弹奏萧邦的夜曲";
            np.Next = "纪念我死去的爱情";
            return np;
        }

        POINT Position(int w, int h)
        {
            Rectangle b = Screen.PrimaryScreen.Bounds;
            int x, y;
            switch (_s.Anchor)
            {
                case "TopLeft": x = 24; y = 24; break;
                case "TopCenter": x = (b.Width - w) / 2; y = 24; break;
                case "TopRight": x = b.Width - w - 24; y = 24; break;
                case "MiddleLeft": x = 24; y = (b.Height - h) / 2; break;
                case "Center": x = (b.Width - w) / 2; y = (b.Height - h) / 2; break;
                case "MiddleRight": x = b.Width - w - 24; y = (b.Height - h) / 2; break;
                case "BottomLeft": x = 24; y = b.Height - h - 90; break;
                case "BottomRight": x = b.Width - w - 24; y = b.Height - h - 90; break;
                default: x = (b.Width - w) / 2; y = b.Height - h - 90; break;   // BottomCenter
            }
            POINT p = new POINT();
            p.X = x + _s.OffsetX;
            p.Y = y + _s.OffsetY;
            return p;
        }

        void DrawShadow(Graphics g, string text, Font font, Rectangle rect, StringFormat fmt,
            Color c1, Color c2, int blur)
        {
            // 正经描边：用文字轮廓路径画一圈黑边，再把彩色填进去。
            // （早先用 24 次偏移绘制，细看会糊成一团黑。）
            int a = Math.Min(200, Math.Max(90, (int)(c1.A * 0.75)));
            using (GraphicsPath path = new GraphicsPath())
            {
                try
                {
                    path.AddString(text, font.FontFamily, (int)font.Style, font.Size, rect, fmt);
                    if (blur > 0)
                    {
                        float pw = blur * 1.2f;
                        if (pw < 1.5f) pw = 1.5f;
                        using (Pen pen = new Pen(Color.FromArgb(a, 0, 0, 0), pw))
                        {
                            pen.LineJoin = LineJoin.Round;
                            g.DrawPath(pen, path);
                        }
                    }
                    if (c1 == c2)
                    {
                        using (Brush b = new SolidBrush(c1)) g.FillPath(b, path);
                    }
                    else
                    {
                        using (Brush b = new LinearGradientBrush(rect, c1, c2, LinearGradientMode.Horizontal))
                            g.FillPath(b, path);
                    }
                    return;
                }
                catch
                {
                    path.Reset();
                }
            }
            // 兜底：AddString 失败时退回普通绘制
            using (Brush b = new SolidBrush(c2)) g.DrawString(text, font, b, rect, fmt);
        }

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int biSize;
            public int biWidth;
            public int biHeight;
            public short biPlanes;
            public short biBitCount;
            public int biCompression;
            public int biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public int biClrUsed;
            public int biClrImportant;
        }

        [DllImport("gdi32.dll")]
        static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage,
            out IntPtr bits, IntPtr hSection, uint offset);
    }
}
