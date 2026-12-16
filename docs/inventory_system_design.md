# 背包系统设计稿

> 状态：设计基准；实现进行中（2026-11-27 已有 `script/inventory/` 模型/服务骨架、`InventorySystem` Autoload、24 格背包 UI 与 `open_backpack` / `return` 输入映射；拾取、`LockedDoor`（门禁节点）、快照仍未接入）。方案部分仍是设计基准，实现进度以代码为准。
>
> 适用环境：Godot 4.8-beta5 .NET / C#，主场景 `scene/maps/world.tscn`。

## 1. 目标与范围

做一个剧情向、单机、槽位制的背包，优先服务“拾取物品、查看说明、用钥匙开门、阅读文档、背包状态快照”，不做生存数值。

**MVP 包含：**

- 24 格背包（6×4）
- 物品定义与物品目录（数据驱动）
- 拾取、堆叠、查看详情
- 钥匙类物品与 `LockedDoor`（门禁节点） 联动
- 背包界面、拾取提示、获得/背包已满提示
- 背包快照的保存/恢复接口
- 打开背包时软暂停玩家输入（不暂停整个场景树）

**MVP 不做：**

- 负重、稀有度、耐久、装备栏、热键栏
- 制作、交易、容器存储、多人
- 消耗品效果（当前没有生命/体力系统，不凭空设计数值）
- 丢弃（放到二期，避免世界掉落物的存档问题）
- 手柄导航、排序、拆分堆叠（二期）
- 独立文档阅读器（MVP 在详情面板显示描述，二期可加）

## 2. 默认决策

| 项目 | 默认方案 | 说明 |
|---|---|---|
| 容量 | 24 格（6×4） | 1280×720 下布局合适 |
| 堆叠 | 由 `ItemDefinition.MaxStack` 决定 | 钥匙/文档 1，消耗品 20，材料 50 |
| 负重 | 无 | 剧情演示不需要 |
| 打开/关闭 | `I` 打开，`I`/`Esc` 关闭 | 不用 Tab，避免和 UI 焦点导航冲突 |
| 暂停方式 | 软暂停 | 禁用玩家移动/视角/交互，不设置 `GetTree().Paused` |
| 钥匙 | 由 `LockedDoor`（门禁节点） 检查背包 | 是否消耗由门的导出开关决定 |
| 文档 | 详情面板显示描述 | 二期再做全屏阅读器 |
| 丢弃 | 二期 | 世界掉落物暂不持久化 |
| 存档 | 只提供快照，不把文件 IO 写进背包模型 | 等完整存档系统接入 |
| 中文字体 | 引入 CJK 字体并做 Theme | 不能假设默认字体覆盖中文 |

## 3. 架构

```text
ItemCatalog(.tres)
      │
      ▼
 ItemDatabase ──► InventorySystem (Autoload)
                        │
                        ├── Inventory（纯 C# 模型）
                        │      └── C# event：Changed / SlotChanged
                        │
                        ├── InventoryUI (CanvasLayer)  ← 订阅事件
                        ├── ItemPickup (Area3D)        ← 调用 TryAdd
                        └── LockedDoor                   ← 调用 Has/Remove
```

分层职责：

- **数据定义层**：`ItemDefinition`（单个物品的静态定义）和 `ItemCatalog`（物品目录）。
- **模型层**：`Inventory`、`InventorySlot`，只负责槽位、堆叠、增删、移动和快照。两者都是普通 C# 类，不依赖 `Node`，对外用 C# `event` 通知（见 4.4），方便单元测试。
- **服务层**：`InventorySystem` 自动加载单例，持有唯一背包和物品数据库，作为全局访问入口。
- **表现层**：`InventoryUI`、`ItemPickup`、提示/toast；只通过服务层读写，不直接改模型内部数组。
- **接入层**：`LittleA`、`LockedDoor`（门禁节点）、未来的存档系统；通过公开 API 和事件接入。

建议文件落点（仅规划，不创建）：

```text
script/inventory/InventorySystem.cs     # Autoload
script/inventory/Inventory.cs           # 纯 C# 模型
script/inventory/InventorySlot.cs       # 槽位模型
script/inventory/ItemDefinition.cs      # Resource
script/inventory/ItemCatalog.cs         # Resource
script/inventory/ItemDatabase.cs        # Id -> ItemDefinition
scene/ui/inventory/inventory_ui.tscn
scene/ui/inventory/InventoryUI.cs
scene/items/item_pickup.tscn
scene/items/ItemPickup.cs
assets/items/item_catalog.tres
assets/items/definitions/*.tres
assets/items/icons/*.png
assets/fonts/NotoSansSC-Regular.otf
```

