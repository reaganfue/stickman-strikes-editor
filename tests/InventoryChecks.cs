using System.IO;

namespace StickmanStrikes;

internal static class InventoryChecks
{
    public static void Run(Pb world, string gameRoot)
    {
        var catalog = InventoryCatalog.Read(gameRoot);
        Assert(catalog.Items.Count == 675 && catalog.Gear.Count == 288 && catalog.Plugs.Count == 25, catalog.Error);
        Assert(catalog.ItemName("木头") == "木頭" && catalog.English("Item/名称_木头") == "Wood", "繁中與英文物品名應來自同一原生詞條。");
        Assert(catalog.Items["毁灭战甲"] is { Category: "防具", Subcategory: "胸甲" },
            "毀滅戰甲的商店標籤為武器，分類應依裝備欄位判定。");
        Assert(catalog.Items["火球术"].Subcategory == "法術書" && catalog.Items["邪恶之种"].Subcategory == "法術書" &&
            catalog.Items["力量之书"].Subcategory == "屬性書", "不同名稱來源的法術書應歸在一起，與屬性書分開。");
        Assert(catalog.Items["初级治疗药剂"].Subcategory == "藥劑" && catalog.Items["潜力药剂"].Subcategory == "藥劑" &&
            catalog.Items["青铜钥匙"].Subcategory == "鑰匙" && catalog.Items["亚麻口袋"].Category == "背包",
            "藥劑須涵蓋不同用途，鑰匙與背包應可分開查找。");
        Assert(InventoryCatalog.GameTextTable(gameRoot, "BuffWorldCfg").Length == 21, "其他頁面應能取得共用原生表格。");
        Assert(InventoryCatalog.GameTextTable(Path.Combine(gameRoot, "missing-installation"), "ItemCfg").Length == 0,
            "缺少資源檔時應停用圖鑑查詢。");

        byte[] original = world.Bytes();
        var isolated = world.Clone();
        var team = isolated.Need(17).Need(4);
        var bag = team.Need(8);
        var originalRows = InventoryRules.Rows(bag);
        Assert(originalRows.Count > 1, "世界樣本需有多個背包格供對照。");
        var target = originalRows.First(row => catalog.Items.ContainsKey(row.Id) && row.Count > 1 && !row.Bound);
        var control = originalRows.First(row => row.Slot != target.Slot);
        byte[] controlBefore = control.Entry.Bytes();
        int oldQuantity = target.Count;
        InventoryRules.SetQuantity(bag, catalog, target, oldQuantity - 1);
        var reread = Pb.Parse(isolated.Bytes()).Need(17).Need(4).Need(8);
        Assert(InventoryRules.Find(reread, 1, target.Slot, target.Uid, target.Id).Count == oldQuantity - 1,
            "調整數量後應保留同一格位和實例。");
        Assert(InventoryRules.Find(reread, 1, control.Slot, control.Uid, control.Id).Entry.Bytes().SequenceEqual(controlBefore),
            "另一格的原始資料應完整保留。");
        InventoryRules.SetQuantity(bag, catalog, target, 0);
        Assert(InventoryRules.Rows(bag).All(row => row.Slot != target.Slot), "設為零應移除所選格位。");
        Assert(world.Bytes().SequenceEqual(original), "測試不得改寫原始世界。");

        var stackBag = new Pb();
        Append(stackBag, 1, 0, 10, "木头", 9998, 0);
        Append(stackBag, 1, 2, 11, "木头", 10000, 2);
        var plan = InventoryRules.PlanAdd(stackBag, catalog, "木头", 3);
        Assert(plan.Fills.Count == 1 && plan.Fills[0].Added == 1 && plan.Stacks.SequenceEqual(new[] { (1, 2) }),
            "應先填補剩一格容量的堆疊，再用索引最小的空格。既有超額堆疊保留原值。");
        InventoryRules.Add(new Pb(), stackBag, catalog, "木头", 3);
        var stacks = InventoryRules.Rows(Pb.Parse(stackBag.Bytes())).OrderBy(row => row.Slot).ToArray();
        Assert(stacks.Select(row => row.Count).SequenceEqual(new[] { 9999, 2, 10000 }) && stacks.All(row => row.ValidSlot),
            "新增後堆疊數量及 Map Key 應在重讀後一致。");
        Assert(stacks.Select(row => row.Uid).Distinct().Count() == 3, "新堆疊須有獨立且無衝突的 UID。");
        ExpectFailure(() => InventoryRules.Add(new Pb(), stackBag, catalog, "木头", int.MaxValue));
        ExpectFailure(() => InventoryRules.Add(new Pb(), stackBag, catalog, InventoryRules.SoulLantern, 1));
        Assert(stacks.Select(row => row.Count).SequenceEqual(InventoryRules.Rows(stackBag).OrderBy(row => row.Slot).Select(row => row.Count)),
            "加入驗證失敗後應保留所有格位。");

        var lanternBag = new Pb();
        var traits = catalog.Traits.Keys.Take(2).ToArray();
        InventoryRules.Add(new Pb(), lanternBag, catalog, InventoryRules.SoulLantern, 2, traits[0]);
        InventoryRules.Add(new Pb(), lanternBag, catalog, InventoryRules.SoulLantern, 1, traits[1]);
        var lanterns = InventoryRules.Rows(lanternBag);
        Assert(lanterns.Count == 2 && lanterns[0].Count == 2 && lanterns[1].Count == 1 &&
            lanterns[0].Item.Texts(5).Single() == traits[0] && lanterns[1].Item.Texts(5).Single() == traits[1],
            "不同特性的靈魂提燈不得合併。");

        var gearBag = new Pb();
        const string GearId = "亚麻拳套";
        var grouped = Append(gearBag, 1, 2, 123, GearId, 2, 2);
        grouped.Item.Set(101, "unknown item field");
        var (slot, uid) = InventoryRules.SplitGear(new Pb(), gearBag, catalog, grouped);
        var split = InventoryRules.Find(gearBag, 1, slot, uid, GearId);
        Assert(split.Count == 1 && grouped.Count == 1 && split.Uid != grouped.Uid && split.Item.Text(101) == "unknown item field",
            "拆分同款裝備應保存原組 UID 及新件的附加資料。");
        byte[] groupedBefore = grouped.Entry.Bytes();
        InventoryRules.ChangeGear(isolated, catalog, split, "7", 20, 9);
        var changed = InventoryRules.Find(Pb.Parse(gearBag.Bytes()), 1, slot, uid, GearId);
        Assert(changed.Item.Text(6) == "7" && InventoryRules.ReadProperties(changed.Item, 15)[20] == 9 &&
            InventoryRules.ReadProperties(changed.Item, 4)[20] == 9 && InventoryRules.ReadProperties(changed.Item, 4)[6] == 8,
            "詞綴與附加屬性都應同步至遊戲讀取的屬性表。");
        InventoryRules.ChangeGear(isolated, catalog, split, "", 20);
        Assert(!split.Item.Has(6) && !InventoryRules.ReadProperties(split.Item, 4).ContainsKey(6) &&
            !InventoryRules.ReadProperties(split.Item, 4).ContainsKey(20) && grouped.Entry.Bytes().SequenceEqual(groupedBefore),
            "移除效果後應保留同款另一件的位元組。");

        var equipment = new Pb();
        Append(equipment, 11, 1, 51, GearId, 1, -1);
        var worn = InventoryRules.Find(equipment, 11, 1, 51, GearId);
        InventoryRules.ChangeGear(isolated, catalog, worn, "7");
        Assert(worn.Item.Int(8) == -1 && worn.Item.Text(6) == "7", "穿戴中的實例以 Map Key 定位，保留原始 Index。");
        var protectedBag = new Pb();
        var locked = Append(protectedBag, 1, 0, 15, "木头", 2, 0);
        locked.Item.Set(14, 900);
        byte[] lockedBefore = protectedBag.Bytes();
        ExpectFailure(() => InventoryRules.SetQuantity(protectedBag, catalog, locked, 0));
        Assert(protectedBag.Bytes().SequenceEqual(lockedBefore), "製作中物品的格位與數量應完整保留。");
    }

    private static InventoryRow Append(Pb container, int tag, int slot, int uid, string id, int quantity, int index)
    {
        var item = new Pb();
        item.Set(1, uid);
        item.Set(2, id);
        item.Set(3, quantity);
        item.Set(8, index);
        var entry = new Pb();
        entry.Set(1, slot);
        entry.Set(2, item);
        container.Add(tag, entry);
        return new InventoryRow(slot, entry, item);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void ExpectFailure(Action action)
    {
        try { action(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException("不合法的背包操作應中止。");
    }
}
