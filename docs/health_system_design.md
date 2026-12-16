# 生命值系统设计稿

> 状态：设计基准（尚未实现，2026-12-15）。
>
> 适用环境：Godot 4.8-beta5 .NET / C#，Jolt Physics，主场景 `scene/maps/world.tscn`。

## 1. 目标与范围

服务主探索场景（[`world_streaming_and_optimization.md`](./world_streaming_and_optimization.md)）多阶段流程的生命值与伤害反馈系统：覆盖封闭休整区物资搜集、迷雾林区被敌对单位追击受创、以及环境危险区持续掉血与突围，提供**轻生存、重叙事反馈、组件化可复用**的生命值闭环。

**MVP 包含：**

- 纯 C# 生命值模型 `HealthModel`（无节点依赖、C# `event` 驱动、支持快照与恢复）
- 可复用节点组件 `HealthComponent`（挂载在 `Player` 下，未来也可复用到 `Zombie` 与载具）
- 统一受击协议 `IDamageable` + `DamageInfo` / `DamageResult`（含伤害类型、击退方向、受击无敌帧）
- `Zombie` 近战攻击、目标死亡归位与可选受击扩展（作为首个可直接游玩验证的伤害闭环）
- 与左下角 `AvatarHud` / `AvatarRig2D` 融合的状态表现（血条、受击惊呼、濒危喘息与基础表情优先级、全屏受击红闪/濒危暗角）
- 恢复与环境伤害接入：`InventoryUi` 消耗品右键“使用”回血、`Bed` 休息回血、`FallDamageMonitor` 摔落伤害、`HazardZone` 区域持续掉血
- 死亡流程（`InputLock` 锁控、模态界面强制关闭、`DeathScreenUi` 与检查点重生）
- `DebugOverlay` 生命值实时显示与受击/治疗测试快捷键

**MVP 不做：**

- RPG 数值体系（护甲、抗性、暴击、等级成长、伤害数字飘字）
- 独立体力（Stamina）/ 饥饿 / 理智等多维生存条（如需体力条可作为后续独立模块或二期扩展）
- 复杂状态机（流血、中毒、骨折、部位受伤倍率；浓雾持续掉血仅由 `HazardZone` 覆盖区域周期结算）
- 复杂战斗系统（格挡、翻滚、近战武器连段；当前第二幕以潜行躲避和冲刺拉扯为主）

## 2. 默认决策

| 项目 | 默认方案 | 说明 |
|---|---|---|
| 架构形态 | 组件化 `HealthComponent`（挂在实体下）+ `PlayerManager` 全局玩家入口 | 生命值属于“实体”而非全局单例；`Zombie` 与未来敌人可直接复用同一组件，UI/背包/存档通过 `PlayerManager` 获取玩家血量 |
| 模型与事件 | 纯 C# `HealthModel` + C# `event` | 与 `Inventory` 一致，脱离场景树即可单元测试；如未来需要 GDScript 监听，仅在 `HealthComponent` 节点上转发 `[Signal]` |
| 数值类型 | 内部 `float`（默认 `MaxHealth = 100f`），UI 整数显示存活时 `Mathf.CeilToInt` | `float` 便于线性摔落与浓雾周期伤害计算；向上取整避免 `0.4 HP` 显示成 `0` 却未死亡 |
| 受击无敌帧 | 默认 `0.8s`（对 `Melee` / `Generic` 生效） | 防止 `Zombie` 贴脸每物理帧连咬瞬秒玩家；`FogHazard`、`Fall`、`KillZone` 可设 `BypassInvulnerability = true` |
| 回血机制 | 不自动回满；通过消耗品（`ItemCategory.Consumable`）与 `Bed` 休息恢复 | 维持第二、三幕的资源紧迫感，让背包消耗品拥有明确用途 |
| 状态分档 | `Healthy (>60%)` / `Injured (30%~60%)` / `Critical (1%~30%)` / `Dead (0%)` | 驱动血条配色、头像基础表情、呼吸频率与屏幕暗角，减少玩家盯数字的负担 |
| 死亡与重生 | 默认检查点复活（传送回检查点 + `Revive()` + `1.5s` 出生无敌帧） | 保留当前背包与院落解锁进度；若未配置检查点或触发兜底按钮，则重载当前场景 |
| 命名规范 | C# 文件/类 PascalCase，全局命名空间；场景/资源/目录 snake_case | 与 `script/inventory/`、`docs/footstep_system_design.md` 规范一致 |

## 3. 架构

```text
HealthConfig (.tres)
       │
       ▼
HealthComponent (Node, 挂载于 Player / 可选 Zombie)
  ├── HealthModel（纯 C#：数值、状态档位、事件、Snapshot）
  ├── InvulnerabilityTimer（受击无敌帧）
  └── 实现 IDamageable.TryApplyDamage(in DamageInfo)

伤害与治疗输入源                         订阅与表现输出层
├─ Zombie (近战攻击/死亡脱战) ──┐          ┌─► AvatarHud / AvatarRig2D（表情与呼吸）
├─ FallDamageMonitor (摔落) ───┤          ├─► HealthHud（双层血条 + 受击/濒危暗角）
├─ HazardZone (浓雾/危险区) ───┼─────────►├─► DeathScreenUi（死亡遮罩 + 重生/重载）
├─ InventoryUi (消耗品使用) ───┤          ├─► InputLock（"Dead" 输入锁）
└─ Bed (休息恢复) ─────────────┘          └─► DebugOverlay / SaveManager（快照）
```

分层职责：

