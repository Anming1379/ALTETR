# Λstetrisk

离线俄罗斯方块（C# / .NET 10 / WPF），包含 **40 Lines**、**Zen** 与 **VS AI**（对战 AI）三个模式。
（项目名 / 程序文件名是 `Astetrisk`，游戏里显示的标题是 `Λstetrisk`。）

## 环境

- Windows 10/11 x64
- .NET SDK 10（开发）／ .NET 10 桌面运行时（运行框架依赖版本）
- Inno Setup 6（仅打包需要，本机在 `D:\Program Files (x86)\Inno Setup 6`）

## 运行

```
dotnet run --project src/Astetrisk.App
```

## 分发

打包一条命令，产出两个文件：

```
powershell -File installer/build.ps1 -Version 0.2.0
  dist\Astetrisk-0.2.0-setup.exe     -- 一键安装包（3.3 MB，框架依赖）
  dist\Astetrisk-0.2.0-portable.zip  -- 便携版（68 MB，自包含 .NET）
```

**一键安装包**：窗口是 `WizardStyle=modern dark includetitlebar hidebevels` +
`WizardBackColor=#11111b`，和游戏同一套暗色；`SetupIconFile` 用同一个图标，标题栏也跟着换。
双击就开始装，没有任何"下一步"——`DisableWelcomePage / DisableDirPage /
DisableProgramGroupPage / DisableReadyPage / DisableFinishedPage` 全部关掉，只剩进度条。
装到 `%LOCALAPPDATA%\Programs\Astetrisk`（不需要管理员），自动创建桌面和开始菜单快捷方式，
装完直接启动。启动前 `PrepareToInstall` 会检查 .NET 10 桌面运行时（查 `%ProgramFiles%\dotnet`、
`%LOCALAPPDATA%\Microsoft\dotnet` 等位置的 `Microsoft.WindowsDesktop.App\10.*`），
缺了就通过 urlmon 的 `URLDownloadToFileW` 从 `https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe`
（永远指向最新补丁版，当前 10.0.15，约 60 MB）下载并 `/install /quiet /norestart` 静默装上，
需要提权时自动走一次 `runas`；下载或安装失败才弹提示让人手动装。

**图标**：源图 `assets\Astetrisk.png`，用
`python _tools\make_icon.py assets\Astetrisk.png src\Astetrisk.App\app.ico` 生成。

一次出 10 帧：`16 / 20 / 24 / 32 / 40 / 48 / 64 / 96 / 128 / 256`，每个尺寸都单独缩，
不是拿一张大图硬缩（explorer 列表、任务栏、标题栏要的都是真实尺寸的帧）。

两套构图：

- `40` 及以上：原图整张（圆角底板 + 背景星芒 + 字样）
- `32` 及以下：**色块底板 + 撑满宽度的字样**。原图整张缩到 16px 时 "ATK" 只有 3px 高，
  糊成一条灰；改成底板（色值、圆角比例照抄原图）+ 原图里真实抠出来的字样放大，
  只放大不拉伸，小尺寸才真的看得清。`--plain` 可以强制所有尺寸都用原图。

缩法是**一半一半地降采样**（1080→540→270→…→目标尺寸），比一次性大倍率缩更保笔画；
`≤ 24` 再补一点 unsharp。`≤ 64` 写 BMP(DIB) 帧、`> 64` 写 PNG 帧——资源管理器在
部分系统上对 PNG 帧支持不稳，DIB 最稳。

csproj 里同时配了 `ApplicationIcon`（exe / 快捷方式读它）和 `<Resource Include="app.ico" />`
+ `Window.Icon="app.ico"`（标题栏 / 任务栏读的是窗口图标，光有 exe 图标不够）。

