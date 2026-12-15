using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace StickmanStrikes;

internal static partial class WorldPages
{
    private static FrameworkElement Location(Editor e, Pb location, string[][] cfg, string[][] shopCfg)
    {
        var view = Section();
        string name = Display(location.Text(1));
        int type = WorldRules.LocationType(location, cfg);
        bool town = type is >= 1 and <= 3;
        bool currentBuildings = WorldRules.HasCurrentBuildings(location);
        view.Children.Add(Title(name));
        view.Children.Add(Label($"類型 {LocationTypeName(type)}　陣營 {Display(location.Text(2))}　持有者 {DisplayId(location.Int(36))}", muted: true));
        view.Children.Add(Label($"防禦 {Fmt(location.Float(7))}（存檔值）　建築 {location.All(10).Count} 座　倉庫 {location.All(31).Count} 筆"));
        view.Children.Add(Label("城鎮防禦會在遊戲載入時依現行讀檔規則處理。", muted: true));
        if (town)
        {
            if (WorldRules.KeepsTownRelation(location))
                NumberForm(e, view, "城鎮關係", name, FloatField(location, 3, "關係", -100, 100));
            else
                view.Children.Add(Label($"好感 {Fmt(location.Float(3))}。遊戲讀取沒有建築的城鎮時會重設好感。"));
            if (currentBuildings)
            {
                NumberForm(e, view, "城鎮狀態", name,
                    FloatField(location, 4, "人口", 0, float.MaxValue),
                    FloatField(location, 5, "經濟", 0, 100),
                    FloatField(location, 6, "治安", 0, float.MaxValue));
                var sharesClock = WorldRules.StringEntry(location, 29, "店铺分红");
                if (sharesClock is not null)
                    NumberForm(e, view, "店鋪分紅", name,
                        FloatField(sharesClock, 2, "分紅倒數（遊戲小時）", 0, 24));
            }
            else
            {
                view.Children.Add(Label($"人口 {Fmt(location.Float(4))}　經濟 {Fmt(location.Float(5))}　治安 {Fmt(location.Float(6))}"));
                view.Children.Add(Label("這座城鎮的建築或城鎮數值會在載入時重設。請先用現行版本載入並另存，再調整人口、經濟、治安與股份。"));
            }
            NumberForm(e, view, "銀行存款", name,
                LongField("餘額（銅）", WorldRules.BankBalance(location), 0, long.MaxValue,
                    value => WorldRules.SetBankBalance(location, value)));
            view.Children.Add(Label("遊戲計息時按最多 10,000 金的本金重算銀行餘額。", muted: true));
            PriceDetail(e, view, location, shopCfg);
        }
        else
            view.Children.Add(Label("城鎮數值適用於城市、城鎮與村莊，類型依本機遊戲圖鑑顯示。", muted: true));

        MapVisit(e, view, location);
        LocationEvents(e, view, location);
        AddTextList(view, "地點事件紀錄", location.All(28).Select(MapEvent));
        AddTextList(view, "倉庫", location.All(31).Select(ItemLine));
        return Frame(view);
    }

    private static void LocationEvents(Editor e, StackPanel view, Pb location)
    {
        Pb[] events = location.All(21).ToArray();
        if (events.Length == 0)
            return;
        var content = Section();
        foreach (Pb record in events)
        {
            string id = record.Text(1);
            if (record.Int(2) > 0 && events.Count(other => other.Text(1) == id) == 1)
                NumberForm(e, content, Display(id), Display(location.Text(1)),
                    IntField(record, 2, "剩餘遊戲小時", 1, int.MaxValue));
            else
                content.Children.Add(Label($"{Display(id)} · 剩餘時間 {record.Int(2)}"));
        }
        view.Children.Add(new Expander { Header = $"進行中地點事件（{events.Length}）", Content = content, Margin = new Thickness(0, 8, 0, 3) });
    }

