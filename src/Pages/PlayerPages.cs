using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using static StickmanStrikes.Ui;

namespace StickmanStrikes;

internal static class PlayerPages
{
    private static TextBox Field(string value) => new() { Width = 125, Text = value };
    private static StackPanel Box(string name, TextBox input) => Stack(Note(name), input);

    public static FrameworkElement Resources(Editor e)
    {
        var bag = e.Bag;
        int gold = bag.Int(2), silver = bag.Int(3), copper = bag.Int(4), fame = e.World.Need(17).Int(8);
        var a = Field(gold.ToString()); var b = Field(silver.ToString());
        var c = Field(copper.ToString()); var f = Field(fame.ToString());
        int Read(TextBox t) => int.TryParse(t.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value : throw new ArgumentException("請輸入不含千分位的非負整數。");
        string Summary()
        {
            int n = Read(a), s = Read(b), k = Read(c), v = Read(f);
            string text = $"隊伍 {gold:N0} 金 {silver} 銀 {copper} 銅 → {n:N0} 金 {s} 銀 {k} 銅    聲望 {fame} → {v}";
            if (n >= 150000)
            {
                int bars = (n - 150000) / 50000 + 1;
                text += $"。重新讀檔預計剩 {n - bars * 50000:N0} 金，遊戲會嘗試加入 {bars:N0} 塊金磚。";
            }
            return text;
        }
        var preview = Label(Summary(), 15, "#007B70", true);
        foreach (var input in new[] { a,b,c,f })
            input.TextChanged += (_,_) => { try { preview.Text = Summary(); } catch (ArgumentException ex) { preview.Text = ex.Message; } };
        long bars = bag.All(1).Select(x => x.Need(2)).Where(x => x.Text(2) == "金砖").Sum(x => (long)x.Int(3));
        var teamStats = new Dictionary<int,string> { [13]="精力", [16]="飢餓", [17]="口渴", [18]="士氣" };
        var stats = Row();
        foreach (var (id,name) in teamStats)
        {
            var current = WorldRules.IntEntry(e.Team,20,id);
            var basis = WorldRules.IntEntry(e.Team,19,id);
            stats.Children.Add(Stack(Label(name, 15, bold:true), Note("動態值  " + (current == null ? "未記錄" : Num(current.Float(2)))),
                Note("基礎值  " + (basis == null ? "未記錄" : Num(basis.Float(2))))));
        }
        return Scroll(Stack(Card(Label("隊伍錢包與玩家聲望", 18, bold:true),
            Note("輸入最終餘額。每金為 100 銀，每銀為 100 銅。聲望範圍為 0 至 1,000。"),
            Row(Box("金幣",a), Box("銀幣",b), Box("銅幣",c), Box("聲望",f)), preview,
            Row(Button("套用至草稿", () => e.Apply(Summary(), () => PlayerRules.Money(e.World,Read(a),Read(b),Read(c),Read(f))),true),
                Button("回到讀取值", () => { a.Text = gold.ToString(); b.Text = silver.ToString(); c.Text = copper.ToString(); f.Text = fame.ToString(); }))),
            Card(Label($"背包金磚    {bars:N0} 塊", 17, bold:true),
                Note("請在「背包與物品」搜尋金磚增減。讀檔達 150,000 金可能觸發兌換，收入達 180,000 金會採用另一套規則。未實測滿包結果前，高額調整只供預覽。")),
            Card(Label("隊伍狀態", 17, bold:true), stats, Note("基礎值未包含加成。要在目前這一局維持狀態，請前往「即時修改」。"))));
    }

    private sealed record Person(int Uid, bool IsHero, string Display)
    {
        public override string ToString() => Display;
    }

    private static FrameworkElement Choose(Editor e, Func<Pb,FrameworkElement> details, bool training = false)
    {
        var people = e.Team.All(WorldRules.Members).Select(x =>
        {
            bool hero = x.Ints(WorldRules.UnitTags).Contains(4);
            return new Person(x.Int(1), hero,
                $"{(hero ? "主角 · " : "")}{WorldRules.UnitName(x)}    等級 {WorldRules.Property(x,2)}    #{x.Int(1)}");
        }).ToList();
        var combo = new ComboBox { MinWidth = 320 };
        AutomationProperties.SetName(combo,"隊伍成員");
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        var top = Row();
        var root = new DockPanel();
        DockPanel.SetDock(top,Dock.Top);
        top.Margin = new(0,0,0,9);
        root.Children.Add(top);
        root.Children.Add(detail);
        combo.SelectionChanged += (_,_) =>
        {
            if (combo.SelectedItem is not Person selected) return;
            e.State["person"] = selected.Uid.ToString();
            if (!selected.IsHero) e.State["training.partner"] = selected.Uid.ToString();
            try { detail.Content = details(PlayerRules.Role(e.Team, selected.Uid)); }
            catch (Exception ex) { detail.Content = Note(ex.Message); }
        };
        void SelectGroup(bool? hero)
        {
            var group = people.Where(p => hero == null || p.IsHero == hero).ToList();
            combo.ItemsSource = group;
            string? id = hero == true ? null : e.State.GetValueOrDefault(hero == false ? "training.partner" : "person");
            combo.SelectedItem = id == null ? group.FirstOrDefault(p => p.IsHero) ?? group.FirstOrDefault()
                : group.FirstOrDefault(p => p.Uid.ToString() == id);
            if (combo.SelectedItem == null) detail.Content = Note(group.Count != 0 ? "原隊員已離開，請重新選取。"
                : hero == true ? "隊伍中找不到標記為主角的角色。" : "隊伍中尚無伙伴。");
        }
        if (training)
        {
            var main = new RadioButton { Content = "主角養成", Margin = new(0,0,18,0), VerticalAlignment = VerticalAlignment.Center };
            var partners = new RadioButton { Content = "伙伴養成", Margin = new(0,0,18,0), VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(main);
            top.Children.Add(partners);
            main.Checked += (_,_) => SelectGroup(true);
            partners.Checked += (_,_) => SelectGroup(false);
            var selected = people.FirstOrDefault(p => p.Uid.ToString() == e.State.GetValueOrDefault("person"));
            (selected?.IsHero == false ? partners : main).IsChecked = true;
        }
        else
        {
            top.Children.Add(Label("隊伍成員",bold:true));
            SelectGroup(null);
        }
        top.Children.Add(combo);
        top.Children.Add(Note("角色與技能頁共用選取"));
        return root;
    }

    public static FrameworkElement Characters(Editor e) => Choose(e, role =>
    {
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "基礎屬性", Content = AttributeForm(e,role,false) });
        tabs.Items.Add(new TabItem { Header = "基本信息", Content = AttributeForm(e,role,true) });
        tabs.Items.Add(new TabItem { Header = "特性", Content = AbilityPage.Build(e,role,traitsOnly:true) });
        tabs.SelectedIndex = int.TryParse(e.State.GetValueOrDefault("training.tab"),out int index) && index is >= 0 and < 3 ? index : 0;
        tabs.SelectionChanged += (_,args) =>
        {
            if (args.OriginalSource == tabs) e.State["training.tab"] = tabs.SelectedIndex.ToString();
        };
        return tabs;
    }, training:true);

