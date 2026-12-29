# 写实海洋地图与海浪物理系统设计文档

本文档记录新增海洋测试场景（`ocean_map.tscn`）的整体架构与实现方案，涵盖 CPU/GPU 同步 Gerstner 海浪、同心环 Clipmap LOD 网格、海水光学着色、多探针阿基米德浮力、程序化弯月形海湾地形、无缝立体声海浪环境音以及海况/时段交互控制。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 / 公开样例 | 用途与说明 |
| :--- | :--- | :--- |
| **海水着色器（公开样例）** | [`samples/shaders/ocean_water.gdshader`](../samples/shaders/ocean_water.gdshader) | 8 波 Gerstner 顶点位移与光学片元着色（微涟漪法线、折射、焦散、吸收、Fresnel、SSS、泡沫与高光） |
| **海岸着色器（公开样例）** | [`samples/shaders/coastal_seabed.gdshader`](../samples/shaders/coastal_seabed.gdshader) | 干沙、海底沙、动态潮湿冲刷带与岬角岩坡材质混合 |
| **海浪参数与 CPU 采样（公开样例）** | [`samples/ocean_system/OceanWaveParams.cs`](../samples/ocean_system/OceanWaveParams.cs) | 定义 `OceanSeaState`、4 档海况预设与 8 组 `GerstnerWave`，提供与 GPU 一致的高度/法线/Jacobian 采样 |
| **Clipmap LOD 网格构建（公开样例）** | [`samples/ocean_system/OceanClipmapMesh.cs`](../samples/ocean_system/OceanClipmapMesh.cs) | 程序化生成带 1 格无缝过渡带与四角扇形的同心环海洋网格 |
| **多探针浮力组件（公开样例）** | [`samples/ocean_system/BuoyancyBody3D.cs`](../samples/ocean_system/BuoyancyBody3D.cs) | 基于 `RigidBody3D` 的多探针阿基米德浮力、水阻尼与水平锚泊约束 |
| **海浪环境音（公开样例）** | [`samples/ocean_system/OceanAmbientAudio.cs`](../samples/ocean_system/OceanAmbientAudio.cs) | 实时合成 16 秒立体声无缝循环粉红噪声海浪音效并随海况平滑淡入淡出 |
| **海洋主场景与材质（私有仓库）** | `scene/maps/ocean/ocean_map.tscn`<br/>`scene/maps/ocean/ocean_environment.tres`<br/>`scene/maps/ocean/shaders/ocean_material.tres`<br/>`scene/maps/ocean/shaders/coastal_seabed_material.tres` | 组合 `Sky3D`、海洋网格、程序化海岸、木栈桥、浮标/木筏/浮木、礁石树木、环境音与主角 Aila |
| **海洋场景与海岸控制（私有仓库）** | `script/ocean/OceanController.cs`<br/>`script/ocean/CoastalTerrainGenerator.cs`<br/>`script/ocean/OceanMapController.cs` | 管理网格对齐跟随与光照同步、弯月形海湾地形与碰撞生成、以及海况/时段快捷键与涉水保护 |

---

## 1. 实现原理与方法

### 1.1 CPU/GPU 同步 8 波 Gerstner 海浪与海况预设

[`OceanWaveParams.cs`](../samples/ocean_system/OceanWaveParams.cs) 与 [`ocean_water.gdshader`](../samples/shaders/ocean_water.gdshader) 共享同一组 8 列 `GerstnerWave` 参数（方向主要朝向 `+Z`，使海浪由外海 `-Z` 自然推向海湾与栈桥 `+Z`）：

- 波长覆盖 `56.0m` 至 `4.3m`，对应基础振幅 `0.42m` 至 `0.044m`；
- 按深水色散关系计算角频率 $\omega = \sqrt{g k}$（$k = 2\pi / \lambda$, $g = 9.81$），并使用上限钳制 $q_a = \min(a \cdot \text{choppiness},\; 0.78 / (8k))$ 防止波峰自交；
- 提供 4 档海况预设（`OceanSeaState`）：

| 海况 | 显示名称 | `WaveScale` | `Choppiness` | `NormalStrength` | `FoamAmount` | `WindSpeed` | `AudioVolumeDb` |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :---: |
| `Calm` | 平静海面 | 0.42 | 0.55 | 0.45 | 0.25 | 2.0 | -16.0 dB |
| `Moderate` | 真实海浪 | 1.00 | 1.00 | 0.82 | 0.72 | 5.5 | -10.5 dB |
| `Rough` | 大浪涌动 | 1.55 | 1.18 | 1.05 | 1.15 | 11.0 | -6.5 dB |
| `Storm` | 狂风暴浪 | 2.10 | 1.28 | 1.25 | 1.55 | 18.0 | -3.0 dB |

切换海况时，`OceanController._Process` 以指数平滑系数 $1 - e^{-\text{StateBlendSpeed}\cdot dt}$ 插值各项波浪参数，并同步更新 `Sky3D` 的风速与海浪音量目标值。