- **数据定义层**：`HealthState`、`DamageType`、`DamageRejectReason`、`DamageInfo`、`DamageResult`、`HealthSnapshot`、`HealthConfig`（`Resource`），纯数据契约与配置，不含运行时逻辑。
- **纯模型层**：`HealthModel`（普通 C# 类，不继承 `Node` / `RefCounted`），负责血量钳制、状态档位切换、事件派发与快照生成/恢复，可直接脱离 Godot 引擎运行单元测试。
- **组件与协议层**：`IDamageable`（统一受击接口）与 `HealthComponent`（`Node`），持有 `HealthModel` 实例，处理无敌帧计时、外部无敌开关、`HealthConfig` 装配及节点击退联动。
- **输入源层**：`Zombie`、`FallDamageMonitor`、`HazardZone`、`InventoryUi`、`Bed`，仅通过 `IDamageable` 或 `HealthComponent` 公开方法施加伤害或治疗，不直接修改模型数值。
- **表现与系统接入层**：`HealthHud`、`AvatarHud`、`DeathScreenUi`、`DebugOverlay`、`SaveManager`，通过 C# `event` 订阅状态变化并在 `_ExitTree` 退订。

建议文件落点（仅规划，当前不创建）：

```text
script/health/
├─ HealthState.cs               # enum: Healthy / Injured / Critical / Dead
├─ DamageType.cs                # enum: Generic / Melee / Fall / FogHazard / Impact / KillZone
├─ DamageRejectReason.cs        # enum: None / Dead / InvalidAmount / Invulnerable / ExternalInvulnerable
├─ DamageInfo.cs                # readonly record struct（伤害值、类型、来源、位置、击退、无视无敌帧）
├─ DamageResult.cs              # readonly record struct（生效标志、实际扣血、致死标志、拦截原因）
├─ HealthSnapshot.cs            # 存档快照 DTO（Version, CurrentHealth, MaxHealth）
├─ HealthConfig.cs              # [GlobalClass] Resource（最大生命、无敌帧、状态阈值）
├─ HealthModel.cs               # 纯 C# 核心模型（含 C# event）
├─ IDamageable.cs               # 统一受击接口
├─ HealthComponent.cs           # [GlobalClass] Node：包装模型、无敌帧与击退回调
├─ FallDamageMonitor.cs         # [GlobalClass] Node：挂在 Player 下，按着陆速度结算摔落伤害
├─ HazardZone.cs                # [GlobalClass] Area3D：区域周期伤害（第三幕磁暴浓雾）
└─ Checkpoint.cs                # [GlobalClass] Area3D：检查点注册与重生落点

scene/ui/health/
├─ health_hud.tscn              # 左下角血条 + 全屏受击红闪/濒危暗角
├─ HealthHud.cs
├─ death_screen_ui.tscn         # 死亡遮罩、检查点重生/重载场景按钮
└─ DeathScreenUi.cs

assets/health/
├─ player_health_config.tres    # Aila / LittleA 默认配置（100 HP, 0.8s 无敌帧）
└─ zombie_health_config.tres    # Zombie 可选配置（供后续反击/载具撞击）
```

## 4. 数据契约

### 4.1 枚举与值类型（纯 C#）

```csharp
using Godot;

public enum HealthState
{
    Healthy = 0,  // > InjuredThreshold (默认 > 60%)
    Injured = 1,  // > CriticalThreshold ~ InjuredThreshold (默认 30% ~ 60%)
    Critical = 2, // > 0% ~ CriticalThreshold (默认 1% ~ 30%)
    Dead = 3      // == 0%
}

public enum DamageType
{
    Generic = 0,
    Melee = 1,     // 僵尸近战抓咬
    Fall = 2,      // 高处摔落
    FogHazard = 3, // 第三幕磁暴/浓雾持续伤害
    Impact = 4,    // 载具或重物撞击
    KillZone = 5   // 坠崖/边界即死区
}

public enum DamageRejectReason
{
    None = 0,
    Dead = 1,
    InvalidAmount = 2,
    Invulnerable = 3,
    ExternalInvulnerable = 4
}

public readonly record struct DamageInfo(
    float Amount,
    DamageType Type = DamageType.Generic,
    Node Source = null,
    Vector3 HitPosition = default,
    Vector3 Knockback = default,
    bool BypassInvulnerability = false
);

public readonly record struct DamageResult(
    bool Applied,
    float ActualDamage,
    bool IsFatal,
    DamageRejectReason RejectReason = DamageRejectReason.None
)
{
    public static DamageResult Rejected(DamageRejectReason reason) =>
        new(false, 0f, false, reason);
}
```

### 4.2 `IDamageable` 与 `HealthConfig`

```csharp
public interface IDamageable
{
    bool IsAlive { get; }
    DamageResult TryApplyDamage(in DamageInfo info);
}

[GlobalClass]
public partial class HealthConfig : Resource
{
    [Export] public float MaxHealth = 100f;
    [Export] public float InitialHealth = 100f;
    [Export] public float InvulnerabilityDuration = 0.8f;
    [Export(PropertyHint.Range, "0.05,0.95,0.05")] public float InjuredThreshold = 0.6f;
    [Export(PropertyHint.Range, "0.05,0.90,0.05")] public float CriticalThreshold = 0.3f;
}
```

### 4.3 `HealthSnapshot`

```csharp
public sealed class HealthSnapshot
{
    public int Version { get; set; } = 1;
    public float CurrentHealth { get; set; }
    public float MaxHealth { get; set; }
}
```

### 4.4 `HealthModel`（纯 C# 模型）

`HealthModel` 与 `Inventory` 一样为普通 C# 类，不继承 `GodotObject`，仅依赖基础数值与 C# `event`：

