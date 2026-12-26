# Aila 头发物理系统设计与调优文档

本文档记录 Aila 角色头发物理系统的当前架构、外力合成模型、参数配置、Godot 4.8 引擎排坑经验以及验证基准。头发建模、贴图集与各向异性着色总览见 [`aila_hair_system.md`](aila_hair_system.md)。

---

## 1. 涉及文件

| 模块 | 文件路径 | 职责 |
| :--- | :--- | :--- |
| **运行时物理驱动脚本** | [`players/aila/spring_bone_simulator_3d.gd`](../samples/physics_and_camera/spring_bone_simulator_3d.gd) | 60 Hz 速度滤波与外力合成、分链异步重力微澜、瞬移重置、延迟激活、Shader 单调相位同步、Face SDF 朝向同步与一键重建工具（`setup_hair_now`） |
| **角色骨骼与模拟器场景** | `players/aila/aila_skin.tscn` | 挂载 `SpringBoneSimulator3D`（9 条发束弹簧链、3 个零穿入碰撞体）、`Skeleton3D` 与 `AnimationTree` |
| **发丝顶点微颤着色器** | [`assets/shaders/hair_strand.gdshader`](../samples/shaders/hair_strand.gdshader) | 基于局部坐标与外部单调相位的发梢微颤与风弯（硬限幅 `0.026 m`） |
| **导入后处理脚本** | `assets/models/players/aila/apply_a01_toon.gd` | 同步 `Mat_Aila_Hair_Clean_Sculpted` 默认风弯/微颤参数，并确保底帽（`BaseCap` / `Scalp`）关闭顶点物理 |

---

## 2. 核心架构与工作原理

### 2.1 数据流总览

```mermaid
flowchart LR
    A["Skeleton3D 世界位姿<br/>（60 Hz _physics_process）"] --> B["双时间常数速度滤波<br/>+ 瞬移保护（disp > 1.5 m）"]
    B --> C["平滑外力合成<br/>微风 + 阻力/升力 + 带通惯性<br/>+ 转向横摆 + 步态律动"]
    C --> D["SpringBoneSimulator3D（宏观层）<br/>center_node = NodePath('..')<br/>局部空间外力 + 分链重力波纹 + 3 碰撞体"]
    C --> E["hair_strand.gdshader（微观层）<br/>hair_wind_world + 单调积分相位<br/>发梢顶点微颤（限幅 0.026 m）"]
```

系统将头发运动拆分为两层，既保证行走/冲刺/转身/跳跃有清晰的轮廓飘逸感，又杜绝 60 Hz 物理位移混叠抖动和单帧突变：

1. **宏观骨骼层（`SpringBoneSimulator3D`）**：驱动 9 条发束骨链的整体摆动、下垂与碰撞避让。
2. **微观发梢层（`hair_strand.gdshader`）**：仅对发梢（`UV.y ∈ [0.30, 1.0]`）叠加低频柔和微颤与风场弯曲，为发尾增加空气感和碎发呼吸感。

### 2.2 宏观骨骼层配置（`aila_skin.tscn`）

全局参数：
- `influence = 0.94`
- `center_from = 1`（`CENTER_FROM_NODE`），`center_node = NodePath("..")`（父级 `Skeleton3D` 自身）
- `extend_end_bone = true`，`end_bone/direction = 6`，`end_bone/length = 0.048`
- `Skeleton3D.modifier_callback_mode_process = 1`（默认 `IDLE`）
- `AnimationTree.callback_mode_process = 1`（默认 `IDLE`）

9 条弹簧链配置：

| 链索引 | 根骨骼 → 末骨骼 | 碰撞半径 | 刚度（`stiffness`） | 阻尼（`drag`） | 重力（`gravity`） | 特性定位 |
| :---: | :--- | :---: | :---: | :---: | :---: | :--- |
| `0` | `Ahoge_01` → `Ahoge_03` | `0.010` | `1.40` | `0.38` | `0.04` | 呆毛，高回弹轻重力 |
| `1` | `HairBangs_C_01` → `HairBangs_C_02` | `0.011` | `1.20` | `0.48` | `0.08` | 中央刘海，克制摆动防穿眼 |
| `2` / `3` | `HairFront_L/R_01` → `03` | `0.011` | `0.80` | `0.42` | `0.14` | 前发两侧，柔和跟随 |
| `4` / `5` | `HairSide_L/R_01` → `03` | `0.011` | `0.60` | `0.38` | `0.16` | 鬓角侧发，中等飘动 |
| `6` / `7` / `8` | `HairBack_L/C/R_01` → `03` | `0.011` | `0.48` | `0.36` | `0.20` | 后发三束，最柔顺舒展 |