**便携版**：解压即用，自带 .NET 运行时，目标机器什么都不用装。包里有一个空文件 `portable.flag`，
程序启动时看到它就把存档写到自己旁边的 `data\` 目录（`AppStorage.ResolveDirectory`），
删掉 `data` 就等于恢复出厂设置；没有这个标记文件时仍然写 `%LOCALAPPDATA%\Astetrisk`。

## 测试

核心逻辑全部有无依赖的控制台断言，不需要测试框架：

```
dotnet run --project src/Astetrisk.Tests            # 全部断言（踢墙表 / 形状 / 7-Bag / 场地 / 引擎）
dotnet run --project src/Astetrisk.Tests -- demo    # 控制台自动打一局 40 Lines
```

界面自检（本机截图不可靠时用，输出到 `%TEMP%\astetrisk-smoke-*.png`）：

```
dotnet run --project src/Astetrisk.App -- --smoke           # 开局并注入一次硬降
dotnet run --project src/Astetrisk.App -- --smoke-menu      # 主菜单
dotnet run --project src/Astetrisk.App -- --smoke-settings  # 设置页（并拨一格滑条验证存档）
dotnet run --project src/Astetrisk.App -- --smoke-finish    # 结算面板
dotnet run --project src/Astetrisk.App -- --smoke-undo      # Zen 硬降后撤销
dotnet run --project src/Astetrisk.App -- --smoke-fx        # 四消粒子特效定格
dotnet run --project src/Astetrisk.App -- --smoke-hold      # 长按移动（验证每格一次音效）
dotnet run --project src/Astetrisk.App -- --smoke-cells     # 每格描边模式
dotnet run --project src/Astetrisk.App -- --smoke-about     # 关于面板
dotnet run --project src/Astetrisk.App -- --smoke-keys      # 改键链路（按下 Q 后 MoveLeft=Q，菜单提示隐藏）
dotnet run --project src/Astetrisk.App -- --smoke-hover     # 标题悬停态（变色 + 下划线 + 副标题换词）
dotnet run --project src/Astetrisk.App -- --smoke-versus-pick # AI 难度选择页
dotnet run --project src/Astetrisk.App -- --smoke-versus    # 对战开局（跑过倒计时，AI 已落子）
dotnet run --project src/Astetrisk.App -- --smoke-versus-end # 整场打到 0:7（AI 赢）的结算画面
dotnet run --project src/Astetrisk.App -- --smoke-versus-win # 整场打到 7:0（玩家赢）的结算画面
dotnet run --project src/Astetrisk.App -- --smoke-versus-round # 单回合结束的中场结算页
dotnet run --project src/Astetrisk.App -- --smoke-versus-esc # 对战里长按 Esc 的提示
dotnet run --project src/Astetrisk.App -- --smoke-countdown # 开局 3-2-1 倒计时
dotnet run --project src/Astetrisk.App -- --smoke-menu-early# 菜单入场动画中途
```

## 打包

```
installer\build.cmd            # 默认 0.1.0
installer\build.ps1 -Version 0.2.0
```

产物：`dist\Astetrisk-<版本>-setup.exe`（按用户安装，无需管理员权限；安装前检测 .NET 10 桌面运行时）。

## 按键（默认，对齐 TETR.IO）

| 操作 | 键位 |
|---|---|
| 左移 / 右移 | A / D（或小键盘 4 / 6） |
| 软降 | W（或小键盘 8） |
| 硬降 | S（或小键盘 5） |
| 逆时针 / 顺时针 / 180 | ← / → / ↑（或小键盘 7 / 9 / 2） |
| Hold | Shift（或小键盘 Enter） |
| 重开 | R |
| 撤销 / 重做（仅 Zen） | Ctrl+Z / Ctrl+Y |
| 返回菜单 | 按住 Esc 满 1 秒（防误触） |
| 打开设置 | 菜单中按 O 或点 SETTINGS |
| 对战重开 | R（带着当前难度重开整场） |
| 对战返回菜单 | 长按 Esc 1 秒（按下就会在中间出现 `HOLD ESC`，别松手） |

键位可以在设置页的 **CONTROLS / 按键** 分组里逐个重绑：点一下右侧的键名按钮，整个设置页
进入"按任意键"状态（这时按 Esc 取消），按下想要的新键就写进存档。**一个键只能绑一个动作**——
如果选中的键已经被别的动作占用，两个动作的键会自动对调，不会出现"某个动作突然没键可用"。
改过任意一个键之后，主菜单底部那句默认键位提示会自动隐藏（它已经不准确了），
按 CONTROLS 里的 `恢复默认键位` 才会重新出现。

## VS AI（对战）

菜单里的 `VS AI` 进入难度选择（EASY / NORMAL / HARD），**先赢 7 局**的一方赢下整场比赛。
玩家在左、AI 在右，两边场地并排；窗口装不下时自动变大（上限是工作区大小），
再小的话外层套了一层 `Viewbox`，会整体等比缩小而不是被裁掉。

**垃圾行规则**（对齐 TETR.IO 的 TETRA LEAGUE）：

| 项目 | 规则 |
|---|---|
| 基础攻击 | 单 0 / 双 1 / 三 2 / 四 4；T-Spin 单 2 / 双 4 / 三 6；Mini 单 0 / 双 1 |
| Combo | **乘法**：`base × (1 + 0.25 × combo)`，向下取整；基础为 0 且 combo ≥ 2 时改走 `ln(1 + 1.25 × combo)` |
| B2B Charging | B2B 链生效期间每次攻击 +1；B2B 到 4 连开始蓄 Surge（等级越高攒得越多），链一断全砸出去 |
| All Clear | +5 行（Season 2 的值，B2B 只 +1） |
| Garbage Special Bonus | 用四消 / Spin 清掉垃圾行时额外固定 +1 行 |
| Opener Phase | 前 14 个方块期间，抵消量翻倍 |
| Windup | 单次收到的攻击 ≥ 8 行时拆成每段 4 行：先等 1 秒，之后每段间隔 0.5 秒，最多 4 段 |
| 垃圾外观 | 灰色（`#585b70`）实心块，同一行垃圾合并成一整条、**行与行之间留一条缝**，一眼能数出压了几行 |
| 危险阈值 | 待落垃圾 ≥ 8 行整条套红边 |
| 滚入 | 垃圾**一行一行压进来**（每行 83ms，对齐 TETR.IO 的 `garbageare = 5` 帧），不是整块砸下来 —— TETR.IO 默认就是 one-by-one，房间设置里那个"All garbage lines enter at once"才是加速选项 |
| 延迟 | **按"再放几块方块"来算**（默认 2 块，Windup 第一段 3 块、之后每段 2 块）——不管手快手慢都是"我还能再摆两块"的节奏，和 TETR.IO 一致 |
| 消行延迟 | **任意一次消行**（即使这次攻击是 0、或已经被完全抵消）都会让所有待落垃圾多等 **1 块**；消行的那一块本身不计入垃圾倒计时。所以连续消行可以一直把垃圾压住 |
| 伤害 | 打出去的垃圾会以 `+N` 亮在中间比分下面（挨打是红色的 `-N`），同时**落地那块场地的边框闪一下红** |
| 警告条 | 场地两侧的竖条，从下往上堆：倒计时过半前是半透明黄，过半变实心红（马上要落），Windup 时顶部一条金线 |
| 回合节奏 | 一回合结束有 1.8 秒的中场结算页（回合号 / 谁赢 / 当前比分），然后下一回合重新 3-2-1-GO |
| 顶出判定 | **只有 Block Out 判负**（生成位被占且这一手没消行）；锁在可见区之上不判死——TETR.IO 默认关闭 Lock Out |
| 特殊消行 | T 必须**已经压住**且 3 个角被占（没屋檐、半空中转都不算）；其它方块要**上下左右四面都动不了**才算 Mini |
| Clutch Clear | 消了行之后如果生成位被占，下一个方块会被顶到堆叠上方继续打（每帧只对"刚消过行"生效） |
| 界面 | **整块从单人复制过来**：左栏 = HOLD（上）/ 动作文字（中，带 2px 下划线）/ SCORE·LINES·TIME（下）；垃圾条夹在左栏和场地之间；右栏 = NEXT × 5（上）/ PPS·PIECES（下）。AI 那边是镜像的一套。中间一列放回合号、双方比分 pip、大提示和中场 / 最终结算页 |
| 重力 | 直接用单人 40L 设置里的重力，两边一致，不会"换个模式像换了个游戏" |
| 窗口 | 进对战时窗口会自己长大，长完之后重新摆回屏幕正中 |
| 音效 | 对手（AI）那边的落子与消行按 **50% 音量**播放，和玩家自己区分开；垃圾落下 / 送出各有闷响 |