| 成员 / 方法 / 事件 | 说明 |
|---|---|
| `CurrentHealth` / `MaxHealth` | 当前生命值与上限（`float`） |
| `NormalizedHealth` | 归一化比例 `MaxHealth > 0 ? CurrentHealth / MaxHealth : 0f` |
| `DisplayHealth` / `DisplayMaxHealth` | 整数展示值：`IsAlive ? Mathf.CeilToInt(CurrentHealth) : 0` |
| `IsAlive` / `IsFull` | `CurrentHealth > 0f` / `CurrentHealth >= MaxHealth` |
| `State` | 当前 `HealthState`（`Healthy` / `Injured` / `Critical` / `Dead`） |
| `ApplyDamage(in DamageInfo info)` | 扣血并钳制到 `[0, MaxHealth]`；非法值或已死亡返回 `Rejected`，不发事件 |
| `Heal(float amount)` | 治疗并钳制到 `[0, MaxHealth]`；死亡、非法值或已满血返回 `0f`，不发事件 |
| `SetMaxHealth(float newMax, bool keepRatio = false)` | 调整上限（`newMax <= 0` 忽略）；必要时钳制当前生命值并重算档位 |
| `Revive(float? health = null)` | 重置存活状态（默认满血，`health` 钳制到 `(0, MaxHealth]`），触发 `Revived` 与 `HealthChanged` |
| `CreateSnapshot()` / `Restore(HealthSnapshot)` | 存档边界；恢复坏数据时按第 8 节兜底并触发变化事件 |
| `event Action<float, float> HealthChanged` | 参数：`(currentHealth, maxHealth)` |
| `event Action<DamageInfo, float> Damaged` | 参数：`(info, actualDamage)` |
| `event Action<float> Healed` | 参数：`(actualHeal)` |
| `event Action<HealthState, HealthState> StateChanged` | 参数：`(previousState, currentState)` |
| `event Action<DamageInfo> Died` | 参数：`(lethalDamage)` |
| `event Action Revived` | 重生完成通知 |

### 4.5 变化通知：C# event 语义与退订规则

遵循 [inventory_system_design.md](./inventory_system_design.md) 第 4.4 节约定：

- **失败不触发**：`Amount <= 0`、`NaN` / `Infinity`、无敌帧拦截、死亡状态下尝试治疗或满血状态下尝试治疗，一律不改内部状态且不发任何事件。
- **生命周期管理**：`HealthComponent` 随所属实体（如 `Aila`、`Zombie`）进入/离开场景树；但跨实体订阅者（如 `DebugOverlay`、全局 `DeathScreenUi` 或 `HazardZone`）必须在 `_Ready` / `BodyEntered` 订阅并在 `_ExitTree` / `BodyExited` 严格退订，防止持已释放节点包装抛出 `ObjectDisposedException`。
- **GDScript 扩展边界**：不要让 `HealthModel` 继承 `Resource`（`Resource` 自带 `changed` 信号且需引擎运行时）。如果后续有 `.gd` 脚本需要监听，仅在 `HealthComponent`（`Node`）上声明 `[Signal]` 并在内部转发 `HealthModel` 事件。

### 4.6 `HealthComponent`（可挂载节点）

```csharp
[GlobalClass]
public partial class HealthComponent : Node, IDamageable
```

职责与公开接口：

- `[Export] public HealthConfig Config { get; set; }`（未指定时回退默认值：`MaxHealth = 100f`，`InvulnerabilityDuration = 0.8f`，`InjuredThreshold = 0.6f`，`CriticalThreshold = 0.3f`）
- `[Export] public bool Invulnerable { get; set; }`（外部无敌总开关，例如载具保护或过场演出）
- `HealthModel Model { get; }` 与只读快捷属性：`CurrentHealth`、`MaxHealth`、`NormalizedHealth`、`DisplayHealth`、`IsAlive`、`IsFull`、`State`、`IsInInvulnerabilityFrames`
- 转发 `Model` 的 6 个 C# `event`（与 `InventorySystem` 转发模式一致，便于订阅方无需缓存 `Model` 实例）
- `_Process(double delta)` 仅在 `_invulnerabilityRemaining > 0f` 时递减计时器，平时可通过 `SetProcess(false)` 零开销休眠
- `TryApplyDamage(in DamageInfo info)`：检查外部无敌与无敌帧后再调用 `Model.ApplyDamage`，生效后启动无敌帧并将非零水平击退转发给宿主（如 `Player.ApplyKnockback`）
- `Heal(float amount)`、`Revive(float? health = null)`、`GrantInvulnerability(float seconds)`、`CreateSnapshot()`、`Restore(HealthSnapshot)`

## 5. 核心规则与伤害结算管线

### 5.1 状态档位判定

设 `ratio = MaxHealth > 0f ? CurrentHealth / MaxHealth : 0f`：

- `CurrentHealth <= 0f` → `HealthState.Dead`
- `0f < ratio <= CriticalThreshold`（默认 `0.30f`）→ `HealthState.Critical`
- `CriticalThreshold < ratio <= InjuredThreshold`（默认 `0.60f`）→ `HealthState.Injured`
- `ratio > InjuredThreshold` → `HealthState.Healthy`

### 5.2 伤害结算顺序（`HealthComponent.TryApplyDamage`）

