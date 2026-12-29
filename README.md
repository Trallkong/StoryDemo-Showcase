# StoryDemo — Technical Showcase

中文 | [English](./README_EN.md)

> [!NOTE]
> 本仓库为 **Godot 4.8 (.NET / C#)** 第三人称 3D 叙事探索项目的**公开技术展示仓库（Technical Showcase）**，收录实机渲染展示、系统架构设计文档及精选着色器 / 物理 / 领域层 / 流式加载样例代码。
> 完整的游戏工程文件、关卡场景（`.tscn`）、业务脚本及 3D / 音频资产保留在私有仓库中，不在此处公开。

---

## 技术栈概览

| 维度 | 选型与核心方案 |
| :--- | :--- |
| **引擎与物理** | Godot 4.8-stable (.NET 10 / C# + GDScript)，Vulkan Forward+，Jolt Physics |
| **超分与低延迟** | NVIDIA DLSS Super Resolution / DLAA + Reflex（基于开源 GDExtension 的 Godot 4.8 兼容补丁本地编译、相机硬切历史帧重置与 F3 实时状态监测） |
| **角色与发丝渲染** | 自定义 `GDShader`：双波瓣 Kajiya-Kay 各向异性发丝高光、支持 Face SDF 与可选 NPR+PBR 混合贴图的多光源余量软限幅 Cel 卡通着色、反面外扩描边 |
| **角色物理与动画** | `SpringBoneSimulator3D`（9 条发束链 + 4 条配饰链 + 6 个解剖学碰撞体，双时间常数带通惯性与 Godot 4.8 启动/Issue #125026 规避）+ 单调相位顶点微飘动双层物理；程序化双骨骼 IK 环顾状态机 |
| **相机系统** | 基于 `PhantomCamera3D` 扩展《生化危机》风格越肩视角（OTS）：防穿墙射线回缩、右键拉近瞄准与左右换肩 |
| **软件架构** | 严格解耦的纯 C# 领域层（`VitalsModel` / `Inventory`）、事件驱动 HUD 与跨版本快照边界 |
| **大世界与环境** | `Terrain3D`、`Sky3D`、`LightmapGI` 烘焙光照、异步线程 Chunk 流式加载与 32×32 空间分块碰撞体对象池；写实海洋与海岸系统（CPU/GPU 同步 8 波 Gerstner 海浪、同心环 Clipmap LOD、多探针阿基米德浮力、程序化海岸与无缝海浪环境音） |
| **离线资产管线** | Blender Python 程序化发丝图集与模型修复管线、程序化脚步声与载具音频混合管线 |

---

## 实机效果展示

### 1. 角色渲染、头发物理与战术动作表现（Aila）

基于最新 1080p 实机渲染管线录制，展示更新后的角色材质表现、双层头发物理以及战术步枪射击与换弹动画（详见 [Aila 头发物理系统设计与调优文档](./docs/aila_hair_physics.md) 与 [Aila 写实发丝与物理系统设计文档](./docs/aila_hair_system.md)）：

| 新版造型与双层头发物理 | 战术步枪射击与换弹表现 |
| :---: | :---: |
| <img src="./media/aila_hair_show.gif" width="440" alt="Aila 新版头发物理飘动与奔跑惯性实机展示" /> | <img src="./media/aila_combat_show.gif" width="440" alt="Aila 战术步枪射击与换弹实机展示" /> |
| 更新后肤色/面部质感、双向阵风吹拂、慢跑/冲刺空气阻力与步态律动、Face SDF 与眨眼 | 双点握持解算、连射枪口火光/曳光弹/抛壳与烟雾 VFX、退匣换弹拉栓动作及侧风发丝/配饰物理 |

### 2. 场景光照、地形与角色实机表现

| 烘焙光照室内场景 | 雾效外景与门灯氛围 |
| :---: | :---: |
| <img src="./media/world_cell_interior.jpg" width="420" alt="封闭室内场景与 LightmapGI 烘焙光照" /> | <img src="./media/world_cell_exterior.jpg" width="420" alt="雾效外景与建筑立面光影" /> |
| 封闭室内空间材质、`LightmapGI` 烘焙光照与局部点光源对比 | 外立面材质细节、建筑照明与体积/距离雾氛围 |

| 开放地形与林地全景 | 角色实机光照与发丝表现 |
| :---: | :---: |
| <img src="./media/world_terrain_forest.jpg" width="420" alt="Terrain3D 地形与实例化林木全景" /> | <img src="./media/world_aila_showcase.jpg" width="420" alt="Aila 实机多光源光照与发丝效果" /> |
| `Terrain3D` 地形实例化林木、`Sky3D` 晨曦雾效与空地全景 | 卡通肤色软限幅着色与发丝着色器在实机多光源下的表现 |

---

## 系统架构与技术亮点

```mermaid
flowchart TB
    subgraph Rendering["渲染与着色层 (GDShader)"]
        S1["hair_strand.gdshader<br/>双波瓣 Kajiya-Kay + 单调相位微颤"]
        S2["anime_cel_toon.gdshader<br/>Cel 色阶 + Face SDF / NPR+PBR 混合"]
        S3["ocean_water / coastal_seabed.gdshader<br/>8 波 Gerstner + 折射焦散 + 动态潮湿带"]
    end

    subgraph Upscaling["超分与低延迟层 (Vulkan Forward+)"]
        U1["godot-latency-upscaling (Godot 4.8 Patch)<br/>DLSS SR / DLAA + Reflex + 历史帧重置"]
    end

    subgraph Character["角色物理与越肩相机 (GDScript + PhantomCamera3D)"]
        C1["spring_bone_simulator_3d.gd<br/>9 发束 + 4 配饰链 + 六分量平滑外力"]
        C2["ots_camera_excerpt.gd<br/>相机空间偏移 + 防穿墙射线 + 瞄准/换肩"]
    end

    subgraph Domain["纯 C# 领域层 (Zero Engine Coupling)"]
        D1["VitalsModel / VitalStat<br/>伤害拦截管线 IDamageModifier + 体力力竭阈值"]
        D2["Inventory / ItemDefinition<br/>24 格堆叠合并 + Unique 约束 + 细粒度槽位事件"]
    end

    subgraph World["大世界流式加载与海洋物理 (C#)"]
        W1["WorldChunkManager<br/>LoadThreadedRequest 异步预加载 + 卸载回收"]
        W2["TerrainTreeCollider<br/>32x32 空间细胞裁剪 + 有界 StaticBody3D 对象池"]
        W3["OceanWaveParams / Clipmap / Buoyancy<br/>CPU-GPU 同步采样 + 无缝 LOD + 多探针浮力"]
    end

    Character -->|"动态风场/飘动参数"| Rendering
    Domain -.->|"事件与快照契约"| Character
    World -->|"近身物理环境"| Character
    World -->|"波高与海况参数"| S3
    Rendering -->|"运动矢量与深度缓冲"| Upscaling
    Character -->|"相机硬切历史重置"| Upscaling
```

### 核心亮点摘要

1. **双层发丝物理与各向异性渲染**
   - 物理层由 9 条发束链（另扩展 4 条服饰/配饰链）与 6 个零穿入解剖学碰撞体构成；`spring_bone_simulator_3d.gd` 以 60 Hz 合成微风/阵风、稳态空气阻力/升力、双时间常数带通惯性、转向横摆与单调相位步态律动，并固定 `center_node = NodePath("..")`（规避 Godot Issue #125026）与延迟激活（规避 4.8 直接启动主场景 0° 冻结）。
   - 着色器层将平滑外力与 CPU 单调积分相位 `hair_flutter_phase` 同步至 [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader)，在顶点阶段使用局部坐标与 `0.026 m` 硬限幅消除变速相位跳变，片元与光照阶段实现双波瓣 Kajiya-Kay 高光及背面散射。
2. **多光源 PBR 环境下的卡通肤色稳定与 NPR+PBR 混合方案**
   - 在 [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader) 中通过多光源累计亮度余量软限幅（`highlight_soft_clamp`）防止强点光源过曝，并新增可选 Face SDF 脸部阴影、法线/ORM 贴图、MatCap 与卡通高光支持（头朝向由 `spring_bone_simulator_3d.gd` 每物理帧同步）。
3. **《生化危机》风格越肩视角（OTS）防穿墙**
   - 在通用相机控制器中以相机右向量动态计算横向偏移，每帧从角色脊柱向肩侧发射物理射线，遇墙时按 `2x` 速率平滑向内收缩，避免肩侧贴墙穿模或镜头突跳；支持右键拉近瞄准与 `Q` 键左右换肩。
4. **严格解耦的纯 C# 维生与背包领域底座**
   - `samples/vitals_architecture/` 不依赖 Godot 场景树与业务角色脚本，支持多段无敌帧/减伤修饰器（`IDamageModifier`）、`Exhausted` 滞后恢复锁与跨版本快照 DTO，可直接脱离引擎进行单元测试。
5. **把 3D 优化做成空间规则的流式加载与池化碰撞体**
   - 利用封闭区域探索期通过 `WorldChunkManager` 异步线程预加载后续区块；在浓雾林区结合短视距裁剪与 `Terrain3D` `MultiMesh` 实例化，并通过 `TerrainTreeCollider` 以固定上限对象池按 32×32 网格动态维护近身树干碰撞体。
6. **写实海洋光学着色、同心环 Clipmap LOD 与多探针浮力物理**
   - `OceanWaveParams.cs` 与 `ocean_water.gdshader` 共享 8 波 Gerstner 参数，CPU 端通过两步不动点迭代反求原始基准坐标，驱动 `BuoyancyBody3D` 多探针阿基米德浮力与弹性系泊；`OceanClipmapMesh.cs` 生成零裂缝同心环网格，着色器实现 Nyquist 抗混叠、Reverse-Z 深度重建与折射、Voronoi 焦散、Beer-Lambert 吸收与双层泡沫，`OceanAmbientAudio.cs` 合成 16 秒无缝立体声海浪音效。
7. **免改引擎的 Godot 4.8 NVIDIA DLSS 与 Reflex 集成**
   - 对开源 `godot-latency-upscaling`（`v1.0.0`）应用 3 处最小 C++ 补丁（版本校验放行 4.8、`RenderSceneDataRD::UBO` `taa_frame_count` 偏移 `2820 → 2836`、`set_access_resolved_depth(true)`）后本地编译，配合项目侧跨平台安全单例调用（相机硬切重置与 F3 `DebugOverlay` 监测）。在 RTX 4070 Laptop GPU + Godot 4.8-stable Vulkan Forward+ 下实测 `DLSS 310.9.1 through Streamline 2.14.16` 稳定运行（`853×480 → 1280×720`，`ubo_checks: 10 / ubo_mismatches: 0`、`reflex.active: true`）。

---

## 玩法开发 · 敌人导航与交互反馈

[@jiangjieshi103](https://github.com/jiangjieshi103) 负责敌人行为与导航整合、分层 2D 头像和场景拾取反馈。

**玩家离敌人只有 12 米，为什么敌人会转身返回？** 检测区跟着敌人移动，活动范围固定在出生点。两者的区别决定了什么时候开始追逐，以及什么时候必须折返。

[查看设计图与案例](./docs/gameplay/README.md) · [C# 决策样例](./samples/gameplay/Decisions.cs) · [22 项可运行检查](./samples/gameplay/Program.cs)

---

## 技术设计文档索引（`docs/`）

> 所有设计文档均按「实现原理与方法 / 遇到的问题与解决方法 / 不足与期望」结构编写。

| 文档 | 内容说明 |
| :--- | :--- |
| [Aila 头发物理系统设计与调优文档](./docs/aila_hair_physics.md) | 60 Hz 六分量外力合成、9 发束链零穿入碰撞体、Godot 4.8 直接启动冻结与 Issue #125026 排坑及实测基准 |
| [3D 二次元角色头发建模规范（HAIR_MODELING_SPEC）](./docs/HAIR_MODELING_SPEC.md) | 分层实体发束造型、截面轮廓、UV/代理法线规范与自动化 QA 校验执行说明书 |
| [Aila 写实发丝与物理系统设计文档](./docs/aila_hair_system.md) | 2048px 发丝图集生成、`BVHTree` 头皮帽、Kajiya-Kay 着色器与双层物理驱动排坑实录 |
| [Aila 卡通肤色渲染、头颈衔接与前额发层精修文档](./docs/aila_toon_and_head_polish.md) | 多光源余量软限幅 Cel 着色器、脸部椭球平滑法线烘焙与仰视额头遮蔽修复 |
| [Aila 挺拔待机站姿与长时间待机环顾动画系统文档](./docs/aila_idle_and_look_around.md) | 程序化双骨骼 IK 重构待机姿势、`quintic_smooth` 环顾动作与 `AnimationTree` 零延迟打断 |
| [《生化危机》风格越肩相机控制系统文档](./docs/over_the_shoulder_camera.md) | OTS 横向偏移、防穿墙射线检测、右键拉近瞄准、左右换肩及旧场景兼容 |
| [统一生命与体力系统（Vitals System）实现文档](./docs/vitals_system.md) | 纯 C# `VitalStat` / `HealthModel` / `StaminaModel` 三层解耦架构、幽灵血条 HUD 与测试验证 |
| [生命系统总体设计文档](./docs/health_system_design.md) | 轻生存叙事反馈设计、敌人攻击/摔落/环境伤害规则、立绘表情联动与存档边界 |
| [背包与物品系统设计文档](./docs/inventory_system_design.md) | 24 格格子背包数据模型、堆叠/唯一性规则、防误触输入锁与可阅读文档契约 |
| [角色脚步声系统设计文档](./docs/footstep_system_design.md) | 动画事件优先 + 位移步长兜底的双模式脚步声、三层地面材质解析与随机防重复音高池 |
| [NVIDIA DLSS 与 Reflex 集成设计文档](./docs/dlss_and_reflex_integration.md) | 免改引擎接入 `godot-latency-upscaling`、Godot 4.8 三处兼容性补丁与本地编译、相机硬切历史重置及 RTX 4070 实机验证 |
| [写实海洋地图与海浪物理系统设计文档](./docs/ocean_system.md) | CPU/GPU 同步 8 波 Gerstner 海浪、同心环 Clipmap LOD、光学着色、多探针阿基米德浮力与无缝立体声海浪音效 |
| [大世界流式加载与性能优化架构设计文档](./docs/world_streaming_and_optimization.md) | 遮挡剔除、异步 Chunk 预加载/卸载、浓雾短视距裁剪与 `Terrain3D` 林木碰撞体池化架构 |

---

## 精选代码样例（`samples/`）

查看完整目录与说明：[**`samples/README.md`**](./samples/README.md)

- **渲染着色器**：[`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) · [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader) · [`ocean_water.gdshader`](./samples/shaders/ocean_water.gdshader) · [`coastal_seabed.gdshader`](./samples/shaders/coastal_seabed.gdshader)
- **超分与低延迟（DLSS / Reflex）**：[`godot48_latency_upscaling.patch`](./samples/rendering_and_upscaling/godot48_latency_upscaling.patch) · [`dlss_reflex_integration_excerpt.cs`](./samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs) · [`dlss_camera_cut_reset.gd`](./samples/rendering_and_upscaling/dlss_camera_cut_reset.gd)
- **写实海洋与海浪物理**：[`OceanWaveParams.cs`](./samples/ocean_system/OceanWaveParams.cs) · [`OceanClipmapMesh.cs`](./samples/ocean_system/OceanClipmapMesh.cs) · [`BuoyancyBody3D.cs`](./samples/ocean_system/BuoyancyBody3D.cs) · [`OceanAmbientAudio.cs`](./samples/ocean_system/OceanAmbientAudio.cs)
- **物理与越肩相机**：[`spring_bone_simulator_3d.gd`](./samples/physics_and_camera/spring_bone_simulator_3d.gd) · [`ots_camera_excerpt.gd`](./samples/physics_and_camera/ots_camera_excerpt.gd)
- **维生系统纯 C# 领域层**：[`VitalStat.cs`](./samples/vitals_architecture/VitalStat.cs) · [`VitalsModel.cs`](./samples/vitals_architecture/VitalsModel.cs) · [`HealthModel.cs`](./samples/vitals_architecture/HealthModel.cs) · [`StaminaModel.cs`](./samples/vitals_architecture/StaminaModel.cs) · [`IDamageModifier.cs`](./samples/vitals_architecture/IDamageModifier.cs)（含全套状态/契约/快照定义）
- **背包系统领域层**：[`Inventory.cs`](./samples/inventory_architecture/Inventory.cs) · [`InventorySlot.cs`](./samples/inventory_architecture/InventorySlot.cs) · [`ItemDefinition.cs`](./samples/inventory_architecture/ItemDefinition.cs)
- **大世界流式加载与碰撞体池**：[`WorldChunkManager.cs`](./samples/world_streaming/WorldChunkManager.cs) · [`TerrainTreeCollider_Excerpt.cs`](./samples/world_streaming/TerrainTreeCollider_Excerpt.cs)

---

## 许可说明（License）

- `samples/` 目录下的样例代码采用 **MIT License** 开源，可供学习与参考；
- `media/` 中的视觉展示素材、完整项目源码与私有美术/音频资产保留所有权利（All Rights Reserved）。详见 [`LICENSE`](./LICENSE)。
