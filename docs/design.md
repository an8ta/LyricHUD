# 设计说明（给想改代码的人）

## 为什么是「C# 主程序 + PowerShell 桥」两段式

要拿「现在在放什么、放到第几秒」，正规做法是 WinRT 的 `Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager`。

- C# 侧直接用：需要引用 `Windows.winmd` / `System.Runtime.WindowsRuntime`，还要处理 `IAsyncOperation` 的等待，用 `csc.exe` 命令行编会碰到一堆投影问题。
- PowerShell 侧直接用：`[Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows.Media.Control, ContentType=WindowsRuntime]` 一行就能拿到对象，配合 `System.Runtime.WindowsRuntime` 的 `AsTask` 泛型 await 即可同步取值。

于是分工是：**桥负责所有「重、会变、需要联网」的事**（读媒体会话、按歌名+歌手+时长搜歌词、缓存 LRC、维护平滑播放游标），把结果写成 `key=value` 的 `state.txt`；**主程序只读文件、画窗口、处理输入**，完全不碰网络和 WinRT。

好处：任一侧崩了都能单独重跑；改取词源不用重新编译 exe；调试时 `type state.txt` 就能看到真相。

## 手势状态机

每个「物理按钮」一个 `Tracker`，四个可能的出口：

| 出口 | 条件 |
| --- | --- |
| `LongHold` | 按下持续 ≥ 1200ms（按满即触发，不等松手） |
| `Hold` | 松手时按住时长 ∈ [600, 1200) ms |
| `Double` | 上一次单击的待定窗口内（≤400ms）再次按下并松开 |
| `Single` | 松手后 400ms 内没有第二次按下 |

`LongHold` 触发之后松手不再触发 `Hold`，所以「超长按」和「长按」不会重复执行。
键盘绑定目前只用 `Single`（按住方向键切歌没有意义），但模型是共通的。

## 歌词同步为什么要自己算时间

Smtc 的 `TimelineProperties.Position` 在多数实现里是**整秒截断**的：一秒钟内反复读都一样，然后突然跳 1 秒。直接用会出现两件事：

1. 句子在该换的时候不换（慢半拍）；
2. 配合 1~2 秒一次的文件刷新，累积成一两句的滞后。

处理办法（`assets/bridge.ps1`）：

- 维持一个 `play` 游标：播放中按墙钟时间自然增长；
- 每轮用上报值 `pos + 0.5` 作为参考，误差 >2s 直接对齐，否则每轮最多修正 0.12s；
- 写 `anchor`（锚点位置）与 `awall`（锚点对应的 UTC 毫秒）。

浮层（`OverlayForm.Render`）每 33ms 重画一次，位置等于 `anchor + (now - awall)/1000 + lyricOffset`，最多外推 3 秒（防止桥挂了以后歌词无限往前跑）。

## 浮层为什么必须用 CreateDIBSection

`UpdateLayeredWindow` 要求传入的位图带**预乘 alpha**，而 GDI+ 的 `Bitmap.GetHbitmap()` 在转换时会**丢掉 alpha 通道**（得到全 0），结果就是「窗口在、层级对、ULW 返回成功，但屏幕上什么也没有」。这个坑很难从现象反推，所以：

1. `CreateDIBSection` 建一块 32bpp 自顶向下的 DIB；
2. 用 `LockBits` 读出 GDI+ 位图，逐行 `Marshal.Copy`；
3. 顺手做预乘：`rgb = rgb * a / 255`；
4. 把这块 DIB 选进内存 DC，再交给 `UpdateLayeredWindow`。

另外窗口必须带 `WS_EX_TRANSPARENT`（鼠标穿透）和 `WS_EX_NOACTIVATE`（不抢焦点），否则在游戏里点一下就把游戏切到后台了。

## 白名单闸门

`Util.GameInFront(Settings)`：取前台窗口的进程名，和 `games` 列表逐个忽略大小写比较（允许写 `.exe`）。它同时管两件事：

- `InputManager`：不在白名单就**不派发任何动作**（连媒体键都不发）；
- `OverlayForm`：不在白名单就 `Hide()`，回桌面自动收起。

白名单为空时退化为「哪里都生效」，方便第一次用还没填游戏名的情况。

## 高 DPI

进程启动第一件事 `SetProcessDPIAware()`。否则在 150% 缩放的笔记本上：

- `Screen.PrimaryScreen.Bounds` 报的是逻辑尺寸（1707×1067），而系统又把窗口按 1.5 倍映射到物理坐标，浮层会被摆到屏幕外面；
- 文字位图被拉伸，边缘发糊。

声明 DPI 感知后，坐标和像素一一对应，字号就是真实像素。

## 后台脚本的生命周期

`bridge.ps1` 是独立进程，主程序被杀时容易留下野进程，两个脚本同时写 `state.txt` 会互相覆盖（表现为日志里 `state.txt.tmp 正被另一进程使用`）。所以：

- 主程序启动时把自身 PID 用 `-ParentPid` 传给脚本；
- 脚本每轮循环检查父进程还在不在，不在就自己退出；
- 脚本把自己 PID 写进 `bridge.pid`，启动时先把上一个同 PID 文件里的进程干掉；
- 主程序退出时先 `Kill` 自己启动的那个进程对象，再按 `bridge.pid` 兜底杀一次。

