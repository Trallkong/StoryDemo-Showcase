# Aila 写实发丝与物理系统设计文档

本文档记录 Aila 角色（`Character_A01`）头发资产从块状卡通建模升级为**分层发丝面片 + 360° 贴合头皮遮罩 + 各向异性 Kajiya-Kay 着色器 + 双层物理系统（骨骼弹簧 + 顶点微飘动）**的设计方案、关键参数、调试排坑经验及后续优化方向。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 | 用途与说明 |
| :--- | :--- | :--- |
| **纹理生成脚本** | `tools/blender/generate_hair_textures.py` | 基于 Blender 5.2.2 LTS 内置 Python + `numpy` 程序化生成 2048×2048 四列发丝图集与 1024×1024 头皮纹理 |
| **发型几何构建脚本** | `tools/blender/build_aila_hair.py` | 构建弧面三维发片（`HairMeshBuilder`）、360° `BVHTree` 贴合头皮帽、发片层级与骨骼蒙皮权重 |
| **角色管线入口脚本** | `tools/blender/fix_aila.py` | 在 `clean_upper_weights(arm)` 之后调用 `rebuild_aila_hair(arm)` 并导出最终 GLB |
| **发丝材质贴图** | `assets/models/players/aila/hair_strand_pink_albedo.png`<br>`assets/models/players/aila/hair_strand_mint_albedo.png`<br>`assets/models/players/aila/hair_strand_normal.png`<br>`assets/models/players/aila/hair_strand_data.png`<br>`assets/models/players/aila/hair_scalp_pink.png` | 2048×2048 粉色/薄荷绿反照率、切线空间圆柱法线图、数据图（高光偏移/AO/发丝ID/归一化V）及 1024×1024 头皮底色图 |
| **角色三维模型** | `assets/models/players/aila/character_A01.glb` | 含 86 根骨骼、70 个网格与 3 套头发材质（`Mat_Hair_Scalp`、`Mat_HairCard_Pink`、`Mat_HairCard_Mint`） |
| **导入后处理脚本** | `assets/models/players/aila/apply_a01_toon.gd` | Godot `EditorScenePostImport` 脚本，为头发节点绑定自定义着色器、双面阴影与物理开关并跳过反面描边壳 |
| **发丝自定义着色器** | [`assets/shaders/hair_strand.gdshader`](../samples/shaders/hair_strand.gdshader) | 双波瓣 Kajiya-Kay 各向异性高光、Mipmap 透明度补偿、背面散射以及发梢微飘动/风弯顶点着色器 |
| **运行时物理驱动脚本** | [`players/aila/spring_bone_simulator_3d.gd`](../samples/physics_and_camera/spring_bone_simulator_3d.gd) | 控制 `SpringBoneSimulator3D` 的风场、空气阻力、异步重力波动、瞬移复位与着色器风参数同步 |
| **角色皮肤与骨骼场景** | `players/aila/aila_skin.tscn` | 挂载 `SpringBoneSimulator3D`（9 条弹簧链、3 个解剖学碰撞体）与 `AnimationTree` |

---

## 1. 实现原理与方法

### 1.1 整体管线架构

```mermaid
flowchart LR
    A["generate_hair_textures.py<br/>程序化 2048px 纹理集"] --> B["build_aila_hair.py / fix_aila.py<br/>3D 发片 + 360° BVH 头皮导出 GLB"]
    B --> C["apply_a01_toon.gd<br/>EditorScenePostImport 绑定材质与物理属性"]
    C --> D["hair_strand.gdshader<br/>Kajiya-Kay 光照 + 发梢顶点微飘动"]
    E["spring_bone_simulator_3d.gd + aila_skin.tscn<br/>9 条骨骼弹簧链 + 3 个碰撞体 + 实时风阻"] --> D
```

### 1.2 程序化发丝图集设计（`generate_hair_textures.py`）

