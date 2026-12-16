# Aila 挺拔待机站姿与长时间待机环顾动画系统文档

本文档记录主角 Aila（`Character_A01`）修复旧版 `Idle_A` 含胸驼背与跨步过大问题、通过程序化双骨骼 IK 重构挺拔待机与 5 秒 `Idle_LookAround` 环顾动作，并接入 Godot `AnimationTree` 状态机实现静止自动触发与即时打断的完整方案。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 | 用途与说明 |
| :--- | :--- | :--- |
| **Blender 动画构建脚本** | `tools/blender/fix_aila.py` | 新增 `quintic_smooth` 与 `build_idle_animations(arm)`，程序化生成 `Idle_A` 与 `Idle_LookAround` 并附带 QA 断言 |
| **角色导出资产** | `assets/models/players/aila/character_A01.glb` | 含 7 条动画轨道：`Idle_A`（3.0s）、`Idle_LookAround`（5.0s）、`Walk_Formal`、`Run_Female`、`Jump_Start`、`Jump_air`、`Jump_Land` |
| **状态机与物理场景** | `players/aila/aila_skin.tscn` | 在 `AnimationTree` 状态机添加 `IdleLookAround` 节点、条件过渡与跨状态平滑混合时间 |
| **角色动画控制脚本** | `players/aila/Aila.cs` | 统计地面静止待机时长、管理随机环顾间隔并监听移动/跳跃/输入锁定实现零延迟打断 |

---

## 1. 实现原理与方法

### 1.1 离线生成与运行时状态机架构

```mermaid
flowchart LR
    A["Blender: fix_aila.py<br/>build_idle_animations(arm)"] --> B["GLB 导出 30fps 轨道<br/>Idle_A (0..90) + Idle_LookAround (0..150)"]
    B --> C["aila_skin.tscn<br/>AnimationTree (Locomotion <-> IdleLookAround)"]
    D["Aila.cs<br/>静止计时 & 输入/离地瞬时打断"] --> C
    C --> E["SpringBoneSimulator3D<br/>转头与上胸摆动自动驱动发丝物理"]
```

### 1.2 程序化挺拔 `Idle_A`（30 fps，0..90 帧 = 3.0 秒无缝循环）

直接借用与 `Walk_Formal` 同源的双骨骼腿部解析 IK 框架（`solve_2bone_ik_world`、`orient_bone_to_world_axis`、`local_euler_rot`、`compute_lowest_mesh_z`），彻底统一角色在待机与起步态之间的骨盆高度、站姿肩宽与自然指形：

1. **Blender 世界 X 轴姿态修正**：在面向 `-Y`、头顶朝 `+Z` 的坐标系下，`-RotX` 为抬头挺胸直立，`-RotX` 与微小的呼吸韵律（`breath = 0.5 - 0.5 * cos(w)`、`sway = sin(w)`）结合得出关键躯干角偏移：`Spine = -0.5°`、`Chest = -1.2°`、`UpperChest = -1.0°`、`Head = -0.5°`，骨盆下降仅 `-0.012m`（保证自然站高且腿部伸展率 `reach_ratio` 控制在 `0.990 <= 0.993` 避免膝盖死锁）。
2. **自然重心脚位与肩臂外展间距**：左脚踝固定于 `(+0.096, -0.045, ankle_height)`（足尖微外展 `+9.0°`）、右脚踝固定于 `(-0.088, +0.020, ankle_height)`（外展 `-6.0°`），鞋底贴地误差控制在 `±0.1 mm`；双肩微开、上臂内收 `12.8°`（`hand|X| ∈ [0.198, 0.217] m`），自然悬于腿侧并完全避开左侧腰包与右侧腿带。
3. **配饰与手指微动作**：`IDTag_L_01`、`Pouch_L_01`、`OrangeStrap_R_01~03` 与 `WristChain_R_01~02` 随重心摆动给出柔和次级晃动，五指保留柔美弯曲弧度。

### 1.3 长时间待机环顾 `Idle_LookAround`（30 fps，0..150 帧 = 5.0 秒单次动作）

1. **五次方极平滑时间曲线（`quintic_smooth`）**：以 $6t^5 - 15t^4 + 10t^3$ 驱动分段环顾曲线 `look_curve(t)`，保证起止加速度为零不突兀：`0~6%` 起势停留、`6~24%` 平滑左看、`24~36%` 左顾停顿微扫视、`36~58%` 转头扫向右方、`58~74%` 右顾停顿微扫视、`74~94%` 回正、`94~100%` 静止稳定。
2. **头领胸随的解剖学联动**：头部转动 `Head` 最大偏航 `±44°`、颈部 `Neck` `±27°`；上胸与腰脊柱引入 `t_lag = max(0, t - 0.025)` 相位滞后，逐级分担扭转量（`UpperChest ±15°`、`Chest ±10°`、`Spine ±6°`、`Hips ±3.5°`），转头速度导数 `torso_vel` 同步驱动挂件微摆，且游戏运行中 `SpringBoneSimulator3D` 会随头部运动自然甩动发梢与呆毛。
3. **第 0 帧与第 150 帧精确闭合**：将环顾起止状态全部归零，并与 `Idle_A` 第 0 帧逐骨骼对齐（断言校验 `Hips` 位置误差 `< 1e-5`、`UpperChest` / `Head` 四元数夹角 `< 1e-4 rad`），确保进出混合零跳变。
4. **内置 Blender QA 断言结果**：
   - `Idle_A QA`：`Chest=-1.2deg UpperChest=-1.0deg, max_reach=0.990, hand|X|=[0.198,0.217], soleZ=[-0.0001,-0.0001]`；
   - `Idle_LookAround QA`：`HeadYaw=[-44.0,+44.0]deg, max_reach=0.992, hand|X|=[0.177,0.215], soleZ=[-0.0001,-0.0001]`；
   - Godot 导入后实测 `AnimationPlayer` 列表包含 `Idle_LookAround`（`length = 5.0`, `loop_mode = 0`）与 `Idle_A`（`length = 3.0`, `loop_mode = 1`）。