**AI 怎么下**（`Core/Ai/VersusBot.cs`）：枚举"每个旋转态 × 每一列"的所有落点，拿场地副本试摆一次，
用一套线性评价函数打分，选分最高的落点；顺便还会比较"先 Hold 换一手"会不会更好，会就换。
然后把"转几次、移到哪一列、硬降"拆成一个个按键按出去。全部走 `GameEngine.Press`，
踢墙、锁定延迟、垃圾行、顶出都受同一套规则约束，**没有作弊**。

### 攻击与垃圾规则（对着 TETR.IO wiki 抄的）

| 项目 | 规则 |
|---|---|
| 基础攻击 | 单 0 / 双 1 / 三 2 / 四 4；T-Spin 单 2 / 双 4 / 三 6；Mini 单 0 / 双 1 |
| Combo | 乘法：`base × (1 + 0.25 × combo)`；**base 为 0 时改用 `ln(1 + 1.25 × combo)`，且要 2 连以上** |
| 舍入 | DOWN（向下取整）——TETRA LEAGUE / ZEN 用这种，QUICK PLAY 才用概率舍入 |
| B2B Charging | 链生效期间每次攻击 +1；到 4 连开始蓄 Surge（4 行起，每多一级 +1），链断了一次性砸出去 |
| Garbage Special Bonus | 四消 / Spin 清掉垃圾行，额外固定 +1（不吃倍率） |
| 抵消窗口 | 队列里的、以及**正在一行一行滚入但还没压到场地上的**垃圾都能被抵消；已经落地的退不回去 |
| Opener Phase | 前 14 块方块，抵消翻倍 |
| All Clear | +5 行，并额外 +2 B2B |
| 单次攻击容量 | **最多 16 行**：拆成 4 段 × 4 行，超出的直接丢掉（TETR.IO 的 Windup 就是这么截断的） |
| 待落垃圾容量 | **不设上限**（TETR.IO 的 `garbageabsolutecap` 默认 0 = 关闭） |
| Top Out | 只看活跃方块：生成位被占（Block Out）、或垃圾把活跃块顶死。**堆叠越过可见区不判负** |
| Lock Out | 单人才判；**只要这一手消了行，就按 Clutch 救回来** |
| 特殊消行 | T 必须**已经压住**且 3 个角被占（没屋檐、半空中转都不算）；其它方块要**上下左右四面都动不了**才算 Mini |
| Clutch Clear | 必须是"刚消了行"才生效（不分模式）；文字按 TETR.IO 的 `cleartypes` 表分级：CLUTCH / DOUBLE CLUTCH / ... / DECA CLUTCH / CLUTCH X11 |
| 危险线 | **8 行**，对应 TETR.IO 的 `garbagecap` 默认值 |