命名遵循现有工程：C# 文件/类 PascalCase，GDScript、场景和目录 snake_case，C# 使用全局命名空间。物品定义放在 `assets/items/` 下，和音频、材质、模型一样按资产类型区分。

## 4. 数据契约

### 4.1 ItemDefinition（Resource）

| 字段 | 类型 | 说明 |
|---|---|---|
| `Id` | `string` | 稳定 ID，snake_case；存档只存它，发布后不要改 |
| `DisplayName` | `string` | 中文显示名 |
| `Description` | `string` | 详情面板文本，可多行 |
| `Icon` | `Texture2D` | 128×128 左右，透明背景 |
| `Category` | `enum` | Key / Quest / Document / Consumable / Material |
| `MaxStack` | `int` | 钥匙、文档为 1；消耗品 20；材料 50 |
| `Unique` | `bool` | 为 true 时重复拾取直接拒绝 |
| `CanDrop` | `bool` | 任务物品为 false；丢弃二期才使用 |
| `WorldScene` | `PackedScene?` | 可选，掉落物/世界展示用；MVP 可空 |
| `PickupPrompt` | `string?` | 可选，覆盖默认“E 拾取 {名称}” |
| `SortOrder` | `int` | 可选，为将来的排序预留 |

MVP 不做每件物品的实例状态（耐久、充能、是否已读）。需要“已读”时用剧情 flag（例如 `document_read_letter`），不要把它塞进背包槽位。

### 4.2 ItemCatalog（Resource）

- 一个 `ItemDefinition[]` 数组，显式引用所有物品定义。
- 运行时由 `ItemDatabase` 构建 `Id -> ItemDefinition` 字典。
- **不要让运行时用 `DirAccess` 扫 `res://assets/items`**：导出构建不保证所有未被引用的 `.tres` 都会打包；`ItemCatalog` 的显式引用会保证依赖被包含。
- 启动时校验：重复 ID、空 ID、`MaxStack <= 0`、图标缺失。开发期用 `GD.PushError` 明确报错，发布期跳过坏数据。

### 4.3 Inventory 与 InventorySlot

`InventorySlot`：`ItemDefinition Definition` + `int Count`，空槽 `Definition == null`。

`Inventory` 当前 API（实现见 `script/inventory/Inventory.cs`）：

| 方法/事件 | 作用 |
|---|---|
| `TryAdd(ItemDefinition item, int count)` | 先合并已有堆叠，再放空槽；受 `MaxStack`/`Unique` 限制，返回实际加入数量，剩余留给拾取物 |
| `TryRemove(int slotIndex, int count)` | 从指定槽位移除；数量越界/为负时拒绝 |
| `TryRemove(string itemId, int count)` | 按物品 ID 从第一个匹配堆叠开始移除；供钥匙消耗/剧情检查使用 |
| `TryMove(int from, int to)` | 同物品可堆叠则合并，否则交换；目标为空则移动 |
| `Has(string itemId, int count = 1)` | 是否拥有足够数量，供门/剧情检查 |
| `CountOf(string itemId)` | 当前总数 |
| `CreateSnapshot()` / `Restore(snapshot)` | 存档边界；不负责文件读写 |
| `Changed`、`SlotChanged(int)` | C# event，供 UI 刷新；语义见 4.4 |

`Inventory` 是纯 C# 类，不继承 `Node` / `RefCounted`，也不使用 Godot `[Signal]`（通知方式见 4.4）；`InventorySystem` 负责把 ID 解析成 `ItemDefinition`，并持有唯一实例。场景侧优先调用 `InventorySystem.TryAdd(itemId, ...)`，由服务层解析定义后再调用模型；模型内部只处理 `ItemDefinition`。按 ID 移除时，服务层直接转发到模型的 `TryRemove(string itemId, int count)`。

当前实现把 `InventoryUi` 实例挂在 `players/little_a/little_a.tscn` 下（`CanvasLayer`，跟随玩家加载）；如果以后加入多场景切换，再把 UI 提升为常驻的 `UIRoot` Autoload，避免每个场景重复挂载和状态不同步。

### 4.4 变化通知：C# event，不是 Godot Signal

