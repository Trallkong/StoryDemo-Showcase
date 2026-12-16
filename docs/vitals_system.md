# 统一生命与体力系统（Vitals System）实现文档

本文档记录游戏中**严格解耦的统一维生资源系统（Health + Stamina Vitals System）**及独立 HUD 的已落地架构、数值管线、UI 对齐改造、测试验证与后续扩展方向。总体设计蓝图见 [`health_system_design.md`](./health_system_design.md)。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 | 用途与说明 |
| :--- | :--- | :--- |
| **核心纯 C# 数值基类** | [`script/vitals/VitalStat.cs`](../samples/vitals_architecture/VitalStat.cs) | 通用连续数值槽（钳位、增减实变计算、`Normalized`、`DisplayCurrent` 与 `Changed` 事件） |
| **状态与协议定义** | [`script/vitals/HealthState.cs`](../samples/vitals_architecture/HealthState.cs)<br>[`script/vitals/StaminaState.cs`](../samples/vitals_architecture/StaminaState.cs)<br>[`script/vitals/DamageType.cs`](../samples/vitals_architecture/DamageType.cs)<br>[`script/vitals/DamageRejectReason.cs`](../samples/vitals_architecture/DamageRejectReason.cs)<br>[`script/vitals/DamageInfo.cs`](../samples/vitals_architecture/DamageInfo.cs)<br>[`script/vitals/DamageResult.cs`](../samples/vitals_architecture/DamageResult.cs)<br>[`script/vitals/IDamageable.cs`](../samples/vitals_architecture/IDamageable.cs)<br>[`script/vitals/IDamageModifier.cs`](../samples/vitals_architecture/IDamageModifier.cs) | 生命/体力枚举、伤害类型与拒绝原因、只读伤害载荷与结果结构体、可受击及可扩展减伤/过滤修饰器接口 |
| **纯 C# 领域模型** | [`script/vitals/HealthModel.cs`](../samples/vitals_architecture/HealthModel.cs)<br>[`script/vitals/StaminaModel.cs`](../samples/vitals_architecture/StaminaModel.cs)<br>[`script/vitals/VitalsModel.cs`](../samples/vitals_architecture/VitalsModel.cs)<br>[`script/vitals/VitalsSnapshot.cs`](../samples/vitals_architecture/VitalsSnapshot.cs) | 无引擎依赖的生命值、体力与聚合维生模型（支持按字符串键注册扩展属性 `RegisterStat`/`TryGetStat` 与存档快照模型） |
| **Godot 配置与组件** | `script/vitals/VitalsConfig.cs`<br>`script/vitals/VitalsComponent.cs`<br>`assets/vitals/player_vitals_config.tres` | 数据驱动配置资源 `Resource` 及可挂载节点组件，负责无敌帧倒计时、`IDamageModifier` 管线与事件转发 |
| **独立 HUD 场景与脚本** | `scene/ui/vitals/vitals_hud.tscn`<br>`scene/ui/vitals/VitalsHud.cs` | 左下角常驻双条 HUD（红血条 + 白色滞后幽灵条、黄色体力条、危急脉冲与 `F11`/`F12` 调试快捷键） |
| **立绘 HUD 布局调整** | `scene/ui/avatar/avatar_hud.tscn` | 将 `Live2D` 立绘视口容器调整至屏幕右下角（`anchors_preset = 3`），与左下角 HUD 错位排版 |
| **角色微耦合挂载** | `players/Player.cs`<br>`players/aila/aila.tscn` | `Player` 通过可选 `[Export] VitalsComponent` 在冲刺时调用 `ConsumeSprint`；`aila.tscn` 挂载组件与 HUD |

---

## 1. 实现原理与方法

### 1.1 严格解耦的三层架构

为确保生命与体力系统作为完全独立的底座，核心模块 `script/vitals/` 不引用 `Player`、`Aila`、`Zombie`、`AvatarHud`、`InventorySystem`、`SaveManager`、`InputLock`、`Bed` 或 `Car` 等任何具体业务脚本，外部仅通过组件引用、接口（`IDamageable` / `IDamageModifier`）或事件与它交互：