3 个解剖学碰撞体（静止姿态零穿入，最小间隙 `min_clearance = +0.0056 m`、`negative_count = 0`）：

| 节点名 | 类型 | 绑定骨骼（索引） | 尺寸参数 | `position_offset` |
| :--- | :--- | :--- | :--- | :--- |
| `HeadCollider` | `SpringBoneCollisionSphere3D` | `Head` (`38`) | `radius = 0.076` | `(0.0, 0.102, 0.004)` |
| `NeckCollider` | `SpringBoneCollisionCapsule3D` | `Neck` (`37`) | `radius = 0.044`, `height = 0.11` | `(0.0, 0.035, 0.0)` |
| `CollarCollider` | `SpringBoneCollisionSphere3D` | `UpperChest` (`17`) | `radius = 0.078` | `(0.0, 0.076, -0.014)` |

> [!NOTE]
> 最新版样例脚本 [`spring_bone_simulator_3d.gd`](../samples/physics_and_camera/spring_bone_simulator_3d.gd) 在上述 9 条发束链与 3 个上半身碰撞体基础上，进一步扩展了 4 条服饰/配饰弹簧链（`OrangeStrap_R`、`IDTag_L`、`Pouch_L`、`WristChain_R`）、3 个下半身碰撞体（`PelvisCollider`、`ThighCollider_L/R`）以及 Face SDF 头部世界朝向每帧同步。

### 2.3 平滑外力合成模型（`spring_bone_simulator_3d.gd`）

脚本在 `_physics_process(delta)` 中以 60 Hz 固定步长计算世界空间合外力，随后变换到 `Skeleton3D` 局部空间写入 `external_force`：

1. **瞬移保护**：单帧位移 `disp.length() > 1.5 m` 时，清零 `_vel_fast`、`_vel_slow`、`_smoothed_yaw_vel`、`_smoothed_force`、`_stride_phase`、`_ripple_phase` 并调用 `reset()`，避免角色传送或场景重置时头发瞬间拉爆。
2. **双时间常数指数滤波**：
   - 快通道：`vel_fast_rate = 10.0`
   - 慢通道：`vel_slow_rate = 3.0`
   - 带通速度差：`vel_delta = _vel_fast - _vel_slow`，只在启停、变向、起跳、落地阶段产生平滑惯性滞后，彻底过滤单帧速度尖刺。
3. **六个外力分量叠加**：
   - **环境微风 + 阵风**：沿归一化 `wind_direction` 叠加低频双正弦阵风（`0.65` / `1.15 rad/s`）与正交微扰（`0.85 rad/s`）。
   - **稳态空气阻力 + 升力**：水平方向 `-horiz_vel * air_drag_strength`；垂直方向叠加奔跑抬升 `clamp(horiz_speed * run_lift_strength, 0.0, 0.95)` 与下落上浮 `clamp(-_vel_slow.y * fall_lift_strength, 0.0, 0.85)`。
   - **带通惯性滞后**：水平 `-vel_delta.xz * inertia_strength`，垂直 `clamp(-vel_delta.y * vertical_inertia_strength, -0.95, 0.95)`。
   - **转向横向甩动**：角速度限幅至 `±12 rad/s` 后经 `6.0` 低通平滑，沿角色右侧反方向施加 `clamp(_smoothed_yaw_vel * yaw_inertia_strength, -1.15, 1.15)`。
   - **步态律动**：步频随水平速度在 `1.75–2.85 Hz` 平滑插值，使用单调积分 `_stride_phase`（`fposmod(..., TAU * 1000.0)`）产生左右横摆（`stride_sway_strength = 0.24`）与二倍频上下弹动（`stride_bounce_strength = 0.16`），并由 `smoothstep(0.15, 1.35, horiz_speed)` 平滑淡入淡出。
4. **限幅、二次低通与局部空间映射**：
   - 合外力模长上限：`max_external_force = 1.05`；
   - 二次指数平滑：`force_smooth_rate = 14.0`；
   - 坐标系转换：`external_force = skel.global_basis.orthonormalized().inverse() * _smoothed_force`。
