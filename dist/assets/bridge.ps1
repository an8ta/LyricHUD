# LyricHUD bridge
# 读 Windows 媒体会话（SMTC）拿"现在在放什么、放到第几秒"，按需联网取 LRC 歌词，
# 结果写进 state.txt 给主程序读。这样主程序（C#）不用碰 WinRT。
# 注意：PowerShell 5.1 读源码时按 ANSI 处理无 BOM 文件，所以本文件必须存成 UTF-8 with BOM。

$ErrorActionPreference = 'SilentlyContinue'

$root    = Join-Path $env:APPDATA 'LyricHUD'
# 便携模式：主程序会用 -Root 指定配置目录（exe 旁边的 data）
$ri = [array]::IndexOf($args, '-Root')
if ($ri -ge 0 -and $args.Count -gt $ri + 1) { $root = [string]$args[$ri + 1] }
$cache   = Join-Path $root 'lyrics'
$state   = Join-Path $root 'state.txt'
$cfg     = Join-Path $root 'bridge.cfg'
$logs    = Join-Path $root 'bridge.log'
$pidFile = Join-Path $root 'bridge.pid'

# 父进程（主程序）退出后自己退出，别留下野进程重复写 state.txt
$parentPid = 0
$pi = [array]::IndexOf($args, '-ParentPid')
if ($pi -ge 0 -and $args.Count -gt $pi + 1) { [int]::TryParse([string]$args[$pi + 1], [ref]$parentPid) | Out-Null }

# 单实例：上一次没退干净的先干掉
try {
  if (Test-Path -LiteralPath $pidFile) {
    $old = 0
    [int]::TryParse([string](Get-Content -LiteralPath $pidFile -Raw), [ref]$old) | Out-Null
    if ($old -gt 0 -and $old -ne $PID) {
      $op = Get-Process -Id $old -ErrorAction SilentlyContinue
      if ($op -and $op.ProcessName -eq 'powershell') { Stop-Process -Id $old -Force -ErrorAction SilentlyContinue }
    }
  }
  Set-Content -LiteralPath $pidFile -Value $PID -Encoding ASCII
} catch { }

if (-not (Test-Path $root))  { New-Item -ItemType Directory -Path $root -Force | Out-Null }
if (-not (Test-Path $cache)) { New-Item -ItemType Directory -Path $cache -Force | Out-Null }

function Write-Log($msg) {
  try {
    $fi = Get-Item -LiteralPath $logs
    if ($fi -and $fi.Length -gt 200000) { Remove-Item -LiteralPath $logs -Force }
    Add-Content -LiteralPath $logs -Value ((Get-Date -Format 'HH:mm:ss') + '  ' + $msg) -Encoding UTF8
  } catch { }
}

function Read-Offset {
  try {
    if (Test-Path -LiteralPath $cfg) {
      foreach ($line in (Get-Content -LiteralPath $cfg -Encoding ASCII)) {
        if ($line -match '^\s*offset\s*=\s*(-?\d+(\.\d+)?)\s*$') { return [double]$matches[1] }
      }
    }
  } catch { }
  return 0.0
}

# ---------------- WinRT 异步等待 ----------------
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
  } | Select-Object -First 1)

function Await($WinRtTask, $ResultType) {
  $t = $asTaskGeneric.MakeGenericMethod($ResultType)
  $nt = $t.Invoke($null, @($WinRtTask))
  $nt.Wait(15000) | Out-Null
  if (-not $nt.IsCompleted) { throw 'timeout' }
  return $nt.Result
}

# ---------------- 网页播放器兜底（读浏览器页面文字） ----------------
# 有些网页播放器（例如 QQ 音乐网页版）不往 Windows 媒体会话登记，系统里查不到。
# 这时退一步：直接从浏览器窗口的无障碍树里把"歌名 - 歌手"和播放时间读出来。
$webEnabled = $true
try {
  if (Test-Path -LiteralPath $cfg) {
    foreach ($line in (Get-Content -LiteralPath $cfg -Encoding ASCII)) {
      if ($line -match '^\s*webfallback\s*=\s*0\s*$') { $webEnabled = $false }
      if ($line -match '^\s*webfallback\s*=\s*1\s*$') { $webEnabled = $true }
    }
  }
} catch { }