### 1.2 同心环 Clipmap LOD 网格与相机跟随

- [`OceanClipmapMesh.BuildClipmap`](../samples/ocean_system/OceanClipmapMesh.cs) 默认以 `HalfExtentCells = 48`、`BaseCellSize = 0.35m`、`RingCount = 8` 生成由内到外逐环尺度翻倍（`1L << k`）的同心方环网格；
- 通过 `vertexMap` 按整数网格坐标去重共享顶点，并将每个顶点对应的网格单元尺寸 `cellSize` 与归一化环序号 `ringNorm` 编码进顶点色 `COLOR.r` / `COLOR.g`；
- `OceanController` 在运行时启用 `FollowActiveCamera`，按 `SnapStep = 5.6f` 对齐相机 `XZ` 位置平移海面网格，避免顶点采样滑动闪烁，同时设置 `CustomAabb`（`5000 × 30 × 5000`）防止视锥剔除。
- `SyncLightingUniforms` 自动读取 `SunLight`（若能量 `> 0.01`）或 `MoonLight` 的方向、颜色和能量并同步到着色器 Uniform。

### 1.3 海水光学着色（`ocean_water.gdshader`）

- **3 层世界空间微涟漪法线**：以两张无缝 `NoiseTexture2D` 法线图在 3 种缩放与滚动速度下叠加，并按相机距离做衰减过渡；
- **屏幕深度重建与折射**：通过 `depth_texture` 重建背景世界坐标，计算垂直水深与光学路径长度，叠加按水深与距离衰减的屏幕空间折射；
- **浅水焦散**：在垂直水深 `< 6.5m` 且光学距离 `< 35m` 的海底区域叠加两层滚动 Voronoi 细胞边焦散；
- **Beer-Lambert 吸收与水体散射**：基于 `absorption_coeff = (0.40, 0.135, 0.075)` 计算透射率，并按光学深度在浅水青绿 `shallow_color` 与深海蓝 `deep_color` 间混合；
- **Schlick Fresnel 与背光 SSS**：按海水折射率 $F_0 = 0.02$ 计算反射权重；在波峰及逆光视角叠加次表面散射（随太阳高度角衰减）；
- **双层泡沫与高光抗闪烁**：结合 Jacobian 压缩度、浪高与双层滚动噪声生成白沫浪冠（`whitecap`），并按水深和正弦推进波生成岸边碎浪（`shore_foam`）；片元端叠加日月高光及夜间冷色微光泽。

### 1.4 多探针阿基米德浮力与锚泊约束

[`BuoyancyBody3D`](../samples/ocean_system/BuoyancyBody3D.cs) 继承 `RigidBody3D`，在 `_PhysicsProcess` 中遍历导出数组 `FloatProbes`：

- 将每个局部探针转换到世界坐标后调用 `OceanController.SampleWaterHeight`，当探针低于水面时施加按浸没深度钳制（`MaxSubmersionDepth`）且均摊到探针数的向上浮力；
- 对各探针点速度（含角速度叉乘力臂）施加线性阻尼，并在存在浸没探针时施加角阻尼以抑制失控摇晃；
- 启用 `EnableMooring` 后，若水平偏离初始位置超过 `MooringMaxRadius`，施加带径向速度阻尼的弹性系泊拉力。场景中已挂载于航标 `ChannelBuoy`、木筏 `WoodenRaft` 与浮木 `Driftwood1`。

### 1.5 程序化海岸地形与木栈桥环境

- `CoastalTerrainGenerator`（`[Tool]`）通过解析高度函数 `SampleCoastHeight(x, z)` 生成 `[-130, 130] × [-100, 160]` 的弯月形海湾、两侧岩石岬角、平滑栈桥入口平台与海底缓坡，并同步生成 `ConcavePolygonShape3D` 物理碰撞与 `surface_dirt` 分组；
- [`coastal_seabed.gdshader`](../samples/shaders/coastal_seabed.gdshader) 结合多尺度值噪声、高度与法线倾角混合干沙、海底沙、随 `TIME` 波动的潮湿冲刷带以及 `Ground022` 岩石贴图，并在湿润区域降低粗糙度、提高镜面反射；
- `ocean_map.tscn` 另行布置木栈桥（`WoodenPier`，`surface_wood` 分组）、灯柱、海岸礁石（`namaqualand_boulder`）、松树与灌木。

### 1.6 程序化立体声无缝海浪环境音

[`OceanAmbientAudio`](../samples/ocean_system/OceanAmbientAudio.cs) 在 `_Ready` 中使用固定种子（`1337`）生成 44.1 kHz / 16-bit 立体声、时长 16 秒的 `AudioStreamWav` 循环：

- 基于 Paul Kellet 改进粉红噪声算法生成左右双声道独立噪声，再经浪涌低通（`lpSurfCut ≈ 0.055`）与深海低频隆隆声低通（`lpRumbleCut = 0.0085`）混合；
- 路由至 `SFX` 总线（若不存在则回退 `Master`），并在运行时随海况平滑插值 `VolumeDb`。

