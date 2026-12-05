# 拆屋见雪

在门口看两场雪。第一场给完整屋板积雪。停雪后，同一串定点冲击敲开右侧屋板，洞下地面暂时仍是干的。第二场雪从实际开口落进屋里。前墙的窗洞可以在 CAD 配方里移动。

## 本机运行

使用 Windows x64、Python 3.11 或更新版本、Unity 编辑器 7000.0.0a20。仓库根目录执行：

```powershell
python SnowHouse/build.py "$env:TEMP/MaterialLab-Snow"
./SnowHouse/Run.ps1 -Build "$env:TEMP/MaterialLab-Snow"
```

构建脚本下载并校验 [Testground 1 的 Windows 包](https://github.com/li1fang/material-lab/releases/tag/testground-1-v1.0.0)，从本仓库的 Testground 1 源码重编材料，并装入雪层和门口机位。首次构建需要网络。已有原始 ZIP 可传 `--archive`；非默认 Unity 路径可传 `--editor`。构建输出需使用新的目录。地表贴图来自 Poly Haven，天气资源、着色器和许可在 [Weather](Weather)。

## 一处 CAD 改动

[原墙](CAD/facade.json)与[改墙](CAD/shifted.json)仅有一个数值不同。前墙窗洞中心向右移 0.44 米，洞宽均为 1.20 米。两份使用相同的厂版 S 砖、灰缝、碰撞几何和受击代码。更换配方无需重新编译播放器。

```powershell
$build = "$env:TEMP/MaterialLab-Snow"
./SnowHouse/Run.ps1 -Build $build -Case original -Evidence .\original
./SnowHouse/Run.ps1 -Build $build -Case shifted -Evidence .\shifted
python SnowHouse/compare.py original shifted
```

每条命令从同一个构建启动干净进程。原材料先走工厂自己的几何与规则校验，开窗后在窗的四个边内外量砖面。雪试验完成后，向实物窗台施加同一击并检查灰缝断开。屋板回放沿用原材料的球命中接口，三组固定落点依次输入，已打空的位置保留为空击。

每份 `house-snow.json` 保存命中次序、露天测点的积雪深度、邻屋下雪深，以及每阶段 96 帧的整帧 P95 和最慢帧。四阶段依次是干地、完整屋板降雪、开洞后停雪、开洞后再下雪。计时窗口不含启动、截图或积雪快进。加 `-Film` 单独输出同机位连续画面；加 `-CheckSky` 可单独逐步用实际碰撞复查雪深。录像或逐点复查应与计时分别运行。
