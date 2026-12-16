using Godot;
using System;

[Serializable]
public partial class InventorySlot
{
    public ItemDefinition Definition;
    public int Count;
    public bool IsEmpty => Definition is null || Count <= 0;
}
