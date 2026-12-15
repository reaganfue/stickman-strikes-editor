using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace StickmanStrikes;

internal sealed class LivePage : UserControl, IDisposable
{
    private readonly string gameRoot;
    private readonly string owner = Guid.NewGuid().ToString("N");
    private readonly DispatcherTimer timer;
    private readonly StackPanel page = new() { Margin = new Thickness(20) };
    private readonly TextBlock location = Label("尚未選擇隔離副本。");
    private readonly TextBlock connection = Label("等待橋接。");
    private readonly TextBlock feedback = Label("");
    private readonly CheckBox apply = new() { Content = "啟用即時控制" };
    private readonly ComboBox target = new() { Width = 220, Margin = new Thickness(0, 6, 14, 6), SelectedIndex = 0 };
    private readonly Dictionary<string, CheckBox> toggles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (TextBox Box, float Min, float Max)> factors = new(StringComparer.Ordinal);
    private readonly TextBox gold = Input(95);
    private readonly TextBox silver = Input(48);
    private readonly TextBox copper = Input(48);
    private readonly InventoryPages.ItemPicker itemPicker;
    private readonly TextBox quantity = Input(65, "1");
    private readonly Button create;
    private readonly Button open;
    private readonly Button launch;
    private readonly Button saveFolder;
    private readonly Button setMoney;
    private readonly Button addItem;
    private LiveSandbox? sandbox;
    private FileStream? clientLock;
    private Pending? pending;
    private Dictionary<string, string> response = new(StringComparer.Ordinal);
    private string completedId = "";
    private bool disposed;

