using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace LyricHUD
{
    /// <summary>
    /// 手柄 + 键盘统一输入。支持四档手势：单击 / 双击 / 长按(0.6~1.2s 松手) / 超长按(按满 1.2s)。
    /// 只在白名单游戏前台时才真正触发动作。
    /// </summary>
    public class InputManager
    {
        // ---------------- XInput ----------------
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
        static extern int XInputGetState14(int slot, ref XINPUT_STATE state);
        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")]
        static extern int XInputGetState13(int slot, ref XINPUT_STATE state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        static extern int XInputGetState9(int slot, ref XINPUT_STATE state);

        static bool _xinputTried;
        static int _xinputApi;   // 0 = 1_4, 1 = 1_3, 2 = 9_1_0

        static bool XInputState(int slot, ref XINPUT_STATE st)
        {
            if (!_xinputTried)
            {
                _xinputTried = true;
                try { XInputGetState14(0, ref st); _xinputApi = 0; }
                catch
                {
                    try { XInputGetState13(0, ref st); _xinputApi = 1; }
                    catch { _xinputApi = 2; }
                }
            }
            try
            {
                if (_xinputApi == 0) return XInputGetState14(slot, ref st) == 0;
                if (_xinputApi == 1) return XInputGetState13(slot, ref st) == 0;
                return XInputGetState9(slot, ref st) == 0;
            }
            catch { return false; }
        }

        static ushort Bit(int index)
        {
            switch (index)
            {
                case 0: return 0x0001;
                case 1: return 0x0002;
                case 2: return 0x0004;
                case 3: return 0x0008;
                case 4: return 0x0010;
                case 5: return 0x0020;
                case 6: return 0x0040;
                case 7: return 0x0080;
                case 8: return 0x0100;
                case 9: return 0x0200;
                case 10: return 0x1000;
                case 11: return 0x2000;
                case 12: return 0x4000;
                case 13: return 0x8000;
            }
            return 0;
        }

        // ---------------- 手势状态机 ----------------
        class Tracker
        {
            public bool Down;
            public bool IsSecond;
            public bool PendingSingle;
            public long DownAt, LastRelease, PressedAt;
            public bool LongFired;

            public const int HoldMin = 600;     // 松手 >= 600ms 算长按
            public const int LongHold = 1200;   // 按满 1200ms 立刻触发超长按
            public const int DoubleGap = 400;   // 两次按下间隔

            /// <summary>返回本次 tick 要触发的动作手势（null 表示没有）。</summary>
            public string Update(bool down, long now)
            {
                string fire = null;

                if (down && !Down)
                {
                    Down = true;
                    DownAt = now;
                    LongFired = false;
                    IsSecond = PendingSingle && (now - LastRelease <= DoubleGap);
                    if (IsSecond) PendingSingle = false;
                }
                else if (down && Down)
                {
                    if (!LongFired && !IsSecond && (now - DownAt) >= LongHold)
                    {
                        LongFired = true;
                        fire = "LongHold";
                    }
                }
                else if (!down && Down)
                {
                    Down = false;
                    long dur = now - DownAt;
                    LastRelease = now;
                    if (LongFired) fire = null;
                    else if (dur >= HoldMin) fire = "Hold";
                    else if (IsSecond) { fire = "Double"; IsSecond = false; }
                    else { PendingSingle = true; PressedAt = now; }
                }

                if (PendingSingle && !down && (now - PressedAt) > DoubleGap)
                {
                    PendingSingle = false;
                    if (fire == null) fire = "Single";
                }
                return fire;
            }

            public void Reset() { Down = false; PendingSingle = false; IsSecond = false; LongFired = false; }
        }

        // ---------------- 本体 ----------------
        readonly Action<string> _dispatch;
        Settings _s;
        Thread _thread;
        volatile bool _running;
        int _slot = -1;
        long _lastScan;
        Dictionary<string, Tracker> _trackers = new Dictionary<string, Tracker>();
        // 当前生效的绑定表：通用 + 命中当前前台游戏的方案。前台换了才重算。
        List<Binding> _eff;
        string _effFg = null;

        public InputManager(Settings s, Action<string> dispatch)
        {
            _s = s;
            _dispatch = dispatch;
        }

        public void Reload(Settings s)
        {
            _s = s;
            _eff = null;
            lock (_trackers) { _trackers.Clear(); }
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { if (_thread != null) _thread.Join(300); } catch { }
        }

        Tracker GetTracker(string key)
        {
            Tracker t;
            if (_trackers.TryGetValue(key, out t)) return t;
            t = new Tracker();
            _trackers[key] = t;
            return t;
        }

        void Loop()
        {
            while (_running)
            {
                try { Tick(); }
                catch (Exception ex) { Util.Log("input: " + ex.Message); }
                Thread.Sleep(15);
            }
        }

        /// <summary>前台程序变了才重算绑定表（通用 + 命中该游戏的方案）。</summary>
        void EnsureEffective(Settings s)
        {
            string fg = Util.ForegroundProcessName();
            if (_eff == null || !string.Equals(fg, _effFg, StringComparison.Ordinal))
            {
                _effFg = fg;
                _eff = ProfileLogic.Effective(s, fg);
            }
        }

        void Tick()
        {
            long now = Environment.TickCount;
            Settings s = _s;
            bool allowed = !s.OnlyInGames || Util.GameInFront(s);
            EnsureEffective(s);
            List<Binding> list = _eff != null ? _eff : s.Bindings;

            // ---- 键盘 ----
            if (s.KeyboardEnabled)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    Binding b = list[i];
                    if (b.Device != BindingDevices.Keyboard || b.Key <= 0) continue;
                    bool down = Util.KeyDown(b.Key);
                    if (down && (b.Ctrl != Util.KeyDown(0x11) || b.Alt != Util.KeyDown(0x12) || b.Shift != Util.KeyDown(0x10)))
                        down = false;

                    Tracker t = GetTracker("kb:" + b.Key);
                    string g = t.Update(down, now);
                    if (g != null && allowed && g == b.Gesture) _dispatch(b.Action);
                }
            }

            // ---- 手柄 ----
            if (s.GamepadEnabled)
            {
                XINPUT_STATE st = new XINPUT_STATE();
                if (_slot < 0 || (now - _lastScan) > 3000)
                {
                    _lastScan = now;
                    _slot = -1;
                    for (int i = 0; i < 4; i++)
                    {
                        if (XInputState(i, ref st)) { _slot = i; break; }
                    }
                }

                if (_slot >= 0)
                {
                    st = new XINPUT_STATE();
                    if (!XInputState(_slot, ref st)) { _slot = -1; }
                    else
                    {
                        for (int btn = 0; btn < 16; btn++)
                        {
                            bool down;
                            if (btn <= 13) down = (st.Gamepad.wButtons & Bit(btn)) != 0;
                            else if (btn == 14) down = st.Gamepad.bLeftTrigger > 60;
                            else down = st.Gamepad.bRightTrigger > 60;

                            Tracker t = GetTracker("pad:" + btn);
                            string g = t.Update(down, now);
                            if (g == null) continue;
                            if (!allowed) continue;
                            for (int i = 0; i < list.Count; i++)
                            {
                                Binding b = list[i];
                                if (b.Device == BindingDevices.Gamepad && b.Button == btn && b.Gesture == g && b.Action != null)
                                {
                                    _dispatch(b.Action);
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