为了避免手工绘制发片贴图造成的分辨率不足、Alpha 边缘黑边及发丝分组生硬问题，脚本通过纯 `numpy` 向量化生成 **2048×2048** 发丝图集（共 **403 根**独立发丝）及 **1024×1024** 头皮贴图，并在最后执行 20 轮 RGB 向透明区域扩张（`dilate_rgb_into_transparent(..., iters=20)`）消除双线性采样与 Mipmap 黑边：

1. **四列分层布局（每列 512 px，对应 U 区间 `0.00 ~ 1.00`）**：
   - **Col 0 `[0.00, 0.25]`（实底内衬/底帘）**：`x ∈ [8, 504)` 区域在发根至中段（`V ∈ [0.0, 0.56]`）保持 `alpha = 1.0` 的连续纤维纹理底膜，经锯齿状 `v_cut`（`0.56 ~ 0.72`）与 **158 根**下垂发丝平滑过渡至 `V = 0.985`。专用于头冠遮挡、前额发际线底座、耳侧内层与后颈底帘，防止透过外层碎发看到头模内部或虚空。
   - **Col 1 `[0.25, 0.50]`（主发束）**：44 根凝聚态发根填充丝 + 96 根子发束，收敛至 `[0.16, 0.39, 0.62, 0.84]` 四个主束中心，构成主要发型轮廓与体量。
   - **Col 2 `[0.50, 0.75]`（透气碎发）**：70 根中等通透度的分离发丝，分布在 `[0.12, 0.30, 0.50, 0.70, 0.88]` 五组波纹簇上。
   - **Col 3 `[0.75, 1.00]`（精细飘丝）**：35 根极细飞散碎发，分布在 `[0.15, 0.33, 0.50, 0.68, 0.85]`，用于外轮廓透气感与逆光轮廓丝。
2. **双色调色板与数据贴图**：
   - 粉色主发：`pink_root = [0.815, 0.490, 0.580]` -> `pink_mid = [0.976, 0.686, 0.768]` -> `pink_tip = [1.000, 0.825, 0.875]`；
   - 薄荷绿挑染：`mint_root = [0.220, 0.588, 0.486]` -> `mint_mid = [0.420, 0.839, 0.706]` -> `mint_tip = [0.620, 0.945, 0.839]`；
   - 头皮纹理（`hair_scalp_pink.png`）：`root_col = [0.85, 0.54, 0.63]` -> `mid_col = [0.95, 0.66, 0.74]`；
   - 法线贴图：`nx_raw = d_clamped * 0.84`，`ny_raw = -nx_raw * clamp(dxdy_sub, -0.5, 0.5)`，透明背景设为 `(0, 0, 1)`；
   - 数据贴图（`RGBA`）：`R = spec_shift`（高光纵向错位噪声）、`G = strand_ao`（发丝间隙环境光遮蔽）、`B = fiber_id`、`A = v_norm`。

### 1.3 三维弧面发片与 360° BVH 头皮帽（`build_aila_hair.py`）

`rebuild_aila_hair(arm)` 严格保留角色原有的 **6 个头发网格名称**（`Hair_Back_Pink`、`Hair_Back_Mint`、`Hair_Front_Pink`、`Hair_Front_Mint`、`Hair_Side_Pink`、`Hair_Ahoge`）、**86 根骨骼**及 **70 个总网格**，确保既有绑定、场景引用与物理链索引零破坏：

1. **弧面三维发片（`HairMeshBuilder.add_card()`）**：
   - 沿 Catmull-Rom 样条在横截面上生成 3 顶点凸起弧面（`camber = 0.10 ~ 0.16`），使发片从侧面观察依然具备厚度体积感而非扁平纸片；
   - 严格映射 `v_uv = 1.0 - t`（即 Godot 中 `UV.y = 0` 为发根、`UV.y = 1.0` 为发梢）；
   - 自定义顶点法线在头部径向矢量与发片朝外法线之间混合，消除纸片交界处的硬折线高光；
   - 蒙皮权重取前 4 根最接近骨骼并归一化，其中发根段（`t <= 0.16`）100% 绑定 `Head`，其余按 `max_sway` 参数渐进分配给对应摆动骨链。