    public LivePage(string gameRoot)
    {
        this.gameRoot = gameRoot;
        Background = Brushes.White;
        Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var setup = Section("遊戲副本");
        setup.Children.Add(Label("即時修改支援 Steam Build 25365143。請先登入有遊戲授權的 Steam 帳號，再從此頁啟動隔離副本。Steam 帳號成就仍屬該帳號。"));
        create = Action("建立隔離副本", async (_, _) => await CreateSandbox());
        open = Action("選擇已建立的副本", (_, _) => ChooseSandbox());
        launch = Action("啟動隔離副本", (_, _) => LaunchSandbox());
        launch.IsEnabled = false;
        saveFolder = Action("開啟隔離存檔資料夾", (_, _) => RevealSaves());
        saveFolder.IsEnabled = false;
        setup.Children.Add(Row(create, open, launch, saveFolder));
        setup.Children.Add(location);
        setup.Children.Add(connection);

        var combat = Section("戰鬥與角色");
        target.Items.Add("主角");
        target.Items.Add("主角及我方隊員");
        target.SelectedIndex = 0;
        combat.Children.Add(Row(apply, Label("作用對象"), target));
        combat.Children.Add(Row(
            Toggle("hp", "生命補滿"), Toggle("mana", "魔力不減並補滿"), Toggle("stamina", "體力不減並補滿"),
            Toggle("anger", "怒氣不減並補滿"), Toggle("cooldown", "法術冷卻清零"), Toggle("noStagger", "取消受擊硬直")));
        combat.Children.Add(Row(
            Factor("outgoing", "傷害倍率", 0, 10), Factor("incoming", "承傷倍率", 0, 5),
            Factor("experience", "經驗倍率", 0, 10)));
        combat.Children.Add(Label("戰鬥中阻止所選資源扣除，並定期補到上限。怒氣包含怒氣條與招式消耗的格數。生命補滿時，承傷倍率會等停用生命補滿後生效。"));
        combat.Children.Add(Label("取消受擊硬直讓一般受擊不中斷動作。出招後搖、擊退、暈眩與擊倒仍依遊戲規則生效。"));

        var map = Section("大地圖與製作");
        map.Children.Add(Row(
            Toggle("sleep", "隊伍精力補滿"), Toggle("hunger", "隊伍飽食補滿"),
            Toggle("water", "隊伍水分補滿"), Toggle("morale", "隊伍士氣補滿"),
            Toggle("freeze", "暫停大地圖自然時間")));
        map.Children.Add(Row(
            Factor("movement", "隊伍移速倍率", 0.1f, 5), Factor("carry", "隊伍負重上限倍率", 0.1f, 10),
            Factor("speed", "正常遊戲速度倍率", 0.1f, 5), Factor("craft", "製作速度倍率", 0.1f, 10)));
        map.Children.Add(Label("時間暫停只停止大地圖自然流逝。住宿、等待等手動操作仍依遊戲規則推進時間。"));

        var resources = Section("隊伍資源");
        resources.Children.Add(Row(
            Toggle("moneyHold", "保持隊伍金錢"), Toggle("pointsHold", "保持主角可分配點數"),
            Toggle("itemHold", "保持下方指定堆疊物品")));
        resources.Children.Add(Label("金錢保留收入與兌換規則，啟用時阻止隊伍支付扣款。配點與指定堆疊物品在換場後重新取值。"));
        setMoney = Action("設定當局金錢", (_, _) => QueueMoney());
        addItem = Action("立即加入隊伍背包", (_, _) => QueueItem());
        resources.Children.Add(Row(Label("金"), gold, Label("銀"), silver, Label("銅"), copper, setMoney));
        AutomationProperties.SetName(gold, "隊伍金錢的金");
        AutomationProperties.SetName(silver, "隊伍金錢的銀");
        AutomationProperties.SetName(copper, "隊伍金錢的銅");
        var catalog = InventoryCatalog.Read(gameRoot);
        itemPicker = new InventoryPages.ItemPicker(catalog, new());
        resources.Children.Add(Label("加入物品"));
        resources.Children.Add(itemPicker);
        resources.Children.Add(Row(Label("數量（1 至 1,000）"), quantity, addItem));
        AutomationProperties.SetName(quantity, "加入數量");
        var itemHint = Label("");
        resources.Children.Add(itemHint);
        resources.Children.Add(feedback);

        void SelectionChanged()
        {
            var selected = itemPicker.Selected;
            toggles["itemHold"].IsEnabled = selected is { Stack: > 1 };
            itemHint.Text = selected switch
            {
                null when catalog.Error.Length > 0 => "",
                null when itemPicker.Empty => "沒有符合的物品，請切換分類或清除搜尋。",
                null => "請選擇物品。在大地圖或世界場景可直接加入隊伍背包。",
                { Stack: > 1 } => "保持堆疊會套用到目前選取的物品，背包已有該物品時生效。",
                _ => "此物品無法堆疊，可直接加入隊伍背包。"
            };
            UpdateCommands();
        }
        itemPicker.Changed += SelectionChanged;
        SelectionChanged();
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) => Poll();
        timer.Start();
    }

    private async Task CreateSandbox()
    {
        string source = gameRoot;
        if (!File.Exists(Path.Combine(source, "speak.exe")))
        {
            var sourceDialog = new OpenFolderDialog { Title = "選擇原版遊戲的安裝資料夾" };
            if (sourceDialog.ShowDialog(Window.GetWindow(this)) != true)
                return;
            source = sourceDialog.FolderName;
        }
        create.IsEnabled = false;
        open.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(message => location.Text = message);
            var created = await Task.Run(() => LiveSandbox.Create(source, LiveSandbox.Workspace, progress));
            if (!disposed)
                SelectSandbox(created);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            location.Text = error.Message;
        }
        finally
        {
            create.IsEnabled = !disposed;
            open.IsEnabled = !disposed;
        }
    }

    private void ChooseSandbox()
    {
        var dialog = new OpenFolderDialog { Title = "選擇已建立的隔離副本" };
        if (Directory.Exists(LiveSandbox.Workspace))
            dialog.InitialDirectory = LiveSandbox.Workspace;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
            return;
        try
        {
            SelectSandbox(LiveSandbox.Open(dialog.FolderName, LiveSandbox.Workspace));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            location.Text = error.Message;
        }
    }

    internal void SelectSandbox(LiveSandbox selected)
    {
        if (sandbox?.Root == selected.Root)
            return;
        string lockPath = Path.Combine(selected.StateFolder, "client.lock");
        LiveWire.RequireDirectPath(lockPath);
        var locked = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        ReleaseSandbox();
        clientLock = locked;
        sandbox = selected;
        location.Text = selected.Root;
        connection.Text = "隔離副本已選定。等待遊戲橋接回報。";
        launch.IsEnabled = true;
        saveFolder.IsEnabled = true;
        response.Clear();
        pending = null;
        UpdateCommands();
        completedId = "";
        feedback.Text = "";
    }

    private void LaunchSandbox()
    {
        if (sandbox == null || disposed)
            return;
        try
        {
            sandbox.Launch();
            connection.Text = "已開啟隔離副本，等待 Steam 驗證和遊戲橋接。";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            connection.Text = error.Message;
        }
    }

    private void RevealSaves()
    {
        if (sandbox == null)
            return;
        try
        {
            LiveWire.RequireDirectPath(sandbox.SaveFolder);
            Process.Start(new ProcessStartInfo(sandbox.SaveFolder) { UseShellExecute = true });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            feedback.Text = error.Message;
        }
    }

    internal void Poll()
    {
        if (sandbox == null || disposed)
            return;
        string statusPath = Path.Combine(sandbox.StateFolder, LiveWire.Response);
        string requestPath = Path.Combine(sandbox.StateFolder, LiveWire.Request);
        try
        {
            LiveWire.RequireDirectPath(statusPath);
            LiveWire.RequireDirectPath(requestPath);
            var status = LiveWire.Read(statusPath);
            bool live = status.Value("version") == LiveWire.Version && status.Fresh(1600);
            if (live && status.Value("error").Length != 0)
                connection.Text = "遊戲端停止即時控制。 " + status.Value("error");
            else if (live)
                ShowStatus(status);
            else
                connection.Text = "等待隔離副本的即時橋接。已保留畫面開關及輸入。";

            if (pending is { } wait)
            {
                if (live && status.Value("session") == wait.Session && status.Value("owner") == owner
                    && status.Value("command") == wait.Id)
                {
                    completedId = wait.Id;
                    feedback.Text = status.Value("result");
                    pending = null;
                }
                else if ((live && (status.Value("session") != wait.Session || status.Value("generation") != wait.Generation))
                    || DateTimeOffset.UtcNow > wait.Expires)
                {
                    feedback.Text = "未收到當局的確認。請先核對遊戲畫面與背包，再決定是否重送。";
                    pending = null;
                }
            }
            if (live && completedId.Length != 0 && status.Value("command") == completedId && status.Value("saved") == "1")
                feedback.Text = status.Value("result") + " 遊戲已寫入該世界存檔，重讀結果待核對。";

            if (live)
                response = status;
            else
                response.Clear();
            UpdateCommands();
            LiveWire.Write(requestPath, CreateRequest(live ? status : new Dictionary<string, string>()));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            response.Clear();
            UpdateCommands();
            connection.Text = "連線資料目前無法使用。 " + error.Message;
        }
    }

    private Dictionary<string, string> CreateRequest(Dictionary<string, string> status)
    {
        var request = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["version"] = LiveWire.Version, ["time"] = LiveWire.Timestamp(), ["owner"] = owner,
            ["session"] = pending?.Session ?? status.Value("session"),
            ["generation"] = pending?.Generation ?? status.Value("generation"),
            ["target"] = target.SelectedIndex == 1 ? "team" : "hero"
        };
        if (apply.IsChecked == true)
        {
            foreach (var toggle in toggles)
            {
                if (toggle.Value.IsChecked != true) continue;
                if (toggle.Key != "itemHold")
                    request[toggle.Key] = "1";
                else if (itemPicker.Selected is { Stack: > 1 } selected)
                    request[toggle.Key] = selected.Id;
            }
            foreach (var factor in factors)
            {
                var input = factor.Value;
                if (float.TryParse(input.Box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    && number >= input.Min && number <= input.Max)
                {
                    input.Box.ClearValue(Control.BorderBrushProperty);
                    request[factor.Key] = LiveWire.Number(number);
                }
                else
                    input.Box.BorderBrush = Brushes.IndianRed;
            }
        }
        if (pending is { } command)
        {
            request["command"] = command.Id;
            request["operation"] = command.Operation;
            request["amount"] = command.Amount.ToString(CultureInfo.InvariantCulture);
            request["item"] = command.Item;
        }
        return request;
    }

    private void ShowStatus(Dictionary<string, string> status)
    {
        string stage = status.Value("stage") switch
        {
            "map" => "大地圖",
            "battle" => "戰鬥",
            "world" => "世界場景",
            _ => "尚未載入世界"
        };
        var active = status.Value("applied").Split('、', StringSplitOptions.RemoveEmptyEntries)
            .Select(effect => toggles.TryGetValue(effect, out var toggle) ? (string)toggle.Content : effect).ToArray();
        connection.Text = status.Value("world").Length == 0 ? $"橋接已連線。{stage}。"
            : $"世界 {status.Value("world")}　{stage}　主角 {status.Value("role")}　隊伍 {status.Value("money")}。";
        if (apply.IsChecked == true)
            connection.Text += active.Length == 0 ? "\n已選的即時效果目前待命。" : "\n當局控制中。 " + string.Join("、", active);
    }

    private void QueueMoney()
    {
        if (!ReadQuantity(gold, 0, 149_999, out long g) || !ReadQuantity(silver, 0, 99, out long s)
            || !ReadQuantity(copper, 0, 99, out long c))
        {
            feedback.Text = "金可輸入 0 至 149,999，銀與銅各輸入 0 至 99。";
            return;
        }
        Queue("money", g * 10000 + s * 100 + c, "");
    }

    private void QueueItem()
    {
        if (itemPicker.Selected is not { Id.Length: > 0 and <= 120 } item)
        {
            feedback.Text = "請先從圖鑑選擇可加入的物品。";
            return;
        }
        if (!ReadQuantity(quantity, 1, 1000, out long count))
        {
            feedback.Text = "加入數量請輸入 1 至 1,000 的整數。";
            return;
        }
        Queue("item", count, item.Id);
    }

    private bool CanQueue => pending == null && response.Fresh(1600) && response.Value("error").Length == 0
        && response.Value("stage") is "map" or "world";

    private void Queue(string operation, long amount, string id)
    {
        if (!CanQueue)
        {
            feedback.Text = "等待可修改的隔離遊戲場景。";
            return;
        }
        completedId = "";
        pending = new Pending(Guid.NewGuid().ToString("N"), response.Value("session"), response.Value("generation"),
            operation, amount, id, DateTimeOffset.UtcNow.AddSeconds(3));
        UpdateCommands();
        feedback.Text = "已排入即時命令，等待遊戲回報。";
        Poll();
    }

    private void UpdateCommands()
    {
        bool enabled = CanQueue;
        setMoney.IsEnabled = enabled;
        addItem.IsEnabled = enabled && itemPicker.Selected is { Id.Length: > 0 and <= 120 };
    }

    private static bool ReadQuantity(TextBox box, long min, long max, out long amount) =>
        long.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out amount)
        && amount >= min && amount <= max;

    private CheckBox Toggle(string key, string label)
    {
        var field = new CheckBox { Content = label, VerticalAlignment = VerticalAlignment.Center };
        toggles.Add(key, field);
        return field;
    }

    private StackPanel Factor(string key, string label, float min, float max)
    {
        var input = Input(50, "1");
        factors.Add(key, (input, min, max));
        AutomationProperties.SetName(input, label);
        input.ToolTip = $"輸入 {LiveWire.Number(min)} 至 {LiveWire.Number(max)}。1 為沿用遊戲原值。";
        return new StackPanel { Children = { Label(label), input } };
    }

    private StackPanel Section(string title)
    {
        var section = new StackPanel();
        section.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black });
        page.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(247, 249, 252)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(220, 226, 235)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(16), Child = section
        });
        return section;
    }

    private static TextBlock Label(string value) => new()
    {
        Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(48, 64, 82)),
        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4)
    };

    private static TextBox Input(double width, string value = "0") => new()
    {
        Width = width, Text = value, Height = 28, VerticalContentAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Left
    };

    private static Button Action(string label, RoutedEventHandler clicked)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 6, 10, 6) };
        button.Click += clicked;
        return button;
    }

    private static WrapPanel Row(params FrameworkElement[] elements)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 5, 0, 3) };
        foreach (var element in elements)
        {
            element.Margin = new Thickness(0, 3, 12, 3);
            row.Children.Add(element);
        }
        return row;
    }

    private void ReleaseSandbox()
    {
        if (sandbox == null)
            return;
        try
        {
            string path = Path.Combine(sandbox.StateFolder, LiveWire.Request);
            LiveWire.RequireDirectPath(path);
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The game-side lease also expires if the desktop cannot remove its heartbeat.
        }
        finally
        {
            clientLock?.Dispose();
            clientLock = null;
        }
    }

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        ReleaseSandbox();
    }

    private sealed record Pending(string Id, string Session, string Generation, string Operation,
        long Amount, string Item, DateTimeOffset Expires);
}
