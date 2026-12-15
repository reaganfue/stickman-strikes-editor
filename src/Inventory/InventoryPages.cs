using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static StickmanStrikes.Ui;

namespace StickmanStrikes;

internal static class InventoryPages
{
    private sealed record Choice<T>(T Value, string Caption);
    private sealed record GearOwner(Pb Container, string Key, string Name);
    private sealed record GearChoice(InventoryRow Row, int Tag, string Location)
    {
        public string Key => $"{Tag}/{Row.Slot}/{Row.Uid}/{Row.Id}";
    }

    public static FrameworkElement Bag(Editor e)
    {
        var catalog = InventoryCatalog.Read(e.GameRoot);
        var rows = InventoryRules.Rows(e.Bag).OrderBy(row => row.Slot).ToArray();
        var (weight, unknown) = InventoryRules.Weight(e.Bag, catalog);
        var capacities = e.Team.All(19).Where(entry => entry.Int(1) == 7).Take(2).ToArray();
        float recorded = capacities.Length == 1 ? capacities[0].Float(2) : 0;
        double? weightLimit = recorded > 0 && float.IsFinite(recorded) ? Math.Round(recorded) : null;
        var summary = Label($"{rows.Length:N0} 格　　已知重量 {weight:0.##}" +
            (weightLimit is double limit ? $"　　記錄的基礎負重 {limit:0.##}" : ""), 19, "#1B514C", true);
        var notes = Note(unknown > 0 ? $"有 {unknown} 格查無重量。" : "");
        notes.Visibility = unknown > 0 ? Visibility.Visible : Visibility.Collapsed;
        var banner = Card(summary, notes);
        var search = Search(e, "inventory.bag.search", "搜尋背包物品或原始 ID");
        var rowsList = List<InventoryRow>("隊伍背包物品");
        var count = Note("");
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var status = catalog.Error.Length > 0 ? Note(catalog.Error) : null;
        var left = status == null ? Card(Label("搜尋持有物品", 17, bold: true), search, rowsList, count) :
            Card(Label("搜尋持有物品", 17, bold: true), status, search, rowsList, count);

        bool filtering = false;
        void Filter()
        {
            filtering = true;
            var filtered = rows.Where(row => MatchesItem(catalog, row.Id, search.Text))
                .Select(row => new Choice<InventoryRow>(row,
                    $"{row.Slot + 1L,3}　{catalog.ItemName(row.Id)}　× {row.Count:N0}")).ToArray();
            rowsList.ItemsSource = filtered;
            rowsList.SelectedItem = filtered.FirstOrDefault(choice => RowKey(choice.Value) == e.State.GetValueOrDefault("inventory.bag.selected"));
            count.Text = $"顯示 {filtered.Length:N0} / {rows.Length:N0} 格";
            filtering = false;
            Select();
        }

        void Select()
        {
            if (filtering) return;
            if (rowsList.SelectedItem is Choice<InventoryRow> selected)
            {
                e.State["inventory.bag.selected"] = RowKey(selected.Value);
                detail.Content = SelectedDetail(() => BagDetail(e, catalog, selected.Value, weight, unknown, weightLimit));
            }
            else detail.Content = Card(Note("選取持有物品後可查看數量、重量與可用操作。"));
        }

        search.TextChanged += (_, _) => Filter();
        rowsList.SelectionChanged += (_, _) => Select();
        Filter();

        return Scroll(Stack(banner, Columns(left, detail), AddCard(e, catalog, weight, unknown, weightLimit)));
    }

