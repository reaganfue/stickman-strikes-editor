using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickmanStrikes;

internal static partial class WorldPages
{
    private static readonly SolidColorBrush Ink = Brush("#162735");
    private static readonly SolidColorBrush Muted = Brush("#496270");
    private static readonly SolidColorBrush Accent = Brush("#176655");
    private static readonly SolidColorBrush Line = Brush("#D7E3E2");
    private static readonly SolidColorBrush Canvas = Brush("#F5F9F8");

    private sealed record Entry(string Key, string Label, string Search, Pb Data, Pb? Parent = null);
    private sealed record Field(string Label, string Original, Func<string, Action?> Parse);

    public static FrameworkElement Team(Editor e)
    {
        var page = Page("從隊員與俘虜清單選取角色，並管理招募、坐騎配對與契合度。");
        string[][] cfg = InventoryCatalog.GameTextTable(e.GameRoot, "UnitCfg");
        var team = e.Team;
        var members = team.All(WorldRules.Members);
        var prisoners = team.All(WorldRules.Prisoners);
        var entries = members.Select(unit => UnitEntry(unit, false))
            .Concat(prisoners.Select(unit => UnitEntry(unit, true))).ToArray();
        int mounted = members.Count(unit => unit.Ints(WorldRules.UnitTags).Contains(WorldRules.Mounted));
        page.Children.Add(Label($"隊員 {members.Count - mounted} 位　騎乘中坐騎 {mounted} 隻　俘虜 {prisoners.Count} 位", bold: true));
        page.Children.Add(Browser(e, "team", entries, entry => TeamDetail(e, entry, cfg)));
        return Ui.Scroll(page);
    }

    public static FrameworkElement World(Editor e)
    {
        var page = Page("選取城鎮、陣營、店鋪、營地或世界紀錄。套用後可在存檔管理核對差異。");
        var tabs = new WrapPanel { Margin = new Thickness(0, 5, 0, 12) };
        var container = new ContentControl();
        page.Children.Add(tabs);
        page.Children.Add(container);

        Pb world = e.World;
        var locations = world.All(4);
        string[][] cfg = InventoryCatalog.GameTextTable(e.GameRoot, "LocationCfg");
        string[][] buildingCfg = InventoryCatalog.GameTextTable(e.GameRoot, "BuildingCfg");
        string[][] shopCfg = InventoryCatalog.GameTextTable(e.GameRoot, "ShopPercCfg");
        var categories = new (string Key, string Text, Func<FrameworkElement> Open)[]
        {
            ("locations", $"城鎮與地點 {locations.Count}", () => Browser(e, "locations",
                locations.Select(location => Named(location, 1)), entry => Location(e, entry.Data, cfg, shopCfg))),
            ("factions", $"陣營 {world.All(3).Count}", () => Browser(e, "factions",
                world.All(3).Select(camp => Named(camp, 1)), entry => Faction(e, entry.Data))),
            ("shops", "店鋪與持股", () => Browser(e, "shops", Shops(locations, buildingCfg),
                entry => Shop(e, entry.Parent!, entry.Data, buildingCfg))),
            ("basements", $"營地 {world.All(35).Count}", () => Browser(e, "basements",
                world.All(35).Select(basement => new Entry($"{basement.Text(1)}/{basement.Text(2)}",
                    $"{Ui.T(basement.Text(1))} · {Ui.T(basement.Text(2))}", basement.Text(2), basement)),
                entry => Basement(e, entry.Data))),
            ("map", $"地圖 {world.All(13).Count}", () => Browser(e, "map",
                world.All(13).Select(point => new Entry(Fmt(point.Int(1)),
                    $"#{point.Int(1)} · {PointType(point.Int(2))}", Fmt(point.Int(7)), point)),
                entry => MapPoint(world, entry.Data))),
            ("quests", $"任務與事件 {world.All(15).Count}", () => QuestBrowser(e)),
            ("teams", $"世界隊伍 {world.All(5).Count}", () => Browser(e, "teams",
                world.All(5).Select(team => new Entry(Fmt(team.Int(1)),
                    $"{Display(team.Text(2))} · #{team.Int(1)}", team.Text(3), team)),
                entry => WorldTeam(entry.Data)))
        };
        var buttons = new List<Button>();
        void Open(int index)
        {
            e.State["world.category"] = categories[index].Key;
            for (int i = 0; i < buttons.Count; i++)
            {
                buttons[i].Background = i == index ? Accent : Brushes.White;
                buttons[i].Foreground = i == index ? Brushes.White : Ink;
            }
            container.Content = categories[index].Open();
        }
        for (int i = 0; i < categories.Length; i++)
        {
            int index = i;
            var button = Button(categories[i].Text, () => Open(index));
            buttons.Add(button);
            tabs.Children.Add(button);
        }
        Open(Math.Max(0, Array.FindIndex(categories, item => item.Key == e.State.GetValueOrDefault("world.category"))));
        return Ui.Scroll(page);
    }