### 1.4 运行时触发与瞬时打断（`aila_skin.tscn` & `Aila.cs`）

- **`aila_skin.tscn` 状态机改动**：在 `AnimationTree` 添加 `IdleLookAround` 节点及 4 条带条件过渡：`Locomotion -> IdleLookAround`（`is_looking_around`，`xfade_time = 0.35`）、`IdleLookAround -> Locomotion`（`exit_look_around`，`xfade_time = 0.25`）、以及直接抢占跳跃的 `IdleLookAround -> JumpStart`（`0.10s`）和 `IdleLookAround -> JumpAir`（`0.15s`），未改动 `Skeleton3D` 或 `SpringBoneSimulator3D`（`index="70"`）。
- **`Aila.cs` 计时与抢占打断**：
  - 导出参数 `IdleLookAroundMinDelay = 5.0f`、`IdleLookAroundMaxDelay = 8.0f`、`LookAroundEndBlendMargin = 0.30f`；
  - 仅在 `onFloor && !isJumping && !isInAir && horizontalSpeed <= 0.05f && !isInputLocked && !wantsMoveOrJump && _locomotionBlend <= 0.05f` 时累计 `_idleTimer`；首次静止达 `5.0s` 触发环顾，每次环顾结束后在 `[5.0, 8.0]` 秒区间重随下次触发时间；
  - 播放接近末尾（`playPos >= length - LookAroundEndBlendMargin` 且至少已播放 `0.35s` 防止切入瞬间误退出）或任意时刻收到 `WASD`、`Space`、离地或 `InputLock` 锁定时，立即置 `exit_look_around = true` 丝滑切回 `Locomotion` 或跳跃态。

---

## 2. 遇到的问题以及解决方法

1. **问题 1：原版 `Idle_A` 不仅原有动作驼背跨步大，旧版微调脚本还因旋转轴符号弄反导致“越改越驼背”**
   - **原因**：在 Blender 检查发现原 `character_A01_orig.glb` 的 `Idle_A` 两脚前后跨开达 35.4cm、右脚外撇 `-43.7°`、`UpperChest` 前倾 `+15.9°`；同时旧 `fix_aila.py` 尝试在世界 X 轴施加 `+6.0°` 矫正，实际 `+RotX` 是朝 `-Y` 前弯腰而非挺直，导致 `UpperChest` 前倾恶化到 `+22.1°`。
   - **解决方法**：放弃对旧 `Idle_A` 动作的补丁式重定向，改用与 `Walk_Formal` 一致的解析 IK 框架从零程序化构建 `Idle_A`，并将胸腰角度显式设为负 X 挺拔微倾。

2. **问题 2：Blender 5.2 新建 Action 写入 NLA Track 时因 ActionSlot 绑定顺序问题容易空轨道导出**
   - **原因**：Blender 5.x 引入分层 Action Slot 机制，刚创建的 `bpy.data.actions.new(...)` 没有 `slots` 也尚未创建 `layers`，必须先赋值 `arm.animation_data.action` 并插入关键帧生成 `OBArmature_A01` 槽位，之后再创建 NLA Strip 并绑定 `action_slot`、确保 `mute = False`。
   - **解决方法**：封装 `clear_action_keys()` 判空 `action.layers`，并在完整写入所有关键帧后再创建 `Idle_LookAround` 的 NLA 轨道与 Strip，且额外用 Blender 重导脚本核实 `Actions` 列表与长度完全一致。

3. **问题 3：环顾转体时右侧手臂距离胯部过近触发 QA 断言，及 `Quaternion.angle` 类型报错**
   - **原因**：初版 `hips_dx` 侧移 `0.015m` 且 `ua_roll = 14.5°` 时，身体旋转 `15°` 会让右前臂横向投影 `hand|X|` 缩至 `0.156m` 接近腰包；另外 Blender `mathutils.Quaternion.angle` 是浮点只读属性而非方法。
   - **解决方法**：改用 `q1.rotation_difference(q2).angle` 计算姿态夹角，将上臂微内收角调回与走路匹配的 `12.8°` 并收敛骨盆侧移至 `0.008m`，使整段环顾的 `hand|X|` 稳居 `[0.177, 0.215] m`。

---

## 3. 不足与期望

1. **环顾变体单一且未联动表情形态键**：目前长时间待机只有「先左后右环顾」一种动作序列，也未驱动 `Body_Head` 自带的 `Blink` / `Eye_Relaxed` 等 28 个表情形态键；后续可补充多段差异化待机动作库并在环顾间隙插入自然眨眼。
2. **尚未接入剧情交互目光追踪**：未来在靠近可交互道具、NPC 或门扉时，可在环顾动作基础上扩展头部 `LookAt` IK 目标权重，使角色会主动朝感兴趣对象偏头观察。
