using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static StickmanStrikes.Ui;

namespace StickmanStrikes;

internal sealed class MainWindow : Window
{
    internal static readonly string[] Pages = ["存檔管理", "玩家與資源", "角色養成", "背包與物品", "裝備與強化",
        "技能與特性", "隊伍與坐騎", "世界與經營", "即時修改"];
    private readonly SaveCodec codec;
    private readonly ComboBox worlds = new() { MinWidth = 375 };
    private readonly TextBlock heading = Label("", 24, bold: true);
    private readonly TextBlock status = Note("");
    private readonly TextBlock draft = Label("", 13, "#007B70", true);
    private readonly ContentControl body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly List<Button> buttons = [];
    private readonly Button undo, export, commit;
    private readonly Grid shell = new() { Background = Ink("#F1F5F7") };
    private readonly LivePage live;
    private Editor? editor;
    private string folder;
    private int page;
    private bool selecting;

    public MainWindow(SaveCodec codec, string folder, bool autoScan = true)
    {
        this.codec = codec;
        this.folder = Path.GetFullPath(folder);
        live = new LivePage(codec.Root);
        Title = "火柴人征戰異世界  |  進度編輯器";
        Width = Math.Min(1340, SystemParameters.WorkArea.Width);
        Height = Math.Min(880, SystemParameters.WorkArea.Height);
        MinWidth = 1010; MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = shell;
        shell.ColumnDefinitions.Add(new() { Width = new(184) });
        shell.ColumnDefinitions.Add(new());
        var nav = new StackPanel { Margin = new(14,24,14,8) };
        var rail = new Border { Background = Ink("#142E40"), Child = nav };
        shell.Children.Add(rail);
        nav.Children.Add(Label("STICKMAN", 20, "#78DCCC", true));
        nav.Children.Add(Label("火柴人征戰異世界", 15, "#F2FAFC", true));
        for (int i = 0; i < Pages.Length; i++)
        {
            if (i is 0 or 8)
            {
                var group = Label(i == 0 ? "存檔編輯" : "當局控制", 12, "#A7BEC9");
                group.Margin = new(5,20,0,5);
                nav.Children.Add(group);
            }
            int n = i;
            var button = Button($"{i + 1:00}    {Pages[i]}", () => Navigate(n));
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Foreground = Brushes.White;
            button.BorderThickness = new(0);
            button.Padding = new(14,10,10,10);
            buttons.Add(button);
            nav.Children.Add(button);
        }
        nav.Children.Add(Label("v1.0 預覽版", 12, "#A7BEC9"));
        var panel = new DockPanel { Margin = new(22,14,16,12) };
        Grid.SetColumn(panel, 1); shell.Children.Add(panel);
        var toolbar = Row(Label("世界", 14, bold:true), worlds, Button("重讀", () => Reload(folder)),
            Button("選資料夾", PickFolder));
        var head = Stack(toolbar, heading);
        head.Margin = new(0,0,0,10);
        DockPanel.SetDock(head, Dock.Top); panel.Children.Add(head);
        undo = Button("撤銷上一步", () => editor?.Undo());
        export = Button("另存副本", Export);
        commit = Button("寫回遊戲", Commit, true);
        var actions = Row(draft, undo, export, commit);
        var bottom = Stack(actions, status);
        bottom.Margin = new(0,8,0,0);
        DockPanel.SetDock(bottom, Dock.Bottom); panel.Children.Add(bottom);
        panel.Children.Add(body);

        worlds.SelectionChanged += (_,_) =>
        {
            if (selecting || worlds.SelectedItem is not WorldRow row) return;
            if (!Discard())
            {
                SelectPath(editor?.Store.FilePath);
                return;
            }
            LoadRow(row);
        };
        Closing += (_,args) => args.Cancel = !Discard();
        Closed += (_,_) => live.Dispose();
        if (autoScan) Loaded += async (_,_) => await Scan(this.folder);
        Navigate(0);
    }

    internal FrameworkElement? CurrentPage => body.Content as FrameworkElement;
    internal void Navigate(int n)
    {
        page = n;
        Draw(page == 8 ? "即時操作與離線草稿各自獨立。換場時重新辨識目標。" :
            "輸入後請先套用至草稿，寫回才會更動磁碟。");
    }

    private bool Discard() => editor?.Dirty != true || Confirm("這個世界仍有未寫回的草稿。要放棄全部草稿嗎？");

    private void PickFolder()
    {
        var pick = new OpenFolderDialog { Title = "選擇包含 world_*.dat 的存檔資料夾" };
        if (pick.ShowDialog(this) == true) Reload(pick.FolderName);
    }
    private async void Reload(string path)
    {
        if (Discard()) await Scan(path);
    }