1. **数值校验**：若 `!float.IsFinite(info.Amount) || info.Amount <= 0f`，返回 `DamageResult.Rejected(DamageRejectReason.InvalidAmount)`。
2. **存活校验**：若 `!Model.IsAlive`，返回 `DamageResult.Rejected(DamageRejectReason.Dead)`。
3. **外部无敌校验**：若 `Invulnerable && info.Type != DamageType.KillZone`，返回 `DamageResult.Rejected(DamageRejectReason.ExternalInvulnerable)`（`KillZone` 如坠崖边界无视普通无敌）。
4. **受击无敌帧校验**：若 `_invulnerabilityRemaining > 0f && !info.BypassInvulnerability`，返回 `DamageResult.Rejected(DamageRejectReason.Invulnerable)`。
5. **模型扣血**：记录 `prevHealth` 与 `prevState`；`nextHealth = Mathf.Max(0f, prevHealth - info.Amount)`；`actualDamage = prevHealth - nextHealth`；更新 `State`。
6. **开启无敌帧**：若 `!info.BypassInvulnerability && Model.IsAlive && InvulnerabilityDuration > 0f`，设置 `_invulnerabilityRemaining = InvulnerabilityDuration` 并启用 `_Process`。
7. **击退转发**：若宿主要求击退且 `info.Knockback != Vector3.Zero && Model.IsAlive`，通知宿主执行水平击退。
8. **事件派发顺序**（严格固定，保证订阅方观察到的状态一致）：
   `Damaged(info, actualDamage)` → `HealthChanged(CurrentHealth, MaxHealth)` →（若档位变化）`StateChanged(prevState, State)` →（若归零）`Died(info)`。

### 5.3 治疗与显示规则

- **治疗校验**：`!IsAlive`、`!float.IsFinite(amount)`、`amount <= 0f` 或 `IsFull` 时，直接返回 `0f` 且不触发事件——保证背包消耗品在满血或死亡时不会被误消耗。
- **治疗事件顺序**：`Healed(actualHeal)` → `HealthChanged(CurrentHealth, MaxHealth)` →（若跨过阈值如 `Critical -> Injured`）`StateChanged(prevState, State)`。
- **UI 取整**：当 `IsAlive == true` 时，`DisplayHealth = Mathf.CeilToInt(CurrentHealth)`（至少为 `1`）；仅在 `Dead` 时显示 `0`。

## 6. 现有系统与新增实体的接入设计

### 6.1 `Zombie` 近战攻击与双向复用（首个可玩闭环）

结合已合入的 `scene/zombie/Zombie.cs`、`scene/zombie/zombie.tscn` 与 `scene/maps/world.tscn` 实际参数：

- **现有数值基准**：`Aila` 在 `world.tscn` 中 `WalkSpeed = 1.5`、`aila.tscn` 中 `RunSpeed = 3.5`；`Zombie` 在 `zombie.tscn` 中 `LeashRadius = 30.0`、`Speed = 3.0`，在 `world.tscn` 中 `StopDistance = 2.0`。这组数值天然形成**“步行会被追上挨打，按住 Shift 冲刺可以拉开身位并逃出 30m 仇恨圈”**的玩法节奏。
- **攻击行为补充**：当前 `Zombie` 追到 `StopDistance = 2.0` 后会停下静止，接入后在 `scene/zombie/Zombie.cs` 增加以下导出参数与攻击逻辑：
  - `[Export] public float AttackDamage = 20f;`（玩家满血可承受 5 次攻击，受击后有逃脱容错）
  - `[Export] public float AttackRange = 2.2f;`（**必须略大于 `StopDistance` 的 `2.0`**，否则僵尸在停步距离外永远摸不到玩家）
  - `[Export] public float AttackCooldown = 1.2f;`（略长于玩家 `0.8s` 无敌帧，形成清晰的受击节奏）
  - `[Export] public float AttackKnockback = 4.5f;`（沿僵尸指向玩家的水平方向施加轻微推开，防止双方碰撞胶囊卡死）
  - 在 `State.Chase` 下，每帧扣减 `_attackCooldownLeft`；当与 `_target` 水平距离 `<= AttackRange` 且 `_attackCooldownLeft <= 0f` 时，查找目标身上的 `IDamageable`（优先通过 `Player.Health` 或子节点的 `HealthComponent`）调用 `TryApplyDamage`，施加 `DamageType.Melee`。
- **目标死亡脱战与防守尸**：
  - 在 `OnNearZombie(Node3D body)` 中检查目标 `IDamageable.IsAlive`，玩家已死亡时不触发追击。
  - 在 `Zombie._PhysicsProcess` 的 `Chase` 退出条件中增加 `!IsTargetAlive()`：一旦玩家死亡，僵尸立即清空 `_target`、停止追击并切回 `State.Return` 返回出生点，避免复活时被僵尸堵在原地贴脸连咬。
- **反向复用 `HealthComponent`（可选但预留统一接口）**：
  - `zombie.tscn` 可按需挂接 `HealthComponent`（绑定 `zombie_health_config.tres`）并让 `Zombie` 实现 `IDamageable` 转发。
  - 当僵尸死亡（`Died`）时，关闭碰撞层或 `SetPhysicsProcess(false)`、禁用 `DetectArea` 监控并播放倒地占位表现，以便后续接入防身道具或第三幕吉普车撞击。
- **惊吓头像联动**：`Zombie` 已有 `[Signal] NearZombie`，可由主角或 `AvatarHud` 监听，在 `Zombie` 进入追击时触发 `OpenMouth(0.6f, 0.25f)` 惊呼反应。

### 6.2 `Player`、`Aila` 与 `PlayerManager`

- **`players/Player.cs`**
  - 新增 `[Export] public HealthComponent Health { get; set; }`，并在 `_Ready()` 中通过 `Health ??= GetNodeOrNull<HealthComponent>("HealthComponent");` 自动装配。
  - 让 `Player` 直接实现 `IDamageable`，将 `TryApplyDamage` 与 `IsAlive` 转发给 `Health`（若 `Health == null` 返回 `Rejected`），这样 `Zombie` 和 `HazardZone` 对任意挂在 `player` 组的角色都能用 `body is IDamageable` 统一结算，无需知道具体子类。
  - 新增水平击退支持：`private Vector3 _knockbackVelocity;` 与 `public void ApplyKnockback(Vector3 impulse)`，在 `_PhysicsProcess` 中叠加到水平速度并以指数/线性阻尼快速衰减（约 `0.2s` 归零），不影响正常输入锁判定。
