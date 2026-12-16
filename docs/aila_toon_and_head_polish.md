# Aila 卡通肤色渲染、头颈衔接与前额发层精修文档

本文档记录主角 Aila（`Character_A01`）在主世界 PBR 环境下的面部过曝发白、“塑料感”高光块、头颈连接处断层与黑边粗细不一致，以及低机位仰视露出光额头等视觉问题的定位过程、多端联调修复方案与后续打磨方向。前序发丝资产管线详见 [`aila_hair_system.md`](./aila_hair_system.md)。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 | 用途与说明 |
| :--- | :--- | :--- |
| **卡通 Cel 着色器** | [`assets/shaders/anime_cel_toon.gdshader`](../samples/shaders/anime_cel_toon.gdshader) | 控制漫反射色阶、禁除 PBR 镜面高光并实施多光源亮度余量软限幅，防止面部发灰过曝 |
| **GLB 导入后处理脚本** | `assets/models/players/aila/apply_a01_toon.gd` | Godot `EditorScenePostImport` 脚本，统一皮肤系列材质光照参数与反面外扩描边粗细 |
| **Blender 网格/法线精修** | `tools/blender/fix_aila.py` | `refine_head_and_neck(arm)`：烘焙脸部与嘴周椭球平滑法线、内收脖子盖帽并过渡权重 |
| **前额发层加密脚本** | `tools/blender/build_aila_hair.py` | `add_scalp_cap` 与 Tier 0 内层前额发帘加密，消除仰视角度下透出的光额头 |
| **角色导出模型** | `assets/models/players/aila/character_A01.glb` | 经过几何、法线与发帘重构后的最终角色资产（保留 86 根骨骼、70 个网格与 28 个头部形态键） |

---

## 1. 实现原理与方法

### 1.1 跨工具协同管线

```mermaid
flowchart LR
    A["Blender: fix_aila.py<br/>椭球平滑面部法线 + 颈帽内收与权重过渡"] --> C["character_A01.glb<br/>86骨 / 70网格 / 28形态键"]
    B["Blender: build_aila_hair.py<br/>头皮帽下探 + 28片Tier 0前额发帘"] --> C
    C --> D["Godot: apply_a01_toon.gd<br/>皮肤材质统一化 + 0.0018暖棕描边"]
    D --> E["Shader: anime_cel_toon.gdshader<br/>specular_disabled + 顺序无关高亮限幅"]
```

### 1.2 着色器抗过曝与去塑料感（`anime_cel_toon.gdshader`）

主世界包含天光、环境探针与多盏点光/平行光，原卡通着色器若直接累加多光源与高光反射，会让皮肤呈现刺眼的白色高光与塑胶反射：

1. **禁用 PBR 镜面高光**：启用 `render_mode diffuse_toon, specular_disabled, cull_back;`，并在 `fragment()` 强制 `ROUGHNESS = 1.0;`、`SPECULAR = 0.0;`、`ALBEDO = tex.rgb * albedo_scale;`（默认 `albedo_scale = 0.86`），自发光补光压低至 `flat_lit_boost = 0.04`，让暗部干净而不泛白。
2. **柔和阴影色阶**：采用平滑阶梯 `smoothstep(shadow_threshold - shadow_smoothness, shadow_threshold + shadow_smoothness, ndotl)`，混合 `shadow_tint.rgb * shadow_light_factor`，取代生硬黑白切线。
3. **与光源遍历顺序无关的亮度余量压缩（Headroom Clamp）**：在 `light()` 中先计算当前光源贡献 `raw_contrib`，再结合当前累计漫射光 `DIFFUSE_LIGHT` 与天花板 `ceiling = max(ALBEDO * max_direct_light + ..., vec3(0.05))` 计算剩余余量 `headroom = clamp(1.0 - DIFFUSE_LIGHT / ceiling, 0.0, 1.0)`，按 `highlight_soft_clamp = 0.90` 柔顺压缩叠加增量（`direct_light_scale = 0.74`、`max_direct_light = 0.92`），避免面部在强聚光灯与太阳光叠加区域过曝死白。