2. **360° 贴合不透明头皮帽（`add_scalp_cap(head_obj, mat_idx=0)`）**：
   - 围绕 `Body_Head`（头心参考点 `C_HEAD = (0, 0.012, 1.448)`）构建 `48 × 18` 环绕球冠，顶部极点位于 `Z = 1.534`；
   - 发际线高度随方位角连续变化：后枕部（`|theta| <= 68°`）下探至 `Z = 1.365`，耳廓两侧 `110°` 抬升至 `1.412`，太阳穴 `150°` 抬至 `1.438`，前额 `180°` 落在眉骨上方 `1.452`（高于眉毛区域 `Z ≈ 1.433`）；
   - 投影时采用**分区射线策略**：上半部（`z >= C_HEAD.z`）使用球心径向 `BVHTree` 射线贴合，后枕与耳后区域（`z < C_HEAD.z`）改为水平定高切片射线且限制最大外推距离 `max_push = 0.076`，避免被耳廓/颈部拓扑向外拽出穿模。
3. **发片密度分层统计**：
   - `Hair_Back_Pink`：360° 头皮帽 + 14 片后颈低垂内衬帘（`Col 0`, `max_sway = 0.35`）+ Tier 1（48 片 `Col 0` 实底内层）+ Tier 2（46 片 `Col 1` 主束）+ Tier 3（32 片 `Col 2/3` 飘丝）；
   - `Hair_Back_Mint`：22 片 `Col 1/2` 背面挑染束；
   - `Hair_Front_Pink`：18 片 `Col 0` 前额发际线底座（`max_sway = 0.35`）+ 32 片 6 簇 V 型拱起刘海（`Col 1/2/3`）+ 30 片脸颊两侧修饰束 + 10 片 `Col 3` 额前碎发；
   - `Hair_Side_Pink`：20 片 `Col 0` 耳侧内衬底帘 + 32 片 `Col 1/2` 鬓角发束 + 18 片 `Col 2/3` 外翻碎发；
   - `Hair_Front_Mint`：8 片左额偏分挑染（`X ∈ [-0.078, -0.048]`，避开左眼视线）+ 10 片耳侧挑染；
   - `Hair_Ahoge`：5 片 `Col 1/2/3` 呆毛发丝层。

### 1.4 各向异性着色与导入后处理（`hair_strand.gdshader` & `apply_a01_toon.gd`）

1. **导入后处理（`apply_a01_toon.gd`）**：
   - 通过 `load()` 动态加载着色器与贴图，规避资源首次导入时的循环依赖或空引用；
   - 对头发节点开启 `SHADOW_CASTING_SETTING_DOUBLE_SIDED`，启用 `alpha_scissor = 0.26`，跳过卡通描边反面壳（Outline）；
   - 自动区分材质属性：`Mat_Hair_Scalp` 关闭 `use_alpha_scissor` 与 `enable_strand_physics`（保持头皮稳固不透光），发片材质 `Mat_HairCard_Pink` / `Mat_HairCard_Mint` 开启 `enable_strand_physics = true`。
2. **着色模型（`hair_strand.gdshader`）**：
   - 渲染状态：`render_mode cull_disabled, depth_draw_opaque, specular_disabled;`；
   - 片段阶段执行 Mipmap 稀疏补偿：`ALPHA = clamp(tex.a * 1.15, 0.0, 1.0); ALPHA_SCISSOR_THRESHOLD = alpha_scissor;`，并叠加发丝自发光补光 `EMISSION = ALBEDO * ambient_fill;`（默认 `0.18`）；
   - 光照阶段 `light()` 采用单面/双面统一法线 `vec3 n = normalize(NORMAL);`，包裹漫反射 `(ndotl + 0.45) / 1.45` 混合阴影色调 `vec3(0.86, 0.76, 0.82)`，配合基于切线/副法线的**双波瓣 Kajiya-Kay 高光**（主高光 `primary_shift = -0.14`, `exp = 96`, `strength = 0.42`；次级彩色散射高光 `secondary_shift = 0.22`, `exp = 24`, `strength = 0.32`；通过数据图 `spec_shift` 与 `shift_noise_strength = 0.36` 打破机械条带感），并加入背面透射 `scatter_strength = 0.30` 与菲涅尔边缘光 `rim_strength = 0.20`、`rim_power = 3.5`。