`Inventory` 是普通 C# 类，对外用 C# `event` 通知，不使用 Godot 的 `[Signal]`：

```csharp
public class Inventory
{
    public event Action Changed;
    public event Action<int> SlotChanged;
}
```

原因：`[Signal]` 是 Godot 的源码生成器特性，要求类是 `partial` 且继承 `GodotObject`（`Node` / `RefCounted` / `Resource`）。给纯 C# 模型加 `[Signal]` 通常只能继承 `RefCounted`，创建实例需要 Godot 运行时，也就失去了“脱离场景树做普通单元测试”的意义。当前所有消费方都是 C#，没有 GDScript 侧消费者，C# event 足够。

事件语义：

- `SlotChanged(int index)`：指定槽位的 `Definition` 或 `Count` 发生变化；一次操作中每个槽位最多通知一次。
- `Changed()`：一次成功的增删/移动/恢复操作结束后触发一次，供汇总类刷新（容量、选中项校验、门提示、存档防抖）。它不替代 `SlotChanged`，也不表示“整包重建”。
- 操作失败（数量非法、背包已满且一件都没加入、`Unique` 重复、索引越界）不改变状态，也不发任何事件。
- `Restore` 重建槽位后，对全部索引 `0..Capacity-1` 各发一次 `SlotChanged`，再发一次 `Changed`；UI 不需要为读档写特殊分支。
- 事件只在模型内部触发；`event` 不能由外部调用，避免表现层伪造状态变化。

订阅与退订：

- 场景节点在 `_Ready` 或进入交互区域时 `+=`，在 `_ExitTree` 或离开区域时 `-=`。
- 场景侧统一订阅 `InventorySystem` 的转发事件，不缓存 `Inventory` 实例；以后替换存档或重建背包时订阅不会失效。
- `InventorySystem` 是 Autoload，生命周期长于场景；忘记退订会让事件持有已释放节点的 C# 包装，下一次触发可能抛 `ObjectDisposedException`。
- `InventorySystem` 只转发，不复制状态：

```csharp
private readonly Inventory _inventory = new(24);

public event Action Changed
{
    add => _inventory.Changed += value;
    remove => _inventory.Changed -= value;
}

public event Action<int> SlotChanged
{
    add => _inventory.SlotChanged += value;
    remove => _inventory.SlotChanged -= value;
}
```

如果以后确实需要 GDScript 监听，不要把模型改成 `RefCounted`，而是在 `InventorySystem`（`Node`）上声明 `[Signal]` 并转发：

```csharp
[Signal] public delegate void ChangedEventHandler();
[Signal] public delegate void SlotChangedEventHandler(int slotIndex);

// _Ready:
_inventory.Changed += () => EmitSignal(SignalName.Changed);
_inventory.SlotChanged += index => EmitSignal(SignalName.SlotChanged, index);
```

这样模型仍是纯 C#，Godot 信号只存在于服务层。不要用 `Resource` 承载背包模型：`Resource` 自带 `changed` 信号，会和 `Changed` 撞名。

`InventorySlot` 同样是普通 C# 类，不是 `Node`，字段不加 `[Export]`：

```csharp
public class InventorySlot
{
    public ItemDefinition Definition;
    public int Count;
    public bool IsEmpty => Definition == null || Count <= 0;
}
```

## 5. 背包规则

1. 容量固定 24 格；MVP 不做扩容/缩容。
2. 加入顺序：先填同 ID 的未满堆叠，再按槽位顺序找空槽。
3. 背包满时允许部分加入；剩余数量留在拾取物上，并提示“背包已满，剩余 ×N”。
4. `Unique` 物品已拥有时拒绝再次拾取，提示“已拥有”。
5. 任务/钥匙物品 `CanDrop = false`；MVP 不提供丢弃按钮。
6. 移除后数量为 0 的槽位立即清空。
7. 交换/移动不能复制物品；任何失败都不能改变原状态。
8. 不计算重量、耐久、稀有度；不要从物品名推断规则，全部由定义字段驱动。
9. 存档只记录 `slotIndex + itemId + count`；读档时按目录重建定义。
10. 物品定义在 MVP 期间视为冻结；如果以后改 `MaxStack`，需要迁移或明确截断/拆分策略。

## 6. 交互流程

### 6.1 拾取

复用现有的 `Area3D + Label3D + use` 模式，和 `Bed`、`LockedDoor`（门禁节点） 保持一致：

