# 大世界流式加载与性能优化架构设计文档

> 适用环境：Godot 4.8-beta5 .NET / C# + Jolt Physics + Terrain3D + Sky3D

本文档记录项目在 3D 开放探索场景中采用的**“关卡结构与性能优化协同设计”**方案，以及已落地的核心实现组件：基于后台线程的线性区块流式加载器与基于空间分块对象池的林木碰撞体管理器。

---

## 相关展示样例

| 模块 | 展示文件 | 核心机制 |
| :--- | :--- | :--- |
| **线性区块流式管理器** | [`samples/world_streaming/WorldChunkManager.cs`](../samples/world_streaming/WorldChunkManager.cs) | `ResourceLoader.LoadThreadedRequest` 异步预加载、场景缓存、延迟挂载与显式卸载 |
| **地形林木碰撞体池** | [`samples/world_streaming/TerrainTreeCollider_Excerpt.cs`](../samples/world_streaming/TerrainTreeCollider_Excerpt.cs) | 针对 `Terrain3D` `MultiMesh` 实例化树木的 32×32 空间细胞查询与有界 `StaticBody3D` 对象池 |

---

## 1. 核心设计理念：把优化做成环境规则

传统开放大世界往往先搭建完整地图，再事后“打补丁”裁剪 Draw Call 与内存。本项目在场景划分初期即把**遮挡剔除、短视距雾效裁剪、LOD / MultiMesh 实例化、AI 距离休眠与线性 Chunk 流式加载**映射为合理的空间与气象设计：

```mermaid
flowchart LR
    Z1["Zone 1: 封闭建筑与围合院落<br/>(遮挡剔除 + 异步预加载窗口)"] --> Z2["Zone 2: 浓雾针叶林区<br/>(短视距裁剪 + MultiMesh + 池化碰撞体)"]
    Z2 --> Z3["Zone 3: 山林公路走廊<br/>(线性 Chunk 窗口 + 过场卸载旧区块)"]
```

---

## 2. 分区架构与性能预算控制

### 2.1 Zone 1：封闭室内与围合院落——遮挡剔除与异步预加载窗口

- **空间布局与渲染红利**：
  - 高墙、封闭室内结构与 `LightmapGI` 烘焙光照天然阻断玩家对外部远景的视线，配合 Godot 遮挡剔除（Occlusion Culling）大幅削减院外林区几何体与着色器开销。
- **零卡顿预加载窗口**：
  - 玩家在初始封闭区域进行探索、交互与系统教学的 1~2 分钟，恰好作为后台异步加载下一区块（Zone 2）的安全缓冲期。
  - 通过 [`WorldChunkManager.PreloadChunk`](../samples/world_streaming/WorldChunkManager.cs) 发起 `ResourceLoader.LoadThreadedRequest`，在 `_Process` 中轮询 `LoadThreadedGetStatus`，加载完成后先缓存 `PackedScene`（`_cachedScenes`），直到真正跨越区域边界时再执行 `Instantiate()` 与 `AddChild()`，避免推门瞬间的主线程 I/O 卡顿。

---

### 2.2 Zone 2：浓雾针叶林区——短视距裁剪、MultiMesh 实例化与碰撞体池化

#### (1) 雾效掩盖 + 短视距裁剪
- **机制**：在高浓度体积/距离雾环境中，合法缩短 `Camera3D.Far` 远裁剪面，并同步收紧 `DirectionalLight3D` 的阴影最大距离（Shadow Max Distance），成倍降低远景几何体与阴影贴图的 Overdraw。

#### (2) 单生态资产复用 + LOD + MultiMesh
- **机制**：寒带林区由少数几种针叶树与枯树原型组成，配合自定义多级 LOD（`tree_lod`）与 `Terrain3D` 实例化系统批量渲染，将材质种类、显存占用与 Draw Call 控制在极低水平。

