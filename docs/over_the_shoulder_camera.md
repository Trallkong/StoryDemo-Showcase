# 《生化危机》风格越肩相机控制系统文档

本文档记录在通用 [`CameraController`](../samples/physics_and_camera/ots_camera_excerpt.gd) 上扩展《生化危机 2/4 重制版》风格越肩视角（Over-The-Shoulder, OTS）的实现细节、相机空间偏移与防穿墙射线方案、右键拉近瞄准与左右换肩控制，以及对吉普车与旧角色场景的后向兼容保护。

---

## 资产分布与文件类型说明

| 资产类型 | 文件路径 | 用途与说明 |
| :--- | :--- | :--- |
| **通用相机控制脚本** | [`samples/physics_and_camera/ots_camera_excerpt.gd`](../samples/physics_and_camera/ots_camera_excerpt.gd)（核心摘录） | 负责一/三人称切换、手柄/鼠标轨道控制及新增的可选 OTS 越肩偏移、防穿墙与右键瞄准拉近 |
| **主角场景配置** | `players/aila/aila.tscn` | 在 Aila 的 `CameraController` 开启 `over_the_shoulder_enabled = true` 并对齐 `ThirdPersonCamera` 初始参数 |
| **兼容保留场景（未改行为）** | `vehicles/jeep/jeep.tscn`<br>`players/little_a/little_a.tscn` | 默认维持 `over_the_shoulder_enabled = false`，延续原有居中第三人称/驾驶相机参数 |
| **第三方相机底座（只读未改）** | `addons/phantom_camera/scripts/phantom_camera/phantom_camera_3d.gd` | 提供 `PhantomCamera3D` 第三人称弹簧臂碰撞、旋转与 `follow_offset` / `set_fov` 底层驱动 |

---

## 1. 实现原理与方法

### 1.1 运行期控制流水线

```mermaid
flowchart TD
    A["_physics_process / _unhandled_input"] --> B{"InputLock.IsLocked() ?"}
    B -- "是" --> C["冻结转向/瞄准并退出"]
    B -- "否" --> D{"third_person 且启用 OTS ?"}
    D -- "否" --> E["沿用原有第一人称或普通第三人称"]
    D -- "是" --> F["轮询右键按住 -> 更新 _is_aiming 与 _aim_blend"]
    F --> G["由 _get_camera_yaw_rad() 计算 camera_right 基向量"]
    G --> H["_compute_safe_lateral_offset() 脊柱到肩部防穿墙射线"]
    H --> I["指数平滑横向偏移/高度/spring_length/FOV 写入 ThirdPersonCamera"]
    I --> J{"_is_aiming ?"}
    J -- "是" --> K["角色平滑转向相机正前方 _get_camera_yaw_rad()"]
    J -- "否" --> L["角色跟随移动输入方向转向"]
```

### 1.2 相机空间右肩构图与全部配置参数

由于 `PhantomCamera3D._get_target_position_offset()`（第 1548 行）是将 `follow_offset` **在世界坐标系下** 直接加到目标坐标上，若在场景里写死 `(0.42, 1.38, 0)`，角色一转身画面构图就会跑偏到左前或背后。因此脚本每物理帧根据当前偏航角计算水平右向量 `camera_right = Basis.IDENTITY.rotated(Vector3.UP, _get_camera_yaw_rad()).x`，合成世界空间偏移：

```text
follow_offset = camera_right * _current_lateral_offset + Vector3(0.0, _current_height, 0.0)
```

- **常态越肩探索参数**（`@export_group("Over The Shoulder")`）：
  - `over_the_shoulder_enabled = false`（仅 Aila 场景显式开启为 `true`）；
  - `shoulder_offset_x = 0.42 m`、`shoulder_height = 1.38 m`、`default_spring_length = 1.65 m`、`default_fov = 68.0°`，将 Aila 稳定置于屏幕左侧约 1/3 区域、视线从右肩上方干净越出；
  - 允许滚轮在 `[min_spring_length = 0.95, max_spring_length = 4.0]` m 之间连续微调臂长；常态非瞄准奔跑时（检测 `"sprint"` 与移动输入），视场角平滑叠加 `sprint_fov_bonus = +5.0°`。
- **右键越肩瞄准拉近**（`@export_group("Over The Shoulder Aim")`）：
  - 按住鼠标右键（`MOUSE_BUTTON_RIGHT`）时切换至紧密越肩构图：`aim_spring_length = 1.05 m`、`aim_shoulder_offset_x = 0.46 m`、`aim_shoulder_height = 1.42 m`、`aim_fov = 52.0°`（使用 `third_person_camera.set_fov` 仅驱动第三人称 `Camera3DResource`，不干扰第一人称）；
  - 鼠标与手柄视角灵敏度同步乘以插值系数 `aim_sensitivity_scale = 0.65`，并以 `aim_character_turn_speed = 14.0` 让 Aila 朝向始终对准相机前方；所有状态变量均采用帧率无关指数平滑 `1.0 - exp(-speed * delta)`。
