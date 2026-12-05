# 拆屋见雪

在门口看两场雪。第一场给完整屋板积雪。停雪后，同一串定点冲击敲开右侧屋板，洞下地面暂时仍是干的。第二场雪从实际开口落进屋里。前墙的窗洞可以在 CAD 配方里移动。

[看 19 秒同机位短片](https://raw.githubusercontent.com/li1fang/material-lab/main/SnowHouse/media/snow-house.mp4) · [查看本次验收原始数据](evidence)

## 开洞后再降雪的性能候选

[看优化前后同机位短片](https://raw.githubusercontent.com/li1fang/material-lab/snow-house-refill-perf/SnowHouse/media/refill-comparison.mp4) · [逐帧计时与独立核对](evidence/refill/summary.json) · [同场雪面核对方法](diagnostics/README.md)

录像从第一场雪末尾开始。上排是原窗位，下排是窗洞右移 44 厘米。两排均为左旧右新，停雪后发出同样的 87 个固定输入，第二场雪时放大相同的门口画面。掉块随物理进程运动。观感请看短片，性能取自另外的计时进程。

在 RTX 3070 Ti Laptop、Windows D3D11、1280 × 800 上，每一格取三次干净启动，合并该阶段的 288 个整帧间隔计算 P95，最慢帧包含全部三次。

| 配方 | 整帧 P95，旧 → 新 | 最慢帧，旧 → 新 |
|---|---:|---:|
| 原窗位 | 31.0 → 30.3 ms | 93.2 → 101.6 ms |
| 窗洞右移 | 36.1 → 30.5 ms | 118.2 → 102.2 ms |

上一版两次历史尖峰对应的遮雪扫描各花了 121.4 和 108.0 ms，扫描帧约有 19 万条建筑曝光射线。分段重跑显示，扫描时间同时花在整理待查表面、准备查询、射线执行和读回上。候选复用姿态完全相同的采样坐标，将地面射线合批，并让两个固定大小的缓冲区交替准备和执行屋板查询。射线位置、雪层更新频率及材质参数沿用原值。逐帧记录里的 job 是主线程等待，工作线程的实际执行可以与准备下一批查询重叠。

独立验证时，在同一物理世界同时运行旧算法与候选。再次降雪结束，两个配方分别有 185,843 和 193,278 个雪面三角形的曝光标志和雪深逐一相等。地面每个配方又独立累计核了 70,760 个读数，误差为零。旁边屋顶下的雪深都是 0 mm。[中间候选与失败记录](evidence/refill/experiments.json)

此候选保留独立入口。原 CAD 最慢帧在这批复测中仍比旧版长 8.4 ms，因此日常 Windows 入口继续采用原版。要试本候选，请在此分支按下文的 Windows 安装步骤选择新目录。浏览器试玩尚未发布。

## Windows 直接试玩

下载或克隆整个仓库，在仓库根目录用 Python 3.11 或更新版本安装。此路径直接使用实测的 Windows x64 程序集，首次联网下载 Testground 1 的公开播放器。安装后打开原墙或改墙均可离线进行。

```powershell
python SnowHouse/get_player.py "$env:TEMP/MaterialLab-Snow-Player"
./SnowHouse/Run.ps1 -Build "$env:TEMP/MaterialLab-Snow-Player"
```

要玩改墙版，在第二条命令末尾加 `-Case shifted`。手动模式开启降雪，WASD 移动，按住右键转向，左键发球，滚轮调力度。下面的取证命令会固定相机、暂停第一场雪再打屋板。

## 从公开源码重建

使用 Windows x64、Python 3.11 或更新版本、Unity 编辑器 7000.0.0a20。仓库根目录执行：

```powershell
python SnowHouse/build.py "$env:TEMP/MaterialLab-Snow"
./SnowHouse/Run.ps1 -Build "$env:TEMP/MaterialLab-Snow"
```

构建脚本下载并校验 [Testground 1 的 Windows 包](https://github.com/li1fang/material-lab/releases/tag/testground-1-v1.0.0)，从本仓库的 Testground 1 源码重编材料，并装入雪层和门口机位。首次构建需要网络。已有原始 ZIP 可传 `--archive`，非默认 Unity 路径可传 `--editor`。构建输出需使用新的目录。地表贴图来自 Poly Haven，天气资源、着色器和许可在 [Weather](Weather)。

## 一处 CAD 改动

[原墙](CAD/facade.json)与[改墙](CAD/shifted.json)仅有一个数值不同。前墙窗洞中心向右移 0.44 米，洞宽均为 1.20 米。两份使用相同的厂版 S 砖、灰缝、碰撞几何和受击代码。更换配方无需重新编译播放器。

```powershell
$build = "$env:TEMP/MaterialLab-Snow"
./SnowHouse/Run.ps1 -Build $build -Case original -Evidence .\original
./SnowHouse/Run.ps1 -Build $build -Case shifted -Evidence .\shifted
python SnowHouse/compare.py original shifted
```

每条命令从同一个构建启动干净进程。原材料先走工厂自己的几何与规则校验，开窗后在窗洞左右边缘内外各量一次实际砖面。雪试验完成后，向实物窗台施加同一击并检查灰缝断开。屋板回放沿用原材料的球命中接口，三组固定落点依次输入，已打空的位置保留为空击。

相同发球序列的实际命中数可以不同，碎块可能挡住后续落点。雪量测在实际地面格中心对照，留在屋板洞口下的残块也能遮雪。

每份 `house-snow.json` 保存命中次序、露天测点的积雪深度、邻屋下雪深，以及每阶段 96 帧的整帧 P95 和最慢帧。四阶段依次是干地、完整屋板降雪、开洞后停雪、开洞后再下雪。计时窗口不含启动、截图或积雪快进。加 `-Film` 单独输出同机位连续画面，加 `-CheckSky` 可单独逐步用实际碰撞复查雪深。录像或逐点复查应与计时分别运行。

## 本次 Windows 实测

在空目录从 GitHub 取源码、公开的 Testground 1 包和本样例配方，重编后分别开新进程计时、录像和复查天光。播放器为 Unity 7000.0.0a20，Direct3D 11，RTX 3070 Ti Laptop GPU，1280 × 800。免编辑器安装路径的 Player 和 CAD 共 290 个文件与实测重编版逐字节相同。

两局都发了 87 个相同的定点输入，原墙有 84 个实际屋板命中，改墙有 85 个。第一场雪结束时，屋板下 143 个测点都是干的。计时局在第二场雪前后都保持露天的点分别为 24 和 21 个，全部积雪，最深 30.375 毫米。旁边有屋顶的测点两局均为零。独立复查局各用真实碰撞射线累计比对了 70,760 个雪深读数，两局最大差均为零。

完整 S 墙先核对几何和规则，再按配方开窗，窗台仍能受击。原墙与改墙的同一落点均断开 7 条灰缝。[重建版本与摘要](evidence/run.json) · [原墙计时](evidence/original/house-snow.json) · [改墙计时](evidence/shifted/house-snow.json)

| 同机位阶段 | 原墙整帧 P95 / 最慢（ms） | 改墙整帧 P95 / 最慢（ms） |
| --- | ---: | ---: |
| 干地 | 25.9 / 29.9 | 23.1 / 25.6 |
| 完整屋板降雪 | 21.4 / 26.5 | 20.5 / 36.5 |
| 开洞后停雪 | 55.8 / 63.9 | 44.1 / 74.6 |
| 开洞后再降雪 | 48.3 / 147.4 | 40.1 / 130.4 |

每格来自该配方一次独立计时回放的 96 个呈现帧间隔。峰值包含该窗口的真实卡顿。批量输入、加速积雪和视频读帧在计时窗口以外。这组数适合估计本机运行成本；两份配方的先后顺序和碎块终态都可能影响耗时。

早期验收把历史开口的固定测点直接当作露天。公开包重跑时，有些点上方停着落下的混凝土。现在从雪格中心量到实际地面，旧的 21 个点仍逐一列出挡住它们的构件。另有一个从冻结材料源码带出的空集合问题已在样例构建时回补：接触处没有朝向冲击的切面时跳过这次崩角。材料参数沿用原值。[早期未通过的记录](evidence/earlier-failures.json) · [独立雪深核对](evidence/sky-shifted/house-snow.json)