    private static FrameworkElement BagDetail(Editor e, InventoryCatalog catalog, InventoryRow row,
        double weight, int unknown, double? weightLimit)
    {
        string name = catalog.ItemName(row.Id);
        var header = Label($"第 {row.Slot + 1L} 格　{name}", 17, bold: true);
        string plug = row.Item.Text(6);
        string identity = $"ID {row.Id} · 實例 {row.Uid} · 目前 {row.Count:N0} 件" +
            (plug.Length != 0 ? $" · {catalog.PlugName(plug)}" : "");
        if (!row.ValidSlot || row.Bound || !catalog.Items.TryGetValue(row.Id, out var item))
        {
            string reason = !row.ValidSlot ? "格位索引不一致。可在遊戲整理背包後重新讀取。" :
                row.Bound ? "物品已綁定製作。可在遊戲解除綁定後編輯。" : "本機圖鑑查無此物品。";
            return Card(header, Note(identity), Note(reason));
        }

        string description = catalog.Name(item.DescriptionTerm);
        if (description == item.DescriptionTerm || string.IsNullOrWhiteSpace(item.DescriptionTerm)) description = "";
        int maximum = InventoryRules.QuantityLimit(catalog, row);
        var preview = Note("");
        var quantity = Input(row.Count.ToString(CultureInfo.InvariantCulture), "背包格位新數量", 105);
        var save = Button("套用數量", () =>
        {
            int target = ReadAmount(quantity.Text);
            if (target <= 0 || target > maximum) throw new InvalidOperationException($"請輸入 1 到 {maximum:N0} 件。");
            e.Apply($"背包第 {row.Slot + 1L} 格 {name}　{row.Count:N0} → {target:N0}",
                () => InventoryRules.SetQuantity(e.Bag, catalog, row, target));
        }, true);
        var remove = Button("移除此格", () =>
        {
            if (!Confirm($"從背包第 {row.Slot + 1L} 格移除 {name} × {row.Count:N0}？變更會先加入草稿。")) return;
            e.Apply($"移除背包第 {row.Slot + 1L} 格 {name} × {row.Count:N0}",
                () => InventoryRules.SetQuantity(e.Bag, catalog, row, 0));
        });

        void Preview()
        {
            bool valid = TryAmount(quantity.Text, out int target) && target > 0 && target <= maximum;
            save.IsEnabled = valid && target != row.Count;
            preview.Text = valid ? $"{row.Count:N0} → {target:N0} 件 · " +
                WeightPreview(weight, item.Weight * (target - (double)row.Count), unknown, weightLimit) :
                $"此格可設定 1 到 {maximum:N0} 件。";
        }

        quantity.TextChanged += (_, _) => Preview();
        Preview();
        var content = new List<UIElement> { header, Note(identity) };
        if (description.Length != 0) content.Add(Note(description));
        content.Add(Row(Label("新數量"), quantity, save, remove));
        content.Add(preview);
        content.Add(Note("寫回世界後，在遊戲重新讀取進度即可查看。"));
        return Card(content.ToArray());
    }

    internal sealed class ItemPicker : StackPanel
    {
        private readonly ComboBox items = Combo<CatalogItem>("加入的物品");
        public CatalogItem? Selected => (items.SelectedItem as Choice<CatalogItem>)?.Value;
        public bool Empty => items.Items.Count == 0;
        public event Action? Changed;