    private static FrameworkElement AttributeForm(Editor e, Pb role, bool basic)
    {
        int uid = role.Int(1);
        var attributes = basic ? PlayerRules.BasicInfo : new Dictionary<int,string> { [2]="等級", [1]="經驗值", [142]="可用屬性點", [20]="力量",
            [21]="敏捷", [22]="智力", [23]="耐力", [24]="精神", [25]="魅力" };
        var values = new UniformGrid { Columns = 3, Margin = new(0,10,0,4) };
        var boxes = new Dictionary<int,TextBox>();
        var preview = Note("在上方輸入新值即可預覽。");
        Dictionary<int,float> Changes()
        {
            var changes = new Dictionary<int,float>();
            foreach (var (key, box) in boxes)
            {
                float old = WorldRules.Property(role,key);
                if (box.Text == Num(old)) continue;
                float n = ReadNumber(box.Text, attributes[key], key == 2 ? 1 : 0, key == 2 ? 60 : float.MaxValue, !basic && key != 1);
                if (n != old) changes.Add(key,n);
            }
            return changes;
        }
        string Unit(int key) => key is 45 or 46 or 60 or 61 or 62 ? "%" : "";
        string Describe(Dictionary<int,float> entries) => entries.Count == 0 ? "尚無變更" :
            $"{WorldRules.UnitName(role)} #{uid}  " + string.Join("，",entries.Select(x =>
                $"{attributes[x.Key]} {Num(WorldRules.Property(role,x.Key))}{Unit(x.Key)} → {Num(x.Value)}{Unit(x.Key)}"));
        foreach (var (key,name) in attributes)
        {
            var input = boxes[key] = Field(Num(WorldRules.Property(role,key)));
            AutomationProperties.SetName(input,name);
            input.HorizontalAlignment = HorizontalAlignment.Left;
            var missing = WorldRules.IntEntry(role,4,key) == null;
            var box = Box(name + (Unit(key) == "%" ? " (%)" : "") + (missing ? "（未記錄）" : ""),input);
            box.Margin = new(0,0,10,4);
            var added = WorldRules.IntEntry(role,41,key);
            if (added != null) box.Children.Add(Note("額外配點 " + Num(added.Float(2))));
            values.Children.Add(box);
            input.TextChanged += (_,_) => { try { preview.Text = Describe(Changes()); } catch (ArgumentException ex) { preview.Text = ex.Message; } };
        }
        var apply = Button("套用至草稿", () =>
        {
            var changes = Changes();
            e.Apply(Describe(changes), () => { foreach (var (key,n) in changes) PlayerRules.Attribute(e.Team,uid,key,n); });
        },true);
        if (basic)
            return Scroll(Card(Label($"{WorldRules.UnitName(role)}  ·  基本信息基值",18,bold:true),
                Note("只改存檔基值。讀檔後遊戲會再計入屬性、裝備與特性加成。體力為上限基值，不改當前體力。"),
                Note("未記錄的基值顯示為 0。百分比直接填數字，例如暴擊 25% 填 25。移動速度可填 3.5。"),
                values, preview, Row(apply)));
        var exp = InventoryCatalog.GameTextTable(e.GameRoot,"ExpCfg");
        var threshold = exp.FirstOrDefault(x => x.Length >= 2 && x[0] == Num(WorldRules.Property(role,2)))?.ElementAt(1);
        var stats = Row();
        foreach (var (key,name) in new Dictionary<int,string> { [10]="生命值", [11]="魔法值", [12]="體力", [14]="怒氣", [15]="能量" })
        {
            var current = WorldRules.IntEntry(role,8,key);
            var cell = Stack(Label(name,15,bold:true), Note("基礎  " + Num(WorldRules.Property(role,key))),
                Note("動態  " + (current == null ? "未記錄" : Num(current.Float(2)))));
            cell.MinWidth = 136; stats.Children.Add(cell);
        }
        return Scroll(Stack(Card(Label($"{WorldRules.UnitName(role)}  ·  {T(role.Text(2))}",18,bold:true),
            Note($"只調整基礎儲存值，保留額外配點與裝備。現級升級所需經驗為 {(threshold == "0" ? "已滿級" : threshold ?? "待確認")}。"),
            values, preview, Row(apply), Note("直接設定等級不會補發升級點數。遊戲取得經驗時可能再升級，讀檔、換裝與洗點後請核對。")),
            Card(Label("動態數值與基礎值",17,bold:true),stats,Note("最終上限會受裝備、特性與狀態影響，需由遊戲重算。"))));
    }

    public static FrameworkElement Skills(Editor e) => Choose(e, role => AbilityPage.Build(e,role));
}
