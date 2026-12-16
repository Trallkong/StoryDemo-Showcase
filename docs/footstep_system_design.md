# 脚步系统设计稿

> 状态：设计基准（尚未实现，2026-12-09）。
>
> 适用环境：Godot 4.8-beta5 .NET / C#，Jolt Physics，主场景 `scene/maps/world.tscn`。

## 1. 目标与范围

为第三人称/第一人称可切换角色（当前为 `Aila` 与 `LittleA`，均继承自 `Player`）提供一套材质感知、步频同步的脚步音效系统，优先保证“不同材质表面脚步声准确切换”与“角色移动步频与音频周期严格同步”，同时兼顾有骨骼动画角色与无骨骼原型角色。

**MVP 包含：**

- 多材质表面识别（支持室外泥土、室内砖石、木板、金属、草地、水面等）
- 4 级材质识别回退链（显式标记 → 节点 Group → 材质资源映射 → 默认兜底）
- 统一的步态相位时钟（支持 `AnimationTree` 动画同步驱动与位移/速度驱动回退）
- 双音频同步模式：
  - **单步切片模式（One-Shot Pool）**：按步态相位精准触发，左右脚双声道交替，防重复洗牌
  - **循环音轨同步模式（Loop Sync）**：实时按步频与音频标称周期对齐播放速率与相位，支持跨材质同相位交叉淡化
- 起跳与落地音效（按着陆垂直速度映射轻/重落地）
- `SFX / Footsteps` 独立音频总线规划与防误触/急停边界处理

**MVP 不做：**

- 脚印贴花（Decal）与粒子扬尘/水花（二期通过订阅脚步事件扩展）
- 角色潜行/蹲伏/攀爬/游泳态（当前 `Player` 仅含走、跑、跳，状态接口预留扩展）
- 室内外动态声学遮挡/混响切换（MVP 仅预留 `Footsteps` 总线，二期接入 `Area3D` 混响区）
- 地形 Splatmap 权重采样（当前主世界为 `BoxMesh` 与 `CSGBox3D`，预留 `IFootstepSurfaceProvider` 接口）
- AI 听觉感知广播（二期通过 `StepTriggered` 事件广播）

## 2. 默认决策

| 项目 | 默认方案 | 说明 |
|---|---|---|
| 挂载方式 | 作为 `Player` 的子节点 `FootstepController (Node3D)` | 与 `JeepAudio` 一致，避免把音频与射线逻辑堆进 `Player.cs` |
| 主同步驱动 | 动画相位同步（`Aila`）/ 位移步长驱动（`LittleA`） | 自动检测角色是否有 `AnimationTree`，无动画自动回退 |
| 主音效形态 | 同时支持单步切片（默认推荐）与循环音轨同步 | 在每个 `FootstepSurfaceProfile` 中按材质独立配置，可混用 |
| 材质探测 | 脚底短射线 `RayCast3D`（排除玩家自身） | 兼容 `StaticBody3D`、`CSGBox3D` 与未来复杂几何体 |
| 材质绑定优先级 | 显式组件/Metadata > Group > 材质名映射 > Default | 零脚本即可用 Group 标注，特殊区域可用组件精确覆盖 |
| 播放器架构 | 左右脚双 `AudioStreamPlayer3D` + 可选双 Loop 播放器 | 防止快跑时截断上一步尾音，同时支持跨材质平滑交叉淡化 |
| 资源发现 | `FootstepSurfaceLibrary.tres` 显式引用所有 Profile | 避免导出构建时 `DirAccess` 扫不到未引用的 `.tres` |
| 音频总线 | `Master -> SFX -> Footsteps` | 便于统一音量控制，及 Loop 模式挂载 `AudioEffectPitchShift` |
| 命名规范 | C# 文件/类 PascalCase，全局命名空间；资源/目录 snake_case | 与现有 `script/inventory/`、`assets/audio/` 规范保持一致 |

## 3. 架构