        public ItemPicker(InventoryCatalog catalog, Dictionary<string, string> state)
        {
            const string all = "全部分類", any = "全部細分類";
            var available = catalog.Items.Values.Where(item => InventoryRules.CanAdd(catalog, item)).ToArray();
            var categories = available.Select(item => item.Category).Distinct().Prepend(all).ToArray();
            var category = new ComboBox { ItemsSource = categories, Width = 150 };
            var subcategory = new ComboBox { Width = 175 };
            AutomationProperties.SetName(category, "物品分類");
            AutomationProperties.SetName(subcategory, "物品細分類");
            category.SelectedItem = categories.FirstOrDefault(c => c == state.GetValueOrDefault("inventory.add.category")) ?? all;
            var results = Note("");
            var search = Input(state.GetValueOrDefault("inventory.add.search", ""), "搜尋圖鑑名稱、英文或原始 ID");
            search.ToolTip = AutomationProperties.GetName(search);
            bool filtering = false;

            void SelectItem()
            {
                if (filtering) return;
                if (Selected is { } item) state["inventory.add.id"] = item.Id;
                Changed?.Invoke();
            }

            void UpdateSubcategories(string? restore)
            {
                filtering = true;
                var options = available.Where(item => Equals(item.Category, category.SelectedItem))
                    .Select(item => item.Subcategory).Where(s => s.Length > 0).Distinct().Prepend(any).ToArray();
                subcategory.ItemsSource = options;
                subcategory.SelectedItem = options.Contains(restore) ? restore : any;
                subcategory.IsEnabled = options.Length > 1;
                filtering = false;
                Filter();
            }

            void Filter()
            {
                if (filtering) return;
                filtering = true;
                string group = category.SelectedItem as string ?? all;
                string detail = subcategory.SelectedItem as string ?? any;
                state["inventory.add.category"] = group;
                state["inventory.add.subcategory"] = detail;
                var filtered = available.Where(item => (group == all || item.Category == group) &&
                        (detail == any || item.Subcategory == detail) && MatchesItem(catalog, item.Id, search.Text))
                    .Select(item => new Choice<CatalogItem>(item, $"{catalog.ItemName(item.Id)}　{item.Category}" +
                        (item.Subcategory.Length == 0 ? "" : $" · {item.Subcategory}")))
                    .OrderBy(choice => choice.Caption, StringComparer.CurrentCulture).ToArray();
                items.ItemsSource = filtered;
                items.SelectedItem = filtered.FirstOrDefault(choice => choice.Value.Id == state.GetValueOrDefault("inventory.add.id"));
                items.IsEnabled = filtered.Length != 0;
                results.Text = $"顯示 {filtered.Length:N0} / {available.Length:N0} 種";
                filtering = false;
                SelectItem();
            }

            category.SelectionChanged += (_, _) => UpdateSubcategories(null);
            subcategory.SelectionChanged += (_, _) => Filter();
            items.SelectionChanged += (_, _) => SelectItem();
            search.TextChanged += (_, _) =>
            {
                state["inventory.add.search"] = search.Text;
                Filter();
            };
            UpdateSubcategories(state.GetValueOrDefault("inventory.add.subcategory"));
            Children.Add(Row(Label("分類"), category, Label("細分類"), subcategory, results));
            Children.Add(Label("搜尋名稱、英文或原始 ID"));
            Children.Add(search);
            Children.Add(items);
            if (catalog.Error.Length > 0) Children.Add(Note(catalog.Error));
        }
    }

    private static FrameworkElement AddCard(Editor e, InventoryCatalog catalog, double weight, int unknown, double? weightLimit)
    {
        if (catalog.Items.Count == 0) return Card(Label("加入物品", 17, bold: true), Note("載入遊戲圖鑑後可從原版物品中選擇。"));
        var picker = new ItemPicker(catalog, e.State);
        var traits = Combo<string>("靈魂提燈特性");
        traits.ItemsSource = catalog.Traits.Select(pair => new Choice<string>(pair.Key, catalog.DisplayName(pair.Value, pair.Key)))
            .OrderBy(choice => choice.Caption, StringComparer.CurrentCulture).ToArray();
        var quantity = Input("1", "加入物品數量", 105);
        var preview = Note("");
        var add = Button("加入背包草稿", () =>
        {
            if (picker.Selected is not { } item) return;
            int count = ReadAmount(quantity.Text);
            string trait = (traits.SelectedItem as Choice<string>)?.Value ?? "";
            if (item.Id != InventoryRules.SoulLantern) trait = "";
            e.Apply($"背包加入 {catalog.ItemName(item.Id)} × {count:N0}",
                () => InventoryRules.Add(e.Team, e.Bag, catalog, item.Id, count, trait));
        }, true);
        var traitLabel = Label("特性");
        var traitRow = Row(traitLabel, traits);

        void Preview()
        {
            add.IsEnabled = false;
            traitRow.Visibility = Visibility.Collapsed;
            if (picker.Selected is not { } item)
            {
                preview.Text = picker.Empty ? "沒有符合的物品，請切換分類或清除搜尋。" : "選擇物品後可預覽堆疊、格位與重量。";
                return;
            }
            string trait = "";
            if (item.Id == InventoryRules.SoulLantern)
            {
                traitRow.Visibility = Visibility.Visible;
                if (traits.SelectedItem is Choice<string> selected) trait = selected.Value;
            }
            try
            {
                int count = ReadAmount(quantity.Text);
                var plan = InventoryRules.PlanAdd(e.Bag, catalog, item.Id, count, trait);
                string slots = plan.Fills.Count <= 4
                    ? string.Join("、", plan.Fills.Select(fill => $"第 {fill.Row.Slot + 1L} 格 +{fill.Added:N0}"))
                    : $"補入 {plan.Fills.Count:N0} 個堆疊，共 {plan.Fills.Sum(fill => (long)fill.Added):N0} 件";
                string stackNote = plan.Stacks.Count == 0 ? "" : $"新開 {plan.Stacks.Count:N0} 格";
                string changes = string.Join("，", new[] { slots, stackNote }.Where(s => s.Length != 0));
                string extras = catalog.Gear.TryGetValue(item.Id, out var gear) && gear.RandomEntries.Length > 0
                    ? "。附加屬性將依範本隨機生成" : "";
                preview.Text = $"加入 {catalog.ItemName(item.Id)} × {count:N0}。{changes}。" +
                    WeightPreview(weight, item.Weight * count, unknown, weightLimit) + extras + "。";
                add.IsEnabled = true;
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException)
            {
                preview.Text = error.Message;
            }
        }

        picker.Changed += Preview;
        traits.SelectionChanged += (_, _) => Preview();
        quantity.TextChanged += (_, _) => Preview();
        Preview();
        return Card(Label("加入物品", 17, bold: true), picker, traitRow, Row(Label("加入數量"), quantity, add), preview);
    }