#### (3) `Terrain3D` `MultiMesh` 碰撞体池化（核心落地）
- **痛点**：`Terrain3D` 使用 `MultiMesh` 批量绘制成千上万棵树木，性能极高，但**不会自动为每棵树生成物理碰撞体**；若全图实例化数千个 `StaticBody3D`，Jolt 物理世界广播阶段（Broadphase）与节点树开销会急剧膨胀。
- **解法**（见 [`TerrainTreeCollider_Excerpt.cs`](../samples/world_streaming/TerrainTreeCollider_Excerpt.cs)）：
  1. **双门槛节流**：`_PhysicsProcess` 中结合 `PollIntervalSeconds`（默认 `0.2s`）与玩家水平位移阈值 `UpdateMoveThreshold`（默认 `2.0m`），角色静止或微调站位时零空间查询开销。
  2. **区域 + 32×32 网格两级空间裁剪**：仅遍历玩家 `ActivationRadius`（默认 `30m`）覆盖到的 `Terrain3D` Region 与 `32×32` 顶点 Cell，不遍历全图实例。
  3. **有界对象池与距离排序**：将候选树干按水平平方距离排序，仅保留最近的 `MaxActiveColliders`（默认 `128`）棵树，复用预先创建的 `StaticBody3D + CylinderShape3D` 池条目；当树干半径/高度变化小于 `0.001` 时跳过形状属性写入，减少物理服务端状态震荡。

#### (4) AI 距离休眠机制
- **机制**：超出玩家周边交互半径的游荡实体关闭寻路、骨骼动画评估与复杂物理检测，仅保留轻量距离触发器；进入近距离感知半径后再局部唤醒并恢复常规 Tick 频率。

---

### 2.3 Zone 3：林间公路走廊——线性流式窗口与资源卸载

- **伪开放、真线性走廊**：
  - 借助山体地形边界、路障与浓雾边界将大范围探索约束为可预测的半线性走廊。任何时刻内存中只需常驻当前区块及其前后各 1~2 个相邻区块。
- **过场掩盖卸载**：
  - 当玩家跨入新区域边界或过渡走廊时，调用 [`WorldChunkManager.UnloadChunk`](../samples/world_streaming/WorldChunkManager.cs) 清理 `_cachedScenes`、取消挂起加载并对旧区块实例执行 `QueueFree()`，并发出 `ChunkUnloaded` 信号，确保内存占用随流程推进平稳回收。
- **音频池精简**：
  - 载具驾驶阶段集中管理引擎循环音、环境风声与局部触发语音，避免全图常驻过多 3D 音频节点。

---

## 3. 优化手段与展示模块对照表

| 场景分区 | 环境/设计策略 | 对应技术优化手段 | 关联展示样例 / 模块 |
| :--- | :--- | :--- | :--- |
| **Zone 1：封闭室内/院落** | 围墙隔断视线 + 初始探索缓冲 | 遮挡剔除（Occlusion Culling）+ 后台线程预加载 | [`WorldChunkManager.cs`](../samples/world_streaming/WorldChunkManager.cs) |
| **Zone 2：浓雾林区** | 浓雾限制能见度（30~40m） | 缩短 `Camera3D.Far` + 阴影最大距离裁剪 | 场景环境配置（私有工程） |
| **Zone 2：浓雾林区** | 针叶树与枯树高密度分布 | 资产复用 + LOD + `Terrain3D` `MultiMesh` 实例化 | 树木 LOD 与林地工具（私有工程） |
| **Zone 2：浓雾林区** | 高密度树木近身树干碰撞 | 32×32 空间分块裁剪 + 有界 `StaticBody3D` 对象池 | [`TerrainTreeCollider_Excerpt.cs`](../samples/world_streaming/TerrainTreeCollider_Excerpt.cs) |
| **Zone 2：浓雾林区** | 远距离敌人静态潜伏 | AI 距离休眠池与局部 Tick 降频 | 敌人控制器（私有工程） |
| **Zone 3：公路走廊** | 地形约束形成半线性通路 | 线性 Chunk 窗口流式加载 + 显式 `UnloadChunk` 回收 | [`WorldChunkManager.cs`](../samples/world_streaming/WorldChunkManager.cs) |