```text
FootstepSurfaceLibrary (.tres)
  └─ SurfaceType ──► FootstepSurfaceProfile (.tres)
                           │
                           ▼
Player (CharacterBody3D) ──► FootstepController (Node3D, Y=0)
  ├─ Aila (AnimationTree)      ├─ SurfaceDetector（短射线 + 4 级解析）
  └─ LittleA (无动画回退)      ├─ GaitPhaseClock（步态相位 φ 与步频 f_step）
                               ├─ OneShotRig（LeftFoot / RightFoot 交替）
                               ├─ LoopSyncRig（LoopA / LoopB 同相淡化）
                               └─ event StepTriggered(surface, foot, intensity)
```

分层职责：

- **数据定义层**：`FootstepSurfaceType`、`FootstepPlaybackMode`、`FootstepSurfaceProfile`、`FootstepSurfaceLibrary`，纯配置资源，不含运行时状态。
- **材质解析层**：`FootstepSurfaceTag`（场景标注节点）与 `FootstepSurfaceResolver`（纯逻辑解析器），负责将命中碰撞体解析为 `FootstepSurfaceType`。
- **步态时钟层**：`GaitPhaseClock`（纯 C# 类，不依赖节点），根据动画混合权重或水平移速输出归一化相位 $\phi \in [0, 1)$、实时步频 $f_{\text{step}}$（步/秒）以及左/右脚触发事件。
- **播放控制层**：`FootstepController`，持有 `RayCast3D` 与 `AudioStreamPlayer3D`，衔接父节点 `Player`、材质解析与双模式音频播放，并对外发布 `StepTriggered` 事件供二期特效/脚印订阅。

建议文件落点（仅规划，当前不创建）：

```text
script/audio/footstep/FootstepSurfaceType.cs        # 材质枚举
script/audio/footstep/FootstepSurfaceProfile.cs     # Resource：单材质音效与周期参数
script/audio/footstep/FootstepSurfaceLibrary.cs     # Resource：材质总表与材质名规则
script/audio/footstep/FootstepSurfaceTag.cs         # Node：场景显式材质标记
script/audio/footstep/FootstepSurfaceResolver.cs    # 4 级材质识别逻辑
script/audio/footstep/GaitPhaseClock.cs             # 纯 C# 步态相位与步频计算
script/audio/footstep/FootstepController.cs         # Node3D：挂载在 Player 下的主控制器

assets/audio/footsteps/default_footstep_library.tres
assets/audio/footsteps/profiles/surface_default.tres
assets/audio/footsteps/profiles/surface_dirt.tres
assets/audio/footsteps/profiles/surface_stone.tres
assets/audio/footsteps/profiles/surface_wood.tres
assets/audio/footsteps/profiles/surface_metal.tres
assets/audio/footsteps/dirt/*.wav
assets/audio/footsteps/stone/*.wav
assets/audio/footsteps/wood/*.wav
assets/audio/footsteps/metal/*.wav
```

## 4. 数据契约

### 4.1 FootstepSurfaceType（枚举）

```csharp
public enum FootstepSurfaceType
{
    Default = 0,
    Dirt = 1,
    Grass = 2,
    Stone = 3,
    Wood = 4,
    Metal = 5,
    Water = 6,
}
```

### 4.2 FootstepPlaybackMode（枚举）

```csharp
public enum FootstepPlaybackMode
{
    OneShotPool = 0,   // 单步切片随机池（默认推荐）
    LoopCycleSync = 1, // 循环音轨按步频周期同步
}
```

### 4.3 FootstepSurfaceProfile（Resource）