- **`script/player/PlayerManager.cs`**
  - 保留已有 `public Aila Aila { get; set; }` 兼容旧代码，同时新增：
    - `public Player ActivePlayer { get; private set; }`
    - `public HealthComponent PlayerHealth => ActivePlayer?.Health;`
    - `public event Action<Player> ActivePlayerChanged;`
    - `public void RegisterPlayer(Player player)`（`Player._Ready()` 调用，若为 `Aila` 同步赋值 `Aila`；在 `Player._ExitTree()` 若当前仍是自身则注销）。
  - 所有全局 HUD、背包使用、调试面板与存档系统统一读取 `PlayerManager.Instance.PlayerHealth`，不再写死 `Aila` 或场景节点路径。
- **角色场景（`players/aila/aila.tscn`、`players/little_a/little_a.tscn`）**
  - 为两个角色场景统一挂载 `HealthComponent` 与 `FallDamageMonitor` 子节点。

### 6.3 `AvatarHud` 与 `AvatarRig2D` 深度联动（含表情优先级与避坑）

结合现存 `scene/ui/avatar/IAvatarActions.cs`、`scene/ui/avatar/AvatarHud.cs` 与 `scene/ui/avatar/AvatarRig2D.cs` 的源码实现，接入时必须处理两个现有代码限制：

1. **临时表情覆盖回退问题**：当前 `AvatarRig2D.SetExpression(expression, duration)` 到期后无条件回到 `AvatarExpression.Neutral`。如果玩家处于 `Critical`（<=30% 血量）状态下拾取物品或玩轮盘（`assets/models/roulette/RouletteTable.cs` 的 `OnResultReflection`），临时 `Smile` / `Regret` 结束后头像会错误变回元气满满的 `Neutral`。
   - **解决方案**：在 `AvatarRig2D` 引入 `_baseExpression`（默认 `Neutral`）及 `SetBaseExpression(AvatarExpression expression)`，临时表情结束时回退到 `_baseExpression` 而非写死 `Neutral`。
2. **`Regret()` 与 `OpenMouth()` 的 Tween 冲突**：当前 `AvatarRig2D.Regret()` 会直接执行 `_mouthTween?.Kill(); _mouthOpenness = 0f;`，并调用 `ShakeHead(0.55f, 2)`。如果在受击时先调 `OpenMouth` 再调 `Regret`，张嘴动作会被立刻打断清零。
   - **解决方案**：在 `IAvatarActions` 和 `AvatarRig2D` 中新增专用的 `Hurt(float duration = 1.2f)` 与 `SetBreathSpeedMultiplier(float multiplier)` 方法，内部统一编排“皱眉 + 剧烈摇头（`ShakeHead(1.15f, 2)`）+ 短促张嘴惊呼（`0.22s` 后闭合）”。

生命事件与头像动作映射如下：

| 生命事件 / 状态 | 头像反馈 |
|---|---|
| `Damaged`（存活） | 调用 `Hurt(1.2f)`；同步屏蔽本帧普通跳跃张嘴 |
| `StateChanged -> Critical` | `SetBaseExpression(AvatarExpression.Regret)` + `SetBreathSpeedMultiplier(1.6f)`（呼吸急促） |
| `StateChanged -> Healthy / Injured` | `SetBaseExpression(AvatarExpression.Neutral)` + `SetBreathSpeedMultiplier(1.0f)` |
| `Healed` | 触发 `Smile(1.4f)`（若回血后仍低于 30%，微笑结束后自动回到基础 `Regret`） |
| `Died` | `SetBaseExpression(AvatarExpression.Regret)` + `SetBreathing(false)` + 抑制 `OnItemAdded` 微笑反应 |
| `Revived` | `ResetToIdle()` + `SetBreathing(true)` + `SetBreathSpeedMultiplier(1.0f)` |

订阅方式：`AvatarHud._Ready()` 优先从 `(_player as Player)?.Health` 或 `PlayerManager.Instance.ActivePlayerChanged` 获取并订阅事件，在 `_ExitTree()` 完整退订。

### 6.4 背包消耗品联动（`ItemDefinition` + `InventoryUi`）

复用 [ItemDefinition.cs](../samples/inventory_architecture/ItemDefinition.cs) 已有的 `ItemCategory.Consumable` 与 `scene/ui/inventory/InventoryUi.cs` 右键上下文菜单体系：

- **`ItemDefinition` 扩展**：新增 `[Export] public float HealAmount = 0f;`（MVP 仅需要单一数值即可支持绷带、止痛药、急救包；未来如需多效果再重构为 `ItemEffect` Resource 数组）。
- **右键菜单扩展**：在 `InventoryUi.BuildContextActions(int slotIndex, InventorySlot slot)` 中，对 `def.Category == ItemDefinition.ItemCategory.Consumable && def.HealAmount > 0f` 添加 `"使用"` 选项。
- **使用校验与提示**：
  - 若 `PlayerHealth == null || !PlayerHealth.IsAlive`：拒绝使用，避免死后改血。
  - 若 `PlayerHealth.IsFull`：拒绝使用（不扣物品），通过 Toast 提示 `"生命值已满"`（可将 `scene/ui/inventory/ToasterItem.cs` 扩展一个通用文本提示重载，或直接显示自定义提示文本）。
  - 校验通过：先调用 `PlayerHealth.Heal(def.HealAmount)`，确认返回值 `> 0f` 后再调用 `InventorySystem.Instance.Inventory.TryRemove(slotIndex, 1)`，避免物品白白消失。
- **死亡强关接口**：在 `InventoryUi` 暴露 `public void ForceClose()`（关闭上下文菜单、隐藏 `_root`、释放 `"InventoryUi"` 锁），供死亡流程统一收起背包。