$webHints = @(
  'QQ音乐', 'qq音乐', 'y.qq.com', '网易云', 'music.163', 'Apple Music', 'music.apple.com',
  'Spotify', 'open.spotify', 'YouTube Music', 'music.youtube', '酷狗', 'kugou', '咪咕',
  '汽水音乐', 'bilibili', '哔哩哔哩', 'YouTube'
)
$uiaReady = $false
try {
  Add-Type -AssemblyName UIAutomationClient
  Add-Type -AssemblyName UIAutomationTypes
  $uiaReady = $true
} catch { Write-Log ('uia 不可用: ' + $_.Exception.Message) }

# 浏览器到底有没有在出声：按进程读音频会话峰值（网页播放器的进度文字在后台会被冻结，靠它判播放/暂停）
$peakReady = $false
try {
  if (-not ('WebAudio' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

public class WebAudio {
  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }

  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDeviceEnumerator {
    int EnumAudioEndpoints(int f, int m, out IntPtr c);
    int GetDefaultAudioEndpoint(int f, int r, out IMMDevice d);
  }
  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IMMDevice {
    int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    int OpenPropertyStore(int a, out IntPtr ps);
    int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetState(out int st);
  }
  [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionManager2 {
    int GetAudioSessionControl(ref Guid g, int f, out IntPtr c);
    int GetSimpleAudioVolume(ref Guid g, int f, out IntPtr v);
    int GetSessionEnumerator(out IAudioSessionEnumerator e);
  }
  [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionEnumerator { int GetCount(out int c); int GetSession(int i, out IAudioSessionControl2 s); }
  [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioSessionControl2 {
    int GetState(out int st);
    int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string n);
    int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string n, ref Guid g);
    int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string p);
    int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string p, ref Guid g);
    int GetGroupingParam(out Guid g);
    int SetGroupingParam(ref Guid g, ref Guid ctx);
    int RegisterAudioSessionNotification(IntPtr n);
    int UnregisterAudioSessionNotification(IntPtr n);
    int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    int GetProcessId(out int pid);
    int IsSystemSoundsSession();
  }
  [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  interface IAudioMeterInformation { int GetPeakValue(out float v); }

  static bool IsBrowser(string n) {
    if (n == null) return false;
    n = n.ToLower();
    return n == "msedge" || n == "chrome" || n == "firefox" || n == "brave" || n == "opera" || n == "vivaldi" || n == "iexplore";
  }

  public static float BrowserPeak() {
    float best = 0f;
    try {
      var en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
      IMMDevice dev;
      if (en.GetDefaultAudioEndpoint(0, 0, out dev) != 0) return 0f;
      object o;
      Guid iid = typeof(IAudioSessionManager2).GUID;
      if (dev.Activate(ref iid, 1, IntPtr.Zero, out o) != 0) return 0f;
      IAudioSessionEnumerator se;
      if (((IAudioSessionManager2)o).GetSessionEnumerator(out se) != 0) return 0f;
      int n; se.GetCount(out n);
      for (int i = 0; i < n; i++) {
        IAudioSessionControl2 c;
        if (se.GetSession(i, out c) != 0 || c == null) continue;
        int pid; c.GetProcessId(out pid);
        string nm = "";
        try { nm = Process.GetProcessById(pid).ProcessName; } catch { continue; }
        if (!IsBrowser(nm)) continue;
        int st; c.GetState(out st);
        if (st != 1) continue;
        var am = (IAudioMeterInformation)c;
        float pv; am.GetPeakValue(out pv);
        if (pv > best) best = pv;
      }
    } catch { }
    return best;
  }
}
'@ -ErrorAction Stop
  }
  $peakReady = $true
} catch { Write-Log ('音频会话不可用: ' + $_.Exception.Message) }