1. 玩家进入 `ItemPickup` 的 `Area3D`，显示 `Label3D`：“E 拾取 旧钥匙”。
2. 按 `use`（E）→ `InventorySystem.TryAdd`。
3. 成功：提示“获得 旧钥匙 ×1”，拾取物隐藏/销毁。
4. 部分成功：更新拾取物剩余数量，提示“背包已满，剩余 ×N”。
5. 失败：提示“背包已满”或“已拥有”，拾取物保留。
6. 玩家离开区域，隐藏提示。

注意：

- 同一区域只放一个拾取物；如果以后出现重叠，按距离/优先级只显示一个提示，或改成统一的 `PlayerInteractor`。MVP 不做统一交互器，避免大范围改现有 `Bed`/`LockedDoor`（门禁节点）。
- 拾取物只认 `player` 组，和 `LockedDoor`（门禁节点） 一致。
- 两帧内重复拾取要幂等：`TryAdd` 成功后立即禁用/销毁拾取物，避免一次按键加两份。

### 6.2 打开背包与输入锁

- 打开用 `open_backpack` 输入动作（`I`），关闭用 `return` 动作（`Esc`）；映射已在 `project.godot` 中配置。
- 打开条件：玩家在步行状态、没有被床/车辆/过场锁定。
- 打开时：鼠标可见、玩家停止移动和鼠标视角、屏蔽 `use` 拾取；关闭时恢复。
- **不要直接复用 `LittleA.Movable`**：它现在只控制 `_PhysicsProcess` 的移动，`_UnhandledInput` 里的鼠标视角仍会转。背包需要同时禁用视角。
- 建议加一个很小的 `PlayerControl`/`InputLock` 服务，按原因加锁（`Bed`、`Inventory`、`Vehicle`、`Cutscene`），用计数/集合而不是单个 bool，避免“床把背包的锁解开”这类问题。
- 实现时让 `LittleA` 的 `_PhysicsProcess`（移动）和 `_UnhandledInput`（鼠标视角）都检查同一把锁，而不是只改 `Movable`。
- 现有 `Bed`、`LockedDoor`（门禁节点）、`ItemPickup` 的输入处理也要检查同一把锁；否则背包打开时按 E 仍可能触发睡觉/开锁/拾取。
- 鼠标模式最好由同一个服务管理；至少 `InventoryUI` 要保存打开前的 `MouseMode`，关闭时恢复，而不是无条件设成 `Captured`。
- 当前 `Car.cs` 在 `_Ready` 里直接捕获鼠标；MVP 建议驾驶时禁止打开背包，避免和车辆输入冲突。

### 6.3 背包界面操作

1. `I` 打开，UI 从 `InventorySystem` 拉取当前槽位并显示。
2. 点击/选中槽位，右侧显示图标、名称、类别、描述。
3. 文档类物品可在详情面板阅读；消耗品/装备的使用按钮暂时禁用或隐藏。
4. `I`/`Esc`/关闭按钮关闭，恢复鼠标和玩家控制。
5. 如果当前选中物品被其他逻辑移除，详情面板清空，不显示悬空引用。

### 6.4 钥匙与 LockedDoor

给 `LockedDoor`（门禁节点） 增加两个导出字段（实现阶段再做）：

- `RequiredItemId`：需要的物品 ID，空字符串表示不需要钥匙。
- `ConsumeRequiredItem`：开锁时是否消耗钥匙。

交互逻辑：

- 门未锁：保持现有行为。
- 门已锁且 `RequiredItemId` 为空：保持现有直接开锁行为。
- 门已锁且需要钥匙：
  - 背包有钥匙 → 提示“E 开锁”；按 E 后 `Unlock()`，按开关决定是否 `TryRemove`。
  - 背包没有钥匙 → 提示“需要 旧钥匙”，不消耗、不改变门状态。
- 玩家在门附近捡到钥匙时，提示应更新；在 `_Ready` 或进入 `Area3D` 时订阅 `InventorySystem.Changed`，在 `_ExitTree` 或离开时取消订阅。按 4.4 的语义，拾取钥匙这种单槽变化也会触发 `Changed`，门只需用 `Has(RequiredItemId)` 重新判断，不关心具体槽位。

### 6.5 文档（MVP）

- 详情面板显示 `Description`，可滚动。
- 不新增全屏阅读器；如果剧情需要长文档/分页，放到二期做独立 `DocumentReaderUI`，不要在背包 UI 里硬编码正文。