### 1.5 双层物理系统（骨骼弹簧 + 顶点微飘动）

> 完整的外力合成模型、全部导出参数表、Godot 4.8 踩坑记录与实测基准详见专项文档：[`aila_hair_physics.md`](aila_hair_physics.md)。

为兼顾发束大尺度甩动与单根碎发呼吸感，系统拆分为宏观与微观两层物理：

1. **宏观发束层（`aila_skin.tscn` + `spring_bone_simulator_3d.gd`）**：
   - 将 `SpringBoneSimulator3D` 设为 `influence = 0.94`、`center_from = 1`（`CENTER_FROM_NODE`）、`center_node = NodePath("..")`（父级 `Skeleton3D` 自身），既规避 Godot Issue #125026 非骨骼中心节点在远离世界原点时的碰撞体漂移，也消除 60 Hz 物理根位移混叠抖动；`Skeleton3D.modifier_callback_mode_process` 与 `AnimationTree.callback_mode_process` 必须保持默认 `IDLE (1)`。
   - 针对 Godot 4.8 直接启动主场景时 `SpringBoneSimulator3D` 永久输出 `0.00°` 的初始化问题，脚本在 `_ready()` 中先设为 `active = false`，再通过 `call_deferred("_activate_simulator")` 于场景树就绪后重新激活并执行 `reset()`。
   - 为 9 条链分配梯度化物理参数（`extend_end_bone = true`，`end_bone_length = 0.048`，呆毛碰撞半径 `0.010`，其余发束 `0.011`）：
     - `Ahoge`（呆毛）：刚度 `1.40` / 阻尼 `0.38` / 重力 `0.04`
     - `Bangs`（刘海）：刚度 `1.20` / 阻尼 `0.48` / 重力 `0.08`
     - `Front_L` / `Front_R`：刚度 `0.80` / 阻尼 `0.42` / 重力 `0.14`
     - `Side_L` / `Side_R`：刚度 `0.60` / 阻尼 `0.38` / 重力 `0.16`
     - `Back_L` / `Back_C` / `Back_R`：刚度 `0.48` / 阻尼 `0.36` / 重力 `0.20`
   - 挂载 3 个零穿入碰撞体（`min_clearance = +0.0056 m`, `negative_count = 0`）：`HeadCollider`（Sphere，绑定 `Head` 骨 `38`，`radius = 0.076`，偏移 `(0, 0.102, 0.004)`）、`NeckCollider`（Capsule，绑定 `Neck` 骨 `37`，`radius = 0.044`，`height = 0.11`，偏移 `(0, 0.035, 0)`）、`CollarCollider`（Sphere，绑定 `UpperChest` 骨 `17`，`radius = 0.078`，偏移 `(0, 0.076, -0.014)`）；
   - `spring_bone_simulator_3d.gd` 在 60 Hz `_physics_process` 中合成低频微风/阵风、稳态空气阻力与升力（`air_drag_strength = 0.14`、`run_lift_strength = 0.045`、`fall_lift_strength = 0.16`）、双时间常数带通惯性（`vel_fast_rate = 10.0`、`vel_slow_rate = 3.0`、`inertia_strength = 0.18`、`vertical_inertia_strength = 0.14`）、转身横向甩动（`yaw_inertia_strength = 0.07`）与单调相位步态律动（`stride_sway_strength = 0.24`、`stride_bounce_strength = 0.16`），经 `max_external_force = 1.05` 限幅和 `force_smooth_rate = 14.0` 二次低通后变换至 `Skeleton3D` 局部空间；按链错峰下发 `set_gravity_direction`，并在单帧位移超过 `1.5m` 时自动重置。
