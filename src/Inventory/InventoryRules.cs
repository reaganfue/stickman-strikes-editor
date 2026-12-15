using System.Buffers.Binary;

namespace StickmanStrikes;

internal sealed record InventoryRow(int Slot, Pb Entry, Pb Item)
{
    public int Uid => Item.Int(1);
    public string Id => Item.Text(2);
    public int Count => Item.Int(3);
    public bool Bound => Item.Int(14) != 0;
    public bool ValidSlot => Slot >= 0 && Item.Int(8) == Slot;
}

internal sealed record AddInventoryPlan(List<(InventoryRow Row, int Added)> Fills, List<(int Slot, int Count)> Stacks);

internal static class InventoryRules
{
    private const int MaxNewStacks = 4096;
    public const string SoulLantern = "灵魂提灯";

    public static List<InventoryRow> Rows(Pb container, int tag = 1) => container.All(tag)
        .Select(entry => new InventoryRow(entry.Int(1), entry, entry.Need(2))).ToList();

    public static InventoryRow Find(Pb container, int tag, int slot, int uid, string id)
    {
        var row = Rows(container, tag).Where(x => x.Slot == slot).ToArray();
        // UnitData.Load resolves a worn item by the map key even when its stored Index differs.
        if (row.Length != 1 || row[0].Uid != uid || row[0].Id != id || (tag == 1 && !row[0].ValidSlot))
            throw new InvalidOperationException("選取的欄位已變動或索引不一致，請重新選取。");
        return row[0];
    }

    public static int QuantityLimit(InventoryCatalog catalog, InventoryRow row)
    {
        if (!catalog.Items.TryGetValue(row.Id, out var definition)) return row.Count;
        int stack = row.Id == SoulLantern && row.Item.Texts(5).Count > 0 ? 9999 : definition.Stack;
        return Math.Max(stack, row.Count);
    }

    public static void SetQuantity(Pb bag, InventoryCatalog catalog, InventoryRow selected, int quantity)
    {
        var row = Find(bag, 1, selected.Slot, selected.Uid, selected.Id);
        if (quantity == row.Count) return;
        EnsureUnbound(row);
        if (quantity < 0 || quantity > QuantityLimit(catalog, row))
            throw new ArgumentOutOfRangeException(nameof(quantity), "輸入的數量超出該堆疊可用範圍。");
        if (!catalog.Items.ContainsKey(row.Id))
            throw new InvalidOperationException("本機圖鑑查無這件物品的定義，請確認安裝版本。");
        if (quantity == 0) bag.Remove(1, row.Entry);
        else row.Item.Set(3, quantity);
    }

    public static bool CanAdd(InventoryCatalog catalog, CatalogItem item) => item.Stack > 0
        && (item.Type != 3 || catalog.Gear.ContainsKey(item.Id))
        && (item.Id != SoulLantern || catalog.Traits.Count > 0);

    public static AddInventoryPlan PlanAdd(Pb bag, InventoryCatalog catalog, string id, int amount, string trait = "")
    {
        if (!catalog.Items.TryGetValue(id, out var definition) || !CanAdd(catalog, definition))
            throw new InvalidOperationException("此物品目前沒有足以建立實例的本機定義。");
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "請輸入正整數數量。");
        if (id == SoulLantern && !catalog.Traits.ContainsKey(trait))
            throw new InvalidOperationException("請選擇要封入靈魂提燈的特性。");
        if (id != SoulLantern && trait.Length != 0)
            throw new InvalidOperationException("此物品無法封入特性。");

        int stackLimit = id == SoulLantern ? 9999 : definition.Stack;
        var rows = Rows(bag);
        var usedSlots = rows.Select(row => row.Slot).ToHashSet();
        if (usedSlots.Count != rows.Count || rows.Any(row => !row.ValidSlot))
            throw new InvalidOperationException("背包的格位索引有衝突，請先在遊戲中整理後再讀入。");
        var fills = new List<(InventoryRow Row, int Added)>();
        int remaining = amount;
        if (stackLimit > 1 && definition.Type != 3)
        {
            foreach (var row in rows.OrderBy(r => r.Slot))
            {
                if (row.Id != id || row.Bound || row.Count <= 0 || row.Count >= stackLimit
                    || (id == SoulLantern && row.Item.Texts(5).FirstOrDefault() != trait)) continue;
                int added = Math.Min(remaining, stackLimit - row.Count);
                fills.Add((row, added));
                remaining -= added;
                if (remaining == 0) break;
            }
        }