    public static FrameworkElement Gear(Editor e)
    {
        var catalog = InventoryCatalog.Read(e.GameRoot);
        var units = e.Team.All(7).Select(unit => new GearOwner(unit, $"unit/{unit.Int(1)}", UnitName(unit, catalog)));
        var sources = units.Prepend(new GearOwner(e.Bag, "bag", "隊伍背包")).ToArray();
        var source = Combo<GearOwner>("裝備持有人");
        var sourceChoices = sources.Select(owner => new Choice<GearOwner>(owner, owner.Name)).ToArray();
        source.ItemsSource = sourceChoices;
        source.SelectedItem = sourceChoices.FirstOrDefault(choice => choice.Value.Key == e.State.GetValueOrDefault("inventory.gear.owner")) ?? sourceChoices[0];
        var search = Search(e, "inventory.gear.search", "搜尋裝備、詞綴或原始 ID");
        var list = List<GearChoice>("所選持有人的裝備");
        var summary = Note("");
        var detail = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var controls = Card(Label("裝備位置", 17, bold: true), source, Label("搜尋裝備"), search, list, summary);
        bool refreshing = false;

        void Select()
        {
            if (refreshing) return;
            if (source.SelectedItem is Choice<GearOwner> owner && list.SelectedItem is Choice<GearChoice> selection)
            {
                e.State[$"inventory.gear.selected.{owner.Value.Key}"] = selection.Value.Key;
                detail.Content = SelectedDetail(() => GearDetail(e, catalog, owner.Value, selection.Value));
            }
            else detail.Content = Card(Note("選取一件背包裝備或已穿戴裝備，查看詞綴與附加屬性。"));
        }

        void Populate()
        {
            if (source.SelectedItem is not Choice<GearOwner> selected) return;
            var owner = selected.Value;
            e.State["inventory.gear.owner"] = owner.Key;
            refreshing = true;
            var entries = owner.Key == "bag" ? InventoryRules.Rows(owner.Container).Where(row => catalog.Gear.ContainsKey(row.Id)
                    || row.Item.Has(4) || row.Item.Has(6) || row.Item.Has(15))
                .Select(row => new GearChoice(row, 1, $"第 {row.Slot + 1L} 格")) :
                InventoryRules.Rows(owner.Container, 11).Select(row => new GearChoice(row, 11, $"武器 {row.Slot + 1L}"))
                .Concat(InventoryRules.Rows(owner.Container, 5).Select(row => new GearChoice(row, 5, EquipSlot(row.Slot))));
            var matching = entries.OrderBy(choice => choice.Row.Slot).Where(choice => MatchesItem(catalog, choice.Row.Id, search.Text)
                    || (!string.IsNullOrWhiteSpace(choice.Row.Item.Text(6)) && Matches(catalog.PlugName(choice.Row.Item.Text(6)), search.Text)))
                .Select(choice => new Choice<GearChoice>(choice, $"{choice.Location}　{catalog.ItemName(choice.Row.Id)}" +
                    (choice.Row.Count > 1 ? $" × {choice.Row.Count}" : ""))).ToArray();
            list.ItemsSource = matching;
            list.SelectedItem = matching.FirstOrDefault(choice => choice.Value.Key == e.State.GetValueOrDefault($"inventory.gear.selected.{owner.Key}"));
            summary.Text = matching.Length > 0 ? $"顯示 {matching.Length:N0} 件／組" : "目前沒有符合條件的裝備。";
            refreshing = false;
            Select();
        }

        source.SelectionChanged += (_, _) => Populate();
        search.TextChanged += (_, _) => Populate();
        list.SelectionChanged += (_, _) => Select();
        Populate();
        return Scroll(catalog.Error.Length == 0 ? Columns(controls, detail) : Stack(Card(Note(catalog.Error)), Columns(controls, detail)));
    }

