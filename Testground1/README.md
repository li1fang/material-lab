# Material Lab · Testground 1 首版

[下载 Windows 试玩与配套源码](https://github.com/li1fang/material-lab/releases/tag/testground-1-v1.0.0)。解压完整 Windows ZIP 后，双击 **打开材料场.cmd**。初始力度为 1，起点在两面相隔 30 厘米的墙前。WASD 移动，按住右键转向，左键敲击，滚轮调力度。

| 试玩位置 | 可以亲手观察的行为 |
| --- | --- |
| 留缝双墙、贴合双墙 | 敲掉底排，观察前墙成片倾倒时石膏怎样剥落，以及后面的素混凝土何时露出来。两组完好时可以按「重放原录制 · 103 球」。切换试件保留损伤，R 复位全场。 |
| 实心混凝土方块 | 在边长 2 米的方块正面和侧面各敲一下，观察两个独立断口。厚度方向也参与分块。 |
| S 砖、素混凝土、钢筋混凝土、裸钢筋、玻璃 | 比较轻敲、持续承压、失去支撑和车辆接触时各材料的反应。完整 T‑34 v2‑8 可以慢顶砖墙，也可以高速撞开。 |
| 石膏贴面、旋转体、实心装饰柱 | 薄层分别贴在砖和混凝土上。旋转体和柱头展示厚石膏的坑缘、断口和内部芯材。 |

**首版范围**覆盖标准单墙、这两种前后墙布置和上述试件。大型砖砌组合留到下一版。下载页同时提供人工试玩确认的构建 `build-20261202-045124-811` 和无损优化后的首版 `build-20261202-052020-914`。两份 Windows 包各带本构建的完整 `Source` 目录。

## 用源码重编材料场

此目录收录首版实际编入 `Assembly-CSharp.dll` 的 126 个 C# 文件。程序生成场内材料。Unity 原生播放器、已序列化场景和已烘焙资源来自同版 Windows 包。编译需要 Windows、Python 3.11 或更新版本，以及 Unity **7000.0.0a20** 和 Windows Build Support；使用的 .NET SDK 随该编辑器提供。路径示例中 `C:\Lab\FirstEdition` 是已解压的 Windows 包，输出目录须是新目录。

```powershell
python .\rebuild.py --kit C:\Lab\FirstEdition --output C:\Lab\MyTestground
& "C:\Lab\MyTestground\打开材料场.cmd"
```

编辑器安装在其他位置时，传入 `--editor "D:\Unity\7000.0.0a20\Editor"`。重编器保留输入包，为自己的构建记录源码摘要和新的程序集摘要。可以先原样重编，再修改 `Source` 中的代码实验。要复现人工试玩版本，用该版本的源码 ZIP 配合对应的 Windows 包。

双墙配方使用米制尺寸。复制 `wall-pair.json` 后，可以指定新的留缝和贴面厚度。在解压的 Windows 包目录中运行下面的命令。独立双墙场还可保存自己的出手记录。

```powershell
.\Run.ps1 -Scene pair -Recipe .\wall-pair.json
```

## 性能与验收

优化只改变几何计算中查重顶点和判断点是否位于凸体内的代码。相同输入按原顺序累加，保持原容差。实际材料场回放同时记录断口几何摘要、每次剥落的体积、单步模拟和几何处理的耗时。重算切割批次另记录托管内存分配。批次的总耗时与整帧耗时各自报告。[同机性能对照](performance.json)

在同一台 Windows 电脑上，两个版本各启动两次独立播放器。每批重算 545 次实测切割，每次启动测 12 批。原版每批中位耗时为 29.20–29.48 毫秒，首版为 15.77–16.08 毫秒。批次托管分配从 12.34 MB 降至 5.16 MB。切割连同网格更新的 P95 在两次首版测量中分别为 20.63 和 17.33 毫秒，最重几帧的开销仍值得单独看。四个断口几何摘要和 31 条切割事件均与原版吻合。

要在自己的电脑上复测，把两个 Windows 包分别解压到下列两个目录，在源码目录里运行。每个采样目录用一次。

```powershell
$baseline = 'C:\Lab\Reviewed'
$release = 'C:\Lab\FirstEdition'
foreach ($n in 1,2) {
    & "$baseline\Run.ps1" -Scene factory -ProofOutput "C:\Lab\base-$n"
    & "$release\Run.ps1" -Scene factory -ProofOutput "C:\Lab\release-$n"
}
python .\compare_geometry.py --baseline-kit $baseline --release-kit $release --baseline C:\Lab\base-1 C:\Lab\base-2 --release C:\Lab\release-1 C:\Lab\release-2 --output C:\Lab\result.json
```

双墙 103 球测试中，即使用同一份程序、同一串输入，末帧可见的后墙面积也有波动。保留了贴合组末帧 120 条射线均未看见后墙的一次失败。表面形状用几何摘要逐项核对，墙体倾倒用接触、位移和后墙命中记录核对。[双墙重复试验](wall-replay.json)

后续可以分别测量远处飞屑的显示数量和石膏碎屑的显示时长。这两项会改动画面，宜用同机位回放衡量收益。首版沿用原设置。

试玩包的 `verification.json` 保存双墙、方块、S 墙慢推与高速通行、钢筋受压、石膏等验收依据。项目原创代码沿用 MIT 许可。Unity 运行库和随播放器分发的资源适用各自条款。[第三方说明](NOTICES.md)