## 配置文件解析

`DataContractJsonSerializer` 遇到 UTF-8 BOM 会直接抛异常。早期实现是「解析失败就用默认值并且立刻把默认值存回文件」，结果用户手改过 `settings.json`（哪怕是记事本另存带 BOM）时会被静默覆盖。现在的策略：

- 读文件先剥 BOM 再解析；
- 解析失败只把原文件复制成 `settings.json.bad` 并写日志，然后用内存里的默认值跑，绝不动原文件。

## 关于设置界面的 DPI

`AutoScaleMode.Dpi` 对这种纯代码建控件的窗体并不总是生效（AutoScaleDimensions 已经设了 96×96，实测在 150% 缩放上不会自动放大）。所以窗口构造最后再按 `Graphics.DpiX / 96` 调一次 `Form.Scale()`，保证 150% 下按钮和提示文字不被裁切。

## 已知取舍

- 键盘绑定目前不区分「同名键不同修饰符」的手势（两个绑定共用一个 Tracker），要精确区分需要把 Tracker 键改成 `vk+modifiers`。
- 歌词只做整句切换，没有逐字高亮：逐字需要 krc/qrc 之类的富格式，来源更不稳定。
- 只用 `Screen.PrimaryScreen`，多显示器时浮层固定在主屏。

## 十、作用范围为什么改成"自动识别全屏"（v1.1 变更）

**问题**：v1.0 要求用户填游戏 exe 名。对开发者不算事，对普通玩家是硬门槛——他不会去任务管理器里找 `ForzaHorizon5.exe`，也分不清"游戏名"和"进程名"。这类配置项会直接把使用者劝退。

**方案**：默认不填任何名字，靠两条互补的判据：

1. **全屏判据（主）**：取前台窗口矩形，与 `GetSystemMetrics(SM_CXSCREEN/CYSCREEN)` 比。宽高都 ≥ 屏幕尺寸 − 8px、左上角 ≤ 8px，就当作"在玩游戏"。独占全屏和无边框全屏都满足；普通最大化窗口只铺满**工作区**（高度要减掉任务栏），不满足；桌面本身（explorer / Progman）和本程序自己显式排除。程序已 `SetProcessDPIAware()`，所以两边都是物理像素，150% 缩放下也对得上。
2. **名单判据（补）**：窗口化游戏识别不到，用一个"点选"按钮兜底——列出所有有可见窗口的进程（进程名 + 窗口标题），过滤掉 TextInputHost / ApplicationFrameHost / steamwebhelper 这类系统壳，用户点一下即可，全程不出现"exe 名"这个概念。

**取舍**：全屏判据会把"全屏看视频/全屏看图"也算作游戏，此时按 LB 会切歌。但手柄 LB 在这些程序里本就没有绑定，误触成本远低于"配不对就用不了"。另外，勾掉"只在游戏里响应"就是全系统生效，行为与 v1.0 的"空名单"语义一致，不再有"空名单 = 全开"这种反直觉的隐式规则——现在空名单 + 关掉自动识别 = 一个程序都不响应，且状态行会直接说明。

**可观测性**：设置页实时显示「当前前台：xxx → 会响应 / 不会响应」。用户不用读文档、不用发日志，自己就能确认配置对不对——这是把"技术判断"变成"看得见的事实"。

## 十一、为什么键位要"通用 + 每个游戏一套"（v1.3）

**问题**：同一个手柄按钮在不同游戏里用途不同。地平线里 LB 可以省出来给切歌，但另一个游戏里 LB 本身就是技能键，按一下就顺手切歌会很烦。每换一个游戏就进设置改一遍键位，等于没法用。

**做法**：

1. `Settings.Bindings` 保留为「通用」——它永远生效，是底层，不能关。
2. 新增 `Settings.Profiles`：每套方案有自己的 `Name`、`Proc`（游戏 exe 名，可多个、可留空）、`Enabled`（勾选才生效）、`NoCommon`（不继承通用）、`Bindings`（自己的键位）。
3. 输入线程不再直接遍历 `Settings.Bindings`，而是遍历 `ProfileLogic.Effective(settings, 前台进程名)`：
   - 当前台进程名命中某套已勾选的方案（`Proc` 留空视为任何游戏都命中），就把它的键位叠在通用之上；
   - 同一个键位（同设备 + 同按钮或同按键 + 同手势）只留一条，**游戏方案覆盖通用**——所以想让某个游戏里 LB 单击变"下一首"，只要在它的方案里加一条 LB 单击，不用去改通用；
   - 任一套命中的方案勾了 `NoCommon`，这一局就完全不加载通用键位。
4. 只在**前台进程变化**时重算（`InputManager.EnsureEffective`），输入线程 15ms 一轮，不做无谓分配。
5. 保存时把方案里填的程序名自动并入「行为页」的响应名单，避免"方案配好了，但闸门没放行"这种看不出原因的沉默失败。

**取舍**：

- 没有用「一个游戏一个配置文件」的多文件方案——单文件更好备份、更好解释、也不会出现"配置散了一地"。
- 勾选框是总开关而不是自动开关：用户仍然可以在没开游戏的时候手动决定这一套生不生效，行为可预测；填了程序名的方案又不许他手动临时关掉就没有意义，所以两者同时存在（勾选 = 允许，程序名 = 什么时候用）。