    private static FrameworkElement GearDetail(Editor e, InventoryCatalog catalog, GearOwner owner, GearChoice selected)
    {
        var row = selected.Row;
        var item = row.Item;
        string name = catalog.ItemName(row.Id);
        var header = Label(name, 20, "#1B514C", true);
        var identity = Note($"{owner.Name} · {selected.Location} · ID {row.Id} · 實例 {row.Uid}" +
            (!row.ValidSlot && owner.Key != "bag" ? $" · 原始索引 {item.Int(8)}" : ""));
        string rawQuality = item.Has(12) ? Num(item.Float(12)) : "未儲存";
        string rawLevel = item.Has(13) ? item.Int(13).ToString(CultureInfo.InvariantCulture) : "未儲存";
        string rarity = catalog.Items.TryGetValue(row.Id, out var definition) ? $"圖鑑稀有度 {definition.Rare} · " : "";
        var quality = Note($"{rarity}原始品質 {rawQuality} · 原始等級 {rawLevel}\n此版本按裝備範本、角色等級與詞綴計算主屬性。");
        string oldPlugId = item.Text(6);
        var plugValue = Note($"目前詞綴　{catalog.PlugName(oldPlugId)}");
        var effective = Note("存檔屬性　" + FormatProperties(InventoryRules.ReadProperties(item, 4).Where(pair => pair.Key != 0)));
        var currentExtras = InventoryRules.ReadProperties(item, 15);
        var extras = Note("附加屬性　" + FormatProperties(currentExtras));
        var intro = Card(header, identity, quality, plugValue, effective, extras);
        bool invalidBagSlot = owner.Key == "bag" && !row.ValidSlot;
        if (invalidBagSlot || row.Bound || !catalog.Gear.TryGetValue(row.Id, out var gear))
        {
            string reason = invalidBagSlot ? "格位索引不一致。" : row.Bound ? "物品已綁定製作。" : "本機圖鑑查無裝備範本。";
            return Stack(intro, Card(Note(reason)));
        }
        if (row.Count > 1 && owner.Key == "bag")
        {
            var split = Button("拆出一件", () => e.Apply($"從背包第 {row.Slot + 1L} 格拆出一件 {name}", () =>
            {
                var (slot, uid) = InventoryRules.SplitGear(e.Team, e.Bag, catalog, row);
                e.State["inventory.gear.selected.bag"] = $"1/{slot}/{uid}/{row.Id}";
            }), true);
            return Stack(intro, Card(Note($"這組有 {row.Count:N0} 件。拆出一件後，可只修改新格位的裝備。"), Row(split)));
        }
        if (row.Count != 1 || (oldPlugId.Length != 0 && !catalog.Plugs.ContainsKey(oldPlugId)))
            return Stack(intro, Card(Note(row.Count != 1 ? "這格沒有可單獨修改的裝備。" : "本機圖鑑查無目前詞綴，暫時無法重算連動屬性。")));

        InventoryRow Resolve()
        {
            if (owner.Key == "bag") return InventoryRules.Find(e.Bag, 1, row.Slot, row.Uid, row.Id);
            int uid = owner.Container.Int(1);
            var unit = e.Team.All(7).SingleOrDefault(candidate => candidate.Int(1) == uid)
                ?? throw new InvalidOperationException("找不到選中的角色。請重新選取。");
            return InventoryRules.Find(unit, selected.Tag, row.Slot, row.Uid, row.Id);
        }

        var plugs = Combo<string>("裝備詞綴");
        var options = catalog.Plugs.Values.Where(plug => plug.Id == oldPlugId || InventoryRules.Compatible(e.World, gear, plug))
            .OrderBy(plug => plug.Rare).ThenBy(plug => catalog.PlugName(plug.Id), StringComparer.CurrentCulture)
            .Select(plug => new Choice<string>(plug.Id, $"{catalog.PlugName(plug.Id)}　{plug.Id}"))
            .Prepend(new Choice<string>("", "無詞綴")).ToArray();
        plugs.ItemsSource = options;
        plugs.SelectedItem = options.FirstOrDefault(choice => choice.Value == oldPlugId);
        var plugPreview = Note("");
        var applyPlug = Button("套用詞綴", () =>
        {
            if (plugs.SelectedItem is not Choice<string> choice) return;
            e.Apply($"{owner.Name} · {name}　詞綴 {catalog.PlugName(oldPlugId)} → {catalog.PlugName(choice.Value)}",
                () => InventoryRules.ChangeGear(e.World, catalog, Resolve(), choice.Value));
        }, true);
        void PlugPreview()
        {
            if (plugs.SelectedItem is not Choice<string> choice) return;
            var plug = catalog.Plugs.GetValueOrDefault(choice.Value);
            plugPreview.Text = $"{catalog.PlugName(oldPlugId)} → {catalog.PlugName(choice.Value)}" +
                (plug == null ? "" : $" · 主屬性倍率 × {1 + plug.MainBonus:0.##} · {FormatProperties(plug.Properties)}");
            applyPlug.IsEnabled = choice.Value != oldPlugId;
        }
        plugs.SelectionChanged += (_, _) => PlugPreview();
        PlugPreview();

        var fields = Combo<int>("附加屬性種類");
        var oldPlug = catalog.Plugs.GetValueOrDefault(oldPlugId);
        bool Overrides(int key) => gear.Properties.ContainsKey(key) || (oldPlug?.Properties.ContainsKey(key) ?? false);
        fields.ItemsSource = InventoryRules.ExtraNames.Where(pair => !Overrides(pair.Key) || currentExtras.ContainsKey(pair.Key))
            .Select(pair => new Choice<int>(pair.Key, $"{pair.Value}　{pair.Key}")).ToArray();
        var value = Input("", "附加屬性新數值", 115);
        var extraPreview = Note("");
        var applyExtra = Button("套用屬性", () =>
        {
            if (fields.SelectedItem is not Choice<int> choice) return;
            if (!TryValue(value.Text, out float next)) throw new InvalidOperationException("請輸入有限數值。");
            e.Apply($"{owner.Name} · {name}　{PropertyName(choice.Value)} → {Num(next)}",
                () => InventoryRules.ChangeGear(e.World, catalog, Resolve(), oldPlugId, choice.Value, next));
        }, true);
        var removeExtra = Button("移除此屬性", () =>
        {
            if (fields.SelectedItem is not Choice<int> choice) return;
            e.Apply($"{owner.Name} · {name}　移除附加屬性 {PropertyName(choice.Value)}",
                () => InventoryRules.ChangeGear(e.World, catalog, Resolve(), oldPlugId, choice.Value));
        });
        void ExtraPreview()
        {
            applyExtra.IsEnabled = removeExtra.IsEnabled = false;
            if (fields.SelectedItem is not Choice<int> choice)
            {
                extraPreview.Text = "請選擇附加屬性。";
                return;
            }
            bool exists = currentExtras.TryGetValue(choice.Value, out float old);
            bool parsed = TryValue(value.Text, out float next);
            bool overrides = Overrides(choice.Value);
            removeExtra.IsEnabled = exists;
            applyExtra.IsEnabled = parsed && !overrides && (!exists || old != next);
            extraPreview.Text = overrides ? "遊戲優先使用此屬性的基礎或詞綴數值。" :
                $"{(exists ? Num(old) : "未設定")} → {(parsed ? Num(next) : "待輸入")} · 寫回後重新讀取進度。";
        }
        fields.SelectionChanged += (_, _) =>
        {
            value.Text = fields.SelectedItem is Choice<int> choice && currentExtras.TryGetValue(choice.Value, out float old) ? Num(old) : "";
            ExtraPreview();
        };
        value.TextChanged += (_, _) => ExtraPreview();
        ExtraPreview();
        return Stack(intro, Card(Label("詞綴", 17, bold: true), plugs, plugPreview, Row(applyPlug)),
            Card(Label("附加屬性", 17, bold: true), fields, Row(value, applyExtra, removeExtra), extraPreview));
    }