    private static void MapVisit(Editor e, StackPanel view, Pb location)
    {
        bool known = location.Int(25) != 0;
        string name = Display(location.Text(1));
        view.Children.Add(Label($"地圖記錄　{(known ? "已造訪" : "尚未造訪")}", bold: true));
        view.Children.Add(Label("造訪記錄控制陣營視窗是否顯示此地點。", muted: true));
        view.Children.Add(Button(known ? "清除造訪記錄" : "標記為已造訪", () =>
            e.Apply($"{name} · {(known ? "已造訪 → 尚未造訪" : "尚未造訪 → 已造訪")}", () => location.Set(25, known ? 0 : 1))));
    }

    private static void PriceDetail(Editor e, StackPanel view, Pb location, string[][] cfg)
    {
        Pb[] prices = location.All(22).ToArray();
        if (prices.Length == 0)
            return;
        var detail = Section();
        detail.Children.Add(Label("各類貨品的市價調整會隨遊戲時間更新。交易筆記保存當時看到的市價快照。", muted: true));
        foreach (Pb entry in prices)
        {
            string id = entry.Text(1);
            var row = WorldRules.FindConfig(cfg, id);
            string[] limits = row is { Length: > 3 } ? row[3].Split(',') : [];
            if (prices.Count(other => other.Text(1) == id) == 1 && limits.Length == 2 &&
                int.TryParse(limits[0], CultureInfo.InvariantCulture, out int low) &&
                int.TryParse(limits[1], CultureInfo.InvariantCulture, out int high) && low <= high)
            {
                NumberForm(e, detail, Display(id), Display(location.Text(1)),
                    IntField(entry, 2, $"市價變動（{low}～{high}）", low, high));
            }
            else
                detail.Children.Add(Label($"{Display(id)} · 市價變動 {entry.Int(2)}"));
        }
        view.Children.Add(new Expander { Header = $"市價調整（{prices.Length}）", Content = detail, Margin = new Thickness(0, 8, 0, 5) });
    }

    private static FrameworkElement Faction(Editor e, Pb camp)
    {
        var view = Section();
        string name = Display(camp.Text(1));
        view.Children.Add(Title(name));
        view.Children.Add(Label($"領袖 UID {DisplayId(camp.Int(8))}　稱號 {Display(camp.Text(9))}", muted: true));
        NumberForm(e, view, "玩家與陣營的關係", name, IntField(camp, 3, "關係（-100～100）", -100, 100));
        AddTextList(view, "敵對陣營", camp.Texts(4).Select(Display));
        return Frame(view);
    }

    private static IEnumerable<Entry> Shops(IEnumerable<Pb> locations, string[][] buildingCfg) =>
        from location in locations
        from building in location.All(10)
        where WorldRules.IsShareBusiness(building, buildingCfg) ||
            building.Child(3) is { } bag && bag.All(1).Count > 0 ||
            building.Child(10) is { } stock && (WorldRules.IntEntry(stock, 1, 1)?.Float(2) ?? 0) > 0
        let label = $"{Display(location.Text(1))} · {Display(building.Text(11))} · #{building.Int(1)}"
        select new Entry($"{location.Text(1)}:{building.Int(1)}", label,
            $"{location.Text(1)} {building.Text(11)}", building, location);

    private static FrameworkElement Shop(Editor e, Pb location, Pb building, string[][] buildingCfg)
    {
        var view = Section();
        string name = $"{Display(location.Text(1))} · {Display(building.Text(11))}";
        view.Children.Add(Title(name));
        int uid = building.Int(1);
        view.Children.Add(Label($"建築 UID {uid}", muted: true));
        Pb? stock = building.Child(10);
        if (stock is not null)
        {
            float ownership = WorldRules.IntEntry(stock, 1, 1)?.Float(2) ?? 0;
            if (WorldRules.IsShareBusiness(building, buildingCfg) && WorldRules.HasCurrentBuildings(location) && uid != 0 &&
                location.All(10).Count(other => other.Int(1) == uid) == 1)
                NumberForm(e, view, "持股", name,
                    FloatField("持股（%）", ownership / 10, 0, 100, value => WorldRules.SetShares(stock, value * 10)));
            else if (!WorldRules.IsShareBusiness(building, buildingCfg))
                view.Children.Add(Label($"持股 {Fmt(ownership / 10)}%。此建築的原版股份操作入口未確認。"));
            else
                view.Children.Add(Label($"持股 {Fmt(ownership / 10)}%。需由遊戲載入並另存含有效建築記錄的進度才能修改。"));
            view.Children.Add(Label("分紅按城鎮經濟、店鋪收益及持股在遊戲中結算。", muted: true));
            if (stock.Child(3) is { } dividends)
                view.Children.Add(Label($"已結算分紅（股東倉庫）　{Money(dividends, 2, 3, 4)}"));
        }
        if (building.Child(3) is { } goods)
            AddTextList(view, "店鋪庫存", goods.All(1).Where(item => item.Has(2)).Select(item => item.Need(2)).Select(ItemLine));
        return Frame(view);
    }