| 字段 | 类型 | 默认值 | 说明 |
|---|---|---|---|
| `SurfaceType` | `FootstepSurfaceType` | `Default` | 对应地表材质类型 |
| `PlaybackMode` | `FootstepPlaybackMode` | `OneShotPool` | 本材质采用的音频同步模式 |
| `WalkStreams` | `AudioStream[]` | 空 | 单步模式：行走单步素材池（建议 4~8 个） |
| `RunStreams` | `AudioStream[]` | 空 | 单步模式：奔跑单步素材池（为空时回退 `WalkStreams`） |
| `LandStreams` | `AudioStream[]` | 空 | 落地单次素材池（为空时回退 `RunStreams` / `WalkStreams`） |
| `JumpStreams` | `AudioStream[]` | 空 | 起跳轻音素材池（可空，为空时不播起跳音） |
| `WalkLoopStream` | `AudioStream?` | `null` | 循环模式：行走无缝循环音频 |
| `WalkLoopSteps` | `int` | `4` | `WalkLoopStream` 一个完整循环内包含的步数 $N$ |
| `RunLoopStream` | `AudioStream?` | `null` | 循环模式：奔跑无缝循环音频（可空，为空时复用行走循环） |
| `RunLoopSteps` | `int` | `4` | `RunLoopStream` 一个完整循环内包含的步数 $N$ |
| `WalkVolumeDb` | `float` | `-6.0f` | 行走基准音量（dB） |
| `RunVolumeDb` | `float` | `0.0f` | 奔跑基准音量（dB） |
| `LandMinVolumeDb` | `float` | `-10.0f` | 轻落地音量（dB） |
| `LandMaxVolumeDb` | `float` | `2.0f` | 重落地音量（dB） |
| `PitchJitter` | `float` | `0.05f` | 单步模式音高随机抖动幅度（±5%） |
| `MinPitchScale` | `float` | `0.75f` | 循环模式允许的最小播放速率 |
| `MaxPitchScale` | `float` | `1.45f` | 循环模式允许的最大播放速率 |

### 4.4 FootstepSurfaceLibrary（Resource）

| 字段 | 类型 | 说明 |
|---|---|---|
| `DefaultProfile` | `FootstepSurfaceProfile` | 兜底配置，找不到匹配时使用 |
| `Profiles` | `FootstepSurfaceProfile[]` | 显式引用的全部材质配置，启动时构建 `Dictionary<FootstepSurfaceType, FootstepSurfaceProfile>` |
| `MaterialNameRules` | `FootstepMaterialRule[]` | 材质路径/名称关键字到 `FootstepSurfaceType` 的映射规则（如 `"ground"` → `Dirt`，`"brick"` → `Stone`，`"metal"` → `Metal`） |

启动校验：若 `DefaultProfile == null` 或 `Profiles` 中存在重复 `SurfaceType`，开发期通过 `GD.PushError` 提示，运行时保留首条有效配置并安全降级。

### 4.5 FootstepSurfaceTag（Node）

挂在任意碰撞体（`StaticBody3D`、`CSGShape3D`、`Area3D`）或其直接父节点上：

- `[Export] public FootstepSurfaceType Surface { get; set; } = FootstepSurfaceType.Default;`
- `[Export] public int Priority { get; set; } = 0;`（预留：多个区域重叠时取高优先级，如室外地面上的浅水区/地毯）

## 5. 核心机制详细设计

### 5.1 4 级材质识别策略

射线配置：
- 起点：`FootstepController.GlobalPosition + Vector3.Up * 0.25f`
- 终点：`FootstepController.GlobalPosition + Vector3.Down * 0.35f`（总长 `0.6m`，兼顾下坡与台阶边缘）
- 碰撞掩码：仅检测环境/地面层，显式调用 `AddException(player)` 排除玩家自身。

解析优先级（命中碰撞体 `collider` 后按序检查，命中即返回）：

1. **L1 显式标记**：检查 `collider` 自身或其子节点/直接父节点是否包含 `FootstepSurfaceTag`，或 `collider.HasMeta("footstep_surface")`。
2. **L2 节点分组（Group）**：检查 `collider` 是否属于约定 Group：
   - `surface_dirt`、`surface_grass`、`surface_stone`、`surface_wood`、`surface_metal`、`surface_water`
3. **L3 材质资源自动匹配**：在 `collider` 及其子节点中查找首个 `MeshInstance3D` 或 `CSGShape3D`，按 `MaterialOverride` → `Mesh.SurfaceGetMaterial(0)` 读取材质的 `ResourcePath` 与 `ResourceName`（转小写），与 `FootstepSurfaceLibrary.MaterialNameRules` 做子串匹配并按 `InstanceId` 缓存结果，避免每步重复遍历节点树。
4. **L4 默认兜底**：返回 `FootstepSurfaceType.Default`。

