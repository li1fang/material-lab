# 在同一组落块上逐面核对积雪

正常计时让两个版本各自开新进程。即使发球次序相同，碎块也可能落在不同位置。这里让旧版与新版在同一个物理场景里同时观察同一批真实构件、落块和降雪。只有新版画到屏幕上。完整屋板降雪后、停雪开洞后、再次降雪后，逐三角面检查分块数、是否暴露和累积雪深。出现差异即报错。

准备脚本从原版提交取回并校验旧算法，用独立类名装入临时目录。需要 Git、Python 3.11+ 和样例对应的 Windows Unity 编辑器。在仓库根目录运行：

```powershell
$pair = "$env:TEMP/MaterialLab-snow-pair-source"
$build = "$env:TEMP/MaterialLab-snow-pair-player"
python SnowHouse/diagnostics/prepare_oracle.py $pair
python "$pair/SnowHouse/build.py" $build
./SnowHouse/Run.ps1 -Build $build -Case original -CheckSky -Evidence ./paired-original
./SnowHouse/Run.ps1 -Build $build -Case shifted -CheckSky -Evidence ./paired-shifted
```

每次使用新目录。三个 SNOW_ORACLE 计数在 player.log，地面的独立天空射线复查次数和雪深误差在 house-snow.json。性能用普通构建另跑，两个算法同时工作会增加耗时。
