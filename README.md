# StoryDemo — Technical Showcase

中文 | [English](./README_EN.md)

> [!NOTE]
> 本仓库为 **Godot 4.8 (.NET / C#)** 第三人称 3D 叙事探索项目的**公开技术展示仓库（Technical Showcase）**，收录实机渲染展示、系统架构设计文档及精选着色器 / 物理 / 领域层 / 流式加载样例代码。
> 完整的游戏工程文件、关卡场景（`.tscn`）、业务脚本及 3D / 音频资产保留在私有仓库中，不在此处公开。

---

## 技术栈概览

| 维度 | 选型与核心方案 |
| :--- | :--- |
| **引擎与物理** | Godot 4.8-beta5 (.NET 10 / C# + GDScript)，Jolt Physics |
| **角色与发丝渲染** | 自定义 `GDShader`：双波瓣 Kajiya-Kay 各向异性发丝高光、多光源余量软限幅 Cel 卡通肤色、反面外扩描边 |
| **角色物理与动画** | `SpringBoneSimulator3D`（9 条弹簧链 + 解剖学碰撞体）+ 顶点微飘动双层物理；程序化双骨骼 IK 环顾状态机 |
| **相机系统** | 基于 `PhantomCamera3D` 扩展《生化危机》风格越肩视角（OTS）：防穿墙射线回缩、右键拉近瞄准与左右换肩 |
| **软件架构** | 严格解耦的纯 C# 领域层（`VitalsModel` / `Inventory`）、事件驱动 HUD 与跨版本快照边界 |
| **大世界与环境** | `Terrain3D`、`Sky3D`、`LightmapGI` 烘焙光照、异步线程 Chunk 流式加载与 32×32 空间分块碰撞体对象池 |
| **离线资产管线** | Blender Python 程序化发丝图集与模型修复管线、程序化脚步声与载具音频混合管线 |

---

## 实机效果展示

### 1. 角色渲染与写实发丝物理（Aila）

通过离线 Blender Python 脚本程序化生成 2048px 四列分层发丝图集、切线空间圆柱法线图与 360° 贴合头皮遮罩，结合 Godot 端双波瓣 Kajiya-Kay 各向异性着色器与「骨骼弹簧 + 顶点微飘动」双层物理系统（详见 [Aila 写实发丝与物理系统设计文档](./docs/aila_hair_system.md)）：

<img src="./media/aila_hair_show.gif" width="520" alt="Aila 头发物理与各向异性高光实机展示" />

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
        S1["hair_strand.gdshader<br/>双波瓣 Kajiya-Kay + 顶点微飘动"]
        S2["anime_cel_toon.gdshader<br/>Cel 色阶 + 多光源余量软限幅"]
    end

    subgraph Character["角色物理与越肩相机 (GDScript + PhantomCamera3D)"]
        C1["spring_bone_simulator_3d.gd<br/>9 条弹簧链 + 风场/阻力 + 着色器参数同步"]
        C2["ots_camera_excerpt.gd<br/>相机空间偏移 + 防穿墙射线 + 瞄准/换肩"]
    end

    subgraph Domain["纯 C# 领域层 (Zero Engine Coupling)"]
        D1["VitalsModel / VitalStat<br/>伤害拦截管线 IDamageModifier + 体力力竭阈值"]
        D2["Inventory / ItemDefinition<br/>24 格堆叠合并 + Unique 约束 + 细粒度槽位事件"]
    end

    subgraph World["大世界流式加载与性能工程 (C#)"]
        W1["WorldChunkManager<br/>LoadThreadedRequest 异步预加载 + 卸载回收"]
        W2["TerrainTreeCollider<br/>32x32 空间细胞裁剪 + 有界 StaticBody3D 对象池"]
    end

    Character -->|"动态风场/飘动参数"| Rendering
    Domain -.->|"事件与快照契约"| Character
    World -->|"近身物理环境"| Character
```

### 核心亮点摘要

1. **双层发丝物理与各向异性渲染**
   - 物理层由 9 条 `SpringBoneSimulator3D` 弹簧链与 3 个头/颈/衣领解剖学碰撞体构成，结合多波形风场、空气阻力与各链异步相位重力波纹，防止穿模与死板同步摆动。
   - 着色器层将实时平滑速度与风矢量同步至 [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader)，在顶点阶段叠加基于 `UV.y` 二次方权重与安全位移上限的发梢微飘动，片元与光照阶段实现双波瓣 Kajiya-Kay 高光及背面散射。
2. **多光源 PBR 环境下的卡通肤色稳定方案**
   - 针对卡通材质在强点光源与环境光叠加下易发白过曝的问题，在 [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader) 中引入多光源累计亮度余量软限幅（`highlight_soft_clamp`），并在离线模型管线烘焙脸部椭球平滑法线。
3. **《生化危机》风格越肩视角（OTS）防穿墙**
   - 在通用相机控制器中以相机右向量动态计算横向偏移，每帧从角色脊柱向肩侧发射物理射线，遇墙时按 `2x` 速率平滑向内收缩，避免肩侧贴墙穿模或镜头突跳；支持右键拉近瞄准与 `Q` 键左右换肩。
4. **严格解耦的纯 C# 维生与背包领域底座**
   - `samples/vitals_architecture/` 不依赖 Godot 场景树与业务角色脚本，支持多段无敌帧/减伤修饰器（`IDamageModifier`）、`Exhausted` 滞后恢复锁与跨版本快照 DTO，可直接脱离引擎进行单元测试。
5. **把 3D 优化做成空间规则的流式加载与池化碰撞体**
   - 利用封闭区域探索期通过 `WorldChunkManager` 异步线程预加载后续区块；在浓雾林区结合短视距裁剪与 `Terrain3D` `MultiMesh` 实例化，并通过 `TerrainTreeCollider` 以固定上限对象池按 32×32 网格动态维护近身树干碰撞体。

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
| [Aila 写实发丝与物理系统设计文档](./docs/aila_hair_system.md) | 2048px 发丝图集生成、`BVHTree` 头皮帽、Kajiya-Kay 着色器与双层物理驱动排坑实录 |
| [Aila 卡通肤色渲染、头颈衔接与前额发层精修文档](./docs/aila_toon_and_head_polish.md) | 多光源余量软限幅 Cel 着色器、脸部椭球平滑法线烘焙与仰视额头遮蔽修复 |
| [Aila 挺拔待机站姿与长时间待机环顾动画系统文档](./docs/aila_idle_and_look_around.md) | 程序化双骨骼 IK 重构待机姿势、`quintic_smooth` 环顾动作与 `AnimationTree` 零延迟打断 |
| [《生化危机》风格越肩相机控制系统文档](./docs/over_the_shoulder_camera.md) | OTS 横向偏移、防穿墙射线检测、右键拉近瞄准、左右换肩及旧场景兼容 |
| [统一生命与体力系统（Vitals System）实现文档](./docs/vitals_system.md) | 纯 C# `VitalStat` / `HealthModel` / `StaminaModel` 三层解耦架构、幽灵血条 HUD 与测试验证 |
| [生命系统总体设计文档](./docs/health_system_design.md) | 轻生存叙事反馈设计、敌人攻击/摔落/环境伤害规则、立绘表情联动与存档边界 |
| [背包与物品系统设计文档](./docs/inventory_system_design.md) | 24 格格子背包数据模型、堆叠/唯一性规则、防误触输入锁与可阅读文档契约 |
| [角色脚步声系统设计文档](./docs/footstep_system_design.md) | 动画事件优先 + 位移步长兜底的双模式脚步声、三层地面材质解析与随机防重复音高池 |
| [大世界流式加载与性能优化架构设计文档](./docs/world_streaming_and_optimization.md) | 遮挡剔除、异步 Chunk 预加载/卸载、浓雾短视距裁剪与 `Terrain3D` 林木碰撞体池化架构 |

---

## 精选代码样例（`samples/`）

查看完整目录与说明：[**`samples/README.md`**](./samples/README.md)

- **渲染着色器**：[`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) · [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader)
- **物理与越肩相机**：[`spring_bone_simulator_3d.gd`](./samples/physics_and_camera/spring_bone_simulator_3d.gd) · [`ots_camera_excerpt.gd`](./samples/physics_and_camera/ots_camera_excerpt.gd)
- **维生系统纯 C# 领域层**：[`VitalStat.cs`](./samples/vitals_architecture/VitalStat.cs) · [`VitalsModel.cs`](./samples/vitals_architecture/VitalsModel.cs) · [`HealthModel.cs`](./samples/vitals_architecture/HealthModel.cs) · [`StaminaModel.cs`](./samples/vitals_architecture/StaminaModel.cs) · [`IDamageModifier.cs`](./samples/vitals_architecture/IDamageModifier.cs)（含全套状态/契约/快照定义）
- **背包系统领域层**：[`Inventory.cs`](./samples/inventory_architecture/Inventory.cs) · [`InventorySlot.cs`](./samples/inventory_architecture/InventorySlot.cs) · [`ItemDefinition.cs`](./samples/inventory_architecture/ItemDefinition.cs)
- **大世界流式加载与碰撞体池**：[`WorldChunkManager.cs`](./samples/world_streaming/WorldChunkManager.cs) · [`TerrainTreeCollider_Excerpt.cs`](./samples/world_streaming/TerrainTreeCollider_Excerpt.cs)

---

## 许可说明（License）

- `samples/` 目录下的样例代码采用 **MIT License** 开源，可供学习与参考；
- `media/` 中的视觉展示素材、完整项目源码与私有美术/音频资产保留所有权利（All Rights Reserved）。详见 [`LICENSE`](./LICENSE)。