        if (((long)remaining + stackLimit - 1) / stackLimit > MaxNewStacks)
            throw new InvalidOperationException($"這次加入會建立超過 {MaxNewStacks:N0} 格，請減少單次輸入數量。");
        var stacks = new List<(int Slot, int Count)>();
        int slot = 0;
        while (remaining > 0)
        {
            while (usedSlots.Contains(slot)) slot++;
            int count = Math.Min(remaining, stackLimit);
            stacks.Add((slot++, count));
            remaining -= count;
        }
        return new(fills, stacks);
    }

    public static void Add(Pb team, Pb bag, InventoryCatalog catalog, string id, int amount, string trait = "")
    {
        var plan = PlanAdd(bag, catalog, id, amount, trait);
        var ids = PlayerItemUids(team, bag);
        var created = new List<Pb>(plan.Stacks.Count);
        foreach (var (slot, count) in plan.Stacks)
        {
            var item = new Pb();
            item.Set(1, NewUid(ids));
            item.Set(2, id);
            item.Set(3, count);
            if (trait.Length != 0) item.Add(5, trait);
            if (catalog.Gear.TryGetValue(id, out var gear))
            {
                var extras = RollExtras(gear.RandomEntries);
                foreach (var (property, value) in extras) PutProperty(item, 15, property, value);
                foreach (var (property, value) in Effective(gear, null, extras)) PutProperty(item, 4, property, value);
            }
            created.Add(SlotEntry(item, slot));
        }
        foreach (var (row, added) in plan.Fills) row.Item.Set(3, row.Count + added);
        foreach (var entry in created) bag.Add(1, entry);
    }

    public static (int Slot, int Uid) SplitGear(Pb team, Pb bag, InventoryCatalog catalog, InventoryRow selected)
    {
        var row = Find(bag, 1, selected.Slot, selected.Uid, selected.Id);
        EnsureUnbound(row);
        if (row.Count < 2 || !catalog.Gear.ContainsKey(row.Id))
            throw new InvalidOperationException("請選一組數量至少為兩件的背包裝備。");
        var slots = Rows(bag).Select(x => x.Slot).ToHashSet();
        int slot = 0;
        while (slots.Contains(slot)) slot++;
        var copy = row.Item.Clone();
        int uid = NewUid(PlayerItemUids(team, bag));
        copy.Set(1, uid);
        copy.Set(3, 1);
        var entry = SlotEntry(copy, slot);
        row.Item.Set(3, row.Count - 1);
        bag.Add(1, entry);
        return (slot, uid);
    }

    private static Pb SlotEntry(Pb item, int slot)
    {
        var entry = new Pb();
        if (slot != 0)
        {
            entry.Set(1, slot);
            item.Set(8, slot);
        }
        else item.Remove(8);
        entry.Set(2, item);
        return entry;
    }

    private static HashSet<int> PlayerItemUids(Pb team, Pb bag)
    {
        var ids = Rows(bag).Select(row => row.Uid).ToHashSet();
        foreach (var unit in team.All(7).Concat(team.All(16)))
            foreach (var row in Rows(unit, 5).Concat(Rows(unit, 11))) ids.Add(row.Uid);
        return ids;
    }

    private static int NewUid(HashSet<int> used)
    {
        int uid;
        do { uid = BinaryPrimitives.ReadInt32LittleEndian(Guid.NewGuid().ToByteArray()); }
        while (uid == 0 || !used.Add(uid));
        return uid;
    }

    private static void EnsureUnbound(InventoryRow row)
    {
        if (row.Bound) throw new InvalidOperationException("此物品綁定製作，請先在遊戲中解除綁定。");
    }

    public static (double Weight, int Unknown) Weight(Pb bag, InventoryCatalog catalog)
    {
        double weight = 0;
        int unknown = 0;
        foreach (var row in Rows(bag))
        {
            if (catalog.Items.TryGetValue(row.Id, out var definition)) weight += definition.Weight * row.Count;
            else unknown++;
        }
        return (weight, unknown);
    }

    public static bool Compatible(Pb world, CatalogGear gear, CatalogPlug plug) =>
        (plug.Types.FirstOrDefault() == 0 || plug.Types.Contains(gear.Type)) &&
        (plug.Subtypes.FirstOrDefault() == 0 || plug.Subtypes.Contains(gear.Subtype)) &&
        (plug.Unlock.Length == 0 || world.Texts(22).Contains(plug.Unlock, StringComparer.Ordinal));

    public static Dictionary<int, float> ReadProperties(Pb item, int tag) => item.All(tag)
        .ToDictionary(entry => entry.Int(1), entry => entry.Float(2));

    private static Dictionary<int, float> Effective(CatalogGear gear, CatalogPlug? plug, Dictionary<int, float> extras)
    {
        var properties = new Dictionary<int, float>(gear.Properties);
        if (plug != null)
            foreach (var (key, value) in plug.Properties) properties.TryAdd(key, value);
        foreach (var (key, value) in extras) properties.TryAdd(key, value);
        return properties;
    }

    private static void PutProperty(Pb item, int tag, int key, float? value)
    {
        var existing = item.All(tag).SingleOrDefault(entry => entry.Int(1) == key);
        if (value is null)
        {
            if (existing != null) item.Remove(tag, existing);
        }
        else if (existing != null)
        {
            if (existing.Float(2) != value) existing.Set(2, value.Value);
        }
        else
        {
            var entry = new Pb();
            if (key != 0) entry.Set(1, key);
            if (value != 0) entry.Set(2, value.Value);
            item.Add(tag, entry);
        }
    }

    public static void ChangeGear(Pb world, InventoryCatalog catalog, InventoryRow row, string plugId,
        int? extraKey = null, float? extraValue = null)
    {
        EnsureUnbound(row);
        if (row.Count != 1 || !catalog.Gear.TryGetValue(row.Id, out var gear))
            throw new InvalidOperationException("請選一件本機圖鑑可辨識的單件裝備。");
        var item = row.Item;
        string oldPlugId = item.Text(6);
        var oldPlug = catalog.Plugs.GetValueOrDefault(oldPlugId);
        var plug = catalog.Plugs.GetValueOrDefault(plugId);
        if (oldPlugId.Length != 0 && oldPlug == null)
            throw new InvalidOperationException("找不到現有詞綴的資料，無法更新連動屬性。");
        if (plugId.Length != 0 && (plug == null || (plugId != oldPlugId && !Compatible(world, gear, plug))))
            throw new InvalidOperationException("此詞綴不適用於這件裝備或目前世界。");

        var extras = ReadProperties(item, 15);
        var effectiveBefore = Effective(gear, oldPlug, extras);
        _ = ReadProperties(item, 4); // Reject duplicate property keys before changing either map.
        if (extraKey is int key)
        {
            if (!ExtraNames.ContainsKey(key) || (extraValue is float number && !float.IsFinite(number)))
                throw new InvalidOperationException("請選擇有效的附加屬性並輸入有限數值。");
            if (extraValue is not null && (gear.Properties.ContainsKey(key) || (plug?.Properties.ContainsKey(key) ?? false)))
                throw new InvalidOperationException("這個屬性已有基礎值或詞綴值，遊戲會以它為優先。");
            if (extraValue is null) extras.Remove(key);
            else extras[key] = extraValue.Value;
        }

        var effectiveAfter = Effective(gear, plug, extras);
        if (extraKey is int edited) PutProperty(item, 15, edited, extraValue);
        if (oldPlugId != plugId)
        {
            if (plugId.Length == 0) item.Remove(6);
            else item.Set(6, plugId);
        }
        foreach (int stat in effectiveBefore.Keys.Union(effectiveAfter.Keys))
        {
            float? before = effectiveBefore.TryGetValue(stat, out float old) ? old : null;
            float? after = effectiveAfter.TryGetValue(stat, out float current) ? current : null;
            if (before != after) PutProperty(item, 4, stat, after);
        }
    }

    private static Dictionary<int, float> RollExtras(string[] entries)
    {
        var result = new Dictionary<int, float>();
        foreach (string entry in entries)
        {
            var cells = entry.Split(':');
            int[] pool = cells[0] switch
            {
                "随机属性" => [20, 21, 22, 23, 24, 25],
                "随机抗性" => [64, 65, 66, 67, 68, 69, 70, 71, 72],
                _ => throw new InvalidOperationException("此裝備含有未辨識的隨機屬性規則。")
            };
            var available = pool.Where(key => !result.ContainsKey(key)).ToArray();
            if (available.Length == 0 || cells.Length != 3)
                throw new InvalidOperationException("此裝備的隨機屬性規則不完整。");
            float middle = InventoryCatalog.Value(cells[1]);
            float delta = InventoryCatalog.Value(cells[2]);
            float value = middle + (2 * Random.Shared.NextSingle() - 1) * delta;
            result.Add(available[Random.Shared.Next(available.Length)], value);
        }
        return result;
    }

    public static IReadOnlyDictionary<int, string> ExtraNames { get; } = new Dictionary<int, string>
    {
        [5] = "移動速度", [6] = "移動速度加成", [7] = "負重", [10] = "生命", [11] = "魔力", [12] = "體力",
        [20] = "力量", [21] = "敏捷", [22] = "智力", [23] = "學識", [24] = "精神", [25] = "魅力",
        [40] = "生命加成", [41] = "生命恢復", [42] = "魔力加成", [43] = "魔力恢復", [44] = "體力恢復",
        [45] = "怒氣增加", [46] = "格擋值", [47] = "近戰傷害", [48] = "遠程傷害", [49] = "魔法",
        [50] = "傷害", [51] = "護甲", [52] = "魔法護甲", [53] = "護甲穿透", [54] = "魔法護甲穿透",
        [55] = "物理傷害加成", [56] = "魔法傷害加成", [57] = "護甲加成", [58] = "魔法護甲加成",
        [60] = "暴擊", [61] = "暴擊抵抗", [62] = "暴擊傷害", [63] = "傷害修正",
        [64] = "物理抗性", [65] = "奧術抗性", [66] = "暗影抗性", [67] = "神聖抗性", [68] = "自然抗性",
        [69] = "火焰抗性", [70] = "雷電抗性", [71] = "冰霜抗性", [72] = "毒素抗性"
    };
}
