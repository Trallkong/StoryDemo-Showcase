# NVIDIA DLSS 与 Reflex 集成设计文档

本文档记录 StoryDemo 在 **Godot 4.8-stable（.NET / Vulkan Forward+）** 上集成开源 GDExtension 插件 [`M-Rocchinotti/godot-latency-upscaling`](https://github.com/M-Rocchinotti/godot-latency-upscaling)（`v1.0.0`，MIT 协议）的实现方案、Godot 4.8 兼容性补丁、项目接入方式、常见问题及实机验证结果。通过该方案，项目在不修改或重编 Godot 引擎源码的前提下获得了 **NVIDIA Reflex Low Latency** 与 **DLSS Super Resolution / DLAA** 支持。

---

## 资产分布与文件说明

| 资产类型 | 文件路径 / 公开样例 | 用途与说明 |
| :--- | :--- | :--- |
| **Godot 4.8 兼容补丁（公开样例）** | [`samples/rendering_and_upscaling/godot48_latency_upscaling.patch`](../samples/rendering_and_upscaling/godot48_latency_upscaling.patch) | 针对上游 `v1.0.0` 的 3 处最小 C++ 补丁（版本校验、UBO 偏移、MSAA 深度解析标志） |
| **跨平台 C# 集成摘录（公开样例）** | [`samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs`](../samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs) | `DebugOverlay` 轮询状态条目与 `ResetDlssHistory()` 安全调用示例 |
| **相机硬切重置摘录（公开样例）** | [`samples/rendering_and_upscaling/dlss_camera_cut_reset.gd`](../samples/rendering_and_upscaling/dlss_camera_cut_reset.gd) | 视角切换、载具镜头交接与过场切镜的 GDScript 历史帧重置模式 |
| **GDExtension 配置与插件** | `addons/latency_upscaling/latency_upscaling.gdextension`<br/>`addons/latency_upscaling/plugin.cfg`<br/>`addons/latency_upscaling/latency_upscaling_plugin.gd` | 扩展入口声明（Windows x86_64）、编辑器插件菜单项（状态打印与运行时下载）与导出检查 |
| **编译动态库** | `addons/latency_upscaling/bin/` | 含本地编译的 `template_debug` 与 `template_release` 两个 Godot 4.8 适配 DLL（不含 `.lib`/`.exp`/`.pdb` 或 C++ 源码） |
| **NVIDIA 运行时清单与锁文件** | `addons/latency_upscaling/nvidia_runtime.json`<br/>`addons/latency_upscaling/nvidia_runtime.lock.json` | 固定 `NVIDIA-RTX/Streamline` `v2.14.1` 发布包、协议文本与全部 DLL 的 SHA-256 校验值 |
| **NVIDIA 运行时目录（未入库）** | `addons/latency_upscaling/bin/nvidia/` | 由各开发者本机同意 NVIDIA RTX SDKs License 后下载生成，内含 `.gitignore`（`*`）与 `.gdignore`，**不提交到 Git 也不打入 PCK** |
| **项目配置** | `project.godot` | 启用插件、切换 Windows 渲染驱动至 Vulkan、关闭 `msaa_3d` 并设置 `dlss/quality=2`（Quality） |
| **接入业务脚本（私有仓库）** | `script/camera/player_camera_controller.gd`<br/>`script/camera/car_camera_controller.gd`<br/>`scene/cg/beginner/cg_beginner.gd`<br/>`scene/bed/Bed.cs`<br/>`scene/ui/debug_overlay/DebugOverlay.cs` | 显式相机硬切/传送处重置 DLSS 历史帧，以及 F3 调试叠加层实时显示 `DLSS`、`Reflex` 与 `Render` |

> **说明**：`addons/latency_upscaling/bin/nvidia/` 受 NVIDIA 许可协议限制，不会随仓库分发；每台新开发机需按 [1.6 节](#16-新机器初始化获取-nvidia-streamline-运行时) 自行确认协议并拉取。

---

## 1. 实现原理与方法

### 1.1 插件架构与工作链路

1. **进程内 Vulkan 加载器挂钩（CORE 初始化阶段）**：插件在 Godot 创建 `DisplayServer` 和 Vulkan 设备之前，于内存中对宿主进程的 `LoadLibraryA` / `LoadLibraryW` / `LoadLibraryExA` / `LoadLibraryExW` 导入表（IAT）安装挂钩，建立轻量 Vulkan 分发层。
2. **NVIDIA Reflex 低延迟通路**：在支持 `VK_NV_low_latency2` 的 NVIDIA 显卡上自动注入 `VK_NV_low_latency2` 与 `VK_KHR_present_id`，把主循环各阶段（模拟、提交、呈现、输入采样）的延迟标记与休眠节奏接入驱动。
3. **Streamline 互操作与 Forward+ 超分槽位接管**：
   - 若检测到已安装并通过签名的 NVIDIA Streamline 运行时，则将 Vulkan 调用经由 `sl.interposer.dll` 转发；
   - 在 Forward+ 渲染器下将主视口置于 `FSR2` 缩放模式以获取引擎的抖动（Halton 序列）、深度与速度缓冲，随后将渲染缓冲切换为 `VIEWPORT_SCALING_3D_MODE_METALFX_TEMPORAL`（Vulkan 上映射为 `SCALE_NONE`，避免 Godot 内置 FSR2 重复执行）；
   - 通过挂载 `EFFECT_CALLBACK_TYPE_POST_TRANSPARENT` 的 `CompositorEffect`（`LatencyUpscalingEffect`）记录占位计算着色器派发，并在命令缓冲录制拦截层将其替换为真实的 `sl.dlss` 评估调用；
   - 额外通过 `VelocityFill` 计算着色器补齐远平面（天空/背景）的相机重投影运动矢量，减少镜头旋转时的背景残影。

### 1.2 Godot 4.8 兼容性补丁与本地编译方法

上游 `v1.0.0` 官方 Release 仅面向 Godot `4.7.x` 并在启动时硬拦截其他次版本，因此无法直接解压使用。核对上游 Issue #2 与 Godot `4.8-stable` 源码（`servers/rendering/renderer_rd/storage_rd/render_scene_data_rd.h`）后，在上游 `v1.0.0` 源码上应用了以下 **3 处最小补丁**（完整 diff 见 [`godot48_latency_upscaling.patch`](../samples/rendering_and_upscaling/godot48_latency_upscaling.patch)）并重新编译：

1. **放行 Godot 4.8 版本校验**（`src/godot/bootstrap.h`、`src/godot/bootstrap.cpp`）
   - 在 `BootState` 中新增 `int godot_minor = 0;`；
   - 在 `bootstrap_core()` 中记录 `g_state.godot_minor = minor;`，并将校验条件从 `minor != 7` 改为 `(minor != 7 && minor != 8)`。
2. **按版本选择场景 UBO 偏移**（`src/godot/upscaler.cpp`）
   - Godot 4.8 在 `RenderSceneDataRD::UBO` 的 `taa_frame_count` 之前新增了 16 字节字段（`float reflection_color[3]; uint32_t pad;`），导致 `taa_frame_count` 偏移量由 `2820` 移至 `2836`；
   - 将原常量替换为按引擎次版本动态选择：
     ```cpp
     constexpr uint32_t UBO_TAA_FRAME_COUNT_OFFSET_4_7 = 2820;
     constexpr uint32_t UBO_TAA_FRAME_COUNT_OFFSET_4_8 = 2836;

     uint32_t ubo_taa_frame_count_offset() {
         return boot_state().godot_minor >= 8 ? UBO_TAA_FRAME_COUNT_OFFSET_4_8 : UBO_TAA_FRAME_COUNT_OFFSET_4_7;
     }
     ```
   - 在 `Upscaler::debug_readbacks(...)` 中调用 `ubo_taa_frame_count_offset()`。
3. **显式声明需要解析后的 MSAA 深度缓冲**（`src/godot/upscaler.cpp`）
   - Godot 4.8 仅在 `CompositorEffect` 显式开启 `set_access_resolved_depth(true)` 时才为 `POST_TRANSPARENT` 效果执行 MSAA 深度解析；
   - 在 `LatencyUpscalingEffect::LatencyUpscalingEffect()` 构造函数中 `set_needs_motion_vectors(true);` 之后新增 `set_access_resolved_depth(true);`。

此外，若使用 **Visual Studio 2026（MSVC 14.52）** 配合 SCons `4.11.1`，在 `SConstruct` 的 `env = godot_cpp_env.Clone()` 之后需兜底设置：

```python
if not env.get("MSVS_VERSION"):
    env["MSVS_VERSION"] = "14.5"
```

#### 本地复现编译步骤（Windows x64，建议在项目根目录外的临时目录操作）

前置依赖：Git、Python 3.10+（推荐 3.12）、MSVC x64 构建工具（含 `vcvars64.bat`）。

```powershell
# 1. 在项目外拉取上游 v1.0.0 与子模块
git clone --branch v1.0.0 --depth 1 --recurse-submodules --shallow-submodules `
    https://github.com/M-Rocchinotti/godot-latency-upscaling.git <build-dir>

# 2. 应用 godot48_latency_upscaling.patch（以及 VS 2026 所需的 SConstruct MSVS_VERSION 兜底）
git -C "<build-dir>" apply <path-to-godot48_latency_upscaling.patch>

# 3. 创建虚拟环境并安装固定版本 SCons（替换 <python3> 为真实 Python 可执行文件）
<python3> -m venv "<build-dir>\.venv"
& "<build-dir>\.venv\Scripts\python.exe" -m pip install --disable-pip-version-check -r "<build-dir>\tools\requirements-build.txt"
```

在 **x64 Native Tools Command Prompt**（或先执行 `call "<VS安装目录>\VC\Auxiliary\Build\vcvars64.bat"`）中编译并运行单元测试：

```bat
"<build-dir>\.venv\Scripts\python.exe" -m SCons -C "<build-dir>" -j8 target=template_debug
"<build-dir>\.venv\Scripts\python.exe" -m SCons -C "<build-dir>" -j8 target=template_release
"<build-dir>\.venv\Scripts\python.exe" -m SCons -C "<build-dir>" -j8 unit_tests
"<build-dir>\build\unit_tests\unit_tests.exe"
```

> 若在 Linux/macOS 下仅用于查看或对比源码，可使用相同的 `git clone` 命令；该插件的 Vulkan IAT 挂钩为 Win32 专用，不支持在非 Windows 平台编译输出可用库。

编译完成后，仅将 `<build-dir>\addons\latency_upscaling\` 下的插件脚本、清单、许可、`bin\.gitkeep` 以及两个 DLL（`godot_latency_upscaling.windows.template_debug.x86_64.dll` 与 `godot_latency_upscaling.windows.template_release.x86_64.dll`）拷贝到工程 `addons/latency_upscaling/`。

### 1.3 项目渲染与插件默认配置（`project.godot`）

| 设置项 | 当前生效值 | 说明 |
| :--- | :--- | :--- |
| `editor_plugins/enabled` | 含 `res://addons/latency_upscaling/plugin.cfg` | 启用编辑器状态报告、Tools 菜单下载弹窗及导出自动携带运行时 |
| `rendering/rendering_device/driver.windows` | `"vulkan"`（引擎默认值） | 从原 `"d3d12"` 切回 Vulkan Forward+（Godot 保存默认值时省略该行） |
| `rendering/anti_aliasing/quality/msaa_3d` | `0`（禁用，引擎默认值） | 从原 `1`（2x MSAA）关闭，避免与 DLSS/DLAA 时间抗锯齿重叠（默认值同样省略） |
| `latency_upscaling/general/enabled` | `true`（插件内置默认） | 启用 Vulkan 挂钩 |
| `latency_upscaling/reflex/mode` | `1`（`On`，插件内置默认） | 默认开启 NVIDIA Reflex Low Latency |
| `latency_upscaling/dlss/enabled` | `true`（插件内置默认） | 启动时加载 DLSS 运行时 |
| `latency_upscaling/dlss/quality` | `2`（`Quality`） | 写入 `project.godot` 覆盖默认 `Auto (0)` |
| `latency_upscaling/fg/enabled` | `false`（插件内置默认） | 暂不开启帧生成（原因见 [第 4 节](#4-不足与期望)） |

`latency_upscaling/dlss/quality` 枚举取值：`0 = Auto`、`1 = DLAA`、`2 = Quality`、`3 = Balanced`、`4 = Performance`、`5 = Ultra Performance`。

**为何默认选 `Quality (2)` 而非 `Auto (0)`**：插件的 `Auto` 档遵循 NVIDIA 建议，在输出分辨率低于 `1920×1080` 时自动关闭 DLSS；而 StoryDemo 默认窗口为 `1280×720`，选用 `Quality` 可在默认窗口直接生效（`853×480 → 1280×720`）。

### 1.4 相机硬切历史帧重置与跨平台安全接入

`LatencyUpscaling` 单例仅在插件 DLL 成功加载的平台（Windows x86_64）存在。若在脚本中直接引用全局类名，在未加载扩展的平台或导出排除插件时会解析失败。因此所有业务脚本均通过 `Engine.has_singleton("LatencyUpscaling")` / `Engine.HasSingleton("LatencyUpscaling")` 安全调用（完整摘录见 [`dlss_camera_cut_reset.gd`](../samples/rendering_and_upscaling/dlss_camera_cut_reset.gd) 与 [`dlss_reflex_integration_excerpt.cs`](../samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs)）：

```gdscript
func _reset_dlss_history() -> void:
	if Engine.has_singleton("LatencyUpscaling"):
		Engine.get_singleton("LatencyUpscaling").reset_dlss_history()
```

```csharp
private static void ResetDlssHistory()
{
	if (Engine.HasSingleton("LatencyUpscaling"))
	{
		Engine.GetSingleton("LatencyUpscaling").Call("reset_dlss_history");
	}
}
```

虽然插件自身已支持根据相机对象切换、单帧旋转角（默认 `60°`）与位移（默认 `10m`）自动判定硬切，但在以下显式硬切与传送点补充了主动重置，避免短距离瞬移或黑屏渐变切镜后残留上一帧历史：

- `script/camera/player_camera_controller.gd`：`_apply_view_switch()`、`activate()`
- `script/camera/car_camera_controller.gd`：`activate()`、`deactivate()`、`snap_behind_target()`
- `scene/cg/beginner/cg_beginner.gd`：`camera_2` ~ `camera_5` 优先级切换后
- `scene/bed/Bed.cs`：角色上床与返回 `_lastPlayerPosition` 后

### 1.5 F3 调试叠加层集成（`DebugOverlay.cs`）

`scene/ui/debug_overlay/DebugOverlay.cs` 新增 `UpdateLatencyUpscalingEntries()`（摘录见 [`dlss_reflex_integration_excerpt.cs`](../samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs)），在 `_Ready()`、按 `F3` 切换显示（`Toggle()`）及 `_Process()` 按 `UpdateInterval` 刷新以下条目：

- 单例可用时：
  - `DLSS`：`get_dlss_status()`（如 `active (Quality, 853x480 -> 1280x720)` 或未安装运行时原因）
  - `Reflex`：`get_reflex_status()`（如 `active`）
  - `Render`：当 `renderSize.X > 0 && targetSize.X > 0` 时显示 `宽x高 -> 宽x高`，否则移除该条目
- 单例不可用时：`DLSS` 显示 `"extension not loaded"`，并移除 `Reflex` 与 `Render`。

### 1.6 新机器初始化：获取 NVIDIA Streamline 运行时

1. 使用 **Godot 4.8 .NET** 打开本项目；
2. 首次启动会弹出 **NVIDIA DLSS runtime** 下载窗口（若未弹出，通过菜单 **`Project -> Tools -> Latency & Upscaling: Get the NVIDIA DLSS Runtime...`** 打开）；
3. 等待两份协议（`nvngx_dlss.license.txt` 与 `license.txt`）均显示并通过 SHA-256 校验，阅读并勾选同意 **NVIDIA RTX SDKs licence**，点击 **Download**（下载包约 276 MB，解压安装约 70 MB 至 `addons/latency_upscaling/bin/nvidia/`）；
4. 下载完成后**重启一次 Godot 编辑器**，按 **F5** 运行游戏并按 **F3** 查看 `DLSS`、`Reflex` 与 `Render` 状态。

如需在命令行核验安装状态，可对照 `addons/latency_upscaling/nvidia_runtime.json` 与 `nvidia_runtime.lock.json` 检查文件清单与哈希。

---

## 2. 遇到的问题以及解决方法

1. **上游 `v1.0.0` 官方预编译包无法在 Godot 4.8 使用**
   - **原因**：`bootstrap.cpp` 硬拦截非 `4.7.x` 引擎；Godot 4.8 在 `RenderSceneDataRD::UBO` 新增 16 字节 `reflection_color` + `pad` 导致 `taa_frame_count` 偏移量从 `2820` 变为 `2836`；且 `POST_TRANSPARENT` 效果需显式调用 `set_access_resolved_depth(true)` 才能获取解析后的 MSAA 深度缓冲。
   - **解决方法**：核对 Godot `4.8-stable` 源码并应用 [1.2 节](#12-godot-48-兼容性补丁与本地编译方法) 的 3 处最小补丁，在本地编译出适配 4.8 的 Debug/Release DLL，并通过 UBO 回读测试验证 `ubo_checks: 10 / ubo_mismatches: 0`。

2. **VS 2026（MSVC 14.52）下 SCons 编译报 `TypeError: expected string or bytes-like object, got 'NoneType'`**
   - **原因**：使用 `vcvars64.bat` 初始化环境后，`SConstruct` 通过 `MSVC_USE_SETTINGS` 跳过 Visual Studio 自动探测，导致 `MSVS_VERSION` 为 `None`，触发 SCons 内部 `_dllEmitter` 的 `msvs_parse_version(None)` 异常。
   - **解决方法**：在 `SConstruct` 克隆 `godot_cpp_env` 后显式兜底 `if not env.get("MSVS_VERSION"): env["MSVS_VERSION"] = "14.5"`，确保 `SharedLibrary` 与 `Program` 构建目标均可正常运行。

3. **原项目配置与 DLSS 默认行为冲突**
   - **原因**：`project.godot` 原 Windows 渲染驱动为 `"d3d12"`（插件仅支持 Vulkan），且启用了 `msaa_3d=1`（与 DLSS 抗锯齿重叠）；同时默认窗口为 `1280×720`，插件内置的 `Auto` 档在低于 `1080p` 时会自动关闭 DLSS。
   - **解决方法**：将 Windows 驱动切回 `"vulkan"`、关闭 `msaa_3d`（`0`），并将 `latency_upscaling/dlss/quality` 显式设为 `2`（`Quality`）。

4. **下载弹窗中“下载”按钮始终呈灰色不可点击**
   - **原因**：弹窗要求**全部**协议文本均从 `raw.githubusercontent.com` 加载并通过 SHA-256 校验后才解锁下载按钮。实测中第一份 `nvngx_dlss.license.txt` 校验成功，但第二份 Streamline MIT `license.txt` 超时失败（显示 `result 13, HTTP 0`，即 `HTTPRequest.RESULT_TIMEOUT` 30 秒超时）。
   - **解决方法**：关闭并重新打开弹窗重试（已通过校验的第一份协议会自动保留，仅重试失败项）；若网络仍不稳定，在 **`编辑器 -> 编辑器设置 -> Network -> HTTP Proxy`** 中配置本地代理主机与端口后再拉取协议与 276 MB 的 `streamline-sdk-v2.14.1.zip`。

---

## 3. 验证结果与未测边界

### 已验证项（Windows x64，RTX 4070 Laptop GPU，驱动 `621.47`，Godot 4.8-stable .NET，Vulkan Forward+）

| 验证项 | 命令 / 场景 | 结果 |
| :--- | :--- | :--- |
| C++ 单元测试 | `unit_tests.exe` | **`175 passed, 0 failed`** |
| C# 编译检查 | `dotnet build StoryDemo.sln --no-restore` | **`0 个警告，0 个错误`** |
| 无头启动冒烟测试 | `<godot_console> --headless --path . --quit-after 5` | 正常退出，`.godot/extension_list.cfg` 自动注册扩展（仅含引擎已知退出泄漏提示） |
| 4.8 补丁与 UBO 偏移探测 | Debug `reference` 后端 + 10 帧 UBO 回读（`world.tscn`） | `frames_upscaled=42`、`jitter.checks=41 / mismatches=0`、**`ubo_checks=10 / ubo_mismatches=0`** |
| 真 NVIDIA DLSS 实机探测 | `world.tscn` 窗口化运行 60 帧 | **`backend="dlss"`**，`DLSS 310.9.1 through Streamline 2.14.16`（签名校验通过，`sl.interposer.dll` 已接管），**`active (Quality, 853x480 -> 1280x720)`**，`evaluated=57`，`substituted=57/57`，`failed=0`，`declined=0`，`reflex.active=true`（`sleeps=59`、`sleep_timeouts=0`），`warnings=[]` |
| Git 安全检查 | `git status -s -uall -- addons/latency_upscaling/bin` | `bin/nvidia/` 已完整忽略，未进入版本控制 |

### 未测边界

- 未在非 RTX 显卡（GTX 10/16、AMD、Intel 核显）上实测回退路径。
- 未验证 Windows Release 导出包是否正确携带并加载可执行文件旁的 `nvidia/` 目录。
- 未在 `ocean_map.tscn`、`vehicle_test_map.tscn`、`tree_gallery.tscn` 等场景逐一进行主观画质审查（如透明水面折射、发丝各向异性高光在 DLSS 下的稳定性）。
- 未进行系统性的 FPS 与端到端延迟对比基准测试（Off / Reflex On / DLSS 各档位）。
- 未启用或测试 Frame Generation（DLSS-G）路径。

---

## 4. 不足与期望

- **暂未开启帧生成（DLSS-G / MFG）**：本机 RTX 4070 硬件支持 2x 帧生成，但若直接开启，当前直接绘制在主视口上的 HUD 会在插帧画面中产生重影。后续如需开启，应先将 HUD 拆分到独立透明 `SubViewport`，每帧调用 `set_hudless_source()` 与 `set_ui_layer()`，并在 `is_frame_generation_recomposing()` 为 `true` 时隐藏自绘 HUD 合成层，同时关闭 VSync。
- **缺少游戏内设置菜单**：目前切换档位需在 `项目设置 -> Latency Upscaling` 中调整。后续可在游戏暂停/设置界面暴露 `dlss_enabled`、`dlss_quality`、`reflex_mode` 与 `reflex_fps_limit` 控制项（遵循 NVIDIA UI 命名规范并在不可用时禁用）。
- **平台兼容性限制**：插件仅提供 Windows x86_64 Vulkan 动态库；后续若导出 Linux / macOS / Android / iOS / Web 预设，需在对应预设的“排除文件过滤器”中填入 `addons/latency_upscaling/*`。
- **上游同步与分发合规**：
  - 本次使用的 DLL 为基于 `v1.0.0` + 3 处补丁的本地编译版本，待上游正式发布原生支持 Godot 4.8 的 Release 后建议替换回官方构建；
  - 若未来对外分发包含 NVIDIA DLSS DLL 的构建（无论是否商用），须遵循 NVIDIA RTX SDKs License：提供不低于其保护力度的最终用户协议、在启动画面/关于页/鸣谢中标注署名与经书面审批的 NVIDIA 商标，且商用发布前需向 NVIDIA 提交上线通知（<https://developer.nvidia.com/sw-notification>）。