### 6.5 `Bed` 休整、摔落伤害、`HazardZone` 与载具

- **`Bed` 休息恢复（`scene/bed/Bed.cs`）**：
  - **兼容性修复**：当前 `Bed.cs` 第 33、43 行写死了 `if (_player != null && _player is LittleA littleA)`，导致当前主场景角色 `Aila` 无法躺床。接入时统一改为 `if (_player is Player player)`，同时在按 `use` 前检查 `InputLock.Instance?.IsLocked() != true`。
  - **恢复开关**：新增 `[Export] public bool RestoreHealthOnRest = true;` 与 `[Export] public float RestHealAmount = 100f;`（`<= 0` 或大于上限按满血处理），玩家躺下且血量未满时自动调用 `player.Health?.Heal(RestHealAmount)`，并可选触发 `AvatarHud` 微笑提示休息完毕。
- **`FallDamageMonitor`（摔落伤害）**：
  - 挂在 `Player` 下，只读检测父节点 `IsOnFloor()` 与离地期间的最大向下速度 `peakFallSpeed = MathF.Max(peakFallSpeed, -player.Velocity.Y)`。
  - 参数基准：`players/Player.cs` 当前 `JumpVelocity = 4.5f`（默认重力 9.8 下平地跳跃着陆速度约 `4.5 m/s`），因此设定 `SafeFallSpeed = 9.5f`（约 4.5m 落差内完全无伤），`MaxDamageFallSpeed = 20.0f`（线性插值至 `MaxFallDamage = 80f`），确保日常跳跃、踩工具车或矮坡完全不误伤。
  - 着陆结算：触发 `DamageType.Fall`，`BypassInvulnerability = true`。若玩家处于 `InputLock.Instance.HasLock("Bed")` 或 `"Vehicle"` 状态，暂停累计并在着陆时清零 `peakFallSpeed`，防止上床/下车瞬间误判摔落。
- **`HazardZone`（区域周期伤害，适配第三幕致命浓雾）**：
  - 独立脚本挂载在 `Area3D` 上，导出 `DamagePerTick = 12f`、`TickInterval = 0.5f`、`DamageType = DamageType.FogHazard`、`BypassInvulnerability = true`、`OnlyAffectPlayer = true`。
  - 维护 `Dictionary<HealthComponent, float> _targetsInside`（记录各目标距下次扣血的剩余冷却时间），在 `BodyEntered` 时入表并可按开关触发立即首次结算或倒计时，在 `BodyExited` 时移出，并在 `_PhysicsProcess` 清理 `!GodotObject.IsInstanceValid` 的引用。
- **载具预留（`vehicles/Car.cs`）**：
  - 后续在上下车系统将玩家输入锁定为 `"Vehicle"` 时，可通过 `HealthComponent.Invulnerable` 或伤害类型过滤策略，实现“在吉普车内免疫普通 `Melee` 抓伤，但高浓度 `FogHazard` 磁暴区或剧烈 `Impact` 碰撞仍可穿透伤人或迫停车辆”。

### 6.6 死亡、输入锁与重生流程

死亡处理最容易出现的线上 Bug 是**模态界面未关闭、光标未释放，或重载场景后 Autoload `InputLock` 残留永久锁死玩家**。

流程设计如下：

1. **触发死亡（`Health.Died`）**：
   - 调用 `InputLock.Instance?.Lock("Dead")`；
   - 强制关闭所有可能挡在屏幕前的交互面板：`InventoryUi.ForceClose()`、`DocumentReaderUi.Instance?.Close()`（如处于关闭动画中可直接跳过或置顶 `DeathScreenUi`）、关闭当前打开的轮盘 UI（并释放 `"RouletteTable"` 锁）；
   - 设置 `Input.SetMouseMode(Input.MouseModeEnum.Visible)`；
   - 显示 `DeathScreenUi`（提供“从检查点继续”与“重新加载场景”按钮）。
2. **检查点机制（`Checkpoint` + 初始出生点兜底）**：
   - 新增轻量的 `PlayerSpawnState`（可挂在 `PlayerManager` 上）记录最近激活的 `Checkpoint` 全局坐标与朝向；游戏启动时默认记录玩家初始位置作为 0 号重生点。
   - **点击“从检查点继续”**：
     1. 将 `ActivePlayer` 的 `GlobalPosition`、`GlobalBasis` 与 `Velocity = Vector3.Zero` 重置到最近检查点；
     2. 触发已处于 `Chase` 状态的 `Zombie` 脱战归位（由于 `IsTargetAlive()` 已使其退回 `Return`，通常已脱离）；
     3. 调用 `PlayerHealth.Revive()` 恢复满血，并调用 `GrantInvulnerability(1.5f)` 防止刚复活瞬间挨打；
     4. 隐藏 `DeathScreenUi`，调用 `InputLock.Instance?.UnLock("Dead")`，恢复 `Input.SetMouseMode(Input.MouseModeEnum.Captured)`。
   - **点击“重新加载场景”**：
     1. **必须在调用 `GetTree().ReloadCurrentScene()` 前解锁 `InputLock.Instance?.UnLock("Dead")` 及所有模态锁**（因为 `InputLock` 是 `project.godot` 中的 Autoload，场景重载不会重建 Autoload）；
     2. 然后再重载主场景。
   - **场景退树兜底**：任何持有死亡锁的 `DeathScreenUi` 或 `Player` 在 `_ExitTree()` 都必须兜底执行 `InputLock.Instance?.UnLock("Dead")`。

### 6.7 `DebugOverlay` 调试接入

接入现存 `scene/ui/debug_overlay/DebugOverlay.cs`：