    private static Grid Columns(UIElement left, UIElement right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        var leftHost = new ContentControl { Content = left, VerticalAlignment = VerticalAlignment.Top, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        grid.Children.Add(leftHost);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    private static FrameworkElement SelectedDetail(Func<FrameworkElement> build)
    {
        try { return build(); }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            return Card(Note($"無法讀取所選資料。{error.Message}"));
        }
    }

    private static TextBox Search(Editor e, string key, string title)
    {
        var input = Input(e.State.GetValueOrDefault(key, ""), title);
        input.ToolTip = title;
        input.TextChanged += (_, _) => e.State[key] = input.Text;
        return input;
    }

    private static TextBox Input(string value, string name, double width = double.NaN)
    {
        var input = new TextBox { Text = value, Width = width };
        AutomationProperties.SetName(input, name);
        return input;
    }

    private static ListBox List<T>(string name)
    {
        var list = new ListBox { DisplayMemberPath = nameof(Choice<T>.Caption), Height = 290 };
        AutomationProperties.SetName(list, name);
        return list;
    }

    private static ComboBox Combo<T>(string name)
    {
        var combo = new ComboBox { DisplayMemberPath = nameof(Choice<T>.Caption), MaxDropDownHeight = 350 };
        AutomationProperties.SetName(combo, name);
        return combo;
    }

    private static string RowKey(InventoryRow row) => $"{row.Slot}/{row.Uid}/{row.Id}";
    private static bool TryAmount(string text, out int count) => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out count);
    private static int ReadAmount(string text) => TryAmount(text, out int count) && count > 0 ? count :
        throw new ArgumentException("數量請輸入大於零的整數。");
    private static bool TryValue(string text, out float value) => float.TryParse(text, NumberStyles.Float,
        CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

    private static bool MatchesItem(InventoryCatalog catalog, string id, string query) => Matches(id, query) ||
        Matches(catalog.ItemName(id), query) || (catalog.Items.TryGetValue(id, out var item) && Matches(catalog.English(item.NameTerm), query));

    private static string WeightPreview(double weight, double change, int unknown, double? weightLimit)
    {
        double after = weight + change;
        string warning = weightLimit is double limit && after > limit ? $"，超過記錄的基礎負重 {limit:0.##}" : "";
        return $"已知重量 {weight:0.##} → {after:0.##}{warning}" + (unknown > 0 ? $"，另有 {unknown} 格重量未知" : "");
    }

    private static string UnitName(Pb unit, InventoryCatalog catalog)
    {
        string id = unit.Text(2);
        string name = unit.Text(27);
        if (name.Length == 0) name = catalog.DisplayName($"Unit/名称_{id}", id);
        if (name.Length == 0) name = "隊員";
        return $"{T(name)}　#{unit.Int(1)}";
    }

    private static string FormatProperties(IEnumerable<KeyValuePair<int, float>> entries)
    {
        var values = entries.Select(pair => $"{PropertyName(pair.Key)} {Num(pair.Value)}").ToArray();
        return values.Length == 0 ? "無" : string.Join("、", values);
    }

    private static string PropertyName(int key) => InventoryRules.ExtraNames.TryGetValue(key, out var title) ? title : $"屬性 {key}";

    private static string EquipSlot(int slot) => slot switch
    {
        2 => "頭部", 3 => "胸甲", 4 => "腿部", 5 => "鞋", 6 => "肩部", 7 => "腰帶", 8 => "手部",
        9 => "項鍊", 10 => "戒指 1", 11 => "飾品 1", 12 => "戒指 2", 13 => "飾品 2", _ => $"欄位 {slot}"
    };
}
