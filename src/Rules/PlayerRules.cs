using System.Globalization;

namespace StickmanStrikes;

internal static class PlayerRules
{
    public static void Money(Pb world, int gold, int silver, int copper, int fame)
    {
        var player = world.Need(17);
        var bag = player.Need(4).Need(8);
        if (gold != bag.Int(2) || silver != bag.Int(3) || copper != bag.Int(4))
        {
            if (gold < 0 || silver is < 0 or > 99 || copper is < 0 or > 99)
                throw new ArgumentException("金幣須為非負數，銀幣和銅幣各為 0 至 99。");
            if (gold >= 150000) throw new ArgumentException("讀檔可能兌換金磚，未確認入袋結果前僅供預覽。");
            if (gold != bag.Int(2)) bag.Set(2, gold);
            if (silver != bag.Int(3)) bag.Set(3, silver);
            if (copper != bag.Int(4)) bag.Set(4, copper);
        }
        if (fame != player.Int(8))
        {
            if (fame is < 0 or > 1000) throw new ArgumentException("聲望應介於 0 與 1,000 之間。");
            player.Set(8, fame);
        }
    }

    public static Pb Role(Pb team, int uid)
    {
        var unit = WorldRules.Member(team, 7, uid);
        if (unit.Int(3) != team.Int(1)) throw new InvalidOperationException("角色的隊伍識別不符。");
        return unit;
    }

    // UnitInfoContent.SetBaseInfo 的順序。百分比以百分點儲存，面板再計入加成。
    internal static readonly IReadOnlyDictionary<int,string> BasicInfo = new Dictionary<int,string>
    {
        [50]="傷害", [51]="護甲", [60]="暴擊",
        [49]="法強", [52]="魔抗", [62]="暴擊傷害",
        [46]="格擋係數", [12]="體力", [61]="暴擊抗性",
        [5]="移動速度", [44]="體力恢復", [53]="護甲穿透",
        [19]="飢餓消耗", [45]="怒氣恢復", [54]="魔抗穿透"
    };

    public static void Attribute(Pb team, int uid, int key, float n)
    {
        var role = Role(team, uid);
        bool basic = BasicInfo.ContainsKey(key);
        if (!basic && key is not (1 or 2 or 20 or 21 or 22 or 23 or 24 or 25 or 142))
            throw new ArgumentException("此欄位未開放修改。");
        if (!float.IsFinite(n) || n < 0 || (!basic && key != 1 && (n != MathF.Truncate(n) || n > 16_777_216)))
            throw new ArgumentException("屬性值無法精確儲存。");
        if (key == 2 && n is < 1 or > 60) throw new ArgumentException("等級表的範圍為 1 到 60。");
        WorldRules.SetIntMapFloat(role, 4, key, n);
    }

    public static void Magic(Pb role, string[] row, string action)
    {
        string id = row[0];
        var learned = role.Texts(13);
        var slots = role.Texts(12);
        if (learned.Count(x => x == id) > 1 || slots.Count(x => x == id) > 1)
            throw new InvalidOperationException("魔法重複，請核對原始資料。");
        if (action == "學習")
        {
            if (learned.Contains(id)) throw new InvalidOperationException("此人已學習這項魔法。");
            role.Add(13, id);
        }
        else if (action == "裝備")
        {
            if (!learned.Contains(id)) throw new InvalidOperationException("請先學習。");
            if (slots.Contains(id)) throw new InvalidOperationException("已裝備此魔法。");
            if (slots.Count >= 4) throw new InvalidOperationException("一般配置的四個位置已滿，請先卸下一項。");
            role.Add(12, id);
        }
        else
        {
            if (row[17] == "1") throw new InvalidOperationException("遊戲將這項魔法標記為不可刪除。");
            int field = action switch { "卸下" => 12, "遺忘" => 13, _ => throw new ArgumentException("操作無效。") };
            if (field == 13 && slots.Contains(id)) throw new InvalidOperationException("請先卸下這項魔法。");
            var list = field == 12 ? slots : learned;
            if (!list.Remove(id)) throw new InvalidOperationException("角色沒有這項紀錄。");
            role.Remove(field);
            foreach (string other in list) role.Add(field, other);
        }
    }

    public static string TraitIssue(Pb team, Pb role, string id, IReadOnlyDictionary<string,string[]> definitions, bool remove)
    {
        if (!definitions.ContainsKey(id)) return "圖鑑找不到這項特性。";
        var held = role.All(6);
        int matches = held.Count(x => x.Text(1) == id);
        if (matches > 1) return "此特性有重複紀錄，無法辨識要修改的項目。";
        if (remove && matches == 0) return "尚未取得這個特性。";
        if (!remove && matches != 0) return "已持有。";
        if (!remove && held.Count >= 16) return "已達 16 項，請先移除一項特性。";
        if (id == "可骑乘" && (role.Int(WorldRules.HorseUid) != 0 ||
            role.Ints(WorldRules.UnitTags).Contains(WorldRules.Mounted) ||
            team.All(WorldRules.Members).Any(member => member.Int(WorldRules.HorseUid) == role.Int(1))))
            return "此角色仍有坐騎關聯，請先在「隊伍與坐騎」解除配對。";
        return "";
    }

    public static void Trait(Pb team, Pb role, string id, IReadOnlyDictionary<string,string[]> definitions, bool remove)
    {
        string issue = TraitIssue(team,role,id,definitions,remove);
        if (issue != "") throw new InvalidOperationException(issue);
        if (remove) role.Remove(6, role.All(6).Single(x => x.Text(1) == id));
        else
        {
            var item = new Pb();
            item.Set(1, id);
            role.Add(6, item);
        }
    }

    public static void Buff(Pb role, string[] row, bool remove)
    {
        var entry = role.All(9).SingleOrDefault(b => b.Text(1) == row[0]);
        if (remove)
        {
            if (entry == null || entry.Need(2).Text(2) != row[0]) throw new InvalidOperationException("狀態紀錄不符。");
            role.Remove(9, entry);
            return;
        }
        if (entry != null) throw new InvalidOperationException("已有這項狀態。");
        if (row[5] == "" || !float.TryParse(row[5], CultureInfo.InvariantCulture, out float duration) || duration <= 0)
            throw new InvalidOperationException("未確認此狀態的持續時間。");
        var buff = new Pb();
        buff.Set(2, row[0]);
        buff.Set(3, duration);
        var pair = new Pb();
        pair.Set(1, row[0]);
        pair.Set(2, buff);
        role.Add(9, pair);
    }
}