    private static FrameworkElement Basement(Editor e, Pb basement)
    {
        var view = Section();
        string name = $"{Display(basement.Text(2))} · {Display(basement.Text(1))}";
        view.Children.Add(Title(name));
        NumberForm(e, view, "營地庫存金錢", name,
            IntField(basement, 7, "金", 0, int.MaxValue),
            IntField(basement, 8, "銀", 0, 99),
            IntField(basement, 9, "銅", 0, 99));
        foreach (Pb building in basement.All(5))
        {
            string buildingName = Display(building.Text(2));
            var detail = Section();
            detail.Children.Add(Label($"UID {building.Int(1)}　{(building.Int(8) != 0 ? "已建成" : "建造中")}　建造進度 {building.Int(9)}", muted: true));
            Pb? clock = WorldRules.StringEntry(building, 3, "等待时间");
            if (clock is not null && clock.Float(2) >= 1)
                NumberForm(e, detail, "開墾倒數", $"{name} · {buildingName}",
                    FloatField(clock, 2, "剩餘遊戲小時", 1, clock.Float(2)));
            AddTextList(detail, "生產項目", building.All(10).Select(product =>
                $"{Display(product.Text(1))} · {(product.Int(4) != 0 ? "暫停" : "進行中")}"));
            view.Children.Add(new Expander { Header = buildingName, Content = detail, Margin = new Thickness(0, 8, 0, 2) });
        }
        AddTextList(view, "營地成員", basement.All(6).Select(role => $"角色 UID {role.Int(1)} · 設施 UID {DisplayId(role.Int(2))}"));
        AddTextList(view, "營地倉庫", basement.All(3).Select(ItemLine));
        return Frame(view);
    }

    private static FrameworkElement MapPoint(Pb world, Pb point)
    {
        var view = Section();
        view.Children.Add(Title($"地圖點 #{point.Int(1)}"));
        view.Children.Add(Label($"{PointType(point.Int(2))}　座標 {Fmt(point.Float(4))}，{Fmt(point.Float(5))}，{Fmt(point.Float(6))}"));
        int uid = point.Int(7);
        Pb? team = uid == 0 ? null : world.All(5).FirstOrDefault(other => other.Int(1) == uid);
        view.Children.Add(Label($"關聯隊伍 {Display(team?.Text(2) ?? "")} · {DisplayId(uid)}"));
        view.Children.Add(Label($"關聯地圖物件 {point.Ints(8).Count} 筆　怪物標記 {point.Int(9)}　地圖物件標記 {point.Int(10)}", muted: true));
        return Frame(view);
    }

    private static FrameworkElement WorldTeam(Pb team)
    {
        var view = Section();
        view.Children.Add(Title($"{Display(team.Text(2))} · #{team.Int(1)}"));
        view.Children.Add(Label($"陣營 {Display(team.Text(3))}　目的地 {Display(team.Text(11))}　地圖點 {team.Int(9)}"));
        AddTextList(view, "隊員", team.All(WorldRules.Members).Select(unit => $"{WorldRules.UnitName(unit)} · #{unit.Int(1)}"));
        AddTextList(view, "俘虜", team.All(WorldRules.Prisoners).Select(unit => $"{WorldRules.UnitName(unit)} · #{unit.Int(1)}"));
        AddTextList(view, "隊伍事件", team.All(18).Select(MapEvent));
        return Frame(view);
    }