- **左右换肩与既有操作保留**：
  - 按 `Q` 键（`allow_shoulder_swap = true`）触发 `swap_shoulder()` 翻转 `_shoulder_side`（`+1.0` 右肩 <-> `-1.0` 左肩），平滑横移构图；
  - 保留 `V` 键（`change_view`）黑屏淡入淡出一/三人称切换；切回第三人称与 `_ready()` 初始化时调用 `_apply_ots_offset_immediate()` 立刻落位，避免首帧闪跳。

### 1.3 肩部横向防穿墙射线检测（`_compute_safe_lateral_offset`）

在狭窄走廊或贴墙站立时，`PhantomCamera3D` 自带的 `ShapeCast3D` 只检测“锚点到相机”的后向射线，无法防止向右横移 `0.42 m` 的锚点本身嵌入侧墙：

- 从角色肩高脊柱中心 `target.global_position + Vector3(0, desired_height, 0)` 沿 `camera_right * sign(desired_lateral)` 发射长度 `abs(desired_lateral) + shoulder_wall_margin`（余量 `0.18 m`）的物理射线（复用 `third_person_camera.collision_mask` 并排除角色自身 RID）；
- 命中墙面时将目标横向偏移钳位到 `max(0.0, hit_dist - shoulder_wall_margin)`；
- **非对称平滑回弹**：贴墙内收时使用 `2 * shoulder_smooth_speed` 快速避让防止穿模，离开墙面时按 `shoulder_smooth_speed = 12.0` 柔和归位。

### 1.4 验证与结果

- **自动化行为验证（`verify_ots_camera.gd` 无头测试）**：验证 `aila.tscn` 开启 OTS 后的初始 `FOV = 68.0`、`spring_length = 1.65`、`_yaw = 0°` 偏移 `(0.42, 1.38, 0)`、`_yaw = 90°` 旋转后偏移 `(0, 1.38, -0.42)`、`swap_shoulder()` 翻转偏移为 `(0, 1.38, 0.42)`，以及 `jeep.tscn` 仍维持 `over_the_shoulder_enabled == false` 与 `follow_offset == (0, 1, 0)`，全部通过；
- **无头与实机验证**：`godot --headless --path . --quit-after 5` 与 2 分 28 秒实机窗口测试期间零脚本与运行报错。

---

## 2. 遇到的问题以及解决方法

1. **问题 1：`PhantomCamera3D.follow_offset` 使用世界坐标系，导致转视角后角色跑偏或挡住屏幕中心**
   - **原因**：`PhantomCamera3D` 在计算跟随锚点时直接将 `follow_offset` 累加在目标世界坐标上，并不跟随旋转角变换。
   - **解决方法**：不在场景静置横向偏移，而是由 `CameraController` 每帧通过 `_get_camera_right_vector()` 计算当前朝向的右向单位向量，动态更新世界空间 `follow_offset`。

2. **问题 2：右肩锚点贴近墙面时，侧移距离容易穿透墙体使相机看到墙内背面**
   - **原因**：`PhantomCamera3D` 的弹簧臂射线从 `follow_offset` 位置出发，若起点已在墙内，后向防穿墙无法修正。
   - **解决方法**：新增从人物中轴脊柱指向肩部外侧的 `_compute_safe_lateral_offset()` 射线检测，优先把偏移起点拉出墙面并保留 `0.18 m` 安全距离。

3. **问题 3：GDScript 调用 C# 自动加载 `InputLock.IsLocked()` 使用 `:=` 触发静态类型推断解析错误**
   - **原因**：`InputLock` 为 C# 实现，GDScript 编译器在静态解析期无法推断跨语言方法返回值类型，`var locked := InputLock.IsLocked()` 会触发 `Parse Error`。
   - **解决方法**：对跨语言返回值与 `intersect_ray()` 字典结果显式声明静态类型（`var locked: bool = ...`、`var hit_dist: float = ...`）。

4. **问题 4：按住右键瞄准期间按 `I` 打开背包或 `V` 切第一人称会导致瞄准状态卡死**
   - **原因**：若依赖离散 `pressed/released` 事件切换状态，锁定输入后松开按键会丢失释放事件。
   - **解决方法**：改为物理帧直接轮询 `Input.is_mouse_button_pressed(MOUSE_BUTTON_RIGHT)` 并由 `third_person`、`not locked` 与 `not _is_switching_view` 联合门控，同时在 `_apply_view_switch()` 中清零瞄准插值。

---

## 3. 不足与期望

1. **缺少一键切换普通居中第三人称与越肩模式的运行期快捷键（默认行为可配置化）**：目前在 `aila.tscn` 中默认直接启用了越肩视角，后续可响应新增快捷键实现运行期一键开/关越肩模式（并支持配置默认保持原有居中相机还是越肩相机）。
2. **与未来战斗、手电筒和 UI 准星的衔接**：待武器、手电筒或交互聚焦系统接入后，可根据 `is_aiming()` 显示屏幕中心准星与微微呼吸晃动，并将射线交互或射击目标点从相机中心透射到角色手部。
