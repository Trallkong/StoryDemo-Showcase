using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class Inventory
{
    private readonly InventorySlot[] _slots;
    
    public event Action Changed;
    public event Action<int> SlotChanged;
    
    public event Action<ItemDefinition, int> ItemAdded;

    public Inventory(int capacity = 24)
    {
        _slots = new InventorySlot[capacity];
        for (var i = 0; i < capacity; i++)
        {
            _slots[i] = new InventorySlot();
        }
    }
    
    /// <summary>
    /// 先合并已有堆叠，再放空槽；受 MaxStack/Unique 限制，返回实际加入数量，剩余留给拾取物。
    /// 数量非法或 Unique 重复时不改状态、不发事件。
    /// </summary>
    /// <param name="item">物品定义</param>
    /// <param name="count">加入数量</param>
    /// <returns>实际加入数量</returns>
    public int TryAdd(ItemDefinition item, int count)
    {
        if (item == null || count <= 0) return 0;
        if (string.IsNullOrEmpty(item.Id)) return 0;

        var maxStack = Math.Max(1, item.MaxStack);
        if (item.Unique)
        {
            if (CountOf(item.Id) > 0) return 0;
            count = 1;
            maxStack = 1;
        }

        var remaining = count;
        var changed = new List<int>();

        // 先合并已有堆叠
        for (var i = 0; i < _slots.Length && remaining > 0; i++)
        {
            var slot = _slots[i];
            if (slot.Definition == null || slot.Definition.Id != item.Id) continue;

            var addedToSlot = FillSlot(slot, item, remaining, maxStack);
            if (addedToSlot <= 0) continue;

            remaining -= addedToSlot;
            changed.Add(i);
        }

        // 再放入空槽
        for (var i = 0; i < _slots.Length && remaining > 0; i++)
        {
            var slot = _slots[i];
            if (!slot.IsEmpty) continue;

            var addedToSlot = FillSlot(slot, item, remaining, maxStack);
            if (addedToSlot <= 0) continue;

            remaining -= addedToSlot;
            changed.Add(i);
        }

        var added = count - remaining;
        if (added <= 0) return 0;
        
        ItemAdded?.Invoke(item, added);
        
        Emit(changed);
        return added;
    }

    /// <summary>
    /// 从指定槽位移除；索引越界、数量非正或数量不足时拒绝，不改状态
    /// </summary>
    /// <param name="slotIndex">槽位索引</param>
    /// <param name="count">移除数量</param>
    public void TryRemove(int slotIndex, int count)
    {
        if (slotIndex < 0 || slotIndex >= _slots.Length) return;
        if (count <= 0) return;

        var slot = _slots[slotIndex];
        if (slot.IsEmpty || slot.Count < count) return;

        RemoveFromSlot(slot, count);
        Emit(new List<int> { slotIndex });
    }

    /// <summary>
    /// 按物品 ID 从第一个匹配堆叠开始移除；供钥匙消耗/剧情检查使用。
    /// 总数量不足时整体拒绝，不改状态。
    /// </summary>
    /// <param name="itemId">物品ID</param>
    /// <param name="count">移除数量</param>
    public void TryRemove(string itemId, int count)
    {
        if (string.IsNullOrEmpty(itemId) || count <= 0) return;
        if (CountOf(itemId) < count) return;

        var remaining = count;
        var changed = new List<int>();

        for (var i = 0; i < _slots.Length && remaining > 0; i++)
        {
            var slot = _slots[i];
            if (slot.Definition == null || slot.Definition.Id != itemId) continue;

            var removed = Math.Min(slot.Count, remaining);
            RemoveFromSlot(slot, removed);
            remaining -= removed;
            changed.Add(i);
        }

        Emit(changed);
    }

    /// <summary>
    /// 同物品且目标可继续堆叠则合并，不同物品交换；目标为空则移动。
    /// 源槽为空、索引越界或同槽操作时不改状态、不发事件。
    /// </summary>
    /// <param name="from">源位置索引</param>
    /// <param name="to">目标位置索引</param>
    public void TryMove(int from, int to)
    {
        if (from < 0 || from >= _slots.Length) return;
        if (to < 0 || to >= _slots.Length) return;
        if (from == to) return;

        var fromSlot = _slots[from];
        var toSlot = _slots[to];
        if (fromSlot.IsEmpty) return;

        var changed = new List<int>()
        {
            from, to
        };

        if (toSlot.IsEmpty)
        {
            toSlot.Definition = fromSlot.Definition;
            toSlot.Count = fromSlot.Count;
            fromSlot.Definition = null;
            fromSlot.Count = 0;
            Emit(changed);
            return;
        }

        if (fromSlot.Definition.Id == toSlot.Definition.Id)
        {
            var maxStack = Math.Max(1, fromSlot.Definition.MaxStack);
            var moved = Math.Min(fromSlot.Count, maxStack - toSlot.Count);
            if (moved <= 0) return;

            toSlot.Count += moved;
            RemoveFromSlot(fromSlot, moved);
            Emit(changed);
            return;
        }

        var definition = fromSlot.Definition;
        var count = fromSlot.Count;
        fromSlot.Definition = toSlot.Definition;
        fromSlot.Count = toSlot.Count;
        toSlot.Definition = definition;
        toSlot.Count = count;
        Emit(changed);
    }
    
    /// <summary>
    /// 是否拥有足够数量，供门/剧情检查
    /// </summary>
    /// <param name="itemId">物品ID</param>
    /// <param name="count">数量</param>
    /// <returns></returns>
    public bool Has(string itemId,  int count = 1)
    {
        return CountOf(itemId) >= count;
    }

    /// <summary>
    /// 当前总数
    /// </summary>
    /// <param name="itemId"></param>
    /// <returns></returns>
    public int CountOf(string itemId)
    {
        return _slots.Where(slot => slot.Definition != null && slot.Definition.Id == itemId).Sum(slot => slot.Count);
    }

    /// <summary>
    /// 获取插槽数据
    /// </summary>
    /// <param name="slotIndex">插槽索引</param>
    /// <returns>插槽</returns>
    public InventorySlot GetSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= _slots.Length) return null;
        return _slots[slotIndex];
    }
    
    /// <summary>
    /// 存档边界；不负责文件读写
    /// </summary>
    public string CreateSnapshot()
    {
        // TODO
        return "";
    }

    /// <summary>
    /// 存档边界；不负责文件读写
    /// </summary>
    /// <param name="snapshot"></param>
    public void Restore(string snapshot)
    {
        // TODO
    }

    /// <summary>
    /// 向槽位写入物品，返回实际写入数量；不改其他槽位，不发事件
    /// </summary>
    private static int FillSlot(InventorySlot slot, ItemDefinition item, int count, int maxStack)
    {
        var added = Math.Min(count, maxStack - slot.Count);
        if (added <= 0) return 0;

        slot.Definition = item;
        slot.Count += added;
        return added;
    }

    /// <summary>
    /// 从槽位移除数量，清空时同时清掉 Definition，避免留下“有定义但数量为 0”的空壳
    /// </summary>
    private static void RemoveFromSlot(InventorySlot slot, int count)
    {
        slot.Count -= count;
        if (slot.Count > 0) return;

        slot.Count = 0;
        slot.Definition = null;
    }

    private void Emit(List<int> changed)
    {
        if (changed.Count == 0) return;
        foreach (var i in changed)
        {
            SlotChanged?.Invoke(i);
        }
        Changed?.Invoke();
    }
}