> 缓存策略：对 `StaticBody3D` 的材质识别结果按 `ulong InstanceId` 缓存（静态地面材质运行期不变）；若碰撞体带 `FootstepSurfaceTag` 且标记为动态，则跳过缓存。

### 5.2 步态相位时钟（驱动层）

定义归一化步态相位 $\phi \in [0, 1)$，代表一次完整的“左脚 + 右脚”步态周期：
- $\phi$ 跨过 `LeftFootPhase`（默认 `0.25`）→ 触发 **左脚** 触地事件
- $\phi$ 跨过 `RightFootPhase`（默认 `0.75`）→ 触发 **右脚** 触地事件

#### 驱动模式 A：动画相位同步（用于 `Aila` 等带 `AnimationTree` 角色）

当前 `Aila` 的 `AnimationTree` 使用 `AnimationNodeBlendSpace1D`（`Idle_A` @ `0.0`、`Walk_Formal` @ `0.5`、`Run_Female` @ `1.0`）。直接在 `Walk` 和 `Run` 动画里各加 Call Method Track 会在 `0.5 ~ 1.0` 混合过渡时产生双响与节拍错乱，因此采用**混合周期插值 + 相位锁相**：

1. 初始化时从 `AnimationPlayer` 自动读取 `Walk_Formal` 周期 $T_{\text{walk}}$ 与 `Run_Female` 周期 $T_{\text{run}}$（也可在 Inspector 手动覆盖）。
2. 每物理帧根据当前 `_locomotionBlend`（`0..1`）计算有效步态周期：
   - 行走区（$b \le 0.5$）：$T_{\text{cycle}} = T_{\text{walk}}$
   - 走跑混合区（$0.5 < b \le 1.0$）：令 $t = (b - 0.5) / 0.5$，插值步频而非周期（避免非线性漂移）：
     $$f_{\text{step}} = \text{lerp}\left(\frac{2}{T_{\text{walk}}},\; \frac{2}{T_{\text{run}}},\; t\right) \times \text{animTimeScale}$$
3. 推进相位：
   $$\Delta\phi = \frac{f_{\text{step}}}{2} \cdot \Delta t, \quad \phi \leftarrow (\phi + \Delta\phi) \bmod 1$$
4. **消除滑步（可选增强）**：在 `Aila` 的 `BlendTree` 中于 `StateMachine` 后串入 `TimeScale` 节点，当实际水平速度与目标动画参考速度有偏差时微调 `animTimeScale`，即可保证 **移动速度 ↔ 动画步伐 ↔ 音频周期** 三者严格同步。

#### 驱动模式 B：位移/速度驱动（用于 `LittleA` 等无骨骼角色）

当 `FootstepController` 未绑定 `AnimationTree` 时自动启用：

1. 根据当前水平速度 $v_{\text{horiz}}$ 在 `WalkStrideLength`（默认 `0.75m`）与 `RunStrideLength`（默认 `1.35m`）之间插值得到当前步长 $L_{\text{stride}}$。
2. 计算实时步频并推进相位：
   $$f_{\text{step}} = \frac{v_{\text{horiz}}}{L_{\text{stride}}}, \quad \Delta\phi = \frac{f_{\text{step}}}{2} \cdot \Delta t$$

### 5.3 音频周期同步（输出层）

#### 模式 1：单步切片同步（`OneShotPool`，推荐主用）

- **精准节拍**：当 `GaitPhaseClock` 检测到 $\phi$ 跨过左/右脚触地阈值时，执行一次 `PlayOneShotStep(footSide, speedRatio)`。
- **双播放器交替**：左脚使用 `LeftFootPlayer`，右脚使用 `RightFootPlayer`（均为 `AudioStreamPlayer3D`，`UnitSize = 3.0`，`MaxDistance = 20.0`），确保快跑时下一步不会截断上一步的残响尾音。
- **防重复洗牌（Shuffle Bag）**：每个材质池维护独立随机洗牌队列，队列耗尽时重新洗牌且保证新队首不等于上一次播放的索引，消除“机关枪效应”。
- **动态表现**：
  - 音量：`Mathf.Lerp(profile.WalkVolumeDb, profile.RunVolumeDb, runRatio)`
  - 音高：`1.0f + rand(-PitchJitter, +PitchJitter)`，随速度增加可叠加极轻微上扬（如 `+0.03 * runRatio`）增强轻快感。