2. **微观发梢层（`hair_strand.gdshader` 顶点着色器）**：
   - 在 `_cache_hair_materials()` 中锁定底帽（`Scalp` / `BaseCap`）关闭、发片开启 `enable_strand_physics` 与 `use_external_flutter_phase = true`；
   - 由 CPU 单调积分 `_flutter_phase` 同步至 `hair_flutter_phase`（`shader_flutter_base = 0.0014`、`shader_flutter_speed_base = 1.5`、`hair_wind_bend = 0.015`），彻底消除变速时 `TIME * speed` 导致的相位突变抖动；
   - 顶点阶段仅对发梢生效（`tip_mask = pow(smoothstep(0.30, 1.0, UV.y), 1.5)`），使用局部坐标 `VERTEX` 构造空间相位，沿 `TANGENT` / `NORMAL` 做柔和微颤与风弯，总偏移硬限幅 `0.026m`。

### 1.6 构建与验证命令

- 重新生成贴图、发型并导出 GLB（Blender 5.2.2 LTS）：
  - `blender --background --python tools/blender/generate_hair_textures.py`
  - `blender --background --python tools/blender/fix_aila.py`
- Godot 资源重导入与启动/渲染检查：
  - `godot --headless --path . --import`
  - `godot --path . res://players/aila/aila.tscn --quit-after 2`（Forward+ D3D12 编译与运行时零报错校验）
  - `godot --headless --path . --quit-after 5`（主场景无头冒烟测试）
- 无头 60fps 物理模拟校验结果（`verify_hair_physics.gd`）：`idle_ext=(0.2557, 0.014768, 0.265859)`、`move_ext=(0.245939, 0.014881, 1.473639)`、后发最大动态偏转 `max_back_deflect_m = 0.0092`、呆毛最大动态偏转 `max_ahoge_deflect_m = 0.0142`。

---

## 2. 遇到的问题以及解决方法

1. **问题 1：原头发呈大块实心塑料质感，且黑色卡通描边破坏发丝轻盈感**
   - **原因**：原 `character_A01.glb` 头发为整块低精度封闭几何体叠加反面扩壳描边（Inverted-Hull Outline），光照只有硬边色阶。
   - **解决方法**：重写整套程序化 2048px 透明发丝图集与分层 3D 弧面发片，并在 `apply_a01_toon.gd` 中禁止对头发节点生成描边壳，改用双波瓣 Kajiya-Kay 各向异性高光与背面透光散射。

2. **问题 2：发冠呈方盒状、太阳穴缺发露出头皮、刘海僵直且左侧薄荷挑染遮挡左眼**
   - **原因**：早期弧片宽度与采样角度分布不均，前额刘海缺乏簇状分叉和拱起弧度，挑染插片过于靠向瞳孔中心线。
   - **解决方法**：调整 `build_aila_hair.py` 顶点高度分布与 6 簇 V 型拱起刘海样条，补充耳侧/鬓角碎发层次，并将左额薄荷绿挑染收束至 `X ∈ [-0.078, -0.048]` 区间。

3. **问题 3：透过外层发丝缝隙能看到空心的 `Body_Head` 后脑背面，且前额发际线过高于眉骨上方露出大片额头**
   - **原因**：外层半透/镂空发片覆盖下缺少底层不透明内衬，同时头皮基准与发际线锚点过高、后颈低垂处发量稀疏。
   - **解决方法**：新增 `Col 0` 实底内衬柱列、360° 贴合头皮帽（`add_scalp_cap`）、14 片后颈底帘（`max_sway = 0.35`）以及 18 片前额发际线底座，实底阻断所有透视穿帮。