## 7. UI 设计

### 7.1 布局

目标分辨率 1280×720，使用居中面板：

- 全屏半透明遮罩（约 60% 黑）。
- 中央面板约 960×600。
- 头部：“背包”、容量“12/24”、关闭按钮。
- 左侧：6 列 × 4 行槽位，单格约 96×96，间距 8。
- 右侧：约 280px 详情栏（图标、名称、类别、描述、操作按钮）。
- 底部：操作提示（`I`/`Esc` 关闭；鼠标选择）。
- 右上角：toast 队列，显示“获得 …”“背包已满”等，约 2 秒淡出。

### 7.2 场景树（规划）

```text
InventoryUI (CanvasLayer, layer 20)
├─ Root (Control, 全屏, visible=false)
│  ├─ Dimmer (ColorRect)
│  └─ Panel (PanelContainer)
│     ├─ Header (HBoxContainer)
│     ├─ Body (HBoxContainer)
│     │  ├─ Grid (GridContainer, columns=6)
│     │  └─ Details (VBoxContainer)
│     └─ Footer (HBoxContainer)
└─ ToastLayer (VBoxContainer, always visible, MouseFilter=Ignore)
```

`ToastLayer` 必须放在 `Root` 外面：拾取发生时的“获得 …”提示需要在背包关闭时也能显示。槽位用一个可复用场景：`Button`/`PanelContainer` + `TextureRect` + 数量 `Label` + 选中边框。预创建 24 个槽位，UI 只更新内容，避免每次打开背包都实例化大量节点。

### 7.3 刷新策略

- `SlotChanged(index)`：只更新对应槽位的内容。
- `Changed`：只做汇总类刷新（容量、选中项是否还有效、操作按钮、门提示、存档防抖），不重建槽位；避免每次拾取都重建 24 个节点。
- 读档/排序等整包替换：`Restore` 对 `0..23` 每个索引各发一次 `SlotChanged`，再发一次 `Changed`；UI 不需要为读档写特殊分支。
- 选中槽位变化：只更新详情栏。
- 不在 `_Process` 里轮询背包；背包数据量很小，但保持事件驱动更干净。

### 7.4 字体与主题

- 工程没有 UI Theme；工作区已加入 `Noto Sans SC`（OFL，`assets/fonts/NotoSansSC-Regular.otf`，目前只有 Regular 字重）。
- 需要在 Theme 中把该字体设为默认字体，避免中文显示成方框；标题/正文字重用同一字重，或补导入 Bold。
- 建议字号：标题 28、物品名 20、正文 16、数量 14；颜色对比度要足够。
- 图标用透明背景 PNG/WebP，导入时关闭 mipmap，保持像素清晰（如果以后用像素风再改过滤）。

### 7.5 暂停语义

- MVP 用软暂停：不设置 `GetTree().Paused`，只锁玩家输入和鼠标。
- 这样 Phantom Camera、场景动画、音频不会被意外冻结，也不用给每个节点改 `ProcessMode`。
- 如果以后要真暂停：`InventoryUI` 必须设 `ProcessMode = Always`，并单独验证 Phantom Camera、车辆、音频和 `Bed` 的状态。
- 打开背包前记录玩家位置/速度；关闭时不要把角色从床上或车里“弹”出来。床/车状态下直接禁止打开。

## 8. 存档设计

MVP 只定义背包快照，不把文件 IO 塞进 `Inventory` 或 UI。等完整存档系统确定后，由 `SaveSystem` 调用 `CreateSnapshot()` / `Restore()`。

建议 JSON 结构：

```json
{
  "version": 1,
  "inventory": {
    "capacity": 24,
    "slots": [
      { "index": 0, "item_id": "old_key", "count": 1 },
      { "index": 3, "item_id": "note_letter", "count": 1 }
    ]
  }
}
```

规则：

- 只保存非空槽位；`index` 范围 0..23。
- 读档时检查 `item_id` 是否存在、`count` 是否为正；`count` 超过当前 `MaxStack` 时优先拆分到空槽，无法拆分则保留并警告，不能静默丢失物品；未知 ID 跳过并记录警告，不能崩溃。
- 重复的唯一物品只保留一个。
- `version` 用于以后迁移；不要在没有版本号的情况下改结构。
- 背包 UI 的选中项、滚动位置、toast 不进入存档。
- MVP 不保存世界掉落物；丢弃功能二期再连同掉落物持久化一起做。
- 保存时机建议在检查点/场景切换，不要每次拾取都写盘；如果以后要自动保存，再做防抖/原子写入。