```mermaid
flowchart LR
    A["纯 C# 领域层<br/>VitalStat / HealthModel / StaminaModel / VitalsModel"] --> B["Godot 组件层<br/>VitalsComponent (实现 IDamageable)"]
    C["数据配置层<br/>VitalsConfig (.tres)"] --> B
    B -- "HealthChanged / StaminaChanged 等 C# 事件" --> D["独立表现层<br/>VitalsHud (左下角双条 HUD)"]
    E["角色控制层<br/>Player.cs (可选 Vitals 引用)"] -- "ConsumeSprint(delta, wantsSprint)" --> B
```

### 1.2 统一模型与可扩展槽位（`HealthModel` / `StaminaModel` / `VitalsModel`）

1. **生命值模型（`HealthModel.cs`）**：
   - 阈值判定遵循百分比划分：`Dead`（`current <= 0`）、`Critical`（`ratio <= 0.3`）、`Injured`（`ratio <= 0.6`）、`Healthy`（`ratio > 0.6`），阈值在 `ApplyThresholds()` 中自动钳位防止倒挂；
   - 提供 `ApplyDamage`、`Heal`、`SetMaxHealth`、`Revive` 与 `CreateSnapshot` / `Restore`（若快照生命 `<= 0` 自动保底复活至 `min(1, max)`）。
2. **体力模型（`StaminaModel.cs`）**：
   - 默认参数来源于 `player_vitals_config.tres`：`MaxStamina = 100`、`SprintDrainPerSecond = 25`、`StaminaRegenPerSecond = 18`、`StaminaRegenDelay = 1.0s`、`ExhaustionRecoveryThreshold = 0.2`（20%）、`LowStaminaThreshold = 0.25`（25%）；
   - `Tick(delta, wantsSprint)` 返回本帧是否允许冲刺：当体力耗尽（`IsEmpty`）进入 `IsExhausted = true` 状态后，只有恢复至 `ExhaustionRecoveryThreshold` 以上才会解除力竭锁并触发 `Recovered` 事件；停止消耗后会先扣减 `RegenDelayRemaining` 才开始回充。
3. **统一聚合与横向扩展（`VitalsModel.cs` & `VitalsComponent.cs`）**：
   - 默认组合 `Health` 与 `Stamina`，同时支持通过 `RegisterStat(key, stat)` / `TryGetStat(key, out stat)` 注册护盾、感染度、理智值等未来扩展属性，无需改动既有组件核心逻辑。

### 1.3 受击判定管线（`VitalsComponent.TryApplyDamage`）

外部伤害统一构造 `DamageInfo` 传入 `IDamageable.TryApplyDamage(in DamageInfo info)`，管线按固定顺序执行并在失败时返回明确的 `DamageRejectReason`：

1. 校验 `Amount` 有限且 `> 0`（否则拒绝：`InvalidAmount`）；
2. 校验角色存活 `IsAlive`（否则：`Dead`）；
3. 校验组件全局无敌开关 `Invulnerable`（除非伤害类型为 `DamageType.KillZone`，否则：`ExternalInvulnerable`）；
4. 校验受击后无敌帧 `_invulnerabilityRemaining > 0`（除非 `info.BypassInvulnerability == true`，否则：`Invulnerable`）；
5. 按 `Priority` 升序遍历 `_modifiers`（`IDamageModifier.ModifyDamage`），允许未来护甲、Buff 或格挡系统拦截或缩放伤害（拦截返回 `Filtered` 或自定义拒绝码）；
6. 调用 `_model.Health.ApplyDamage`，若实际扣血且存活则按 `InvulnerabilityDuration = 0.8s` 开启无敌帧并仅在无敌帧期间启用 `_Process`。

### 1.4 独立 HUD 与右下角立绘布局