    private static Entry UnitEntry(Pb unit, bool prisoner) => new(
        $"{(prisoner ? 16 : 7)}:{unit.Int(1)}",
        $"{WorldRules.UnitName(unit)} · #{unit.Int(1)}",
        $"{unit.Text(2)} {(prisoner ? "俘虜" : "隊員")}", unit);

    private static Entry Named(Pb node, int idTag) =>
        new(node.Text(idTag), Display(node.Text(idTag)), node.Text(idTag), node);

    private static FrameworkElement Browser(Editor e, string name, IEnumerable<Entry> source,
        Func<Entry, FrameworkElement> details)
    {
        Entry[] entries = source.ToArray();
        string searchKey = $"world.{name}.query";
        string selectionKey = $"world.{name}.selected";
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var listCard = Section();
        var search = new TextBox
        {
            Text = e.State.GetValueOrDefault(searchKey, ""),
            Padding = new Thickness(6),
            Margin = new Thickness(0, 4, 0, 6),
            ToolTip = "可搜尋名稱、代碼或 UID"
        };
        var count = Label("", muted: true);
        var list = new ListBox
        {
            MaxHeight = 490,
            MinHeight = 72,
            DisplayMemberPath = nameof(Entry.Label),
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0, 8, 0, 0)
        };
        var pane = new ContentControl { Margin = new Thickness(12, 0, 0, 0) };
        listCard.Children.Add(Label("搜尋"));
        listCard.Children.Add(search);
        listCard.Children.Add(count);
        listCard.Children.Add(list);
        Grid.SetColumn(pane, 1);
        grid.Children.Add(Frame(listCard));
        grid.Children.Add(pane);

        void Update()
        {
            Entry? entry = list.SelectedItem as Entry;
            if (entry is null)
            {
                pane.Content = Frame(Label(entries.Length == 0 ? "此存檔沒有這類資料。" : "選取一筆記錄以檢視與編輯。"));
                return;
            }
            e.State[selectionKey] = entry.Key;
            try
            {
                pane.Content = details(entry);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.IO.InvalidDataException or OverflowException)
            {
                pane.Content = Frame(Label($"無法讀取所選記錄。{ex.Message}"));
            }
        }

        void Filter()
        {
            string selected = e.State.GetValueOrDefault(selectionKey, "");
            var filtered = entries.Where(entry =>
                string.IsNullOrWhiteSpace(search.Text) ||
                Ui.Matches($"{entry.Label} {entry.Search} {entry.Key}", search.Text.Trim())).ToArray();
            list.ItemsSource = filtered;
            var matches = filtered.Where(entry => entry.Key == selected).Take(2).ToArray();
            if (matches.Length == 1)
                list.SelectedItem = matches[0];
            else if (selected.Length == 0 && search.Text.Length == 0 && filtered.Length > 0)
                list.SelectedItem = filtered[0];
            count.Text = $"顯示 {filtered.Length}／{entries.Length} 筆";
            Update();
        }