5. **分链异步重力微澜**：单调积分 `_ripple_phase`（速率随移动在 `0.90–2.0` 插值），按链索引错开相位 `phase = _ripple_phase * (1.0 + 0.07 * i) + i * 1.37`，逐链调用 `set_gravity_direction(i, gdir)` 形成非同步波浪呼吸感。

### 2.4 微观发梢顶点层（`hair_strand.gdshader`）

- 仅对发梢权重生效：`tip_mask = pow(smoothstep(0.30, 1.0, UV.y), 1.5)`，确保发根完全锁定头模。
- **局部空间相位**：使用 `UV.x * 23.0 + dot(VERTEX, vec3(1.8, 1.2, 1.8))` 而非世界坐标，避免角色奔跑时空间相位快速滚动产生高频水波纹闪烁。
- **外部单调相位**：`spring_bone_simulator_3d.gd` 每物理帧单调累加 `_flutter_phase` 并传入 `hair_flutter_phase`（`use_external_flutter_phase = true`），避免着色器内 `TIME * speed` 在变速瞬间发生相位跳变。
- **偏移限幅**：沿 `TANGENT` / `NORMAL` 的微颤与局部风弯总位移硬限幅为 `0.026 m`。
- **底帽隔离**：`_cache_hair_materials()` 与 `apply_a01_toon.gd` 自动对 `Scalp` / `BaseCap` 材质禁用 `enable_strand_physics = false`。

---

## 3. 导出参数速查与调参指南

### 3.1 `spring_bone_simulator_3d.gd` 全部 `@export` 参数

| 参数 | 默认值 | 作用 |
| :--- | :---: | :--- |
| `ignore_root_movement` | `true` | 为 `true` 时使用 `CENTER_FROM_NODE` + `NodePath("..")`（配合脚本平滑外力模拟世界惯性） |
| `wind_direction` | `(0.76, 0.04, 0.64)` | 环境微风方向（脚本内自动归一化） |
| `ambient_wind_strength` | `0.05` | 基础微风强度 |
| `gust_strength` | `0.035` | 低频阵风附加振幅 |
| `air_drag_strength` | `0.14` | 奔跑/行走时的稳态空气阻力系数（决定持续向后飘的幅度） |
| `run_lift_strength` | `0.045` | 水平移动产生的轻微向上升力系数 |
| `inertia_strength` | `0.18` | 启停/变向时的水平带通惯性系数 |
| `vertical_inertia_strength` | `0.14` | 起跳/落地时的垂直带通惯性系数 |
| `fall_lift_strength` | `0.16` | 下落过程中头发上扬的升力系数 |
| `yaw_inertia_strength` | `0.07` | 转身/旋转视角时的横向甩动系数 |
| `stride_sway_strength` | `0.24` | 移动步态引起的左右摆动振幅 |
| `stride_bounce_strength` | `0.16` | 移动步态引起的上下起伏振幅 |
| `vel_fast_rate` | `10.0` | 快通道速度指数滤波速率 |
| `vel_slow_rate` | `3.0` | 慢通道速度指数滤波速率 |
| `force_smooth_rate` | `14.0` | 合外力二次平滑速率 |
| `max_external_force` | `1.05` | 最终外力模长上限 |
| `shader_flutter_base` | `0.0014` | 静止时的发梢顶点微颤基础振幅 |
| `shader_flutter_speed_base` | `1.5` | 静止时的发梢顶点微颤基础角速度 |
| `setup_hair_now` | `false` | 编辑器勾选一次即可按脚本默认值重建 9 条链与 3 个碰撞体 |

### 3.2 常见调参配方

- **行走飘动想更明显 / 更克制**：调整 `stride_sway_strength`（`0.20–0.32`）与 `air_drag_strength`（`0.10–0.18`）。
- **冲刺甩幅偏大 / 偏小**：调整 `air_drag_strength` 与 `max_external_force`（`0.85–1.15`）。
- **转身甩发更有存在感**：提高 `yaw_inertia_strength`（建议不超过 `0.12`，防止急转过冲）。
- **全速冲刺时头顶呆毛（`Ahoge`）弯折略平**：在 `aila_skin.tscn` 中单独提高 `settings/0/stiffness/value`（当前 `1.40`），或调低 `Ahoge` 的外力响应后再勾选/保存场景。
- **重建默认骨链与碰撞体**：在 Godot 编辑器选中 `Aila_Skin/Armature_A01/Skeleton3D/SpringBoneSimulator3D`，勾选 Inspector 中的 `setup_hair_now`，会自动写入全部 9 条链与 3 个碰撞体参数。

