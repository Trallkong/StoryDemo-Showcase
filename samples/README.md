# Curated Code Samples / 精选代码样例

> [!NOTE]
> 本目录仅收录用于技术架构与算法展示的**精选样例代码**，并非可直接编译运行的完整 Godot 工程（完整的场景 `.tscn`、资源 `.tres`、角色/道具业务脚本、美术与音频资产保留在私有仓库中）。

## 目录索引

| 目录 / 文件 | 技术重点 | 对应设计文档 |
| :--- | :--- | :--- |
| **Gameplay 玩法与交互** | | |
| [`gameplay/Decisions.cs`](./gameplay/Decisions.cs) · [`Program.cs`](./gameplay/Program.cs) | 追逐与归位、部分拾取、22 项独立检查（.NET 10） | [敌人导航与交互反馈](../docs/gameplay/README.md) · [English](../docs/gameplay/README_EN.md) |
| **Shaders 着色器** | | |
| [`shaders/hair_strand.gdshader`](./shaders/hair_strand.gdshader) | 双波瓣 Kajiya-Kay 各向异性发丝高光、数据图切线扰动、背面散射与外部单调相位发梢微颤/风弯（限幅 `0.026 m`） | [Aila 头发物理调优](../docs/aila_hair_physics.md) · [发丝系统](../docs/aila_hair_system.md) |
| [`shaders/anime_cel_toon.gdshader`](./shaders/anime_cel_toon.gdshader) | 卡通阴影、多光源亮度余量软限幅，以及可选 Face SDF 脸部阴影与法线/ORM/MatCap/卡通高光混合贴图 | [Aila 卡通肤色渲染与精修](../docs/aila_toon_and_head_polish.md) |
| [`shaders/ocean_water.gdshader`](./shaders/ocean_water.gdshader) | 8 波 Gerstner 顶点位移、Nyquist 抗混叠、Reverse-Z 深度重建与折射、Voronoi 焦散、Beer-Lambert 吸收、Fresnel/SSS 与双层泡沫 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
| [`shaders/coastal_seabed.gdshader`](./shaders/coastal_seabed.gdshader) | 多尺度有机沙粒、海底沙、动态潮湿冲刷带与岬角岩坡材质混合 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
| **Rendering & Upscaling 超分与低延迟（DLSS / Reflex）** | | |
| [`rendering_and_upscaling/godot48_latency_upscaling.patch`](./rendering_and_upscaling/godot48_latency_upscaling.patch) | 针对 `godot-latency-upscaling` `v1.0.0` 的 3 处 Godot 4.8 兼容补丁（放行 4.8、UBO `taa_frame_count` 偏移 `2820 → 2836`、`set_access_resolved_depth(true)`） | [NVIDIA DLSS 与 Reflex 集成设计文档](../docs/dlss_and_reflex_integration.md) |
| [`rendering_and_upscaling/dlss_reflex_integration_excerpt.cs`](./rendering_and_upscaling/dlss_reflex_integration_excerpt.cs) | 跨平台安全调用 `LatencyUpscaling` 单例的 C# 摘录：F3 `DebugOverlay` 状态/分辨率轮询与 `ResetDlssHistory()` | [NVIDIA DLSS 与 Reflex 集成设计文档](../docs/dlss_and_reflex_integration.md) |
| [`rendering_and_upscaling/dlss_camera_cut_reset.gd`](./rendering_and_upscaling/dlss_camera_cut_reset.gd) | 视角渐变切换、载具镜头交接与过场切镜的 GDScript 历史帧重置模式 | [NVIDIA DLSS 与 Reflex 集成设计文档](../docs/dlss_and_reflex_integration.md) |
| **Physics & Camera 物理与相机** | | |
| [`physics_and_camera/spring_bone_simulator_3d.gd`](./physics_and_camera/spring_bone_simulator_3d.gd) | 9 发束链 + 4 配饰链与 6 碰撞体、60 Hz 六分量平滑外力合成、Godot 4.8 直接启动冻结与 Issue #125026 规避、Shader 单调相位及 Face SDF 朝向同步 | [Aila 头发物理调优](../docs/aila_hair_physics.md) · [发丝系统](../docs/aila_hair_system.md) |
| [`physics_and_camera/ots_camera_excerpt.gd`](./physics_and_camera/ots_camera_excerpt.gd) | 《生化危机》风格越肩视角（OTS）：相机空间横向偏移、防穿墙射线回缩、右键拉近瞄准与左右换肩（核心片段摘录） | [越肩相机控制系统文档](../docs/over_the_shoulder_camera.md) |
| **Vitals Architecture 维生域纯 C# 架构** | | |
| [`vitals_architecture/VitalStat.cs`](./vitals_architecture/VitalStat.cs) | 无引擎依赖的通用有界数值槽（钳位、实变计算、事件通知） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/IDamageable.cs`](./vitals_architecture/IDamageable.cs) | 统一受击契约接口 | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/IDamageModifier.cs`](./vitals_architecture/IDamageModifier.cs) | 可扩展伤害拦截/减伤管线接口 | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/DamageInfo.cs`](./vitals_architecture/DamageInfo.cs) | 只读伤害载荷结构体（`readonly record struct`） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/DamageResult.cs`](./vitals_architecture/DamageResult.cs) | 伤害处理结果与拒绝原因工厂方法 | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/DamageType.cs`](./vitals_architecture/DamageType.cs) | 伤害类型枚举 | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/DamageRejectReason.cs`](./vitals_architecture/DamageRejectReason.cs) | 伤害拦截/拒绝原因枚举 | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/HealthState.cs`](./vitals_architecture/HealthState.cs) | 生命状态枚举（Healthy / Injured / Critical / Dead） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/StaminaState.cs`](./vitals_architecture/StaminaState.cs) | 体力状态枚举（Normal / Low / Exhausted） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/HealthModel.cs`](./vitals_architecture/HealthModel.cs) | 纯 C# 生命值领域模型（受击、治疗、死亡/复活、阈值状态迁移与快照） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/StaminaModel.cs`](./vitals_architecture/StaminaModel.cs) | 纯 C# 体力领域模型（冲刺耗能、恢复延迟、力竭锁定阈值与滞后解锁） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/VitalsModel.cs`](./vitals_architecture/VitalsModel.cs) | 维生系统聚合模型（支持按字符串键动态注册扩展属性 `RegisterStat`） | [统一生命与体力系统文档](../docs/vitals_system.md) |
| [`vitals_architecture/VitalsSnapshot.cs`](./vitals_architecture/VitalsSnapshot.cs) | 跨版本存档快照 DTO | [统一生命与体力系统文档](../docs/vitals_system.md) |
| **Inventory Architecture 背包域模型** | | |
| [`inventory_architecture/Inventory.cs`](./inventory_architecture/Inventory.cs) | 24 格背包核心逻辑（先合并已有堆叠再填空槽、Unique 唯一物品约束、原子化扣减与细粒度事件） | [背包与物品系统设计文档](../docs/inventory_system_design.md) |
| [`inventory_architecture/InventorySlot.cs`](./inventory_architecture/InventorySlot.cs) | 背包槽位数据结构 | [背包与物品系统设计文档](../docs/inventory_system_design.md) |
| [`inventory_architecture/ItemDefinition.cs`](./inventory_architecture/ItemDefinition.cs) | 数据驱动物品资源 schema（`Resource`） | [背包与物品系统设计文档](../docs/inventory_system_design.md) |
| **World Streaming & Optimization 世界流式加载与优化** | | |
| [`world_streaming/WorldChunkManager.cs`](./world_streaming/WorldChunkManager.cs) | 基于 `ResourceLoader.LoadThreadedRequest` 的线性区块异步预加载、挂载缓存与卸载管理器（已脱敏） | [大世界流式加载与性能优化设计](../docs/world_streaming_and_optimization.md) |
| [`world_streaming/TerrainTreeCollider_Excerpt.cs`](./world_streaming/TerrainTreeCollider_Excerpt.cs) | 针对 `Terrain3D` `MultiMesh` 实例化林木的 32×32 空间分块查询与有界对象池碰撞体管理器（核心片段摘录） | [大世界流式加载与性能优化设计](../docs/world_streaming_and_optimization.md) |
| **Ocean System 海洋物理与音频系统** | | |
| [`ocean_system/OceanWaveParams.cs`](./ocean_system/OceanWaveParams.cs) | `OceanSeaState` 4 档海况预设、8 组 `GerstnerWave` 参数及两步不动点迭代 CPU 高度/法线/Jacobian 采样 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
| [`ocean_system/OceanClipmapMesh.cs`](./ocean_system/OceanClipmapMesh.cs) | 带 1 格无缝过渡带、4 组角扇形与正面绕序自动校验的同心环 Clipmap LOD 海洋网格生成器 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
| [`ocean_system/BuoyancyBody3D.cs`](./ocean_system/BuoyancyBody3D.cs) | 基于 `RigidBody3D` 的多探针阿基米德浮力、点速度水阻尼、角阻尼与弹性系泊约束 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
| [`ocean_system/OceanAmbientAudio.cs`](./ocean_system/OceanAmbientAudio.cs) | Paul Kellet 粉红噪声 + 双低通波段 + 2 秒等功率交叉淡化合成的 16 秒立体声无缝循环海浪音效 | [写实海洋地图与海浪物理系统](../docs/ocean_system.md) |