## 9. 边界情况与风险

| 情况 | 预期行为 |
|---|---|
| 背包满 | 部分加入或拒绝；拾取物保留剩余；提示 |
| 重复唯一物品 | 拒绝，提示“已拥有” |
| 移除时数量不足/为负 | 拒绝，不改状态 |
| 选中物品被移除 | 清空详情，不访问已释放对象 |
| 在床/车里打开 | 拒绝，提示“现在无法打开背包” |
| 场景切换时 UI 打开 | 先关闭 UI，恢复输入，再切换 |
| 鼠标模式冲突 | 由统一输入锁/保存旧模式解决，不无条件 `Captured` |
| 暂停导致相机/音频异常 | MVP 用软暂停；真暂停需逐项验证 |
| 中文显示方框 | 加 CJK 字体 + Theme |
| 运行时扫物品目录 | 改用 `ItemCatalog` 显式引用 |
| 存档中的物品 ID 被删/改名 | 跳过并警告；发布后不要改 ID |
| 两个拾取 Area 同时触发 | `TryAdd` 原子成功，拾取物立即禁用，加锁/幂等 |
| 物品定义 `MaxStack` 变化 | MVP 冻结定义；变更时做迁移，不静默丢失物品 |
| 操作失败 | 不改状态，也不发 `Changed` / `SlotChanged` |
| 事件订阅者被释放 | 在 `_ExitTree` / 离开区域时退订；Autoload 不能持有已释放节点 |
| 模型误用 `[Signal]` | 普通 C# 类不继承 `GodotObject`，`[Signal]` 无法生成；用 C# event，GDScript 需求由 `InventorySystem` 转发 |
| 丢弃（二期） | 生成成功后才从背包移除；掉落物是否持久化单独设计 |

## 10. 实施阶段

- **P0 设计确认**：确认容量、钥匙是否消耗、是否做丢弃/文档阅读器。
- **P1 数据与模型**：`ItemDefinition`、`ItemCatalog`、`Inventory`、`ItemDatabase`，纯 C# 单元测试。`Inventory` 用 C# event 通知，测试可直接订阅断言；但 `ItemDefinition` 是 `Resource`，如果要在引擎外跑测试，需先抽一层不依赖 Godot 的物品数据接口。当前工程没有测试项目，需先决定是否新增独立的 `StoryDemo.Tests`（不要把测试程序集带进游戏导出）。
- **P2 拾取与 UI**：`ItemPickup`、`InventoryUI`、toast、字体/Theme。
- **P3 接入**：`LockedDoor`（门禁节点） 钥匙检查、输入锁、背包快照。
- **P4 打磨**：空态、禁用态、键盘焦点、存档迁移、性能检查。
- **P5 可选**：丢弃、文档阅读器、热键栏、装备、容器、排序、手柄。

### MVP 验收清单

- 能拾取、堆叠、查看物品；背包满/唯一物品有正确提示。
- `I` 打开背包后不能移动/转视角/拾取；关闭后恢复。
- 钥匙能开对应 `LockedDoor`（门禁节点）；没有钥匙时有明确提示。
- 背包快照恢复后槽位、数量、顺序与保存时一致；坏数据不会崩溃。
- 1280×720 下 UI 完整可见，中文不是方框。
- 打开背包不会和床、车辆、Phantom Camera 输入冲突。
- 拾取/移除/读档过程中没有报错，UI 不轮询背包。

## 11. 待确认项

以下已有默认值；如果不需要调整，实施时按第 2 节执行：

1. 容量 24 格是否合适，还是 20 格（5×4）？
2. 开门是否消耗钥匙？默认按门配置，普通门消耗，剧情钥匙保留。
3. MVP 是否需要“丢弃”？默认二期。
4. 文档是否需要在 MVP 做全屏阅读器？默认详情面板。
5. 是否需要手柄/键盘焦点导航？默认二期。

## 12. 非实现声明

本文记录方案、数据契约、交互规则和接入点；实现按阶段单独提交，并在每一步运行 `dotnet build` 与主场景无头冒烟测试。当前已完成 P1 的模型骨架和 P2 的 UI 初版，拾取（`ItemPickup`）、`LockedDoor`（门禁节点） 钥匙检查、输入锁和快照仍待实现。