function Get-WebNow {
  if (-not $uiaReady) { return $null }
  try { $root = [System.Windows.Automation.AutomationElement]::RootElement } catch { return $null }
  if ($null -eq $root) { return $null }
  $winCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Window)
  $wins = $null
  try { $wins = $root.FindAll([System.Windows.Automation.TreeScope]::Children, $winCond) } catch { return $null }
  if ($null -eq $wins) { return $null }
  $textCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
  foreach ($w in $wins) {
    $cls = ''
    try { $cls = [string]$w.Current.ClassName } catch { }
    if ($cls -notlike 'Chrome_WidgetWin*') { continue }
    $wname = ''
    try { $wname = [string]$w.Current.Name } catch { }
    $hit = $false
    foreach ($h in $webHints) { if ($wname -like ('*' + $h + '*')) { $hit = $true; break } }
    if (-not $hit) { continue }

    # 窗口最小化 / 被完全藏起来时，页面里的进度文字会被浏览器冻结（读到的是老值）
    $min = $false
    try {
      $wp = $w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
      $min = ($wp.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Minimized)
    } catch { $min = $false }

    $cr = New-Object System.Windows.Automation.CacheRequest
    $cr.Add([System.Windows.Automation.AutomationElement]::NameProperty)
    $cr.Push()
    $nodes = $null
    try { $nodes = $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCond) } catch { }
    $cr.Pop()
    if ($null -eq $nodes -or $nodes.Count -eq 0) { continue }

    $song = ''
    $times = New-Object System.Collections.ArrayList
    $n = 0
    foreach ($e in $nodes) {
      $n++
      if ($n -gt 900) { break }
      $t = ''
      try { $t = [string]$e.Cached.Name } catch { }
      if ($t -eq '') { continue }
      $t = $t.Trim()
      if ($t.Length -gt 120) { continue }
      if ($t -match '^(\d{1,2}):(\d{2})$') {
        [void]$times.Add(([int]$matches[1]) * 60 + [int]$matches[2])
      } elseif ($song -eq '' -and $t -match '^(.{1,60}?)\s+-\s+(.{1,40})$') {
        $song = $t
      }
    }
    if ($song -eq '') { continue }
    $pos = -1.0; $dur = 0.0
    if ($times.Count -ge 2) {
      $a = [double]$times[$times.Count - 2]
      $b = [double]$times[$times.Count - 1]
      if ($b -ge $a -and $b -gt 0) { $pos = $a; $dur = $b }
    }
    $parts = $song -split '\s+-\s+', 2
    if ($parts.Count -lt 2) { continue }
    return @{ title = $parts[0].Trim(); artist = $parts[1].Trim(); pos = $pos; dur = $dur; site = 'browser'; min = $min }
  }
  return $null
}

# ---------------- 歌词抓取 ----------------
$UA  = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36'
$HDR = @{ 'Referer' = 'https://music.163.com/'; 'User-Agent' = $UA }

