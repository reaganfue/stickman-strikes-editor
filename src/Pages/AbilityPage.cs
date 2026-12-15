using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static StickmanStrikes.Ui;

namespace StickmanStrikes;

internal static class AbilityPage
{
    private sealed record Entry(string Id, string Name, string Search, string State, string Detail, string Issue, string[] Row)
    {
        public override string ToString() => State.Length == 0 ? Name : $"{Name}   ·   {State}";
    }

    public static FrameworkElement Build(Editor e, Pb unit, bool traitsOnly = false)
    {
        var catalog = InventoryCatalog.Read(e.GameRoot);
        var tabs = new TabControl();
        string[] types = ["魔法", "特性", "世界狀態"];
        string[] cfg = ["MagicCfg","TraitCfg","BuffWorldCfg"];
        int uid = unit.Int(1);
        if (traitsOnly) return Pane(1);
        for (int kind = 0; kind < types.Length; kind++)
            tabs.Items.Add(new TabItem { Header = types[kind], Content = Pane(kind) });
        tabs.SelectedIndex = int.TryParse(e.State.GetValueOrDefault("ability.page"),out int i) && i is >= 0 and < 3 ? i : 0;
        tabs.SelectionChanged += (sender,args) =>
        {
            if (args.OriginalSource == tabs) e.State["ability.page"] = tabs.SelectedIndex.ToString();
        };
        return tabs;

        FrameworkElement Pane(int kind)
        {
            int min = new[] { 18,32,9 }[kind];
            var definitions = InventoryCatalog.GameTextTable(e.GameRoot,cfg[kind])
                .Where(row => row.Length >= min && row[0].Length > 0)
                .ToDictionary(row => row[0],StringComparer.Ordinal);
            if (definitions.Count == 0) return Note("未能讀取本版圖鑑，請確認遊戲資源。");
            string prefix = traitsOnly ? $"training.traits.{uid}." : $"ability.{kind}.";
            var learned = unit.Texts(13);
            var slots = unit.Texts(12);
            var traits = unit.All(6);
            var buffs = unit.All(9);
            var entries = new List<Entry>();
            foreach (var (id,row) in definitions)
            {
                string nameKey = row[kind == 0 ? 2 : 1];
                string title = catalog.DisplayName(nameKey,id);
                string info = catalog.Name(row[kind == 0 ? 3 : 2]);
                string issue = "", state = "";
                if (kind == 0)
                {
                    int index = slots.IndexOf(id);
                    state = index >= 0 ? $"已裝備 {index+1}" : learned.Contains(id) ? "已學習" : "";
                    info += $"\n{T(row[4])}   ·   魔法值 {row[8]}   ·   冷卻 {row[10]}";
                }
                else if (kind == 1)
                {
                    if (id.EndsWith("-初级") || id.EndsWith("-中级") || id.EndsWith("-高级"))
                        title += " · " + T(id[^2..]);
                    bool has = traits.Any(t => t.Text(1) == id);
                    if (has) state = "已持有";
                    issue = PlayerRules.TraitIssue(e.Team,unit,id,definitions,has);
                    if (id == "可骑乘") info += "\n此特性會影響角色能否被選為坐騎。";
                }
                else
                {
                    var active = buffs.SingleOrDefault(x => x.Text(1) == id);
                    if (active != null) state = $"剩餘值 {Num(active.Need(2).Float(3))}";
                    else if (InventoryCatalog.Value(row[5]) <= 0) issue = "持續規則尚未確認，僅供查閱。";
                    info += "\n原始持續值 " + row[5];
                }
                entries.Add(new(id,title,$"{id} {title} {catalog.English(nameKey)}",state,info,issue,row));
            }
            var owned = kind switch
            {
                0 => learned.Union(slots), 1 => traits.Select(x => x.Text(1)), _ => buffs.Select(x => x.Text(1))
            };
            var unknown = owned.Where(id => !definitions.ContainsKey(id)).ToArray();
            var filter = new TextBox { Width = 205, Text = e.State.GetValueOrDefault(prefix+"filter","") };
            AutomationProperties.SetName(filter, "搜尋" + types[kind]);
            var mode = new ComboBox { ItemsSource = new[] { "全部圖鑑", "已持有", "可新增" },
                SelectedIndex = int.TryParse(e.State.GetValueOrDefault(prefix+"mode"),out int selected) ? selected : 0 };
            var list = new ListBox { MinHeight = 160 };
            var right = new ContentControl { Margin = new(14,0,0,0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            void Detail()
            {
                if (list.SelectedItem is not Entry current)
                {
                    right.Content = Note("沒有相符的項目，請調整篩選或清除搜尋。");
                    return;
                }
                e.State[prefix+"id"] = current.Id;
                var actions = Row();
                void Offer(string verb, Action<Pb> change)
                {
                    string target = $"{WorldRules.UnitName(unit)} #{uid}  {verb}{current.Name}";
                    actions.Children.Add(Button(verb, () => e.Apply(target, () => change(PlayerRules.Role(e.Team,uid))), true));
                }
                bool has = current.State != "";
                if (kind == 0)
                {
                    void OfferMagic(string verb) => Offer(verb, role => PlayerRules.Magic(role,current.Row,verb));
                    if (!learned.Contains(current.Id)) OfferMagic("學習");
                    if (slots.Contains(current.Id))
                    {
                        if (current.Row[17] != "1") OfferMagic("卸下");
                    }
                    else if (learned.Contains(current.Id))
                    {
                        if (slots.Count < 4) OfferMagic("裝備");
                        if (current.Row[17] != "1") OfferMagic("遺忘");
                    }
                }
                else if (current.Issue == "")
                {
                    if (kind == 1) Offer(has ? "移除特性" : "加入特性", role => PlayerRules.Trait(e.Team,role,current.Id,definitions,has));
                    else Offer(has ? "解除狀態" : "加入狀態", role => PlayerRules.Buff(role,current.Row,has));
                }

                right.Content = Scroll(Stack(Label(current.Name,19,bold:true),Note($"原始 ID  {current.Id}   {current.State}"),
                    Label(current.Detail),actions,Note(current.Issue),
                    Note(kind switch
                    {
                        0 => "學習與裝備分開。先卸下再遺忘，卸下後其後的魔法依序前移。保護魔法無法移除。",
                        1 => "直接增減選定特性，略過學習條件，保留其他特性與任務進度。同系列或互斥效果是否生效，請讀檔後核對。",
                        _ => "只改這位角色的世界狀態，隊伍狀態與戰場效果分開。請在遊戲過時後核對。"
                    })));
            }
            void Filter()
            {
                e.State[prefix+"filter"] = filter.Text;
                e.State[prefix+"mode"] = mode.SelectedIndex.ToString();
                string? keep = e.State.GetValueOrDefault(prefix+"id");
                var items = entries.Where(x => Matches(x.Search,filter.Text) && (mode.SelectedIndex switch
                {
                    1 => x.State != "", 2 => x.State == "" && x.Issue == "", _ => true
                })).OrderByDescending(x => x.State != "").ThenBy(x => x.Name).ToList();
                list.ItemsSource = items;
                list.SelectedItem = items.FirstOrDefault(x => x.Id == keep) ?? items.FirstOrDefault();
                if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
                Detail();
            }
            list.SelectionChanged += (_,_) => Detail();
            filter.TextChanged += (_,_) => Filter();
            mode.SelectionChanged += (_,_) => Filter();
            Filter();
            string summary = kind switch
            {
                0 => $"已學 {learned.Count} 項  ·  一般配置 {slots.Count} / 4  ·  {string.Join("、",slots.Select(T))}",
                1 => $"已持有 {traits.Count} / 16 項", _ => $"個人狀態 {buffs.Count} 項  ·  隊伍狀態 {string.Join("、",e.Team.All(17).Select(x => T(x.Text(2))))}"
            };
            if (unknown.Length != 0) summary += "    未知項目保留 " + string.Join("、",unknown);
            var pane = new DockPanel { Margin = new(14) };
            var top = Stack(Label(summary,15,bold:true),Row(Label("搜尋"),filter,mode,Note($"圖鑑 {entries.Count} 項")));
            top.Margin = new(0,0,0,10);
            DockPanel.SetDock(top,Dock.Top);
            pane.Children.Add(top);
            list.Width = 287;
            DockPanel.SetDock(list,Dock.Left);
            pane.Children.Add(list);
            pane.Children.Add(right);
            return pane;
        }
    }
}
