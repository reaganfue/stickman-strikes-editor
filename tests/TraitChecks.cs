namespace StickmanStrikes;

internal static class TraitChecks
{
    public static void Run(Pb team, string game)
    {
        var traits = InventoryCatalog.GameTextTable(game,"TraitCfg").ToDictionary(row => row[0]);
        Check(traits.Count == 334, "本版特性圖鑑應有 334 個不同 ID。");
        var failures = new List<string>();
        foreach (var role in team.All(WorldRules.Members))
        {
            WorldRules.SetIntMapFloat(role,WorldRules.BaseProperties,2,1);
            byte[] original = role.Bytes();
            foreach (string id in traits.Keys)
            {
                var copy = Pb.Parse(original);
                try
                {
                    if (copy.All(6).Any(t => t.Text(1) == id)) Edit(copy,id,true);
                    var before = copy.Bytes();
                    Edit(copy,id,false);
                    copy = copy.Clone();
                    Check(copy.All(6).Count(t => t.Text(1) == id) == 1, "加入後 ID 或筆數不符。");
                    Edit(copy,id,true);
                    Check(copy.Bytes().SequenceEqual(before), "移除後其他欄位有變動。");
                }
                catch (InvalidOperationException ex) { failures.Add($"#{role.Int(1)} {id} {ex.Message}"); }
            }
        }
        Check(failures.Count == 0, $"失敗 {failures.Count} 筆。{string.Join("、",failures.Take(3))}");

        var unit = new Pb();
        unit.Set(1,101);
        var foreign = new Pb();
        foreign.Set(1,"unknown");
        foreign.Set(8,79);
        unit.Add(6,foreign);
        foreach (string grade in new[] {"初级","中级","高级"}) Edit(unit,"重型武器精通-"+grade,false);
        Edit(unit,"重型武器精通-中级",true);
        Check(unit.All(6).Select(t=>t.Text(1)).SequenceEqual(["unknown","重型武器精通-初级","重型武器精通-高级"]) &&
            unit.All(6)[0].Int(8)==79,"不可替換同系列特性或改動陌生資料。");
        var extras = traits.Keys.Where(id=>!id.StartsWith("重型武器精通") && id!="可骑乘").Take(14).ToArray();
        foreach (string id in extras.Take(13)) Edit(unit,id,false);
        Check(unit.All(6).Count == 16,"允許填滿第 16 格。");
        Reject(unit,extras[13],false);
        Edit(unit,extras[0],true);
        Reject(unit,extras[1],false);
        Reject(unit,"unknown-id",false);
        Edit(unit,"可骑乘",false);
        unit.Set(WorldRules.HorseUid,102);
        unit.Add(WorldRules.UnitTags,WorldRules.Mounted);
        Reject(unit,"可骑乘",true);
        Edit(unit,extras[1],true);
        Check(unit.Int(WorldRules.HorseUid)==102 && WorldRules.IsMount(unit) &&
            unit.Ints(WorldRules.UnitTags).Contains(WorldRules.Mounted),"一般特性不得改動坐騎配對。");

        void Edit(Pb target,string id,bool remove) => PlayerRules.Trait(team,target,id,traits,remove);
        void Reject(Pb target,string id,bool remove)
        {
            var before = target.Bytes();
            try { Edit(target,id,remove); }
            catch (InvalidOperationException) when (target.Bytes().SequenceEqual(before)) { return; }
            throw new InvalidOperationException($"應拒絕 {id} 並保留角色。");
        }
    }

    private static void Check(bool value,string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
