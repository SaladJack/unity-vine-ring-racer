# Unity 飞行棋 + 反重力大圆环树藤赛车 / Aeroplane Chess & Anti-Gravity Vine Ring Racer

一个 Unity 工程，包含两个游戏场景：

1. **2D 单机飞行棋**（最多 4 人，红方玩家 + 1~3 个 AI）
2. **3D 反重力大圆环树藤赛车**（重力始终离心向外，含过山车式大回环、分叉抄近道、跳台与 AI 自动托管）

赛道与赛车的 3D 模型全部由 **Blender 4.3.2** 制作，源文件与生成脚本位于 `BlenderAssets/`。

```
.
├── UnityProject/      # Unity 工程（Assets / Packages / ProjectSettings）
├── BlenderAssets/     # Blender 源工程与程序化建模 / PBR 贴图脚本
├── Previews/          # Unity 实机渲染预览图
├── .gitignore         # Unity + Blender 通用忽略规则
└── README.md
```

## 环境要求 / Requirements

| 项目 | 版本 |
| --- | --- |
| Unity Editor | `6000.7.1f1`（Unity 6.7） |
| 渲染管线 | Universal Render Pipeline 17.7.0（Universal 2D 模板；赛车场景使用独立的 3D URP Renderer `Assets/Settings/Renderer3D.asset`） |
| 输入系统 | Input System 6.7.0 |
| 测试框架 | Unity Test Framework 1.9.0 |
| Blender | 4.3.2（仅在需要重新生成模型 / 贴图时使用） |

中文字体：`UnityProject/Assets/Resources/Fonts/NotoSansCJKsc-*.otf`（Noto Sans CJK SC）。

## 下载 Windows 版 / Download Windows build

版本 **1.0** 的 Windows 64 位可执行包发布在 GitHub Releases：

- 发布页：https://github.com/SaladJack/unity-vine-ring-racer/releases/tag/1.0
- 文件：`VineRingRacer-1.0-Windows.zip`

解压后双击 `VineRingRacer.exe`。启动后进入反重力赛车，可用 HUD 上的 **切换飞行棋** 进入 2D 飞行棋。

## 网页版 / Web build

版本 **1.0** 的网页版放在 `docs/`，可用浏览器直接打开：

- 游玩地址：https://saladjack.github.io/unity-vine-ring-racer/

启动后进入反重力赛车。网页版需要支持 WebGL 2 的桌面浏览器。

## 打开工程 / Open

1. 在 Unity Hub 中 **Add → Add project from disk**，选择 `UnityProject/` 目录（需使用 Unity `6000.7.1f1`）。
2. 首次打开会重新生成 `Library/`，需要几分钟。

## 场景 1：2D 飞行棋 / Aeroplane Chess

- 场景：`UnityProject/Assets/Scenes/MainGame.unity`
- 2~4 人单机：红方由玩家操作，其余 1~3 方为 AI；可在右上角切换人数或重开。
- 经典规则：掷 6 起飞并奖励连掷、连续三次 6 弃权换手、同色跳跃（+4 格）、飞跃航道（+12 格）、撞机回停机坪、终点超步反弹、四机全部到达终点结算。
- 操作：按 **空格** 或点击 **掷骰子**，再点击高亮的红方飞机。
- 代码：`Assets/Scripts/Core/`（规则与 AI）、`Assets/Scripts/Unity/`（界面与表现）。

## 场景 2：反重力大圆环树藤赛车 / Anti-Gravity Giant Vine Ring Racer

- 场景：`UnityProject/Assets/Scenes/AntiGravityRingRace.unity`
- 半径 150 m 的竖直巨型圆环，重力方向始终**离心向外**，赛车沿圆环内壁 360° 行驶（顶部倒挂贴壁）；赛道沿内壁左右蜿蜒、高低起伏，呈树藤造型。
- **真实物理**：1200 kg `Rigidbody` + 四角 Raycast 弹簧阻尼悬挂，作用在 Blender 赛道 `MeshCollider` 上；接地时有自适应下压力以贴过大回环，腾空后走真实抛物线。
- **过山车式大回环**：2 座 360° 竖直大回环（主赛道 `t = 0.285` 与 `t = 0.740`）。
- **分叉抄近道**：2 处分叉（左「翡翠藤桥近道」、右「穹顶捷径桥」），玩家可自行选路，所有分叉最终汇合回唯一的起终点龙门。
- **跳台**：4 处平滑起跳台，安全落地奖励氮气。
- **AI**：3 名 AI 对手；玩家赛车默认开启 **AI 自动托管跑图**，可随时切回手动。
- 操作：
  - `WASD` / 方向键：驾驶
  - `Space` / `Shift`：氮气加速
  - `R`：复位赛道
  - `T` 或 HUD 顶部 **「AI 托管：开 / 关」** 按钮：切换 AI 托管 / 手动
- 代码：`Assets/Scripts/RingRace/Core/`（样条、赛道图、计圈、托管逻辑）、`Assets/Scripts/RingRace/Unity/`（赛车物理、AI、相机、HUD）。

## Blender 资源 / Blender Assets

| 文件 | 说明 |
| --- | --- |
| `BlenderAssets/VineRingScene.blend` | 完整赛道场景与高精度超跑的 Blender 源工程 |
| `BlenderAssets/generate_vine_ring.py` | 程序化生成大圆环树藤赛道、大回环、分叉近道、跳台、赛车并导出 FBX |
| `BlenderAssets/generate_pbr_textures.py` | 生成写实 PBR 贴图（Albedo / Normal / MetallicSmoothness / Emission） |
| `BlenderAssets/racer_blender_check.png` | Blender 中的赛车检查渲染 |

导出结果已包含在 Unity 工程中：

- `UnityProject/Assets/Models/RingRace/VineRingEnvironment.fbx`
- `UnityProject/Assets/Models/RingRace/HoverRacer.fbx`
- `UnityProject/Assets/Textures/RingRace/*.png`

重新生成（脚本内写死了输出路径，按需修改脚本顶部的 `BLEND_OUT` / `MODELS_DIR` / `TEX_DIR`）：

```bash
blender -b --python BlenderAssets/generate_pbr_textures.py
blender -b --python BlenderAssets/generate_vine_ring.py
```

## 运行测试 / Tests

- 编辑器内：**Window → General → Test Runner**，分别运行 EditMode 与 PlayMode。
- 命令行（EditMode 示例）：

```bash
unity test UnityProject --mode EditMode --output ./test-results.xml
# 或直接使用编辑器：
Unity -batchmode -projectPath UnityProject -runTests -testPlatform EditMode -testResults ./test-results.xml
```

## 预览图 / Previews

| 文件 | 内容 |
| --- | --- |
| `Previews/preview.png` | 2D 飞行棋 |
| `Previews/ring_race_preview.png` | 反重力赛车初版 |
| `Previews/ring_race_autopilot_preview.png` | AI 托管跑图 |
| `Previews/ring_race_blender_preview.png` | Blender 写实画风版 |
| `Previews/ring_race_v2_preview.png` | V2：真实物理 + 大回环 + 分叉 + 跳台 |
| `Previews/racer_closeup_preview.png` | V2 新赛车特写 |