4. **问题 4：`BVHTree` 全局球心射线把后脑勺头皮向外拉出耳廓/颈部造成穿模**
   - **原因**：头中心 `C_HEAD` 位于耳上较高处，下半球朝斜下发射径向射线时会击中突出的耳廓或下颌/颈部边缘。
   - **解决方法**：改为垂直分段射线投射——`z >= C_HEAD.z` 保持球心径向投射，下半区域改为固定 `Z` 高度的水平切片射线投射，并约束 `max_push = 0.076`。

5. **问题 5：Godot 4.8 着色器 `FRONT_FACING` 编译报错与 `preload` 冷导入失败**
   - **原因**：Godot 4.8 Forward+ 中 `light()` 阶段无法直接使用 `FRONT_FACING` 关键字；同时 `apply_a01_toon.gd` 若顶层静态 `preload` 刚生成的纹理/着色器，在干净缓存下可能触发导入顺序冲突。
   - **解决方法**：在 `hair_strand.gdshader` 的 `light()` 中统一使用 `vec3 n = normalize(NORMAL);` 配合 `cull_disabled`；在 `apply_a01_toon.gd` 的 `_post_import()` 内改为运行时 `load()` 动态加载资源。

6. **问题 6：Alpha 裁剪边缘发灰黑边，以及远距离 Mipmap 下发丝变稀漏光**
   - **原因**：透明区域 RGB 默认为黑色，双线性过滤和缩级 Mipmap 会混入黑像素并拉低整体 Alpha 均值。
   - **解决方法**：纹理生成阶段加入 20 次 `dilate_rgb_into_transparent` 边缘颜色扩张；片元着色器中对采样透明度执行 `tex.a * 1.15` 提升后，再配合 `alpha_scissor = 0.26` 裁剪。

7. **问题 7：物理系统“看起来像冻结”、高刚度过阻尼、头模碰撞体过胖及顶点高频闪烁**
   - **原因**：`SpringBoneSimulator3D` 原使用 `CENTER_FROM_NODE` 导致角色在世界空间移动/急停时头发感受不到惯性；旧版刚度过高且 `HeadCollider` 半径过大将后发永久撑起；早期高频顶点噪声在发梢产生 T/F 锯齿闪烁；另外早期测试 `head` 节点移动后发现 `SpringBoneSimulator3D` 依赖 `process_frame` 时步，必须按真实 60fps 间隔推进才能验证准确形变。
   - **解决方法**：切换为 `CENTER_FROM_WORLD_ORIGIN`（`influence = 0.92`）、分部位重调 9 条链刚度/阻尼/重力并收紧 3 个贴合碰撞体（`HeadCollider` `0.082`、`NeckCollider` `0.044`、`CollarCollider` `0.092`）；将着色器扰动限制为仅发梢生效的低频 `UV.x` 正弦平滑波动并硬限幅 `0.024m`。

---

## 3. 不足与期望

1. **缺少基于场景空间的局部风场遮挡**：目前风场为全局一致矢量加阵风扰动，进入室内、门廊或靠近障碍物（如 `LockedDoor`（门禁节点） 门内或车辆内部）时头发仍按室外风力摆动；期望后续接入 `Area3D` 环境风区/室内屏蔽权重，或从世界环境管理器读取动态气象参数。
2. **边缘抗锯齿依赖后期/超采样**：发丝采用 `ALPHA_SCISSOR_THRESHOLD` 硬裁剪配合 `depth_draw_opaque` 以保证排序与阴影正确性，在未开启 TAA/MSAA 时极细 `Col 3` 飘丝远景仍可能出现轻微像素闪烁；期望在项目渲染设置稳定启用 TAA 或改用 Godot `Alpha Hash` 模式进行画质对比评估。
3. **缺少特殊状态下的材质与物理动态响应**：目前发丝颜色与粗细在淋湿、夜间强冷光或高速奔跑/乘车状态下缺少程序化湿发变深、高光收窄及风速增强压扁发帘的联动反馈；期望在角色状态机中进一步打通 `Shader` 参数（如 `ambient_fill`、粗糙度、`alpha_scissor`）与剧情环境事件。