    private static FrameworkElement QuestBrowser(Editor e)
    {
        Pb world = e.World;
        var active = world.All(15)
            .Select((quest, index) => new Entry(
                $"active:{quest.Text(1)}:{quest.Text(2)}:{quest.Int(3)}:{quest.Text(4)}:{quest.Int(5)}:{index}",
                $"{Display(quest.Text(1))} · 進行中", $"{quest.Text(2)} {quest.Text(4)}", quest));
        var completed = world.All(14).Select(record =>
            new Entry($"history:{record.Text(1)}", $"{Display(record.Text(1))} · 完成紀錄", "", record));
        var events = world.All(16).Select(record =>
            new Entry($"worldevent:{record.Int(1)}", $"#{record.Int(1)} · 世界事件群組", "", record))
            .Concat(world.All(26).Select((record, index) =>
                new Entry($"wildevent:{record.Text(1)}:{index}", $"{Display(record.Text(1))} · 隨機事件", "", record)));
        return Browser(e, "quests", active.Concat(completed).Concat(events), entry => Quest(e, entry));
    }

    private static FrameworkElement Quest(Editor e, Entry entry)
    {
        Pb quest = entry.Data;
        string kind = entry.Key.Split(':')[0];
        string name = kind == "worldevent" ? $"世界事件群組 #{quest.Int(1)}" : Display(quest.Text(1));
        var view = Section();
        view.Children.Add(Title(name));
        switch (kind)
        {
            case "active":
                view.Children.Add(Label($"發布地 {Display(quest.Text(2))}　目標地 {Display(quest.Text(4))}"));
                view.Children.Add(Label($"任務值 {quest.Int(20)}　完成條件 {QuestFinishType(quest.Int(23))}　目標 {Display(quest.Text(12))} · {quest.Int(13)}", muted: true));
                NumberForm(e, view, "待領獎勵", name,
                    IntField(quest, 7, "經驗", 0, int.MaxValue),
                    IntField(quest, 8, "金", 0, int.MaxValue),
                    IntField(quest, 9, "銀", 0, 99),
                    IntField(quest, 10, "銅", 0, 99));
                view.Children.Add(Label("獎勵在遊戲完成任務時結算，進度與事件照原遊戲條件推進。", muted: true));
                AddTextList(view, "獎勵物品", quest.All(11).Select(ItemLine));
                break;
            case "history":
                view.Children.Add(Label($"存檔完成次數 {quest.Int(2)}"));
                break;
            case "worldevent":
                view.Children.Add(Label($"事件群組狀態 {quest.Int(2)}"));
                break;
            default:
                view.Children.Add(Label($"冷卻 {quest.Int(2)}　次數 {quest.Int(3)}"));
                break;
        }
        return Frame(view);
    }

    private static string ItemLine(Pb item) => $"{Display(item.Text(2))} × {item.Int(3)}";
    private static string Money(Pb bag, int gold, int silver, int copper) =>
        $"{bag.Int(gold):N0} 金 {bag.Int(silver):N0} 銀 {bag.Int(copper):N0} 銅";

    private static string MapEvent(Pb record) =>
        $"{Display(record.Text(1))} · {Display(record.Text(3))} · {record.Int(4)}";

    private static string PointType(int type) => type switch
    {
        0 => "空地",
        1 => "怪物",
        2 => "道路",
        _ => $"類型 {type}"
    };

    private static string LocationTypeName(int type) => type switch
    {
        1 => "城市",
        2 => "城鎮",
        3 => "村莊",
        4 => "洞穴",
        5 => "墓地",
        6 => "礦場",
        7 => "遺跡",
        _ => "未辨識"
    };

    private static string QuestFinishType(int type) => type switch
    {
        0 => "主條件",
        1 => "繳交物品",
        2 => "持有物品",
        3 => "達成目標值",
        4 => "出售",
        _ => $"類型 {type}"
    };
}