---

## 4. Godot 4.8 踩坑与排错记录

### 4.1 直接启动主场景时 `SpringBoneSimulator3D` 永久冻结为 `0.00°`

**现象**：通过 `change_scene_to_file()` 加载 `world.tscn` 时头发完全正常，但直接运行主场景（`godot --path .`、`godot --path . res://scene/maps/world.tscn` 或编辑器 F5/F6 内嵌窗口）时，头发在全程冲刺中保持静止 rest 姿态。

**对照实验**（纯 `main_scene` 启动、无常驻探针、Forward+ D3D12、`VSYNC_DISABLED`、`max_fps = 165`）：

| 对照项 | 处理方式 | 视觉结果 | `BackC_03` 偏转 / 位移 |
| :--- | :--- | :--- | :---: |
| `ctrl` | 保持原状 | 完全静止 | `0.00° / 0.00 cm` |
| `sig` | 仅连接 `modification_processed`（实测触发 255 次） | 完全静止 | `0.00° / 0.00 cm` |
| `toggle_def` | `_ready()` 中 `active = false` + `call_deferred` 重新启用 | 正常飘动 | `72.67° / 10.27 cm` |
| `addrem` | 下一帧在 `Skeleton3D` 上增删临时 `SkeletonModifier3D` | 正常飘动 | `69.57° / 10.49 cm` |

**结论与修复**：在直接启动主场景时，`SpringBoneSimulator3D` 回调虽每帧触发，但内部状态一直锁定在零输出（即便后续运行中同步 `active = false; active = true; reset()` 也无法恢复）。在 `_ready()` 末尾先关闭 `active = false`，再通过 `call_deferred("_activate_simulator")` 于场景树就绪后恢复 `active = true` 并调用 `reset()`，即可零开销、无临时节点彻底规避该问题。

### 4.2 切勿将 `Skeleton3D` / `AnimationTree` 设为 `PHYSICS (0)` 模式

在 Forward+ D3D12 下，将 `Skeleton3D.modifier_callback_mode_process` 与 `AnimationTree.callback_mode_process` 设为 `0 (PHYSICS)` 会导致 GPU 骨骼蒙皮冻结、角色全身动画消失。必须保持 Godot 默认值 `1 (IDLE)`。

### 4.3 Godot Issue #125026：非 `Skeleton3D` 自定义 `center_node` 的远处碰撞体错位

当 `SpringBoneSimulator3D` 使用 `CENTER_FROM_NODE` 且 `center_node` 指向非父级 `Skeleton3D` 的辅助节点时，引擎在将 `SpringBoneCollision3D` 变换到模拟空间的过程中矩阵乘法顺序有误，导致碰撞体随角色与世界原点 `(0, 0, 0)` 的距离线性漂移。

**规避方案**：将 `center_node` 固定为父级 `Skeleton3D`（`NodePath("..")`），此时变换矩阵与骨骼自身抵消，角色无论移动到多远都不再产生碰撞体错位，同时也消除了 60 Hz 根位移与高刷渲染之间的混叠抖动；世界空间惯性与风阻统一由 `spring_bone_simulator_3d.gd` 的平滑外力模型合成。

### 4.4 着色器 `TIME * speed` 变速相位突变

若在顶点着色器中使用 `sin(TIME * hair_flutter_speed)`，当角色启停导致 `hair_flutter_speed` 动态变化时，相位 `TIME * Δspeed` 会随 `TIME` 增大而剧烈放大，引发发梢高频炸裂抖动。改为由 CPU 在 `_physics_process` 中单调积分 `_flutter_phase` 后传入 `hair_flutter_phase`（`use_external_flutter_phase = true`）彻底根除。

### 4.5 静止姿态碰撞体穿入导致持续高频弹跳

旧版 `HeadCollider` / `CollarCollider` 半径偏大，在 rest 姿态即与部分发根骨链穿入（负间隙），导致 `SpringBoneSimulator3D` 每帧在碰撞推出与刚度拉回之间高频震荡。收紧碰撞体至上表尺寸后，`min_clearance = +0.0056 m`、`negative_count = 0`。

