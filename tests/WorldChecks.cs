namespace StickmanStrikes;

internal static class WorldChecks
{
    public static void Run(Pb world, string gameRoot)
    {
        MountReassignmentAndUnload();
        MountRejectsIncompletePair();
        PrisonerTransferAndRelease();
        CurrentAndMigratingLocations(world, gameRoot);
        ShopSharesAndBankLimits();
    }

    private static void MountReassignmentAndUnload()
    {
        var team = new Pb();
        Pb rider = Unit(10, "rider");
        Pb oldRider = Unit(-15, "rider");
        Pb spare = Unit(19, "rider");
        Pb first = Unit(-35, "mount", true);
        Pb second = Unit(36, "mount", true);
        first.Add(WorldRules.UnitTags, 13);
        foreach (Pb unit in new[] { rider, oldRider, spare, first, second })
            team.Add(WorldRules.Members, unit);
        byte[] control = spare.Bytes();
        string[][] config = [UnitConfig("rider", true)];

        WorldRules.Mount(team, 10, -35, config);
        WorldRules.Mount(team, -15, 36, config);
        WorldRules.SetIntMapFloat(first, WorldRules.BaseProperties, WorldRules.Compatibility, 52);
        WorldRules.SetIntMapFloat(second, WorldRules.BaseProperties, WorldRules.Compatibility, 94);
        WorldRules.Mount(team, 10, 36, config);
        Pb reloaded = Pb.Parse(team.Bytes());
        Check(WorldRules.Member(reloaded, WorldRules.Members, 10).Int(WorldRules.HorseUid) == 36, "騎手寫入新坐騎");
        Check(WorldRules.Member(reloaded, WorldRules.Members, 36).Int(WorldRules.HorseUid) == 10, "坐騎寫入騎手 UID");
        Check(WorldRules.Member(reloaded, WorldRules.Members, -15).Int(WorldRules.HorseUid) == 0, "原騎手卸下");
        Pb old = WorldRules.Member(reloaded, WorldRules.Members, -35);
        Check(old.Int(WorldRules.HorseUid) == 0 && old.Ints(WorldRules.UnitTags).SequenceEqual(new[] { 13 }) &&
            WorldRules.Property(old, WorldRules.Compatibility) == 0, "舊坐騎只移除騎乘標記並重設契合度");
        Check(WorldRules.Property(WorldRules.Member(reloaded, WorldRules.Members, 36), WorldRules.Compatibility) == 0,
            "轉讓時使用新騎手的契合度");
        Check(control.SequenceEqual(WorldRules.Member(reloaded, WorldRules.Members, 19).Bytes()), "未選隊員資料保留");

        WorldRules.Unmount(reloaded, 36);
        Pb restoredRider = WorldRules.Member(reloaded, WorldRules.Members, 10);
        Pb restoredHorse = WorldRules.Member(reloaded, WorldRules.Members, 36);
        Check(!restoredRider.Has(WorldRules.HorseUid) && !restoredHorse.Has(WorldRules.HorseUid) &&
            !restoredHorse.Ints(WorldRules.UnitTags).Contains(WorldRules.Mounted), "可從坐騎側解除兩端關聯");
    }

    private static void MountRejectsIncompletePair()
    {
        var team = new Pb();
        Pb rider = Unit(21, "rider");
        team.Add(WorldRules.Members, rider);
        team.Add(WorldRules.Members, Unit(35, "mount", true));
        rider.Set(WorldRules.HorseUid, 35);
        byte[] before = team.Bytes();
        Reject(() => WorldRules.Unmount(team, 21), "拒絕解除不完整的單向關聯");
        Check(before.SequenceEqual(team.Bytes()), "不完整配對驗證失敗時保留兩端資料");
        team.Set(4, 1);
        Reject(() => WorldRules.Mount(team, 21, 35, [UnitConfig("rider", true)]), "戰鬥中拒絕變更坐騎");
    }

    private static void PrisonerTransferAndRelease()
    {
        var team = new Pb();
        team.Set(1, 81);
        Pb leader = Unit(40, "rider");
        Pb prisoner = Unit(41, "rider");
        Pb control = Unit(42, "unknown");
        team.Add(WorldRules.Members, leader);
        team.Add(WorldRules.Prisoners, prisoner);
        team.Add(WorldRules.Prisoners, control);
        prisoner.Set(140, "extension");
        byte[] leaderBytes = leader.Bytes();
        byte[] controlBytes = control.Bytes();

        string[][] config = [UnitConfig("rider", true)];
        Reject(() => WorldRules.Promote(team, 42, 7, config), "拒絕未確認可招募的範本");
        WorldRules.Promote(team, 41, 725, config);
        Pb reloaded = Pb.Parse(team.Bytes());
        Pb member = WorldRules.Member(reloaded, WorldRules.Members, 41);
        Check(member.Int(3) == 81 && member.Text(140) == "extension", "招募更新隊伍 UID 並保留未知欄位");
        Check(WorldRules.Property(member, WorldRules.Salary) == 725, "招募寫入指定薪資");
        Check(leaderBytes.SequenceEqual(WorldRules.Member(reloaded, WorldRules.Members, 40).Bytes()) &&
            controlBytes.SequenceEqual(WorldRules.Member(reloaded, WorldRules.Prisoners, 42).Bytes()),
            "招募保留原隊員與未選俘虜");
        Check(reloaded.All(WorldRules.Prisoners).Count == 1, "新隊員從俘虜欄移除");
        WorldRules.Release(reloaded, 42);
        Check(reloaded.All(WorldRules.Prisoners).Count == 0 && reloaded.All(WorldRules.Members).Count == 2, "只移除已釋放俘虜");
    }