### 1.3 全皮肤材质参数与描边统一（`apply_a01_toon.gd`）

为消除头部（`Mat_Face`）与躯干/手部皮肤（`Mat_Skin`、`Mat_Hand`）的色温断层和“粗黑脖子边”，在 `_apply_recursive` 与 `_convert_to_toon` 中将包含 `Head`、`Face`、`Skin`、`Hand` 的材质统一视为 `is_skin`：

- **统一暖桃粉色皮肤光照参数**：`albedo_scale = 0.86`、`shadow_tint = Color(0.84, 0.70, 0.70, 1.0)`、`shadow_light_factor = 0.62`、`shadow_threshold = 0.02`、`shadow_smoothness = 0.055`、`flat_lit_boost = 0.05`、`rim_strength = 0.10`。
- **分级 Next-Pass 反面外扩描边**：皮肤统一采用细柔和的暖棕色描边（`grow_amount = 0.0018`、`albedo_color = Color(0.36, 0.24, 0.24, 1.0)`），服装与配饰保留 `grow_amount = 0.004`、`Color(0.18, 0.14, 0.16, 1.0)`，解决原本脸细、脖子黑粗的突兀接缝。

### 1.4 Blender 脸部椭球法线烘焙与无损头颈衔接（`fix_aila.py`）

Aila 的 `Body_Head`（含 **28 个面部表情形态键**）与 `Body_Torso`（含上颈部）是两个独立网格。直接合并网格会破坏形态键与 `aila_skin.tscn` 里依赖固定子节点顺序的 `SpringBoneSimulator3D`（`index="70"`），因此采用 `refine_head_and_neck(arm)` 做无损衔接精修：

1. **脸部与嘴周椭球平滑法线烘焙**：
   - 在 `Body_Head` 前脸区域（`co.y < 0.015`、`|co.x| < 0.072`、`1.322 <= co.z <= 1.490`），以近似椭球（中心 `(0.0, 0.012, 1.425)`、半轴 `(0.072, 0.082, 0.098)`）计算光滑动漫参考法线 `n_ellip`；
   - 保护口腔内部与眼窝深处拓扑（要求 `n.dot(n_ellip) > 0.15 and n.y < 0.35` 才混入），口唇周围区域（`1.332 <= co.z <= 1.396`、`|co.x| < 0.052`、`co.y < -0.020`）高比例混入平滑法线（`blend = 0.88`），其余前脸面颊渐变混入（上限 `0.72`），通过 `normals_split_custom_set_from_vertices` 消除嘴角几何微起伏导致的硬塑料阴影块。
2. **颈帽内收、径向法线统一与权重过渡（`Body_Torso`）**：
   - **内收顶部盖帽**：将原上颈部封闭盖帽顶点（`z > 1.348`）微向上内缩埋入头部腔体（`z += 0.005 * t_cap`、径向收缩系数至 `0.86`），防止盖帽边缘或反面描边从下颌接缝处渗出；
   - **平滑过渡蒙皮权重**：对上颈部（`z > 1.318`）渐进混入 `Head` 骨骼权重（最高 `0.95`），按比例重归一化 `Neck`/`UpperChest`，使转头时头颈交界变形浑然一体；
   - **水平径向法线拉平**：将原本朝上倾斜的上颈部顶点法线（`z > 1.305`）按最高 `0.80` 的比例插值至以 `(0, 0.012)` 为轴心的水平圆柱径向矢量，彻底消除顶盖折痕带来的头颈分层黑影。

### 1.5 前额刘海与头皮帽仰视遮挡加密（`build_aila_hair.py`）