单消连击的伤害就是这么来的（`ln` 曲线，数字是向下取整后的行数）：

```
combo   0  1  2  3  4  5  6  7  8  9  10 ...
伤害    0  0  1  1  1  1  2  2  2  2   2 ...
```

评价函数用的是公认比较强的一组线性特征（比"高度 + 空洞 + 凹凸"三件套干净得多）：

```
分 = -4.500 × 落点高度 + 3.418 × 消掉的自身格数
     - 3.218 × 行接缝 - 9.349 × 列接缝
     - 7.899 × 空洞   - 3.386 × 井深
```

**三档难度用的是同一个评价函数**，差别在**手速**和**手滑概率**（`MistakeChance`：
这一手不用最优解，随机丢一个能放下的位置）。只靠手速拉差距的话，EASY 会慢得像根木桩、
HARD 又快到人类根本打不过，所以高难度留了一点破绽：

| 难度 | 思考时长 | 按键间隔 | 手滑概率 | 3 分钟能消（实测） |
|---|---|---|---|---|
| EASY | 570 ms | 120 ms | 10% | 73 行 / 1.06 PPS |
| NORMAL | 500 ms | 70 ms | 6% | 97 行 / 1.38 PPS |
| HARD | 350 ms | 40 ms | 2% | 146 行 / 2.09 PPS |

思考与按键时间都会被**重力**压住（`think ≤ 重力×2`、`action ≤ 重力/2`）：重力调得再快，
AI 也不会因为"还没想完方块就掉下去了"把自己玩死。

表格里的数字可以用基准命令自己跑：`dotnet run --project src/Astetrisk.Tests -- botbench`。

对战固定重力 400 ms/格（约 Engaging 档），不用 Clutch（生成位被占即顶出）。

## 默认手感

| 项目 | 默认值 |
|---|---|
| DAS | 0 ms |
| ARR | 35 ms |
| 轻点保护 | 90 ms（可调，0 = 关闭）：第一次横移连发不早于按下后 90 ms |
| SDF | ∞（软降瞬间到底，每格 1 分） |
| 锁定延迟 | 500 ms，最多 15 次移动重置（仅在触底时计数）——**固定值，设置里不给改** |
| 垃圾延迟 | **2000 ms 且 至少再放 2 块**（两个门槛都满足才落；时间是 TETR.IO 的 windup 120 帧） |
| 垃圾滚入 | 每行 83 ms（`garbageare` 5 帧），Windup 拆段后每段再多等 1000 ms |
| 40L 重力 | 950 ms/格（约 0.06 G） |
| Zen 重力 | Relaxed 950 / Engaging 400 / Spicy 60 / **OFF**（默认 OFF，不自动下落） |
| Zen 自动固定 | 默认 **关**：贴地/软降都不锁，只有硬降才固定 |
| 预览 | 5 个（固定），Hold 开启，幽灵块开启 |
| 开局 | 3 / 2 / 1 各 700 ms，显示 GO 的同一帧正式开始 |
| 生成位 | 方块从**可见区上方三格**开始落（第 17/18 行，`Pieces.SpawnRow*`），先在场地上方露出来再落进去 |
| 外观 | 网格开、幻影块只描边、`CELL LINES` 默认关（只画整块外轮廓） |

数值语义与 TETR.IO 一致：重力的 0 表示 sonic，> 1000 表示无自动下落。

横移的**首次连发时间 = max(DAS + ARR, 轻点保护)**。新默认是 DAS 0 + ARR 35 + 轻点保护 90 ms：
轻点（按住不到 90 ms）只走一格，按住超过 90 ms 后每 35 ms 连发一格。以前低 DAS
会在松手前就滑出去三四格，看起来像"松手了还有惯性"；设置和 Zen 抽屉里的
`TAP GUARD / 轻点保护` 可以调这个下限，调到 0 就完全交给 DAS + ARR。