- **信息展示**：监听 `PlayerManager.Instance.ActivePlayerChanged` 与 `PlayerHealth.HealthChanged`，实时调用 `DebugOverlay.Instance?.SetEntry("HP", $"{health.DisplayHealth}/{Mathf.CeilToInt(health.MaxHealth)} ({health.State})")`；退树时调用 `RemoveEntry("HP")`。
- **按键避让**：`DebugOverlay` 已占用 `F2`/`F3`，`AvatarHud` 已占用 `F6`~`F10`。因此生命值调试热键（可放在 `HealthComponent` 或 `HealthHud` 上，受 `[Export] public bool EnableDebugHotkeys = true` 控制，且仅在输入未锁定时生效）分配为：
  - `F11`：模拟受击 `-20 HP`（`DamageType.Melee`）
  - `F12`：模拟治疗 `+20 HP`

## 7. UI 布局、场景树与刷新策略

### 7.1 布局规划（1280×720）

结合 `scene/ui/avatar/avatar_hud.tscn` 现有左下角布局（`SubViewportContainer` 锚点左下、`offset_left = 12, offset_top = -280, offset_right = 272`）：

- **生命条容器（`HealthBarRoot`）**：位于左下角头像右侧底部（约 `offset_left = 278, offset_bottom = -20`，宽度约 `220px`、`高度 18px`），避免与右侧和上方剧情区域重叠。
  - **双层进度条**：底层半透明黑底 + 中层白色/浅红缓冲残影条（`GhostBar`，受击后延迟 `0.18s` 用 `Tween` 在 `0.35s` 内追平主血条）+ 顶层主血条（`FillBar`）+ 右侧小号数字标签（`100 / 100`，字体使用 `assets/fonts/NotoSansSC-Regular.otf`）。
  - **档位配色**：`Healthy` 柔和灰绿/冷白、`Injured` 琥珀黄、`Critical` 暗红并叠加低频呼吸闪烁。
- **全屏反馈层（`DamageVignette`）**：全屏 `ColorRect`（`MouseFilter = Ignore`），受击瞬间（`Damaged`）alpha 闪至 `0.35` 并在 `0.35s` 淡出；`Critical` 状态保持低透明度暗红边缘脉动（`alpha 0.08 ~ 0.20`），死亡时淡出并交由 `DeathScreenUi` 接管。
- **死亡界面（`DeathScreenUi`）**：独立 `CanvasLayer`（`layer = 30`，高于 `InventoryUi` 与 `AvatarHud` 的 `layer = 0`），半透明深色遮罩 + 居中面板（标题“意识消散”/副标题死因提示 + “从检查点继续” / “重新开始”按钮），使用 `NotoSansSC-Regular.otf` 字体。

### 7.2 场景树（规划）

```text
HealthHud (CanvasLayer, layer = 1)
├─ DamageVignette (ColorRect, 全屏, MouseFilter = Ignore)
└─ BottomLeftContainer (MarginContainer, 锚点左下, MouseFilter = Ignore)
   └─ HealthBarBox (HBoxContainer)
      ├─ BarFrame (Control, 220×18)
      │  ├─ Background (ColorRect)
      │  ├─ GhostFill (ColorRect)
      │  └─ MainFill (ColorRect)
      └─ ValueLabel (Label, "100 / 100")

DeathScreenUi (CanvasLayer, layer = 30, visible = false)
└─ Root (Control, 全屏)
   ├─ Dimmer (ColorRect)
   └─ CenterPanel (PanelContainer)
      └─ VBoxContainer
         ├─ TitleLabel (Label)
         ├─ ReasonLabel (Label)
         ├─ RespawnButton (Button)
         └─ ReloadButton (Button)
```

### 7.3 刷新策略

- **事件驱动为主**：血条目标值、数字文本、颜色切换、受击红闪均由 `HealthChanged` / `Damaged` / `StateChanged` / `Died` / `Revived` 事件触发，不在 `_Process` 里每帧轮询 `PlayerHealth`。
- **轻量动画更新**：`GhostFill` 与受击闪红使用 `Tween` 驱动（新动画触发前 `Kill()` 旧 `Tween`）；仅当 `State == Critical` 时才开启轻量呼吸脉动（或用循环 `Tween` 替代 `_Process`）。

## 8. 存档快照设计

遵循 [inventory_system_design.md](./inventory_system_design.md) 第 8 节及 `script/save/SaveManager.cs` 的边界划分：`HealthModel` 和 `HealthComponent` **不碰文件 IO**，只负责生成与恢复 `HealthSnapshot`。

建议在未来统一存档结构时并入根对象：

```json
{
  "version": 2,
  "health": {
    "version": 1,
    "current_health": 65.0,
    "max_health": 100.0
  },
  "checkpoint_id": "act1_courtyard_gate"
}
```

恢复校验规则（`HealthModel.Restore(HealthSnapshot snapshot)`）：

- `snapshot == null`：保持当前默认值并跳过，不报错崩溃。
- `snapshot.MaxHealth <= 0` 或非有限数：回退到 `HealthConfig.MaxHealth`（默认 `100f`）并记录 `GD.PushWarning`。
- `snapshot.CurrentHealth` 范围校验：若非有限数则重置为 `MaxHealth`；若 `<= 0`（防止读档直接原地死亡循环），钳制到 `Mathf.Clamp(snapshot.CurrentHealth, 1f, MaxHealth)` 并记录警告。
- `Restore` 完成后显式触发一次 `HealthChanged` 与（如档位变化）`StateChanged`，让所有 UI 无需为读档写特殊分支。

## 9. 边界情况与风险