function Split-Artists($s) {
  if (-not $s) { return @() }
  return @(($s -replace '[&、/,，;；\+]', '/') -split '/' | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
}

function Get-LyricsFromNet($title, $artist, $durSec) {
  $q = [uri]::EscapeDataString(($title + ' ' + $artist).Trim())
  $u = "https://music.163.com/api/search/get/web?csrf_token=&s=$q&type=1&offset=0&total=true&limit=8"
  $r = Invoke-WebRequest -Uri $u -Headers $HDR -UseBasicParsing -TimeoutSec 12
  $j = $r.Content | ConvertFrom-Json
  if (-not $j.result -or -not $j.result.songs) { return $null }

  $wantArtists = Split-Artists $artist
  $best = $null; $bestScore = -1
  foreach ($s in $j.result.songs) {
    $score = 0
    $nm = [string]$s.name
    if ($nm -eq $title) { $score += 60 }
    elseif ($nm -like ('*' + $title + '*') -or $title -like ('*' + $nm + '*')) { $score += 35 }
    $anames = @()
    foreach ($a in $s.artists) { $anames += [string]$a.name }
    $hit = 0
    foreach ($w in $wantArtists) { foreach ($a in $anames) { if ($a -like ('*' + $w + '*') -or $w -like ('*' + $a + '*')) { $hit++; break } } }
    $score += [math]::Min(30, $hit * 15)
    if ($durSec -gt 30 -and $s.duration) {
      $d = [math]::Abs(($s.duration / 1000.0) - $durSec)
      if ($d -le 4) { $score += 40 } elseif ($d -le 12) { $score += 15 }
    }
    if ($score -gt $bestScore) { $bestScore = $score; $best = $s }
  }
  if ($best -eq $null -or $bestScore -lt 55) { return $null }

  $lu = "https://music.163.com/api/song/lyric?id=$($best.id)&lv=-1&kv=0&tv=0"
  $lr = Invoke-WebRequest -Uri $lu -Headers $HDR -UseBasicParsing -TimeoutSec 12
  $lj = $lr.Content | ConvertFrom-Json
  if (-not $lj.lrc -or -not $lj.lrc.lyric) { return $null }
  $txt = [string]$lj.lrc.lyric
  if ($txt.Trim().Length -lt 12) { return $null }
  return @{ text = $txt; song = [string]$best.name }
}

function Get-LyricsFromKugou($title, $artist, $durSec) {
  $kw = [uri]::EscapeDataString(($title + ' ' + $artist).Trim())
  $su = "https://mobileservice.kugou.com/api/v3/search/song?format=json&keyword=$kw&page=1&pagesize=10&showtype=1"
  $sr = Invoke-WebRequest -Uri $su -UseBasicParsing -TimeoutSec 12
  $sj = $sr.Content | ConvertFrom-Json
  if (-not $sj.data -or -not $sj.data.info) { return $null }

  $best = $null; $bestScore = -1
  foreach ($s in $sj.data.info) {
    $fn = [string]$s.filename
    if ($fn -eq '') { $fn = [string]$s.songname }
    $score = 0
    if ($fn -eq $title) { $score += 60 }
    elseif ($fn -like ('*' + $title + '*')) { $score += 35 }
    if ($s.singername -and $artist -and ([string]$s.singername -like ('*' + $artist + '*'))) { $score += 25 }
    if ($durSec -gt 30 -and $s.duration) {
      $d = [math]::Abs($s.duration - $durSec)
      if ($d -le 4) { $score += 40 } elseif ($d -le 12) { $score += 15 }
    }
    if ($score -gt $bestScore) { $bestScore = $score; $best = $s }
  }
  if ($best -eq $null -or $bestScore -lt 55) { return $null }

  $du = [uri]::EscapeDataString($best.filename)
  $ku = "https://krcs.kugou.com/search?ver=1&man=yes&client=mobi&keyword=$du&duration=$($best.duration)&hash=$($best.hash)"
  $kr = Invoke-WebRequest -Uri $ku -UseBasicParsing -TimeoutSec 12
  $kj = $kr.Content | ConvertFrom-Json
  if (-not $kj.candidates -or $kj.candidates.Count -eq 0) { return $null }
  $cand = $kj.candidates[0]

  $lu = "https://lyrics.kugou.com/download?ver=1&client=pc&id=$($cand.id)&accesskey=$($cand.accesskey)&fmt=lrc&charset=utf8"
  $lr = Invoke-WebRequest -Uri $lu -UseBasicParsing -TimeoutSec 12
  $lj = $lr.Content | ConvertFrom-Json
  if (-not $lj.content) { return $null }
  $b64 = ([string]$lj.content).TrimStart([char]0xFEFF)
  $txt = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($b64))
  if ($txt.Trim().Length -lt 12) { return $null }
  return @{ text = $txt; song = [string]$best.filename }
}

# ---------------- 离线自测：只跑一次取词，不进主循环 ----------------
# 用法：powershell -ExecutionPolicy Bypass -File bridge.ps1 -LyricTest "歌名" "歌手" 时长秒
if ($args -contains '-LyricTest') {
  $i = [array]::IndexOf($args, '-LyricTest')
  $tt = if ($args.Count -gt $i + 1) { [string]$args[$i + 1] } else { '演员' }
  $aa = if ($args.Count -gt $i + 2) { [string]$args[$i + 2] } else { '薛之谦' }
  $dd = if ($args.Count -gt $i + 3) { [double]$args[$i + 3] } else { 0 }
  $src = 'netease'
  $r = Get-LyricsFromNet $tt $aa $dd
  if ($r -eq $null) { $src = 'kugou'; $r = Get-LyricsFromKugou $tt $aa $dd }
  if ($r -eq $null) { Write-Output "[LyricTest] NOT FOUND: $tt / $aa"; exit 2 }
  $all = @($r.text -split "`r?`n" | Where-Object { $_.Trim() -ne '' })
  Write-Output "[LyricTest] src=$src song=$($r.song) lines=$($all.Count) chars=$($r.text.Length)"
  Write-Output (($all | Select-Object -First 5) -join ' / ')
  exit 0
}
# ---------------- 主循环 ----------------
$mgrType = [Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType = WindowsRuntime]
$mgr = $null; $mgrTry = 0

$curKey = ''; $lrcKey = ''; $lrcPath = ''; $lrcCount = 0
$webLast = $null; $webSeen = $null; $webNextTry = 0
$webPlaying = $false; $webPeak = 0.0; $webCur = 0.0; $webTick = 0
$webPageMark = ''; $webPageTitle = ''
$failUntil = @{}
$play = $null; $lastTick = $null
$lastSig = ''; $lastWriteTick = 0