按键输入会按**事件发生的真实时刻**结算（`AdvanceEngine`）：按下/松开前先把之前的时间跑完，
不会把按键前的那一帧也算进 DAS，也不会出现"松手后引擎还欠着几毫秒"的多走一格。
另外游戏窗口会**禁用输入法**（`ImeGuard`），避免中文输入法把 A/D/W/S 的 KeyUp 吞掉。

## 目录

```
src/Astetrisk.Core       纯逻辑：场地、形状、7-Bag、踢墙表、引擎、计分
  GarbageQueue.cs     垃圾队列（延迟 / 抵消 / Windup 拆段）
  Attack.cs           对战攻击表（基础值 / Combo 乘法 / B2B / All Clear）
  VersusMatch.cs      一场 1v1：双引擎 + 局分 + 回升
  Ai/VersusBot.cs     对战 AI（枚举落点 + 启发式打分 + 按键节奏）
src/Astetrisk.App        WPF 表现层：自绘场地、HUD、设置、音效池、存档
src/Astetrisk.Tests      控制台断言 + 演示局 AI
_tools/gen_kicks.js   由 teti 的 kicks.js 生成 KickTables.g.cs
_tools/convert_audio.ps1  把 assets/sound 里的 ogg/mp3 转成游戏用的 PCM wav
_reference/teti/      取数用的 teti 原始文件（不参与构建）
installer/            Inno Setup 脚本与打包脚本
assets/               字体与音效（构建时链接到输出目录）
  sound/*.ogg         音效源文件（OGG）
  sound/wav/se_*.wav  转换后的播放文件（游戏实际使用这一份）
```

## 实现要点

- **确定性**：引擎以 1 ms 定步长推进（`GameEngine.Update`），输入立即生效，因此同一组
  (种子, 输入序列, dt 序列) 必然得到同一结果，方便测试与以后加回放。
- **踢墙表**：SRS / SRS+ / SRS-X 三套全部由 teti 的 `kicks.js` 生成，坐标约定 y 向下为正，
  与内部行号一致，无需翻符号。生成脚本可重跑，以后加 NRS/ARS/Tetra-X 只改一行。
- **Spin**：T 块按三角落规则判 Full/Mini，其余方块走不可移动检测（All-Spin / All-Mini+），
  所以 L / J / S / Z / I / O 的旋也计入特殊消行，文字显示为 `L-SPIN DOUBLE` 之类。
  重力、软降、以及"一格都没下的硬降"都**不会**清掉旋转标记——最后这条很关键，
  否则「转进槽里再按硬降」这种最常见的打法永远判不出 Spin；只有真正移动过的横向位移会清掉。
- **消行**：`Board.ClearRows` 采用自底向上的紧凑化，连续多行同时消不会串行搬错（有回归测试）。
- **渲染**：`BoardView` 自绘，方块外观预生成冻结的 `DrawingGroup` 缓存，每帧只做平移复用。
  棋盘固定最大 32 DIP/格，窗口放大后保持原尺寸、四周留白。
- **像素对齐**：格子尺寸按物理像素取整，描边与网格线都是 1 物理像素宽、画在"从边界开始的那一列
  像素"上，所以相邻两块的边线完全重叠、也不会错开半像素。
- **描边**：默认只画整块外轮廓——每格只画"邻居不是同一块"的那几条边，公共边不画，
  所以接缝处不会出现两次描边叠加导致的深色线；渲染分两遍（先铺全部填充、再统一描边），
  相邻格的填充向外多铺半像素以消掉抗锯齿接缝。设置里的 `CELL LINES` 可以切回
  "每格都画线"（公共边仍由左/上那一格画一次，不会变深）。
- **Zen 撤销**：落块前保存整份状态（场地 400 字节 + 7-Bag 计数 + 队列 + 计分计时），
  撤销时连 7-Bag 一起倒回，避免队列错位；下落得分不计入快照，防止反复撤销刷分；
  撤销时方块回到生成位重新开始，不会停在刚才锁定的位置；
  **重做则逐字节还原**（包括方块当时的坐标与旋转）。两者严格互逆——之前重做也会把方块
  拽回生成位，导致"撤销 → 移动 → 再撤销/重做"之后状态错乱，现在由 `Apply(snapshot, respawnPiece)`
  的参数区分：撤销 respawn、重做不 respawn。
- **Zen 顶出**：不做 Clutch，生成位被占或整块锁在可见区之上时立刻清场（显示 RESET）并继续。
- **倒计时输入**：Ready 阶段按住的左右/软降会先记下来，进入 Playing 的那一帧再真正生效，
  所以看到 GO 之前按住方向键不会白按。
- **音效**：共 16 个（13 个原版素材 `move / rotate / spin / soft / hdrop / hold / lose /
  clear_line / clear_tetris / clear_btb / win / countdown / go`，加上界面用的
  `button-hover` / `button`，以及垃圾上升的 `garbage_lines`），全部来自原始素材，
  没有自己合成的东西。
  播放支持独立音量：对战里对手那边的声音固定 50%，垃圾压下来复用 `hdrop`。