    private void SelectPath(string? path)
    {
        selecting = true;
        try { worlds.SelectedItem = worlds.Items.OfType<WorldRow>().FirstOrDefault(x =>
            string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase)); }
        finally { selecting = false; }
    }

    internal async Task Scan(string directory, string? message = null)
    {
        shell.IsEnabled = false;
        status.Text = "正在讀取世界清單…";
        var old = editor?.Store.FilePath;
        try
        {
            var results = await Task.Run(() => SaveStore.Find(codec, directory));
            folder = directory;
            selecting = true;
            worlds.ItemsSource = results;
            selecting = false;
            SelectPath(old ?? results.FirstOrDefault(x => x.Error == null)?.Path);
            if (worlds.SelectedItem is WorldRow row) LoadRow(row, message);
            else
            {
                editor = null;
                Draw(results.Count > 0 ? "請選擇世界。先前的進度可能已移動。" : "沒有找到世界，請改選資料夾。");
            }
        }
        catch (Exception ex) { Draw("無法載入清單，請確認資料夾。 " + ex.Message); }
        finally { shell.IsEnabled = true; selecting = false; }
    }
    private void LoadRow(WorldRow row, string? message = null)
    {
        try
        {
            var store = new SaveStore(codec, row.Path);
            if (row.Id != store.Uid) throw new InvalidDataException("世界已變動，請重新掃描。");
            var previous = editor;
            editor = new Editor(store, codec.Root, Draw);
            if (previous != null && previous.Store.Uid == store.Uid && previous.Store.FilePath == store.FilePath)
                foreach (var state in previous.State) editor.State[state.Key] = state.Value;
            Draw(message ?? "已讀取本機世界。尚未變更進度。");
        }
        catch (Exception ex) { editor = null; Draw(ex.Message); }
    }
    private void Draw(string message)
    {
        status.Text = message;
        heading.Text = Pages[page];
        for (int i = 0; i < buttons.Count; i++)
            buttons[i].Background = i == page ? Ink("#007B70") : Brushes.Transparent;
        draft.Text = page == 8 ? "當局模式" : editor == null ? "未選擇世界" :
            editor.Dirty ? $"{editor.Count} 項草稿尚未寫回" : "與磁碟讀取值相同";
        undo.IsEnabled = commit.IsEnabled = page != 8 && editor?.Dirty == true && !editor.Store.Settled;
        export.IsEnabled = page != 8 && editor != null;
        try
        {
            body.Content = page == 8 ? live : editor is not { } e ? Card(Label("請先選取可讀的世界。"),
                Note(folder), Note(message), Button("尋找存檔資料夾", PickFolder)) :
                page switch
                {
                    0 => Overview(e),
                    1 => PlayerPages.Resources(e),
                    2 => PlayerPages.Characters(e),
                    3 => InventoryPages.Bag(e),
                    4 => InventoryPages.Gear(e),
                    5 => PlayerPages.Skills(e),
                    6 => WorldPages.Team(e),
                    7 => WorldPages.World(e),
                    _ => throw new InvalidOperationException()
                };
        }
        catch (Exception ex) { body.Content = Card(Label("這一頁暫時無法讀取"), Note(ex.Message)); }
    }

    private FrameworkElement Overview(Editor e)
    {
        var list = new ListBox { Height = 128 };
        foreach (var item in e.Store.History()) list.Items.Add(item);
        var restore = Button("還原選取的世界備份", () =>
        {
            if (list.SelectedItem is not BackupInfo backup) throw new InvalidOperationException("請先選擇還原點。");
            if (e.Dirty) throw new InvalidOperationException("請先處理目前的草稿，再還原世界。");
            if (Confirm($"將以 {backup.Time:yyyy/MM/dd HH:mm:ss} 的備份取代目前第 {e.World.Int(9)} 天的世界 #{e.Store.Uid}。\n還原前會備份現況。帳戶與其他世界維持原樣。"))
                SaveAndRefresh(() => e.Store.Restore(backup));
        });
        restore.IsEnabled = list.Items.Count > 0;
        var team = e.Team;
        return Scroll(Stack(
            Card(Label($"第 {e.World.Int(9)} 天    ·    {team.All(7).Count} 名成員    ·    {e.Bag.Int(2):N0} 金 {e.Bag.Int(3)} 銀 {e.Bag.Int(4)} 銅", 19, bold:true),
                Note($"原版 Build {SaveCodec.Build}    /    帳戶版本 {e.Store.Edition}    /    世界格式 {e.World.Int(27)}"),
                Note(e.Store.FilePath), Note("另存會建立獨立世界副本。寫回後先在遊戲內重新讀取，避免舊進度覆蓋。"),
                Row(Button("編輯資源", () => Navigate(1), true), Button("查看隊員", () => Navigate(2)), Button("整理背包", () => Navigate(3)))),
            Card(Label("變更預覽", 17, bold:true), Note(e.Dirty ? e.Summary : "尚未加入任何修改。"),
                Button("放棄全部草稿", () => { if (e.Dirty) Reload(folder); })),
            Card(Label("世界還原點", 17, bold:true), Note(list.Items.Count == 0 ? "首次寫回時會建立備份。" :
                "僅列出相同路徑與世界 UID 的備份。還原不覆蓋帳戶設定和成就。"), list, restore, Note(SaveCodec.BackupRoot))));
    }
    private void Export()
    {
        if (editor == null) return;
        var pick = new OpenFolderDialog { Title = "選擇副本的放置位置，會另建獨立資料夾" };
        if (pick.ShowDialog(this) == true)
            status.Text = "已另存獨立世界，未寫回遊戲。 " + editor.Store.Export(editor.World, pick.FolderName);
    }
    private void Commit()
    {
        if (editor is not { Dirty:true } e) return;
        string summary = e.Summary;
        if (summary.Length > 560) summary = summary[..560] + "\n完整清單可在存檔管理查看。";
        if (Confirm($"確定要寫回世界 #{e.Store.Uid} 嗎？\n{e.Store.FilePath}\n\n{summary}\n\n請先確認遊戲未在儲存或同步。寫回後必須重新讀取世界。"))
            SaveAndRefresh(() => e.Store.Commit(e.World));
    }
    private async void SaveAndRefresh(Func<string?> save)
    {
        try
        {
            string? dir = save();
            await Scan(folder, dir == null ? "內容相同，沒有寫入。" : "已寫入並重讀核對。請在遊戲重新讀取。備份位於 " + dir);
        }
        catch (Exception ex)
        {
            status.Text = ex.Message;
            if (editor?.Store.Settled == true) { commit.IsEnabled = false; undo.IsEnabled = false; }
            MessageBox.Show(this, ex.Message, "請核對進度", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