---

## 5. 验证方法与实测基准

### 5.1 跨平台验证命令（在项目根目录执行）

以下示例假设 `godot` 已在 `PATH` 中；如未配置，请替换为本地 Godot 4.8 .NET 控制台可执行文件路径（例如 `Godot_v4.8-stable_mono_win64_console.exe`）。

Windows（PowerShell）：

```powershell
# 首次拉取仓库或更换资源后生成缓存
godot --headless --path . --import

# 主场景无头启动冒烟测试（预期退出码 0，无脚本/着色器/C# 错误）
godot --headless --path . --quit-after 5

# 启动主场景实机观察头发动态（Walk / Jog / Sprint / Turn / Jump）
godot --path .
```

Linux / macOS（bash / zsh）：

```bash
# 首次拉取仓库或更换资源后生成缓存
godot --headless --path . --import

# 主场景无头启动冒烟测试（预期退出码 0，无脚本/着色器/C# 错误）
godot --headless --path . --quit-after 5

# 启动主场景实机观察头发动态（Walk / Jog / Sprint / Turn / Jump）
godot --path .
```

### 5.2 实测基准数据（当前提交配置）

| 测试项 | 结果 | 备注 |
| :--- | :--- | :--- |
| 静止姿态碰撞体间隙 | `min_clearance = +0.0056 m`, `negative_count = 0` | 检查全部 9 条链骨原点与尾部 |
| `set_gravity_direction()` 连续性 | `0.079°–0.137°/tick` | 无阶跃跳变 |
| 待机（60 / 120 FPS） | `max_step = 0.04–0.10 deg/f`, `0 rev (0.0 Hz)` | 微风呼吸感平稳 |
| 慢跑（60 / 120 FPS） | `BackC_03`: `87.9°`（60 FPS）/ `84.2°`（120 FPS） | 低频反转 `0–1` 次（`0.0–0.3 Hz`） |
| 180° 快速转向（60 FPS） | `BackC_03 = 63.9°`, `0 rev` | 反向甩动顺滑无过冲 |
| 跳跃落地（60 FPS） | `BackC_03 = 51.3°`, `FrontL_03 = 27.3°` | 无前后翻转 |
| Shader 微颤相位稳定性 | `max_dphase = 0.04181 rad/tick`（目标 `< 0.06`） | `use_external_flutter_phase = true` |
| 纯 `main_scene` 实机渲染（D3D12） | 行走/冲刺/转向（`125–126 FPS`）与远点坠落（`32.26, -6.23, -17.8`, `123 FPS`）均自然飘动 | 无冻结、无碰撞体漂移穿模 |
| 清理临时代码后无头冒烟 | `--quit-after 5` 退出码 `0` | 仅存在已知引擎退出时 RID/ObjectDB 清理噪声 |

---

## 6. 已知边界与后续扩展方向

- **已验证边界说明**：上述实机验证均在命令行直接启动主场景（Forward+ D3D12）下完成，尚未通过自动化方式直接操控 Godot 编辑器 `embed_on_play=true` 内嵌播放窗格；建议改动参数后在编辑器内按 F5/F6 复核一次实际观感。
- **已知无关现象**：直接启动主场景时，`Aila` 在第 0 个物理帧前会出现一次与头发系统无关的初始水平偏移（`(0.119, 0.135, -0.093)` → `(0.59, 0.132, -0.463)`），本次未触碰角色出生/移动逻辑。
- **后续扩展建议**：
  1. **室内/风区屏蔽**：接入 `Area3D` 环境风区权重，使角色进入室内或门廊时自动衰减 `ambient_wind_strength` 与 `gust_strength`。
  2. **高帧率一致性跟踪**：关注上游 Godot `SpringBoneSimulator3D` 帧率相关性问题（GitHub Issue #103229）与非 `Skeleton3D` 中心节点碰撞错位问题（GitHub Issue #125026）的官方修复进展。
  3. **材质联动**：在雨天或高速载具行驶状态下，联动调整发梢微颤强度、风弯系数及湿度着色参数。
  4. **呆毛精细曲线**：若后续觉得全速冲刺侧视时呆毛（`Ahoge`）弯折略偏平，可微调 `Ahoge` 链 `stiffness` 或单独配置分段阻尼曲线。