- **Spin 音效**：Spin 判定在**旋转那一刻**就做（对齐 TETR.IO 的 `IsTSpin`：先看还能不能往下掉，
  再数 4 个角，再判特殊踢墙），转出来是 Spin 就播 `spin`、普通旋转播 `rotate`，
  转不动则不出声。半空中转进槽里、之后才落下去的，旋转时还不算 Spin，会在固定时补一声
  （`_spinSoundPlayed` 保证一次 Spin 只响一次）。
- **垃圾上升音效**：`garbage_lines.wav` **一行响一下**（滚入间隔 83ms，声音本体约 0.2 秒、
  后面是静音尾巴，所以叠起来是"一行一行往上顶"的质感，不会糊）。引擎每压一行就报一次
  `GameEventKind.GarbageLine`，整批开头另有一次 `Garbage`（亮红框 / 重画警告条）。
- **音效细节**：`clear_tetris` 同时用于四消和特殊消行（Spin），普通消行用 `clear_line`，
  40L 通关用 `win`；开局倒数每个数字响一次 `countdown`，显示 GO 的瞬间响 `go`。
  源文件是 OGG（倒计时两个是浮点 wav），用 `_tools/convert_audio.ps1` 统一转成 PCM wav。
- **播放器**：用 NAudio 自己混音，不用 `System.Media.SoundPlayer`——它底层是 winmm 的
  `PlaySound`，整个进程同时只能响一个声音，新音效会把上一个掐断（长音像被截断、多键同按丢音）；
  也不用 WPF 的 `MediaPlayer`——它的 `Open` 是异步的，启动后一两秒才就绪，开局倒计时会直接没声。
  现在所有音效在启动时预解码成 44.1kHz 立体声 float 缓冲，一个 `WaveOutEvent` 持续输出
  （显式转 16bit PCM，部分声卡对 float 支持不好），`Play` 只是把一段缓冲挂进混音器，延迟约 100ms 内。

## 视觉与动效