    private static void CurrentAndMigratingLocations(Pb world, string gameRoot)
    {
        string[][] catalog = InventoryCatalog.GameTextTable(gameRoot, "LocationCfg");
        Check(catalog.Length > 0, "可辨識本機地點圖鑑");
        Pb[] locations = world.Clone().All(4).Where(node => WorldRules.LocationType(node, catalog) is >= 1 and <= 3).Take(2).ToArray();
        Check(locations.Length == 2, "本機存檔有兩座可比對城鎮");
        Pb town = locations[0];
        byte[] control = locations[1].Bytes();
        WorldRules.SetBankBalance(town, 120_456_789);
        Check(WorldRules.BankBalance(Pb.Parse(town.Bytes())) == 120_456_789, "存款高於計息本金仍能往返");
        Check(locations[1].Bytes().SequenceEqual(control), "第二座城鎮資料逐位元組保留");

        var migrating = new Pb();
        Check(!WorldRules.HasCurrentBuildings(migrating) && WorldRules.KeepsTownRelation(migrating),
            "舊存檔重建建築時保留好感");
        var version = new Pb();
        version.Set(1, "攻城版本");
        version.Set(2, 1f);
        migrating.Add(29, version);
        Check(!WorldRules.HasCurrentBuildings(migrating) && !WorldRules.KeepsTownRelation(migrating), "新版無建築會重設好感");
        var building = new Pb();
        building.Set(11, "商店");
        migrating.Add(10, building);
        Check(WorldRules.HasCurrentBuildings(migrating) && WorldRules.KeepsTownRelation(migrating), "新版有效建築保留城鎮資料");
        string[][] buildings = InventoryCatalog.GameTextTable(gameRoot, "BuildingCfg");
        building.Set(11, "武器店1");
        Check(WorldRules.IsShareBusiness(building, buildings), "原版有股份入口的建築可編輯");
        building.Set(11, "市政厅1");
        Check(!WorldRules.IsShareBusiness(building, buildings), "市政廳持有建築收益資料但沒有股份入口");
    }

    private static void ShopSharesAndBankLimits()
    {
        var stock = new Pb();
        var dividend = new Pb();
        dividend.Set(2, 42);
        stock.Set(3, dividend);
        var unknown = new Pb();
        unknown.Set(1, 99);
        unknown.Set(2, 15f);
        stock.Add(1, unknown);
        WorldRules.SetShares(stock, 1000);
        Pb reloaded = Pb.Parse(stock.Bytes());
        Check(WorldRules.IntEntry(reloaded, 1, 1)?.Float(2) == 1000, "百分之百股權保存為千分比 1000");
        Check(reloaded.Need(3).Int(2) == 42 && reloaded.All(1).First().Bytes().SequenceEqual(unknown.Bytes()),
            "修改股份保留已結算分紅與未知屬性");
        byte[] before = reloaded.Bytes();
        Reject(() => WorldRules.SetShares(reloaded, 1001), "拒絕超過百分之百持股");
        Check(before.SequenceEqual(reloaded.Bytes()), "拒絕超額持股後資料未變動");
        var bank = new Pb();
        WorldRules.SetBankBalance(bank, long.MaxValue);
        Check(WorldRules.BankBalance(Pb.Parse(bank.Bytes())) == long.MaxValue, "銀行銅幣換算在 Int64 邊界不溢位");
        Reject(() => WorldRules.SetBankBalance(bank, -1), "拒絕負數銀行存款");
    }

    private static Pb Unit(int uid, string template, bool mount = false)
    {
        var unit = new Pb();
        unit.Set(1, uid);
        unit.Set(2, template);
        if (mount)
        {
            var trait = new Pb();
            trait.Set(1, "可骑乘");
            unit.Add(6, trait);
        }
        return unit;
    }

    private static string[] UnitConfig(string id, bool human)
    {
        var config = Enumerable.Repeat("", 27).ToArray();
        config[0] = id;
        config[12] = human ? "1" : "0";
        config[22] = "可招募";
        return config;
    }

    private static void Reject(Action operation, string description)
    {
        try { operation(); }
        catch (InvalidOperationException) { return; }
        throw new InvalidOperationException($"世界驗收失敗。{description}");
    }

    private static void Check(bool result, string description)
    {
        if (!result)
            throw new InvalidOperationException($"世界驗收失敗。{description}");
    }
}