Write-Log 'bridge started'

while ($true) {
  try {
    $offset = Read-Offset
    if ($parentPid -gt 0 -and -not (Get-Process -Id $parentPid -ErrorAction SilentlyContinue)) { Write-Log '父进程已退出，桥退出'; break }

    if ($mgr -eq $null) {
      if ((Get-Date).Ticks -gt $mgrTry) {
        try { $mgr = Await ($mgrType::RequestAsync()) $mgrType }
        catch { $mgr = $null; $mgrTry = (Get-Date).AddSeconds(5).Ticks }
      }
      if ($mgr -eq $null) { Start-Sleep -Milliseconds 800; continue }
    }

    $s = $mgr.GetCurrentSession()
    $srcId = ''
    $title = ''; $artist = ''; $posS = 0.0; $durS = 0.0; $status = 'Paused'
    if ($s -ne $null) {
      try { $srcId = [string]$s.SourceAppUserModelId } catch { }

      $props = Await ($s.TryGetMediaPropertiesAsync()) ([Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties])
      $title = [string]$props.Title
      $rawArtist = [string]$props.Artist
      $artist = $rawArtist
      if ($rawArtist -match ' — ') { $artist = ($rawArtist -split ' — ')[0].Trim() }

      $tl = $s.GetTimelineProperties()
      try { $posS = $tl.Position.TotalSeconds } catch { }
      try { $durS = $tl.EndTime.TotalSeconds } catch { }
      try { $status = [string]$s.GetPlaybackInfo().PlaybackStatus } catch { }
      $webLast = $null; $webSeen = $null
    } else {
      # 没有系统媒体会话：试试从网页播放器页面里读
      if ($webEnabled) {
        if ((Get-Date).Ticks -gt $webNextTry) {
          $webNextTry = (Get-Date).AddSeconds(2).Ticks
          $w = $null
          try { $w = Get-WebNow } catch { $w = $null }
          $pk = 0.0
          if ($peakReady) { try { $pk = [WebAudio]::BrowserPeak() } catch { $pk = 0.0 } }
          $webPeak = $pk
          if ($null -ne $w) {
            $wt = [string]$w.title
            $wpos = [double]$w.pos
            $wmin = [bool]$w.min
            $tickNow = [Environment]::TickCount
            # 页面时间变了 = 页面还在刷新，这时的位置可以当真；页面最小化时时间会冻住，只能靠时钟走
            $cmp = $wt + '|' + [string]$wpos + '|' + [string]$wmin
            if ($cmp -ne $webPageMark) {
              if ($wt -ne $webPageTitle) {
                # 换歌：位置在开头附近就采信，否则从 0 起
                if ($wpos -ge 0 -and $wpos -le 8) { $webCur = $wpos + 0.5 } else { $webCur = 0.5 }
              } elseif (-not $wmin -and $wpos -ge 0 -and [math]::Abs($wpos - $webCur) -gt 1.2) {
                # 同一首歌、窗口正常显示、页面时间确实跳了：拿它校准一次
                $webCur = $wpos + 0.5
              }
              $webTick = $tickNow
              $webPageMark = $cmp
              $webPageTitle = $wt
            }
            $webLast = $w
            $webSeen = Get-Date
          } elseif ($webLast -ne $null -and ((Get-Date) - $webSeen).TotalSeconds -gt 25) {
            $webLast = $null; $webSeen = $null
            $webPageMark = ''; $webPageTitle = ''; $webCur = 0.0; $webTick = 0
          }
        }
        if ($webLast -ne $null) {
          $tickNow2 = [Environment]::TickCount
          # 出声 = 在播；没声 = 暂停（网页播放器不告诉系统播放状态，用音频电平代替）
          $webPlaying = ($webPeak -gt 0.0008)
          if ($webTick -gt 0) {
            $dtSec = ($tickNow2 - $webTick) / 1000.0
            if ($dtSec -lt 0 -or $dtSec -gt 5) { $dtSec = 0 }
            if ($webPlaying) { $webCur = $webCur + $dtSec }
          }
          $webTick = $tickNow2
          $title = [string]$webLast.title
          $artist = [string]$webLast.artist
          $durS = [double]$webLast.dur
          if ($durS -gt 0 -and $webCur -gt $durS) { $webCur = $durS }
          $posS = $webCur
          if ($webPlaying) { $status = 'Playing' } else { $status = 'Paused' }
          $srcId = 'web:' + [string]$webLast.site
        }
      }
      if ($title -eq '') { Start-Sleep -Milliseconds 600; continue }
    }

    # 位置是整秒截断的：自己维护匀速游标，小步纠偏，避免歌词整体滞后
    $nowTick = [Environment]::TickCount
    $cand = $posS + 0.5
    if ($status -eq 'Playing') {
      if ($null -eq $play -or $null -eq $lastTick) {
        $play = $cand
      } else {
        $play = $play + ($nowTick - $lastTick) / 1000.0
        $err = $cand - $play
        if ([math]::Abs($err) -gt 2.0) { $play = $cand }
        else {
          $step = $err * 0.35
          if ($step -gt 0.12) { $step = 0.12 }
          if ($step -lt -0.12) { $step = -0.12 }
          $play = $play + $step
        }
      }
      $curPos = $play
    } else {
      $play = $cand; $curPos = $cand
    }
    $lastTick = $nowTick
    if ($durS -gt 0 -and $curPos -gt $durS) { $curPos = $durS }
    $rawPos = $curPos

    # ---- 取歌词（换歌才联网）----
    $key = $title + '|' + $artist
    if ($key -ne $curKey) {
      $curKey = $key
      $lrcPath = ''; $lrcCount = 0
      if ($title) {
        $sha = [System.Security.Cryptography.SHA1]::Create()
        $hash = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key)))).Replace('-', '').ToLower()
        $file = Join-Path $cache ($hash + '.lrc')
        $have = $false
        if (Test-Path -LiteralPath $file) {
          $raw = Get-Content -LiteralPath $file -Raw -Encoding UTF8
          if ($raw -and $raw.Length -gt 10) { $lrcPath = $file; $have = $true }
        }
        if (-not $have) {
          $retry = $failUntil[$key]
          if (-not $retry -or (Get-Date) -gt $retry) {
            $res = Get-LyricsFromNet $title $artist $durS
            if (-not $res) { $res = Get-LyricsFromKugou $title $artist $durS }
            if ($res) {
              [System.IO.File]::WriteAllText($file, $res.text, (New-Object System.Text.UTF8Encoding $false))
              $lrcPath = $file
              Write-Log ("lyrics ok: " + $title + ' / ' + $artist + ' -> ' + $res.song)
            } else {
              [System.IO.File]::WriteAllText($file, '', (New-Object System.Text.UTF8Encoding $false))
              $failUntil[$key] = (Get-Date).AddMinutes(10)
              Write-Log ("lyrics miss: " + $title + ' / ' + $artist)
            }
          }
        }
      }
    }

    # ---- 写 state ----
    $sig = $title + '|' + $status + '|' + $lrcPath + '|' + $offset
    if ($sig -ne $lastSig -or ($nowTick - $lastWriteTick) -gt 600) {
      $sb = New-Object System.Text.StringBuilder
      [void]$sb.AppendLine('title=' + $title)
      [void]$sb.AppendLine('artist=' + $artist)
      [void]$sb.AppendLine('status=' + $status)
      [void]$sb.AppendLine('pos=' + [math]::Round($rawPos, 2))
      [void]$sb.AppendLine('dur=' + [math]::Round($durS, 2))
      [void]$sb.AppendLine('anchor=' + [math]::Round($rawPos, 2))
      [void]$sb.AppendLine('awall=' + [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds())
      [void]$sb.AppendLine('offset=' + $offset)
      [void]$sb.AppendLine('lrc=' + $lrcPath)
      [void]$sb.AppendLine('src=' + $srcId)
      $tmp = $state + '.tmp' + $PID
      [System.IO.File]::WriteAllText($tmp, $sb.ToString(), (New-Object System.Text.UTF8Encoding $false))
      Move-Item -LiteralPath $tmp -Destination $state -Force
      $lastSig = $sig
      $lastWriteTick = $nowTick
    }
  } catch {
    Write-Log ('loop error: ' + $_.Exception.Message)
    $mgr = $null
    $mgrTry = (Get-Date).AddSeconds(5).Ticks
  }

  Start-Sleep -Milliseconds 400
}

# 退出时清掉自己的 pid 文件
try {
  if ((Test-Path -LiteralPath $pidFile) -and ((Get-Content -LiteralPath $pidFile -Raw).Trim() -eq [string]$PID)) {
    Remove-Item -LiteralPath $pidFile -Force
  }
} catch { }