- **配色**取自 [Catppuccin Mocha](https://catppuccin.com/palette)：七种方块用同一套强调色
  （teal / yellow / mauve / green / red / blue / peach），描边是同色相压暗的版本，
  不用灰色边框；背景分 crust / mantle / base 三层。纯平面、直角、无渐变。
- **方块本身没有任何动画**（无下落缓动、无落地弹跳、无生成缩放），只有 UI 层动效。
- **横移按真实时刻结算**（`AdvanceEngine`）：按键事件发生时先把引擎推进到事件时刻，再改输入的
  "按住"状态。DAS/ARR 不会把按键前的那一帧也算进去，松手时也不会因为帧内积压多走一格。
- **轻点保护**（`TAP GUARD`）：首次横移连发不早于 `max(DAS + ARR, 保护值)`，默认 130 ms。
  低 DAS（比如 45 ms）轻点也只走一格；长按仍然按 ARR 连发；调到 0 完全交回 DAS/ARR。
- **游戏窗口禁用输入法**（`Interop/ImeGuard.cs` + `InputMethod.SetIsInputMethodEnabled`）：
  中文输入法不会再吞掉 A/D/W/S 的 KeyDown/KeyUp，避免"第一下没反应"和"松手后还往墙里滑"。
- **背景流星雨**（`Views/MeteorLayer.cs`）：所有流星统一朝左上 → 右下划落（倾角固定 0.34），
  统一的淡紫蓝色 `#BDC6E2`，不做随机角度也不做横向漂移；靠**远 / 中 / 近三层的视差**出层次
  （速度 95 / 175 / 300 px/s，长度、粗细、亮度依次递增，头部 alpha 152 / 208 / 255）。每条拆成
  "头 / 中段 / 尾巴"三段亮度递减（100% / 55% / 22%），没有渐变。
  菜单透明度 0.7、局内 0.17（场地本身不透明，流星不会跑到方块后面干扰读盘），
  消行时提亮再回落：普通消行到 0.42，四消和特殊消行（Spin）直接顶到 1.0，
  用 `DiscreteDoubleKeyFrame` 在 0ms 瞬间冲上去，再用 760ms 缓出落回。位置按真实毫秒推进、绘制节流 30fps，掉帧也不变速。
- **幻影块**只画描边（同色 2px，alpha 150），不填充，避免和真实方块混淆。
- **超出顶部的部分也会画出来**（全模式）：格子大小按「20 行 + 上下各 4 行」预留
  （上面 4 行放溢出的方块，下面 4 行只是让场地保持垂直居中），溢出的行画在场地矩形
  上方。单人模式控件只占场地 20 行（溢出区画到控件外，场地在窗口里居中）；
  对战外头套了 Viewbox，控件高度改成含溢出区的 23 行，这样等比缩放时会给它留地方，
  不会被窗口顶边切掉。以前 `screenRow < 0` 直接跳过，看起来就像方块凭空消失了。
- **对战的场地尺寸和单人对齐**：对战整块内容套着 Viewbox（只缩不放），它按"无限大"量尺，
  BoardView 会一路顶到 `MaxCellSize`，比受窗口高度限制的单人胖一圈。
  现在 `SyncVersusGeometry()` 按单人同一套规则（`(客户区高 - 40) / 28`，按物理像素取整）
  直接给两块场地设死 Width/Height，并给内层 Grid 加上下边距留出溢出区，
  于是两边场地一样大（实测都是 248x496）、都在窗口里垂直居中、ESC/NEXT/INCOMING 也和网格顶部对齐。
- **进入对战时自动加宽窗口**（`EnsureVersusWidth()`）：内容装不下 Viewbox 就会等比缩小、
  场地跟着变小，所以按内容的自然宽度把窗口补够（上限是工作区 98%，量的是真实的
  "窗口宽 - Viewbox 宽"差值，不是写死 28），加宽不动高度 —— 格子大小按高度算，不受影响。
- **对战里的垃圾槽跟着场地缩放**：高度直接绑场地高度、贴底对齐 ——
  以前它是 `Stretch` 跟整行，比网格高一截。
- **场地边框画在方块之前**：边框（`BorderColor` 那条）以前是最后一个画的，
  方块露在场地上方时会被顶边那条线切成两半；现在它紧跟背景/网格，方块永远压在它上面。
- **落地锁定提示**：方块贴地后按剩余锁定时间**逐渐压暗**当前方块（最多压到 38%，
  往黑色混合、保持色相，不至于认不出是什么块）。移动/旋转刷新锁定时间时进度归零，
  暗色自动退回去（`GameEngine.LockProgress` → `BoardView` 每帧取值，不需要状态机）。
- **落地曝光**：每次固定，刚放下的那一块整块高亮闪一下（150ms，前 25% 最亮、峰值 alpha 226，
  然后三次方急收）。同一次落下的所有格子合并成一个 `GeometryGroup` 一次性填色，
  并且往外多铺 1px —— 描边是跨格子边界画的，这样连描边一起被吃掉，格缝里不会留一圈原色，
  内部也不会因为重叠叠出更亮的细线。
- **滑条**：看得见的还是 3px 细竖条，但热区是 18x26（以前 Thumb 只有 3px 宽，
  根本抓不住）；并且 `IsMoveToPointEnabled=True` —— 点轨道上任意一点会直接跳过去、
  接着就能拖，不会再"点一下跳一大截"。
- **设置界面**：分组（HANDLING 手感 / DISPLAY 显示 / ZEN 禅模式 / CONTROLS 按键），
  **默认全部收起**，点分组标题才展开（标题左侧的方块 `+` / `−` 指示当前状态，右侧有中文摘要）；
  数值项用滑条
  （拖动即吸附到步进值，右侧显示当前值），开关项用方形滑动开关，禅模式重力用分段选择器
  （RELAXED / ENGAGING / SPICY / **OFF**，OFF 就是不自动下落、软降照常）；
  每条都有英文名 + 中文说明，其它界面保持英文。底部 `RESET` 一键恢复默认。
- **Zen 右侧设置抽屉**：对局中点右上角的图标展开 270px 抽屉，重力档位 / DAS / ARR /
  轻点保护 / 软降 / 自动固定 / 幻影 / 网格 / 格子描边都能边玩边调，走 `GameEngine.ApplyLiveTuning`
  **立刻生效**；拖动过程不落盘，收起抽屉时才存一次。
- **Zen 手绘**：鼠标左键拖动画**单格垃圾**（灰块）、右键拖动擦方块
  （擦除会连"这格是垃圾"的标记一起清掉，否则空行上会残留垃圾高光线）；
  一笔只记一个撤销点（Ctrl+Z 一次撤掉一笔），**收笔时把画满的行整行消掉**
  （`GameEngine.ZenBeginEdit / ZenPaint / ZenErase / ZenFinishEdit`）。
  落笔会跳过当前活动方块占着的格子，也不会画到可见区之上。
- **Zen 自动固定开关**（`AUTO LOCK`）：关掉之后贴地、软降都不锁定，可以一直挪/转，
  **只有硬降才固定**；「锁定重置次数用完就锁」这条也一并停用
  （`GameConfig.AutoLock` → `GameEngine.UpdateLock`）。40L 与对战永远是标准规则。
- **图标**：关闭 / 返回 / 设置把手这类按钮用 Material Symbols Sharp 的字形，**不带边框也不带底色**
  （`IconButton` 样式：悬停变亮、按下缩到 0.86）；关于页两个外链带 `open_in_new` 图标。
- **界面音效**：所有按钮统一挂 `button-hover`（掠过一个轻响）和 `button`（真的按下），
  通过 `EventManager.RegisterClassHandler` 按类型挂，新增按钮自动有声音。
- **主菜单按钮**：竖排等宽，依次上浮入场。底部一行中文提示
  「WASD移动，↑↓←→旋转，shift更换并储存方块，Esc退出」，自定义过键位后自动隐藏。
- **关于面板**：点主菜单的 `Astetrisk` 标题打开。标题悬停时明确告诉玩家可点——文字从常规色
  渐变到青色强调色（160ms 缓出）、下方淡入一条 2px 强调色下划线（那条线常驻占位、透明度
  0↔1，所以不会顶动下面的按钮）、副标题 `OFFLINE TETRIS` 换成 `点击查看关于 / ABOUT`。
  面板里显示作者 `Anming_cat`、作者主页 `anming.parallaxis.cn`、
  GitHub 地址（都点击用默认浏览器打开，带外链图标）、版本号、`.NET 10 / WPF`，以及一句
  「本项目由 AI 协助开发，如有 bug 请及时向我们反馈 OvO！！」。
  按 Esc 或点右上角的图标关闭。
- **中间列尺寸锁死**：`BigHint`（HOLD ESC / GO 这类大提示）包了一层 `Viewbox`
  （`StretchDirection=DownOnly`，`MaxWidth` 绑定场地宽度），结算面板也限制了 `MaxWidth`，
  这样长文案只会在场地宽度内缩放/换行，不会把中间这个 Auto 列撑宽、顶得左右侧栏左右乱跳。
- **输入法处理**：游戏窗口在 `SourceInitialized` / 重新激活时禁用 IME，A/D/W/S 不会被中文输入法
  吞掉；因此不再需要 Caps Lock 提醒。窗口失去焦点时场地上盖一层半透明暗色遮罩
  `OUT OF FOCUS / 点击窗口回到游戏`，同时松开所有持续按键，避免回来时方块自己往墙上跑。
- **结算面板**：除了 `R` 重试、`Esc` 回菜单，也提供 `RETRY` / `MENU` 两个按钮可以直接点。
- **UI 动效**：菜单标题极慢呼吸（4.2s 一次，0.9 ↔ 1.0）、按钮按下缩小 0.975 后带回弹、
  菜单按钮依次上浮入场、场景缩放交叉切换、开局侧栏错峰入场（HOLD 先、NEXT 逐条）、
  HUD 分数与行数变化弹跳、动作文字超调缩放 + 下划线扫出 + 辉光衰减。
- **结算文字**：标题拆成单字，每个字母套一个 `ClipToBounds` 的裁切框，字母自己用
  `QuinticEase` 从框底下滑上来（280ms，逐字错开 24ms）——只挪位置，不缩放、不改透明度、
  不回弹，所以露出来的永远是硬边笔画；标题下面是 2px 分隔线从中间瞬间拉开，明细和按钮随后上浮。
  动作文字（TETRIS / T-SPIN / B2B / UNDO）放在**左侧栏中部**，不压在场地中央挡视线。
- **缓出曲线**（都是"一开始最猛、尾巴慢慢收"）：
  - 普通消行闪白：`alpha = 238 × (1-p)³`，前 40% 就掉掉七成亮度
  - 锁定单格闪光：`alpha = 210 × (1-p)³`
  - 特殊消行粒子：光束 `life^1.9`、火花/环 `life^2.8` 衰减；光带张开与扩散环半径用四次缓出
- **特殊消行动效**（`Views/FxLayer.cs`，时间驱动、与帧率无关）：
  - 四消：被消区域作为**一整块**爆发（贯穿场地的光带 + 白色核心 + 扩散环 + 上升光条），
    场地也是整块闪白，不做逐行的横线；另有场地边框脉冲
  - T-Spin：扩散光环 + 径向火花
  - All Clear：金色粒子雨 + 大半径扩散环
  - B2B：额外光条；Combo 5+：中心光环

## 已知未实现

Finesse 统计、Stride Mode、回放、Cheese/Backfire、DCD 与 IRS/IHS 缓冲、
对战的地力等级（TETRA LEAGUE 的 TR 系统）与观战/多目标混战。

## 许可

[MIT](LICENSE) © 2026 Anming_cat

代码由 AI 协助开发；游戏机制参考 TETR.IO 的公开行为，**不含任何官方素材**——
字体用的是 Archivo 与 Material Symbols（各自遵循 OFL / Apache-2.0），音效为自制/免费素材转换而来。

如有 bug 请到 [Issues](https://github.com/Anming1379/Astetrisk/issues) 反馈。