#### 模式 2：循环音轨周期同步（`LoopCycleSync`）

适用于连续录制的无缝循环脚步音频（例如一段包含 $N$ 步、总时长 $T_{\text{audio}}$ 秒的循环素材）：

1. **音频标称步频**：
   $$f_0 = \frac{N}{T_{\text{audio}}}$$
2. **实时周期同步**：每帧根据步态时钟输出的 $f_{\text{step}}$ 更新播放器 `PitchScale`：
   $$\text{pitchScale} = \text{clamp}\left(\frac{f_{\text{step}}}{f_0},\; \text{MinPitchScale},\; \text{MaxPitchScale}\right)$$
   当且仅当 $\text{pitchScale} = f_{\text{step}} / f_0$ 时，音频播放完 1 个循环（$N$ 步）耗时恰好等于角色迈出 $N$ 步的时间，实现**步频与音频周期严格锁相**。
3. **起播与跨材质同相位对齐**：
   - 起步时，计算播放头偏移 `startPos = (phase % (1.0f / (N / 2.0f))) * ...`（具体为将当前步态周期映射到循环音频对应步的起始位置 `Play(fromPosition)`），避免起步半拍错位。
   - 角色从一种材质走到另一种材质时，使用 `LoopPlayerA` 与 `LoopPlayerB` 在 `80~120ms` 内交叉淡化，新播放器以**当前归一化相位对应的秒数**起播，保证切换材质时节奏不断拍。
4. **变速不变调补偿（可选）**：
   - 优先推荐为同一材质分别提供 `WalkLoopStream`（慢速录制）与 `RunLoopStream`（快速录制），在走/跑过渡区交叉淡化，将单个音轨的变速范围控制在 ±15% 以内（音质最自然、无额外 CPU 开销）。
   - 若单段循环音频需覆盖大范围变速（超过 ±20%），可在 `Footsteps` 总线上挂载 `AudioEffectPitchShift`，每帧设置 `PitchScale = 1.0f / playerPitchScale` 实现变速不变调。

### 5.4 起跳、落地与边界条件

| 场景 | 处理逻辑 |
|---|---|
| 起跳（`wasOnFloor && !isOnFloor && Velocity.Y > 0.5f`） | 探测起跳前最后材质，若 `JumpStreams` 非空则播放轻起跳音；暂停步态相位推进 |
| 落地（`!wasOnFloor && isOnFloor`） | 记录离地期间最大下落速度 `peakFallSpeed`（或着陆前一帧 `-lastVelocityY`）；若高于 `MinLandSpeed`（默认 `1.5 m/s`），按速度映射到 `[LandMinVolumeDb, LandMaxVolumeDb]` 播放 `LandStreams`，并重置相位到下一起步前的安全区间，防止落地瞬间紧接触发一步 |
| 急停 / 原地微动 | 当 `horizontalSpeed < MinMoveSpeed`（默认 `0.15 m/s`）或 `InputLock.Instance.IsLocked()` 时冻结相位，Loop 模式在 `80ms` 内淡出静音 |
| 防连响（Debounce） | 维护 `MinStepInterval`（默认 `0.16s`），任意两次单步触发间隔不得小于该值，防止斜坡抖动或快速点按 WASD 产生高频杂音 |
| 离地斜坡容差 | 射线长度 `0.6m` 覆盖轻微贴地抖动；若射线未命中则沿用上一有效材质 |

## 6. 现有代码与场景接入点

### 6.1 脚本最小改动

- `players/Player.cs`
  - 暴露只读属性：`public float HorizontalSpeed { get; private set; }`、`public bool IsSprinting { get; private set; }`，供 `FootstepController` 直接读取，不把音频依赖引入 `Player`。