| 情况 | 预期行为 |
|---|---|
| 伤害/治疗量为负、`0`、`NaN` 或 `Infinity` | 模型直接拒绝并返回 `InvalidAmount` / `0f`，不修改状态、不发事件 |
| 死亡后继续遭到攻击或尝试喝药/回血 | 均被 `IsAlive` 拦截，只能通过 `Revive()` 恢复；背包不扣除道具 |
| `Zombie` 贴脸卡住每物理帧造成多段秒杀 | 玩家受击后触发 `0.8s` 无敌帧 + `Zombie` `1.2s` 攻击冷却 + 轻微水平击退 |
| `Zombie.StopDistance` 大于攻击距离 | `world.tscn` 中 `StopDistance = 2.0`，因此 `AttackRange` 必须 `>= 2.2` |
| 玩家死亡后 `Zombie` 守尸 | `Zombie` 在 `Chase` 检查 `IsTargetAlive()`，玩家死亡立刻切回 `Return` 归位 |
| 濒危状态下拾取物品或玩轮盘 `Smile()` | `AvatarRig2D` 引入 `_baseExpression`，临时表情结束后回到 `Regret` 而非 `Neutral` |
| 先 `OpenMouth` 再调 `Regret()` 被打断 | 用统一的 `Hurt()` 编排受击皱眉、摇头与张嘴惊呼，避免 `Tween` 互相覆盖 |
| 开着背包/文档/轮盘时死亡 | `Died` 强制关闭模态 UI 并解锁其来源锁，同时加 `"Dead"` 锁与切鼠标为 `Visible` |
| 重载场景后 `InputLock` 残留锁死玩家 | `InputLock` 为 Autoload，重载前及 `DeathScreenUi._ExitTree()` 必须解锁 `"Dead"` |
| `Bed.cs` 只认 `LittleA` | 将 `Bed.cs` 类型判断从 `LittleA` 改为基类 `Player`，让 `Aila` 也能躺床休整回血 |
| 上床或上下车时触发 `FallDamageMonitor` | 在 `"Bed"` / `"Vehicle"` 输入锁期间重置并忽略 `peakFallSpeed` |
| `HealthComponent` 订阅者被释放 | 所有跨节点订阅者在 `_ExitTree` / `BodyExited` 退订，避免 `ObjectDisposedException` |

## 10. 实施阶段、验收清单与待确认项

### 实施阶段

- **P0 设计确认**：确认死亡策略、僵尸是否可被击杀、是否同步做体力条等开放决策。
- **P1 核心模型与角色接入**：实现 `script/health/` 下的纯 C# 类型（`HealthModel`、`DamageInfo`、`HealthConfig`、`IDamageable`、`HealthComponent`）及 `Player` / `PlayerManager` 最小接入；补充纯 C# 断言验证模型边界。
- **P2 `Zombie` 攻击与表现/死亡闭环**：扩展 `Zombie.cs` 近战攻击与死亡脱战；实现 `HealthHud`、`DeathScreenUi`、`AvatarRig2D` 基础表情与 `Hurt()` 联动、`DebugOverlay` 状态显示与 `F11`/`F12` 测试快捷键。
- **P3 消耗品、床与环境伤害**：扩展 `ItemDefinition.HealAmount` 与 `InventoryUi` 右键“使用”、修复 `Bed.cs` 并接入休息回血、实现 `FallDamageMonitor` 与 `HazardZone`（第三幕磁暴浓雾测试区）。
- **P4 存档与音频打磨**：对接 `SaveManager` 统一存档格式，补充受击、心跳呼吸、治疗包扎及死亡音效。

### MVP 验收清单

- [ ] `dotnet build StoryDemo.sln` 编译通过，无新增警告或错误。
- [ ] `godot --headless --path . --quit-after 5` 主场景无头启动正常，无新增报错。
- [ ] `world.tscn` 中 `Zombie` 发现并追上 `Aila` 后能正常造成近战伤害（`20 HP`），受击触发 `0.8s` 无敌帧、屏幕红闪与 `AvatarHud` 受击反应，冲刺拉开距离进入 `Return` 归位。
- [ ] 血量降到 `<= 30%` 进入 `Critical`：左下角血条变红脉动、暗角微闪、头像呼吸加速且基础表情保持 `Regret`（即使拾取物品微笑后也会回到 `Regret`）。
- [ ] 背包消耗品右键“使用”在非满血时正常回血并扣减数量；满血时拒绝使用并给出提示，不浪费道具。
- [ ] `Aila` 可正常与 `Bed` 交互休息并恢复生命值，起身不会异常触发摔落伤害。
- [ ] 玩家死亡后 `InputLock` 正确锁住移动/视角/交互，已打开的背包或文档自动关闭，出现鼠标与死亡界面；选择检查点重生或重载场景后控制完全恢复且 `Zombie` 不守尸。

### 待确认项（已有默认值，可直接按默认值推进）

1. **死亡处理**：默认“检查点重生 + 可选重载场景”，是否需要 MVP 先仅保留重载场景以加快落地？
2. **僵尸受击**：默认“先预留 `HealthComponent` / `IDamageable` 接口，第二幕仍以躲避追击为主”，还是希望近期就给 `Aila` 增加反击/击杀僵尸手段？
3. **体力系统（Stamina）**：默认本设计聚焦纯粹的 `Health`，不包含冲刺消耗体力条；是否需要在同一批设计中补充？
4. **其他伤害/恢复源**：除僵尸、摔落、第三幕浓雾、消耗品、床之外，是否需要将 `RouletteTable` 猜错设为可选扣血惩罚（如赌命轮盘模式）？

## 11. 非实现声明

本文档仅记录生命值系统的设计方案、数据契约、与现有工程（包括 `Zombie`、`AvatarHud`、`InventoryUi`、`Bed`、`PlayerManager` 等）的接入点及风险边界；当前尚未创建或修改任何 `.cs`、`.tscn`、`.tres` 文件，后续实施按阶段单独修改并执行 `dotnet build StoryDemo.sln` 与主场景无头冒烟验证。