        search.TextChanged += (_, _) =>
        {
            e.State[searchKey] = search.Text;
            Filter();
        };
        list.SelectionChanged += (_, _) => Update();
        Filter();
        return grid;
    }

    private static FrameworkElement TeamDetail(Editor e, Entry entry, string[][] cfg)
    {
        Pb team = e.Team;
        Pb unit = entry.Data;
        int uid = unit.Int(1);
        bool prisoner = entry.Key.StartsWith("16:", StringComparison.Ordinal);
        bool inBattle = WorldRules.TeamIsInBattle(team);
        var view = Section();
        view.Children.Add(Title(WorldRules.UnitName(unit)));
        view.Children.Add(Label($"{(prisoner ? "俘虜" : "隊員")}　範本 {Display(unit.Text(2))}　UID {uid}", muted: true));
        if (uid == 0 || team.All(prisoner ? WorldRules.Prisoners : WorldRules.Members).Count(x => x.Int(1) == uid) != 1)
        {
            view.Children.Add(Label("角色 UID 未能唯一辨識。"));
            return Frame(view);
        }
        if (inBattle)
            view.Children.Add(Label("目前存檔在戰鬥中，隊伍操作會在大地圖的進度開放。"));

        if (prisoner)
        {
            if (inBattle)
                return Frame(view);
            NumberForm(e, view, "俘虜關係", WorldRules.UnitName(unit),
                MapFloat(unit, WorldRules.BaseProperties, WorldRules.Relation, "關係", -100, 100));
            string[]? config = WorldRules.FindConfig(cfg, unit.Text(2));
            if (WorldRules.CanRecruit(unit, cfg))
            {
                string hint = "直接把此俘虜移入隊伍，招募費為 0 銅。遊戲會依有效特性計算最低薪資，並以基礎與最低薪資中的較高者結算。";
                view.Children.Add(Label(hint, muted: true));
                int defaultSalary = 1;
                if (int.TryParse(config!.ElementAtOrDefault(38), out int quote) && quote > 0)
                    defaultSalary = Math.Max(1, quote / 2);
                var salaryBox = new TextBox { Text = Fmt(defaultSalary), MinWidth = 130, Padding = new Thickness(5) };
                view.Children.Add(Label("基礎薪資（銅）"));
                view.Children.Add(salaryBox);
                view.Children.Add(Button("將俘虜移入隊伍草稿", () =>
                    e.Apply($"招募 {WorldRules.UnitName(unit)}（#{uid}），基礎薪資 {salaryBox.Text.Trim()} 銅", () =>
                    {
                        WorldRules.Promote(e.Team, uid, ParseInt(salaryBox.Text, "基礎薪資", 0, int.MaxValue), cfg);
                        e.State["world.team.selected"] = $"7:{uid}";
                    })));
            }
            else
                view.Children.Add(Label(config is null ? "找不到角色範本，招募候選無法確認。" : "此範本未列為可招募。"));
            view.Children.Add(Button("將俘虜移出草稿", () =>
                e.Apply($"釋放 {WorldRules.UnitName(unit)}（#{uid}）", () => WorldRules.Release(e.Team, uid))));
            return Frame(view);
        }

        var members = team.All(WorldRules.Members);
        int partnerUid = unit.Int(WorldRules.HorseUid);
        Pb? partner = partnerUid == 0 ? null : members.FirstOrDefault(candidate => candidate.Int(1) == partnerUid);
        bool mount = WorldRules.IsMount(unit) || unit.Ints(WorldRules.UnitTags).Contains(WorldRules.Mounted);
        string role = mount ? "騎手" : "坐騎";
        view.Children.Add(Label(unit.Int(WorldRules.HorseUid) == 0 ? $"目前沒有{role}。" :
            partner is null ? $"{role} UID {unit.Int(WorldRules.HorseUid)} 未出現在隊伍清單。" :
            $"{role} {WorldRules.UnitName(partner)} · #{partner.Int(1)}", bold: true));
        if (inBattle)
            return Frame(view);
        if (unit.Int(WorldRules.HorseUid) != 0)
            view.Children.Add(Button("解除配對", () => e.Apply(
                $"解除 {WorldRules.UnitName(unit)}（#{uid}）與 {Display(partner is null ? "" : WorldRules.UnitName(partner))} 的配對，重設契合度",
                () => WorldRules.Unmount(e.Team, uid))));
        if (mount)
        {
            NumberForm(e, view, "坐騎契合度", WorldRules.UnitName(unit),
                MapFloat(unit, WorldRules.BaseProperties, WorldRules.Compatibility, "契合度（0～100）", 0, 100));
            return Frame(view);
        }
        if (!WorldRules.CanRide(unit, cfg))
        {
            view.Children.Add(Label("所選角色的範本無法確認為可騎乘的人形角色。"));
            return Frame(view);
        }
        Entry[] candidates = members.Where(candidate =>
            candidate.Int(1) != 0 && candidate.Int(1) != uid &&
            members.Count(other => other.Int(1) == candidate.Int(1)) == 1 &&
            WorldRules.IsMount(candidate)).Select(candidate => UnitEntry(candidate, false)).ToArray();
        if (candidates.Length == 0)
        {
            view.Children.Add(Label("隊伍目前沒有帶「可騎乘」特性的坐騎。"));
            return Frame(view);
        }
        var choices = new ComboBox { ItemsSource = candidates, DisplayMemberPath = nameof(Entry.Label), MinHeight = 28 };
        var description = Label("先選取坐騎。", muted: true);
        var pair = Button("套用配對至草稿", () =>
        {
            if (choices.SelectedItem is Entry chosen)
                e.Apply(description.Text, () => WorldRules.Mount(e.Team, uid, chosen.Data.Int(1), cfg));
        });
        pair.IsEnabled = false;
        choices.SelectionChanged += (_, _) =>
        {
            if (choices.SelectedItem is not Entry choice)
                return;
            Pb selected = choice.Data;
            int previous = selected.Int(WorldRules.HorseUid);
            string movement = previous != 0 && previous != uid
                ? $"。先解除原騎手 #{previous} 的配對"
                : "";
            string current = partner is not null && partner.Int(1) != selected.Int(1)
                ? $"。原坐騎 #{partner.Int(1)} 會卸下"
                : "";
            description.Text = $"替 {WorldRules.UnitName(unit)}（#{uid}）配對 {choice.Label}{movement}{current}";
            pair.IsEnabled = previous != uid;
        };
        view.Children.Add(Label("指定坐騎"));
        view.Children.Add(choices);
        view.Children.Add(description);
        view.Children.Add(pair);
        return Frame(view);
    }
}
