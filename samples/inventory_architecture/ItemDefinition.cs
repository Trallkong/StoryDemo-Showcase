using Godot;
using System;

[Serializable]
[GlobalClass]
public partial class ItemDefinition : Resource
{
    [Export] public string Id;                      // 稳定 ID，snake_case；存档只存它，发布后不要改
    [Export] public string DisplayName;             // 中文显示名
    [Export] public string Description;             // 详情面板文本，可多行
    [Export] public Texture2D Icon;                 // 128×128 左右，透明背景
    [Export] public ItemCategory Category;          // Key / Quest / Document / Consumable / Material
    [Export] public int MaxStack;                   // 钥匙、文档为 1；消耗品 20；材料 50
    [Export] public bool Unique;                    // 为 true 时重复拾取直接拒绝
    [Export] public bool CanDrop;                   // 任务物品为 false；丢弃二期才使用
    [Export] public PackedScene WorldScene;         // 可选，掉落物/世界展示用；MVP 可空
    [Export] public string PickupPrompt;            // 可选，覆盖默认“E 拾取 {名称}”
    [Export] public int SortOrder;                  // 可选，为将来的排序预留
    [Export] public DocumentDefinition Document;    // 可选，外部 DocumentDefinition Resource（私有工程中用于可收集文档阅读）

    public enum ItemCategory
    {
        None,
        Key, Quest, Document, Consumable, Material
    }
}