- `players/aila/Aila.cs`
  - 暴露只读属性：`public float LocomotionBlend => _locomotionBlend;` 与已有 `AnimationTree` 引用，供 `FootstepController` 读取混合权重与动画周期。

### 6.2 场景节点接入

- `players/aila/aila.tscn`：挂载 `FootstepController` 子节点，绑定 `default_footstep_library.tres`，自动关联 `Aila_Skin/AnimationTree`。
- `players/little_a/little_a.tscn`：挂载 `FootstepController` 子节点，绑定同一份 `default_footstep_library.tres`，自动以位移步长模式运行。
- `scene/maps/world.tscn`：给 `Floor` 添加 Group `surface_dirt`（同时 L3 规则 `ground002 -> Dirt` 也能自动识别）。
- `scene/house.tscn`：给 `Body` 添加 Group `surface_stone`（L3 规则 `bricks066 -> Stone` 同样匹配）。
- `default_bus_layout.tres`：新增 `SFX` 总线及子总线 `Footsteps`。

## 7. 音频资产与制作规范

- **格式与采样率**：
  - 单步切片：单声道 WAV（44.1kHz 或 48kHz，16-bit），便于 3D 空间化定位；音频头部裁剪至发声点前 `<= 5ms`，避免触发延迟感。
  - 循环音轨：单声道无缝循环 WAV，导入时开启 `Loop`，并确保每步间隔均匀、首尾过零点衔接无爆音；命名中标明步数或 BPM 方便配置 `WalkLoopSteps` / `RunLoopSteps`。
- **命名约定**：
  - 单步：`sfx_footstep_<surface>_<action>_<01..06>.wav`（如 `sfx_footstep_dirt_walk_01.wav`、`sfx_footstep_stone_land_01.wav`）
  - 循环：`sfx_footstep_<surface>_<action>_loop.wav`
- **开发期占位策略**：在正式录音资产到位前，可用简单合成脚本（类似 `tools/audio/build_jeep_audio.py` 思路）或临时短音频生成不同频段特征的占位 WAV（泥土低沉噪声、砖石清脆短脉冲、木板中低频共振、金属高频谐波），方便开发阶段直观验证材质切换与步频同步。

## 8. 实施路线与验收清单

### 实施阶段

1. **阶段 1 — 核心骨架与数据资源**：实现 `FootstepSurfaceType`、`FootstepSurfaceProfile`、`FootstepSurfaceLibrary`、`FootstepSurfaceTag`、`FootstepSurfaceResolver` 与 `GaitPhaseClock`。
2. **阶段 2 — 控制器与音频总线**：实现 `FootstepController`（含 `OneShotPool` 与 `LoopCycleSync` 双模式、起跳/落地处理），配置 `SFX / Footsteps` 总线。
3. **阶段 3 — 角色与场景接入**：轻量扩展 `Player.cs` / `Aila.cs`，挂入 `aila.tscn` 与 `little_a.tscn`，标注 `world.tscn` 与 `house.tscn` 地面并接入占位音效。
4. **阶段 4 — 校准与验证**：在编辑器中校准 `Aila` 的 `Walk_Formal` / `Run_Female` 触地相位，验证室外 ↔ 室内材质切换与走/跑/跳/急停表现。

### 验收清单

- [ ] `dotnet build StoryDemo.sln` 编译通过，无新增警告或错误。
- [ ] `Aila` 在 `world.tscn` 室外 `Floor`（泥土）走到 `House` 室内（砖石）时，脚步声即时且准确切换。
- [ ] `Aila` 慢走、快跑及走跑过渡时，脚步声与脚掌触地动作视觉同步，无双响或明显滑拍。
- [ ] `LoopCycleSync` 模式下，修改 `WalkSpeed` / `RunSpeed` 时，循环音频周期随步频平滑对齐，切换材质不断拍。
- [ ] `LittleA`（无骨骼）在同一场景行走、奔跑、跳跃时脚步正常触发。
- [ ] 原地轻点方向键、打开背包/文档（`InputLock` 锁定）时不误触发脚步声。
- [ ] 跳跃起跳与不同高度落地有明显轻重区分，落地瞬间不与第一步重叠加响。