- **双条 HUD 排版（`vitals_hud.tscn` + `VitalsHud.cs`）**：
  - `VitalsPanel` 锚定屏幕左下角（`anchors_preset = 2`，`offset_left = 20`、`offset_top = -104`、`offset_right = 310`、`offset_bottom = -20`），内部 `VBoxContainer` 设为居中对齐（`alignment = 1`），`HealthRow` 与 `StaminaRow` 的前缀标签（`HP`/`SP`）、进度条轨道（`HealthBarTrack` 高度 14px / `StaminaBarTrack` 高度 10px）与右对齐数值 `Label` 均设 `size_flags_vertical = 4` 与 `vertical_alignment = 1` 实现严格垂直居中；
  - 扣血时 `MainFill` 立刻更新，白色 `GhostFill` 在停留 `0.15s` 后用 `0.32s` 三次缓出曲线追平（回血时不延迟）；状态切换为 `Critical` 时启动循环呼吸透明补间（`modulate:a` 在 `0.52 ~ 1.0` 往返），非 `Critical` 立即恢复不透明并清理补间；
  - 默认开启 `EnableDebugHotkeys = true`：`F11` 模拟承受 `20` 点 `DamageType.Generic` 伤害，`F12` 存活时治疗 `20`、死亡时调用 `Revive()`。
- **Live2D 立绘迁位（`avatar_hud.tscn`）**：`SubViewportContainer` 改用右下角预设（`anchors_preset = 3`，`offset_left = -272`、`offset_top = -280`、`offset_right = -12`、`offset_bottom = 0`），避免与左下角状态条争夺屏幕空间。

### 1.5 构建与验证命令

- 编译 C# 解决方案：`dotnet build StoryDemo.sln`（0 警告 0 错误）；
- 纯 C# 模型单元测试（覆盖 `HealthModel`、`StaminaModel`、`VitalsModel` 状态跃迁、力竭锁定恢复与 `TryApplyDamage` 过滤管线）：全部通过；
- 无头启动冒烟测试：`godot --headless --path . --quit-after 5` 正常启动退出；并在 `StoryDemo (DEBUG)` 实机窗口中验证左下角垂直居中双条布局、右下角 Live2D 位置及冲刺消耗与 `F11`/`F12` 调试键表现。

---

## 2. 遇到的问题以及解决方法

1. **问题 1：如何将生命系统与角色/敌人/UI/存档隔离，避免蜘蛛网耦合**
   - **原因**：如果直接把血量逻辑写进 `Player.cs` 或在内部调用 `AvatarHud`、`SaveManager`，未来敌人、可破坏物件或新数值属性都无法复用，且难以单独做纯逻辑测试。
   - **解决方法**：拆分出零引擎依赖的纯 C# 领域层（`script/vitals/`），`VitalsComponent` 只通过 `IDamageable`/`IDamageModifier` 与 C# 事件向外通知，HUD 与 `Player` 均为可插拔的消费端。

2. **问题 2：体力归零瞬间仍按住 Shift 会在每帧回充一点后立刻再次触发冲刺抖动**
   - **原因**：若只判断是否 `> 0`，在 `RegenDelay` 为 0 或微小数值波动时会出现“刚恢复 0.1 点又消耗归零”的动画/速度鬼畜。
   - **解决方法**：在 `StaminaModel` 中加入迟滞恢复阈值（`ExhaustionRecoveryThreshold = 0.2`），力竭后必须恢复到最大体力的 20% 才清除 `IsExhausted` 并重新允许冲刺。

3. **问题 3：初代 HUD 容器内进度条与文字标签偏顶部未垂直居中**
   - **原因**：`VBoxContainer` 默认 `alignment` 为顶部对齐，且行内轨道与标签的垂直尺寸标志未设为缩紧居中。
   - **解决方法**：修改 `vitals_hud.tscn` 中 `VBoxContainer` 的 `alignment = 1`，并将每行 `TagLabel`、条轨道 `Control` 和数值 `Label` 均配置 `size_flags_vertical = 4` 与 `vertical_alignment = 1`。

---

## 3. 不足与期望

1. **尚未打通敌人攻击与世界交互消费端**：目前 `Vitals` 核心底座与主角冲刺/HUD 已实机可用，但 [`health_system_design.md`](./health_system_design.md) 中规划的 `Zombie` 近战受击与防堵门、道具消耗品回血、床铺休整恢复及 `LockedDoor`（门禁节点） 门禁联动尚未接入。
2. **存档与跨表现联动待接入**：`VitalsComponent.CreateSnapshot()` / `Restore()` 与 `AvatarHud` 危急表情/音效、受击画面反馈及屏幕准星/黑屏死亡重生流程尚未串联至 `SaveManager` 与剧情流程。