### 1.7 海洋场景交互与观测控制

`OceanMapController` 在启动时构建轻量 HUD 叠加层（`OceanHudLayer`），默认采用晴朗午后（`14.5h`）与真实海浪（`Moderate`），并支持：

- `1-4`：切换平静 / 真实海浪 / 大浪涌动 / 狂风暴浪 4 档海况；
- `5-8`：切换清晨阳光（`8.5h`）/ 晴朗午后（`14.5h`）/ 落日余晖（`18.45h`）/ 月夜海潮（`22.5h`）；
- `T`：开关 `Sky3D` 昼夜时间流逝；
- `F1`：显示或隐藏右上角提示面板；
- 航标灯 `BuoyBeaconLight` 以 `0.5 Hz` 脉冲闪烁；当相机低于实时水面高度时显示水下蓝绿滤镜 `UnderwaterTint`；
- 涉水保护：当玩家处在水深 `> 1.15m` 区域时施加温和浮力与朝岸 `+Z` 方向的回推速度，并同步写入 `DebugOverlay` 状态条目 `"Ocean"`。

---

## 2. 遇到的问题以及解决方法

1. **LOD 环接缝裂缝与三角面绕序不一致**
   - **原因**：相邻环采样步长翻倍，直接拼接会在边界产生 T-junction 裂缝；手工连接四个方向与四角扇形也易出现背面朝上的绕序错误。
   - **解决方法**：[`OceanClipmapMesh.cs`](../samples/ocean_system/OceanClipmapMesh.cs) 在每个内环边界保留 1 格无缝过渡三角带（3 个三角形对应 2 个内格与 1 个外格）及 4 组对称角扇形，并通过 `AddTriUp` 统一校验 `(vc - va).Cross(vb - va).Y` 强制修正为朝上的正面绕序。

2. **Gerstner 水平位移导致的 CPU 高度采样偏差**
   - **原因**：Gerstner 波同时包含水平 `(X, Z)` 与垂直 `Y` 位移，直接用世界坐标 `worldXZ` 代入波函数会导致浮力探针高度与 GPU 实际波面错位。
   - **解决方法**：在 [`OceanWaveParams.SampleWaterHeightAndNormal`](../samples/ocean_system/OceanWaveParams.cs) 中执行 2 步不动点迭代 `baseXZ = worldXZ - d.XZ` 反求原始基准坐标，再累加高度、切线、副法线与 Jacobian。

3. **Forward+ Reverse-Z 深度重建差异与前景物体误折射**
   - **原因**：Compatibility 渲染器深度范围为 `[0, 1]`（天空为 `1`），Forward+ 使用 Reverse-Z（天空为 `0`）；此外折射 UV 偏移可能采样到水面之前的栈桥木桩或角色像素。
   - **解决方法**：在 [`ocean_water.gdshader`](../samples/shaders/ocean_water.gdshader) 中通过 `#if CURRENT_RENDERER == RENDERER_COMPATIBILITY` 区分天空判定与 NDC 映射，并在折射采样后校验 `dot(ref_bg_world - v_world_pos, -V_world) > 0.0`，无效时回退至原始 `SCREEN_UV`。

4. **远环低密度网格波浪混叠与远距高光闪烁**
   - **原因**：高频短波在外环粗网格上会产生走样锯齿，极低粗糙度在远距离单像素内也会产生剧烈闪烁。
   - **解决方法**：在顶点阶段读取 `COLOR.r` 传入的 `cell_size`，用 Nyquist 权重 `smoothstep(cell_size * 2.2, cell_size * 5.5, wavelength)` 平滑衰减亚网格短波位移并在地平线处渐隐；在片元阶段随相机距离提升粗糙度（`dist_rough_boost`）。

5. **栈桥木桩表面泡沫竖条与折射画面二次受光**
   - **原因**：仅用直线光学距离判断岸边泡沫会在垂直木桩侧面形成粗硬条纹；若将折射颜色直接写入 `ALBEDO`，会再次被场景主光源照亮导致过曝失真。
   - **解决方法**：用 `contact_d = mix(vertical_depth, shore_depth, 0.20)` 柔化接触泡沫边缘，并将折射、焦散透射、SSS 与高光写入 `EMISSION`，实现与 `ALBEDO`（水体散射/泡沫）的物理通道分离。

6. **程序化海浪音效循环接缝爆音**
   - **原因**：随机滤波噪声首尾波形不连续，直接循环会在边界处产生咔嗒声；非整数周期的包络也会引发亮度跳变。
   - **解决方法**：[`OceanAmbientAudio.cs`](../samples/ocean_system/OceanAmbientAudio.cs) 额外生成 2 秒重叠尾部缓冲，在开头 2 秒内做正弦/余弦等功率交叉淡化，并将左右声道浪涌包络设为 16 秒内的整数周期（2 周期与 3 周期），确保零相位跳变。

---
