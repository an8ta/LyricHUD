using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace LyricHUD
{
    public class LrcLine
    {
        public double Time;
        public string Text;
    }

    /// <summary>LRC 解析 + 按播放位置取当前句/下一句。</summary>
    public static class Lrc
    {
        static readonly Regex TimeTag = new Regex(@"\[(\d{1,2}):(\d{2})(?:[\.:,](\d{1,3}))?\]");
        static readonly Regex MetaHead = new Regex(@"^(作词|作曲|编曲|制作|混音|母带|录音|吉他|贝斯|鼓|和声|和音|监制|出品|发行|大提琴|小提琴|中提琴|弦乐|钢琴|打击乐|编程|统筹|策划|企划|封面|视觉|美术|助理|OP|SP)");
        static readonly Regex MetaWord = new Regex(@"^(词|曲)\s*[:：]");
        static readonly Regex RoleOnly = new Regex(@"^[^：]{0,10}：$");

        static string _path;
        static DateTime _mtime;
        static List<LrcLine> _cache = new List<LrcLine>();

        public static List<LrcLine> Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                DateTime mt = File.GetLastWriteTime(path);
                if (_path == path && mt == _mtime) return _cache;

                List<LrcLine> list = new List<LrcLine>();
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length < 5) continue;
                    MatchCollection ms = TimeTag.Matches(line);
                    if (ms.Count == 0) continue;
                    string body = Regex.Replace(line, @"\[[^\]]*\]", "").Trim();
                    if (body.Length == 0) continue;
                    if (IsMeta(body)) continue;
                    foreach (Match m in ms)
                    {
                        int mm = int.Parse(m.Groups[1].Value);
                        int ss = int.Parse(m.Groups[2].Value);
                        double frac = 0;
                        if (m.Groups[3].Success)
                        {
                            string f = m.Groups[3].Value;
                            if (f.Length == 3) frac = int.Parse(f) / 1000.0;
                            else if (f.Length == 2) frac = int.Parse(f) / 100.0;
                            else frac = int.Parse(f) / 10.0;
                        }
                        LrcLine l = new LrcLine();
                        l.Time = mm * 60 + ss + frac;
                        l.Text = body;
                        list.Add(l);
                    }
                }
                list.Sort(delegate(LrcLine a, LrcLine b) { return a.Time.CompareTo(b.Time); });
                _path = path; _mtime = mt; _cache = list;
                return list;
            }
            catch { return null; }
        }

        static bool IsMeta(string s)
        {
            if (MetaHead.IsMatch(s)) return true;
            if (MetaWord.IsMatch(s)) return true;
            if (RoleOnly.IsMatch(s)) return true;
            if (s == "合" || s == "合唱" || s == "全体") return true;
            return false;
        }

        /// <summary>按播放秒数取当前句和下一句。</summary>
        public static void Pick(List<LrcLine> lines, double pos, out string cur, out string next)
        {
            cur = ""; next = "";
            if (lines == null || lines.Count == 0) return;
            int idx = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Time <= pos + 0.05) idx = i; else break;
            }
            if (idx >= 0)
            {
                cur = lines[idx].Text;
                if (idx + 1 < lines.Count) next = lines[idx + 1].Text;
            }
            else
            {
                next = lines[0].Text;
            }
        }
    }
}
