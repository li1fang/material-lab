# 墙生成器

复制一份配方，改一个尺寸，就能走到那面墙前亲手敲一下。播放器从 Testground 1 装配砖、灰缝、混凝土、钢筋和石膏，配方保存墙的设计。可以把同一份配方交给另一位作者或 AI，在更新材料后复验。

## 打开第一面墙

安装 Python 3.11 或更新版本，下载并解压 [Windows 工具包](https://github.com/li1fang/material-lab/releases/tag/wall-generator-v0.1.0)。双击 `WallGenerator/Open-Example.cmd`。首次试玩会下载并缓存官方材料场，当前正式版带配套运行程序集，无需安装 Unity 编辑器。起点在一面偏心开窗、有窗台和混凝土过梁的 S 墙前。WASD 移动，按住右键转向，滚轮调力度，左键敲击。

也可以从下面三份配方开始。运行命令前进入 `WallGenerator` 目录。

| 配方 | 可以试什么 |
| --- | --- |
| [开窗 S 墙](examples/brick-window.json) | 把洞口偏移量改为负值，观察洞口移到另一侧。把窗台层数改成 0，得到一直开到地面的门洞。 |
| [石膏砖墙与后墙](examples/plastered-pair.json) | 敲前墙底排，观察贴面和后面的混凝土。将留缝从 0.30 改成 0，可以试贴合双墙。 |
| [带石膏的钢筋混凝土墙](examples/reinforced.json) | 改墙的长、高、厚，从正面和侧面敲同一处。改用素混凝土可以比较钢筋的牵连作用。 |

## 给 AI 的入口

```sh
python wallgen.py catalog
python wallgen.py schema
python wallgen.py validate examples/brick-window.json
python wallgen.py generate examples/brick-window.json -o my-wall.json
python wallgen.py verify my-wall.json
python wallgen.py play my-wall.json
```

`catalog` 给出当前材料来源、公开选项和完整示例。`schema` 和 `validate` 可离线使用。输入文件名可以换成 `-`，从标准输入接收 JSON。工具将成功结果写入 stdout，将配方错误及字段路径写入 stderr，并以非零状态退出。各墙共用一个播放器，改配方不需要重新编译。

`generate` 输出可保存、可编辑的墙实例 JSON。`verify` 用 Windows 原生播放器装配它，实际量碰撞尺寸，再依次用 1、8、8 档小球打在同一处。回执给出材料构建、运行程序集、真实墙体尺寸、命中数，以及配方中相应的洞口净宽、过梁、背墙净距、钢筋端点或石膏切割次数。详细日志在返回的 `run` 目录。自动测量结束后播放器退出。[本版实测](verified.json)

## 配方范围

尺寸统一用米。`id` 以 ASCII 字母开头，可用字母、数字、下划线和短横线，最长 48 字符。

| 字段 | 含义 |
| --- | --- |
| `core` | `s-brick`、`concrete`、`reinforced-concrete` 三选一。 |
| `sizeM` | 混凝土墙的 [宽、高、厚]，范围分别为 1–5、1–3.2、0.15–0.60。S 砖墙使用已验收的 3.52 × 1.959 × 0.23 米标准段，保留原砖形和灰缝。 |
| `opening` | S 墙的单个开口。`widthM` 大于 0.60 且至多 1.50，`centerM` 以墙中心为零，正值向右，`sillCourses` 为底部保留的 0–5 层砖。两侧须留砌体，详见 `schema` 和 `validate`。 |
| `opening.lintelHeightM` | 可选 0.20–0.35 米原材素混凝土过梁，装在砌体上方，总高度相应增加。省略后得到上方敞开的缺口。 |
| `plasterM` | 实墙正面的粘结石膏厚度，省略或 0 为裸墙，贴面可选 0.025–0.08。洞口配方目前使用裸砖，避免连续贴面遮住开口。 |
| `backing.gapM` | S 墙后方另装完整素混凝土，按两个实际碰撞面的距离布置，范围 0–0.50。前墙开口与后墙独立。 |

当前覆盖单个标准砖段和前后双墙。配方描述墙体成品，输出可直接交回 Material Lab 播放与验收。大型砖砌组合和整栋建筑另有各自的设计与验收范围。

## 材料如何跟随 Testground 1

每次生成、验收和打开时，工具重新解析 `testground-1/current`。开源用户取 GitHub 已发布的最新稳定 Testground 1；在建筑线工作区中，工具优先读取当地已验收的材料场指针，也可以用 `--channel` 或 `MATERIAL_LAB_CHANNEL` 显式指定。生成时的 `generatedAgainst` 保存出处，打开旧配方会再取当时的当前版本。运行中的一局使用启动时查到的材料。

缓存按材料包与适配代码摘要区分。工具核对材料包和程序集；匹配的预编译适配可直接运行。材料更新而配套运行程序集尚未发布时，本机有兼容 Unity 编译环境就从新材料包的完整源码编译一次。找不到编译器、材料包校验失败或装配入口不兼容，会返回错误。可通过 `MATERIAL_LAB_UNITY_EDITOR` 指定编辑器的 `Editor` 目录。公开通道解析需要联网。

源码中，`wallgen.py` 负责配方契约和 CLI，`provider.py` 负责选版和缓存，`GeneratedWall.cs` 调用材料场原装配接口，`Play.ps1` 负责 Windows 启动。开源包保留原材料场的[授权记录](../Testground1/NOTICES.md)。