- **前额不透明头皮帽下探**：在 `add_scalp_cap` 中将正面发际线（`150° ~ 180°`）高度柔和压低至眉骨上方 `Z = 1.434`，封堵高位透光；
- **升级 Tier 0 内层前额发帘**：从原先较稀疏的贴片扩充至 **28 片**宽幅交叉重叠的 `Col 0` 实底发帘，中心贴紧前额曲率（`y_fore = -0.0715 + 0.025 * x_norm²`），发梢下探至 `Z = 1.422` 并微向内收（`p4.y = y_fore + 0.0025`），同时把物理随动权重上限压低至 `max_sway = 0.08`，避免奔跑或风吹时吹起内衬露出光额头；
- **收紧外层刘海贴合度**：将 `y_fore` 基础前沿内收至 `-0.077`，与内层发帘共同构成双层密闭遮挡。

### 1.6 构建与验证命令

- 重新生成模型并保留完整骨架契约：`blender --background --factory-startup --python tools/blender/fix_aila.py`（输出 `Bones: 86, Meshes: 70`、`HEAD shapekeys: 28`）；
- 清理导入缓存并强制执行后处理脚本：删除 `.godot/imported/character_A01.glb-*` 后执行 `godot --headless --path . --import`；
- 冒烟与实机核验：`godot --headless --path . --quit-after 5` 零报错，并在主世界窗口从低仰角、侧逆光与特写机位确认效果改善。

---

## 2. 遇到的问题以及解决方法

1. **问题 1：Aila 在主世界强光/多光源下面部严重发白刺眼、像反光塑料**
   - **原因**：原 `anime_cel_toon.gdshader` 未完全屏蔽 PBR 镜面计算且直接线性累加所有光源贡献，再加上初始 `shadow_tint` 偏灰、人脸默认 `albedo` 反照偏亮，在 `Sky3D` + 门灯环境光下直接溢出。
   - **解决方法**：开启 `specular_disabled`、引入 `albedo_scale = 0.86` 与 `headroom` 多光源余量软限幅，并将阴影色调改为暖桃粉色调（`Color(0.84, 0.70, 0.70)`、`shadow_light_factor = 0.62`）。

2. **问题 2：嘴角与鼻唇沟附近出现不自然的硬块明暗，头颈交界存在黑边分层**
   - **原因**：低多边形嘴周网格的局部顶点法线朝向剧烈跳变，在卡通硬边色阶下被放大成“塑料鼓包”；同时 `Body_Torso` 顶部存在封闭水平盖帽（`n.z ≈ +0.69`），且先前对脸与身体的描边参数不统一。
   - **解决方法**：不破坏网格拓扑也不强行合表，通过 Blender 脚本烘焙带口眼腔保护的椭球脸部法线，并同步做“颈帽内收 + 径向法线拉平 + 头部权重过渡 + 全身皮肤统一 `0.0018` 描边”。

3. **问题 3：相机压低仰视时，能从下往上看透刘海暴露出光额头**
   - **原因**：原外层碎发间隙较大且内层发帘片数与垂度不足，微风/物理摆动后从下方仰视角度会穿帮。
   - **解决方法**：加厚加密为 28 片紧贴前额的 `Col 0` 内层刘海（下探到 `1.422`，摆幅限为 `0.08`），并将不透明头皮帽正面边缘平滑下压到 `1.434`。

4. **问题 4：修改 `apply_a01_toon.gd` 后执行 `godot --import` 未触发重新着色**
   - **原因**：Godot 导入缓存依据 `.glb` 和 `.glb.import` 的文件哈希判定是否跳过，单独改后处理 `.gd` 脚本时缓存仍命中。
   - **解决方法**：在执行 `--import` 前先移除 `.godot/imported/character_A01.glb-b2c4e6e3af62e8eb6edf46ead8a03067.*` 缓存文件。

---

## 3. 不足与期望

1. **脸部光影细节尚未引入阴影贴图（SDF）**：当前通过椭球自定义法线大幅缓解了塑料暗块，但在极端侧光下鼻梁与下颌投影仍依赖标准顶点法线插值；后续可尝试基于 UV 的面部 SDF 阈值贴图，获得更稳定的二次元鼻翼/脸颊光影分区。
2. **尚未联动场景昼夜色温**：皮肤参数目前为固定暖桃粉配置，后续可在全局环境管理器根据 `Sky3D` 时间点动态微调 `shadow_tint` 与 `albedo_scale`。
