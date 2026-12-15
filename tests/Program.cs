using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StickmanStrikes;

internal static class Program
{
    private static int passed;
    private static int failed;
    private static void Require(bool value,string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static void Run(string title,Action run)
    {
        var clock = Stopwatch.StartNew();
        try { run(); passed++; Console.WriteLine($"PASS {title} ({clock.ElapsedMilliseconds} ms)"); }
        catch (Exception e) { failed++; Console.Error.WriteLine($"FAIL {title}: {e}"); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--refresh-isolated", var replica] && Guid.TryParseExact(replica, "N", out _))
        {
            if (Process.GetProcessesByName("speak").Length != 0) throw new IOException("請先結束已開啟的遊戲。");
            var box = LiveSandbox.Open(Path.Combine(LiveSandbox.Workspace,replica),LiveSandbox.Workspace);
            string managed = Path.Combine(box.Root,"speak_Data","Managed");
            string marker = Path.Combine(box.Root,LiveWire.Marker);
            var manifest = LiveWire.Read(marker);
            string current = Path.Combine(managed,"Assembly-CSharp.dll");
            string bridge = Path.Combine(managed,LiveSandbox.LiveAssembly);
            string suffix = "." + Guid.NewGuid().ToString("N");
            File.Copy(Path.Combine(SaveCodec.DefaultGame,"speak_Data","Managed","Assembly-CSharp.dll"),current+suffix);
            File.Copy(Path.Combine(AppContext.BaseDirectory,LiveSandbox.LiveAssembly),bridge+suffix);
            LiveSandbox.PatchAssembly(current+suffix,bridge+suffix);
            manifest["game"] = SaveStore.Hash(File.ReadAllBytes(current+suffix));
            manifest["bridge"] = SaveStore.Hash(File.ReadAllBytes(bridge+suffix));
            File.Replace(current+suffix,current,current+suffix+".previous");
            File.Replace(bridge+suffix,bridge,bridge+suffix+".previous");
            LiveWire.Write(marker,manifest);
            Console.WriteLine(LiveSandbox.Open(box.Root,LiveSandbox.Workspace).SaveFolder);
            return 0;
        }
        if (args is ["--play-isolated", var id] && Guid.TryParseExact(id, "N", out _))
        {
            if (Process.GetProcessesByName("speak").Length != 0) throw new IOException("請先結束已開啟的遊戲。");
            var sandbox = LiveSandbox.Open(Path.Combine(LiveSandbox.Workspace,id),LiveSandbox.Workspace);
            var start = sandbox.BuildLaunchInfo();
            foreach (string option in new[] {"-screen-fullscreen","0","-screen-width","1100","-screen-height","700"})
                start.ArgumentList.Add(option);
            using var gameProcess = Process.Start(start) ?? throw new IOException("未能啟動測試副本");
            Console.WriteLine($"PID {gameProcess.Id} {start.FileName}");
            return 0;
        }
        if (args is ["--prepare-isolated"])
        {
            var sourceCodec = new SaveCodec(SaveCodec.DefaultGame);
            var isolated = LiveSandbox.Create(sourceCodec.Root, LiveSandbox.Workspace);
            foreach (var fileName in new[] {"save.dat", "world_-1776069285.dat"})
                File.Copy(Path.Combine(SaveCodec.DefaultFolder,fileName),Path.Combine(isolated.SaveFolder,fileName));
            var store = new SaveStore(sourceCodec,Path.Combine(isolated.SaveFolder,"world_-1776069285.dat"));
            var draft = Pb.Parse(store.Original);
            PlayerRules.Money(draft,20000,80,40,draft.Need(17).Int(8));
            Console.WriteLine("Backup " + store.Commit(draft));
            Console.WriteLine("Sandbox " + isolated.Root);
            Console.WriteLine("Launch " + isolated.BuildLaunchInfo().FileName);
            return 0;
        }
        var game = args.ElementAtOrDefault(0) ?? SaveCodec.DefaultGame;
        var folder = args.ElementAtOrDefault(1) ?? SaveCodec.DefaultFolder;
        var codec = new SaveCodec(game);
        var input = Path.Combine(folder,"world_-1776069285.dat");
        var shared = Path.Combine(folder,"save.dat");
        var file = File.ReadAllBytes(input);
        var account = File.ReadAllBytes(shared);
        var payload = codec.Open(file);
        var temp = Directory.CreateTempSubdirectory("StickmanTests-").FullName;
        int uid = -1776069285;
        Pb World() => SaveStore.CheckWorld(payload,uid);
        Pb Team(Pb world) => world.Need(17).Need(4);
        Pb Bag(Pb world) => Team(world).Need(8);
        string Setup()
        {
            string path = Directory.CreateDirectory(Path.Combine(temp,Guid.NewGuid().ToString("N"))).FullName;
            File.WriteAllBytes(Path.Combine(path,"save.dat"),account);
            var target = Path.Combine(path,Path.GetFileName(input));
            File.WriteAllBytes(target,file);
            return target;
        }
        SaveStore Store(string path) => new(codec,path,Path.Combine(temp,"Backups"));
        void Check(string name,Action action) => Run(name,action);
        try
        {
            Check("wire unknown fields and lengths", () =>
            {
                byte[] raw = [8,0x81,0, 0x15,0,0,0,0, 0x19,0,0,0,0,0,0,0,0, 0x22,3,1,2,3];
                var parsed = Pb.Parse(raw);
                Require(parsed.Int(1)==1 && parsed.Ints(4).SequenceEqual([1,2,3]) && parsed.Bytes().SequenceEqual(raw),"raw preservation");
                parsed.Set(2,3.25f);
                parsed.Set(5,new string('a',128));
                parsed.Set(6,-73);
                parsed.Set(7,0L);
                var check = parsed.Clone();
                Require(check.Int(6)==-73 && check.Has(7) && check.Float(2)==3.25f && check.Text(5).Length==128,"wire edit");
                Require(check.Bytes().Take(3).SequenceEqual(raw.Take(3)),"unknown varint");
                Reject<InvalidDataException>(() => Pb.Parse([0x12,2,1]));
                Reject<InvalidDataException>(() => Pb.Parse([0x08,0x80]));
                Reject<InvalidDataException>(() => Pb.Parse([0]));
                Reject<InvalidDataException>(() => Pb.Parse([8,1,8,2]).Int(1));
                Reject<InvalidDataException>(() => codec.Open([1,2,3]));
            });
            Check("original 0.1.59 sample and no-op", () =>
            {
                var path = Setup(); var s = Store(path); var w = World();
                Require(s.Edition=="0.1.59" && Team(w).All(7).Count==11 && Team(w).All(16).Count==1,"sample identity");
                Require(Bag(w).All(1).Count==64 && Bag(w).Int(2)==16475 && Bag(w).Int(3)==80 && Bag(w).Int(4)==40,"wallet");
                Require(w.Bytes().SequenceEqual(payload) && codec.Pack(payload).SequenceEqual(file),"roundtrip");
                Require(s.Commit(w)==null && !s.History().Any(),"no-op created backup");
                Reject<InvalidDataException>(() => SaveStore.CheckWorld(payload,123));
            });
            Check("gold 16475 -> 20000, separate copy, commit, restore", () =>
            {
                var path = Setup(); var s = Store(path); var w = World();
                string dir = Path.GetDirectoryName(path)!;
                var neighbor = World(); neighbor.Set(1,42);
                var sibling = Path.Combine(dir,"world_42.dat");
                var control = codec.Pack(neighbor.Bytes());
                File.WriteAllBytes(sibling,control);
                Require(SaveStore.Find(codec,dir).Select(x=>x.Id).ToHashSet().SetEquals([42,uid]),"world selector");
                PlayerRules.Money(w,20000,80,40,w.Need(17).Int(8));
                var candidate = w.Clone();
                Bag(candidate).Set(2,16475);
                Require(candidate.Bytes().SequenceEqual(payload),"unrelated bytes changed");
                var export = s.Export(w,temp);
                Require(File.ReadAllBytes(path).SequenceEqual(file) && Bag(Pb.Parse(codec.Open(File.ReadAllBytes(export)))).Int(2)==20000,"export");
                var backup = s.Commit(w);
                Require(backup!=null && File.ReadAllBytes(Path.Combine(backup,"save.dat")).SequenceEqual(account),"account backup");
                var saved = Store(path);
                Require(saved.Original.SequenceEqual(w.Bytes()),"commit");
                Reject<InvalidOperationException>(() => s.Commit(w));
                saved.Restore(saved.History().Single());
                Require(File.ReadAllBytes(path).SequenceEqual(file) && File.ReadAllBytes(sibling).SequenceEqual(control),"restore");
                Require(File.ReadAllBytes(Path.Combine(dir,"save.dat")).SequenceEqual(account),"account changed");
            });
            Check("gold and fame thresholds, draft undo, error rollback", () =>
            {
                var editor = new Editor(Store(Setup()),game,_=>{});
                var w = editor.World;
                Reject<ArgumentException>(() => PlayerRules.Money(w,150000,80,40,0));
                Reject<ArgumentException>(() => PlayerRules.Money(w,180000,80,40,0));
                Reject<ArgumentException>(() => PlayerRules.Money(w,-1,0,0,0));
                Reject<ArgumentException>(() => PlayerRules.Money(w,1,100,0,0));
                Reject<InvalidOperationException>(() => editor.Apply("invalid",() => PlayerRules.Money(editor.World,5,0,0,1001)));
                Require(!editor.Dirty && editor.World.Bytes().SequenceEqual(payload),"rollback");
                editor.Apply("max", () => PlayerRules.Money(editor.World,149999,99,99,1000));
                editor.Apply("zero", () => PlayerRules.Money(editor.World,0,0,0,0));
                Require(editor.Bag.Int(2)==0 && editor.World.Need(17).Int(8)==0,"zero");
                editor.Undo();
                Require(editor.Bag.Int(2)==149999 && editor.World.Need(17).Int(8)==1000,"undo");
                editor.Undo();
                Require(!editor.Dirty && editor.World.Bytes().SequenceEqual(payload),"undo everything");
            });
            Check("same size + time external changes and locks", () =>
            {
                foreach (bool companion in new[]{true,false})
                {
                    string path = Setup(); var s = Store(path); var w = World();
                    string other = companion ? Path.Combine(Path.GetDirectoryName(path)!,"save.dat") : path;
                    Bag(w).Set(2,1);
                    using (File.Open(other,FileMode.Open,FileAccess.Read,FileShare.None)) Reject<IOException>(() => s.Commit(w));
                    var bytes = File.ReadAllBytes(other);
                    var time = File.GetLastWriteTimeUtc(other);
                    bytes[0] ^= 1;
                    File.WriteAllBytes(other,bytes);
                    File.SetLastWriteTimeUtc(other,time);
                    Reject<IOException>(() => s.Commit(w));
                    Require(!s.History().Any() && File.ReadAllBytes(other).SequenceEqual(bytes),"conflict");
                }
            });
            Check("backup failure and corrupt restore", () =>
            {
                var path=Setup(); var w=World(); Bag(w).Set(2,3);
                var s=new SaveStore(codec,path,path);
                Reject<IOException>(() => s.Commit(w));
                Require(File.ReadAllBytes(path).SequenceEqual(file),"backup failure lost original");
                Store(path).Commit(w);
                var current=Store(path); var point=current.History().Single();
                File.WriteAllText(Path.Combine(point.Folder,Path.GetFileName(path)),"broken");
                Reject<IOException>(()=>current.Restore(point));
                Require(Store(path).Original.SequenceEqual(w.Bytes()),"corrupt restore");
            });
            Check("same role template and reordered UID, skill and trait rules", () =>
            {
                Require(Ui.T("提拉赫爾") == "提拉赫爾" && Ui.Matches("金砖", "金磚"), "Chinese name conversion");
                var w=World(); var t=Team(w); var group=t.All(7).GroupBy(x=>x.Text(2)).First(x=>x.Count()>1).ToList();
                var role=group[1]; int id=role.Int(1);
                byte[] control=group[0].Bytes();
                t.Remove(7,group[0]); t.Add(7,group[0]);
                foreach(int k in new[]{1,2,20,21,22,23,24,25,142}) PlayerRules.Attribute(t,id,k,k==1 ? 127.375f : 33);
                Require(WorldRules.Property(PlayerRules.Role(t.Clone(),id),1)==127.375f && group[0].Bytes().SequenceEqual(control),"wrong role");
                Reject<ArgumentException>(()=>PlayerRules.Attribute(t,id,2,61));
                Reject<ArgumentException>(()=>PlayerRules.Attribute(t,id,21,float.NaN));
                var magic = InventoryCatalog.GameTextTable(game,"MagicCfg");
                Require(magic.Length==84,"magic catalog");
                var row=magic.First(x=>x[17]!="1");
                PlayerRules.Magic(role,row,"學習"); PlayerRules.Magic(role,row,"裝備");
                Reject<InvalidOperationException>(()=>PlayerRules.Magic(role,row,"遺忘"));
                Require(role.Clone().Texts(12).Contains(row[0]),"magic equip");
                PlayerRules.Magic(role,row,"卸下"); PlayerRules.Magic(role,row,"遺忘");
                var traits=InventoryCatalog.GameTextTable(game,"TraitCfg").ToDictionary(x=>x[0]);
                var add=traits.Keys.First(id=>PlayerRules.TraitIssue(t,role,id,traits,false)=="");
                PlayerRules.Trait(t,role,add,traits,false);
                Reject<InvalidOperationException>(()=>PlayerRules.Trait(t,role,add,traits,false));
                PlayerRules.Trait(t,role,add,traits,true);
                var buff=InventoryCatalog.GameTextTable(game,"BuffWorldCfg").First(x=>InventoryCatalog.Value(x[5])>0);
                PlayerRules.Buff(role,buff,false); PlayerRules.Buff(role,buff,true);
                Require(role.All(9).Count==0 && group[0].Bytes().SequenceEqual(control),"buff");
            });
            Check("all trait IDs, independent edits, capacity and mounts", () => TraitChecks.Run(Team(World()),game));
            Check("training base values, UID isolation, commit and restore", () =>
            {
                var path = Setup();
                var store = Store(path);
                var world = World();
                var team = Team(world);
                var hero = team.All(7).Single(r => r.Ints(33).Contains(4));
                var pair = team.All(7).GroupBy(r => r.Text(2)).First(g => g.Count() > 1).ToArray();
                var target = pair[1];
                var original = target.Bytes();
                int[] keys = [50,51,60,49,52,62,46,12,61,5,44,53,19,45,54];
                foreach (int key in keys) PlayerRules.Attribute(team,target.Int(1),key,key == 5 ? 4.5f : key + 7);
                Reject<ArgumentException>(() => PlayerRules.Attribute(team,hero.Int(1),50,float.PositiveInfinity));
                Reject<ArgumentException>(() => PlayerRules.Attribute(team,hero.Int(1),19,-1));
                Reject<ArgumentException>(() => PlayerRules.Attribute(team,hero.Int(1),7,1));
                store.Commit(world);
                var reopened = Store(path);
                var saved = Team(Pb.Parse(reopened.Original));
                var updated = PlayerRules.Role(saved,target.Int(1));
                foreach (int key in keys)
                    Require(WorldRules.Property(updated,key) == (key == 5 ? 4.5f : key + 7), $"base property {key}");
                var before = Pb.Parse(original);
                before.Remove(4);
                updated.Remove(4);
                Require(before.Bytes().SequenceEqual(updated.Bytes()) &&
                    PlayerRules.Role(saved,hero.Int(1)).Bytes().SequenceEqual(hero.Bytes()) &&
                    PlayerRules.Role(saved,pair[0].Int(1)).Bytes().SequenceEqual(pair[0].Bytes()),"training isolation");
                reopened.Restore(reopened.History().Single());
                Require(File.ReadAllBytes(path).SequenceEqual(file),"training restore");
            });
            Check("inventory and equipment",()=>InventoryChecks.Run(World(),game));
            Check("world and team",()=>WorldChecks.Run(World(),game));
            Check("live bridge",()=>LiveChecks.Run(game,temp));
            Check("battle controls and resource spending",BattleChecks.Run);
            Check("WPF nine pages",()=>WindowCheck(codec,Path.GetDirectoryName(Setup())!,args.ElementAtOrDefault(2)));
            Check("WPF hero and partner training",()=>CheckTraining(new Editor(Store(Setup()),game,_=>{})));
            Check("WPF add item categories",()=>CheckItemPicker(new Editor(Store(Setup()),game,_=>{})));
            Check("WPF live item selection and bridge requests",()=>CheckLiveItems(game,temp));
            Check("original inputs unchanged",()=>Require(File.ReadAllBytes(input).SequenceEqual(file) &&
                File.ReadAllBytes(shared).SequenceEqual(account),"input changed"));
        }
        finally
        {
            if (Path.GetDirectoryName(Path.GetFullPath(temp)) == Path.TrimEndingDirectorySeparator(Path.GetTempPath())
                && Path.GetFileName(temp).StartsWith("StickmanTests-",StringComparison.Ordinal)) Directory.Delete(temp,true);
        }
        Console.WriteLine($"{passed} groups passed / {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static void WindowCheck(SaveCodec codec,string folder,string? screenshots)
    {
        var app=new App { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window=new MainWindow(codec,folder,false);
        var frame=new DispatcherFrame();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        Task scan=window.Scan(folder);
        scan.GetAwaiter().OnCompleted(() => frame.Continue=false);
        Dispatcher.PushFrame(frame);
        scan.GetAwaiter().GetResult();
        try
        {
            for(int i=0;i<MainWindow.Pages.Length;i++)
            {
                window.Navigate(i);
                var body=(FrameworkElement)window.Content;
                body.Measure(new Size(1280,820)); body.Arrange(new Rect(0,0,1280,820)); body.UpdateLayout();
                var text=string.Join(" ",Descendants(body).OfType<TextBlock>().Select(t=>t.Text));
                Require(!text.Contains("這一頁暫時無法讀取") && !text.Contains("請先選取可讀") &&
                    window.CurrentPage!=null && text.Contains(MainWindow.Pages[i]), $"page {i}: {text[..Math.Min(450,text.Length)]}");
                if (screenshots==null) continue;
                Directory.CreateDirectory(screenshots);
                var image=new RenderTargetBitmap(1280,820,96,96,PixelFormats.Pbgra32);
                image.Render(body);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var file=File.Create(Path.Combine(screenshots,$"Page{i}.png"));
                encoder.Save(file);
            }
        }
        finally { window.Close(); }
    }
    private static T Find<T>(FrameworkElement page, string name) where T : FrameworkElement =>
        Descendants(page).OfType<T>().SingleOrDefault(c => AutomationProperties.GetName(c) == name)
        ?? throw new InvalidOperationException($"缺少控制項「{name}」。");

    private static void CheckLiveItems(string game, string temp)
    {
        using var page = new LivePage(game);
        page.Measure(new Size(760,550));
        page.Arrange(new Rect(0,0,760,550));
        page.UpdateLayout();
        var category = Find<ComboBox>(page,"物品分類");
        var detail = Find<ComboBox>(page,"物品細分類");
        var items = Find<ComboBox>(page,"加入的物品");
        var search = Find<TextBox>(page,"搜尋圖鑑名稱、英文或原始 ID");
        var quantity = Find<TextBox>(page,"加入數量");
        var add = Descendants(page).OfType<Button>().Single(b => Equals(b.Content,"立即加入隊伍背包"));
        var switches = Descendants(page).OfType<CheckBox>().ToArray();
        var apply = switches.Single(b => Equals(b.Content,"啟用即時控制"));
        var hold = switches.Single(b => Equals(b.Content,"保持下方指定堆疊物品"));
        Require(!Descendants(page).OfType<TextBox>().Any(b => AutomationProperties.GetName(b) == "物品代碼") &&
            items.Items.Count == 675 && category.Items.Count == 9, "即時修改應直接提供完整圖鑑和八大分類。");
        category.SelectedItem = "材料／雜物";
        detail.SelectedItem = "建材";
        search.Text = "Wood";
        Require(items.Items.Count > 0, "應能用英文搜尋。");
        search.Text = "木頭";
        Require(items.Items.Count == 1, "建材應能找到木頭。");
        items.SelectedIndex = 0;
        Require(!add.IsEnabled, "斷線時可選物但不可送出。");

        var box = new LiveSandbox(Path.Combine(temp,"simulated"),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(box.StateFolder);
        page.SelectSandbox(box);
        var status = new Dictionary<string,string> { ["version"] = LiveWire.Version, ["session"] = "sample",
            ["generation"] = "map1", ["stage"] = "map" };
        string request = Path.Combine(box.StateFolder, LiveWire.Request);
        Dictionary<string,string> Poll()
        {
            status["time"] = LiveWire.Timestamp();
            LiveWire.Write(Path.Combine(box.StateFolder, LiveWire.Response),status);
            page.Poll();
            return LiveWire.Read(request);
        }
        Require(Poll().Value("operation") == "" && add.IsEnabled, "選取時不可自動加入。");
        quantity.Text = "1001";
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Poll().Value("operation") == "", "超出上限不可送出。");
        quantity.Text = "17";
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var sent = LiveWire.Read(request);
        Require(sent.Value("operation") == "item" && sent.Value("item") == "木头" && sent.Value("amount") == "17" &&
            !add.IsEnabled, "即時加入應傳送選定的原始 ID 和數量，等待回覆時不可重送。");
        apply.IsChecked = hold.IsChecked = true;
        Require(Poll().Value("itemHold") == "木头", "保持物品應使用同一選取。");
        category.SelectedItem = "武器";
        var pending = Poll();
        Require(items.Items.Count == 0 && !add.IsEnabled && pending.Value("itemHold") == "" &&
            pending.Value("command") == sent.Value("command") && pending.Value("item") == "木头",
            "空結果應停止保持，不能改寫已送出的命令。");
        status["owner"] = sent.Value("owner");
        status["command"] = sent.Value("command");
        Require(Poll().Value("operation") == "" && !add.IsEnabled, "收到回報後沒有選取仍不可加入。");
        detail.SelectedItem = "拳套";
        search.Text = "亚麻拳套";
        items.SelectedIndex = 0;
        Require(Poll().Value("itemHold") == "" && add.IsEnabled, "單件裝備可以加入但不能保持堆疊。");
        status["stage"] = "battle";
        string[] combatOptions = ["魔力不減並補滿","體力不減並補滿","怒氣不減並補滿","取消受擊硬直"];
        foreach (string title in combatOptions)
            switches.Single(b => Equals(b.Content,title)).IsChecked = true;
        var battle = Poll();
        Require(battle.Value("mana") == "1" && battle.Value("stamina") == "1" && battle.Value("anger") == "1"
            && battle.Value("noStagger") == "1" && battle.Value("hp") == "" && battle.Value("target") == "hero",
            "戰鬥資源和取消硬直應獨立於生命及傷害選項。");
        apply.IsChecked = false;
        var disabled = Poll();
        Require(!disabled.ContainsKey("mana") && !disabled.ContainsKey("stamina") && !disabled.ContainsKey("anger"),
            "關閉總開關後停止資源控制。");
        Require(!disabled.ContainsKey("noStagger"), "關閉總開關後停止取消硬直。");
        Require(!add.IsEnabled, "戰鬥不可加入物品。");
        status["stage"] = "world";
        Poll();
        Require(add.IsEnabled, "回到世界場景應能加入目前選取的物品。");
        status["time"] = "0";
        LiveWire.Write(Path.Combine(box.StateFolder, LiveWire.Response),status);
        page.Poll();
        Require(!add.IsEnabled && items.SelectedIndex == 0, "連線逾時應保留選取並停用加入。");
    }

    private static void CheckTraining(Editor editor)
    {
        var page = PlayerPages.Characters(editor);
        void Layout()
        {
            page.Measure(new Size(840,570));
            page.Arrange(new Rect(0,0,840,570));
            page.UpdateLayout();
        }
        void Tab(string title)
        {
            Descendants(page).OfType<TabItem>().Single(x => Equals(x.Header,title)).IsSelected = true;
            Layout();
        }
        void Click(string title) => Descendants(page).OfType<Button>().Single(x => Equals(x.Content,title))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var hero = editor.Team.All(7).Single(r => r.Ints(33).Contains(4));
        var partner = editor.Team.All(7).Single(r => r.Text(2) == "希丽雅");
        Layout();
        Require(Descendants(page).OfType<RadioButton>().Single(b => Equals(b.Content,"主角養成")).IsChecked == true,"hero default");
        Tab("基本信息");
        Find<TextBox>(page,"移動速度").Text = "4.5";
        Find<TextBox>(page,"暴擊").Text = "25";
        Click("套用至草稿");
        var changed = PlayerRules.Role(editor.Team,hero.Int(1));
        Require(WorldRules.Property(changed,5)==4.5f && WorldRules.Property(changed,60)==25 &&
            WorldRules.IntEntry(changed,4,50) == null &&
            PlayerRules.Role(editor.Team,partner.Int(1)).Bytes().SequenceEqual(partner.Bytes()),"hero base values");
        page = PlayerPages.Characters(editor);
        Layout();
        Tab("特性");
        Find<TextBox>(page,"搜尋特性").Text = "醫生";
        Layout();
        Descendants(page).OfType<RadioButton>().Single(b => Equals(b.Content,"伙伴養成")).IsChecked = true;
        Layout();
        var people = Find<ComboBox>(page,"隊伍成員");
        Require(people.Items.Count == editor.Team.All(7).Count-1 && !people.Items.Cast<object>().Any(x =>
            x.ToString()!.Contains($"#{hero.Int(1)}")), "hero in partner list");
        people.SelectedItem = people.Items.Cast<object>().Single(x => x.ToString()!.Contains($"#{partner.Int(1)}"));
        Layout();
        Tab("特性");
        Require(Find<TextBox>(page,"搜尋特性").Text == "" &&
            Descendants(page).OfType<ListBox>().Single().SelectedItem?.ToString()?.Contains("已持有") == true,
            "partner should show own traits, not the hero filter");
        Find<TextBox>(page,"搜尋特性").Text = "臂力超群";
        Layout();
        Click("移除特性");
        Require(!PlayerRules.Role(editor.Team,partner.Int(1)).All(6).Any(t=>t.Text(1)=="臂力超群") &&
            PlayerRules.Role(editor.Team,hero.Int(1)).Bytes().SequenceEqual(changed.Bytes()), "partner trait removal");
        page = PlayerPages.Characters(editor);
        Layout();
        Click("加入特性");
        Require(PlayerRules.Role(editor.Team,partner.Int(1)).All(6).Count(t=>t.Text(1)=="臂力超群")==1,"partner trait add");
        page = PlayerPages.Characters(editor);
        Layout();
        Descendants(page).OfType<RadioButton>().Single(b => Equals(b.Content,"主角養成")).IsChecked = true;
        Layout();
        Require(Find<TextBox>(page,"搜尋特性").Text == "醫生","hero trait filter lost");
        while (editor.Dirty) editor.Undo();
        Require(editor.World.Bytes().SequenceEqual(editor.Store.Original), "training undo");

        var traits = InventoryCatalog.GameTextTable(editor.GameRoot,"TraitCfg");
        var trait = traits.Single(row => row[0] == "屹立不倒");
        Require(trait[14] == "10", "測試需要等級門檻為 10 的特性。");
        foreach (var member in new[] { hero, partner })
        {
            int uid = member.Int(1);
            editor.Apply("測試等級", () => PlayerRules.Attribute(editor.Team,uid,2,1));
            editor.State["person"] = uid.ToString();
            foreach (var build in new Func<Editor,FrameworkElement>[] { PlayerPages.Characters, PlayerPages.Skills })
            {
                page = build(editor);
                Layout();
                Tab("特性");
                var list = Descendants(page).OfType<ListBox>().Single();
                var search = Find<TextBox>(page,"搜尋特性");
                search.Clear();
                var mode = Descendants(page).OfType<ComboBox>().Single(c => c.Items.Contains("可新增"));
                mode.SelectedIndex = 2;
                int held = PlayerRules.Role(editor.Team,uid).All(6).Count;
                Require(list.Items.Count == traits.Length-held, $"1 級角色應能選取所有未持有特性，實際可新增 {list.Items.Count} 項。");
                search.Text = "重型武器精通-高级";
                Layout();
                Require(list.Items.Count == 1 && list.SelectedItem!.ToString()!.Contains("高級"),"必須辨識高級重型武器精通。");
                Click("加入特性");
                Require(PlayerRules.Role(editor.Team.Clone(),uid).All(6).Any(t=>t.Text(1)=="重型武器精通-高级"),
                    "1 級角色可直接加入高級重型武器精通。");
                editor.Undo();
                mode.SelectedIndex = 0;
                Find<TextBox>(page,"搜尋特性").Text = "屹立不倒";
                Layout();
                Require(Descendants(page).OfType<Button>().Any(b => Equals(b.Content,"加入特性") && b.IsEnabled),
                    "1 級角色應能加入屹立不倒。");
                Click("加入特性");
                var saved = PlayerRules.Role(editor.Team.Clone(),uid);
                Require(WorldRules.Property(saved,2) == 1 && saved.All(6).Count(t => t.Text(1) == trait[0]) == 1,
                    "加入特性後只應增加一筆，角色維持 1 級。");
                editor.Undo();
            }
            if (editor.Dirty) editor.Undo();
            Require(editor.World.Bytes().SequenceEqual(editor.Store.Original),"撤銷特性與等級應還原原始世界。");
        }
    }

    private static void CheckItemPicker(Editor editor)
    {
        FrameworkElement Page()
        {
            var page = InventoryPages.Bag(editor);
            page.Measure(new Size(760,550));
            page.Arrange(new Rect(0,0,760,550));
            page.UpdateLayout();
            return page;
        }

        var page = Page();
        var category = Find<ComboBox>(page,"物品分類");
        var detail = Find<ComboBox>(page,"物品細分類");
        var items = Find<ComboBox>(page,"加入的物品");
        var search = Find<TextBox>(page,"搜尋圖鑑名稱、英文或原始 ID");
        var add = Descendants(page).OfType<Button>().Single(b => Equals(b.Content,"加入背包草稿"));
        var all = items.Items.Cast<object>().ToHashSet();
        Require(all.Count == 675 && category.SelectedIndex == 0, "全部分類應列出完整可加入圖鑑。");
        var union = new HashSet<object>();
        for (int i = 1; i < category.Items.Count; i++)
        {
            category.SelectedIndex = i;
            var group = items.Items.Cast<object>().ToHashSet();
            Require(group.Count > 0 && !union.Overlaps(group), "分類不可重複或為空。");
            union.UnionWith(group);
            if (!detail.IsEnabled) continue;
            var subset = new HashSet<object>();
            for (int j = 1; j < detail.Items.Count; j++)
            {
                detail.SelectedIndex = j;
                Require(items.Items.Count > 0 && !subset.Overlaps(items.Items.Cast<object>()), "細分類應有不重複的候選。");
                subset.UnionWith(items.Items.Cast<object>());
            }
            Require(subset.SetEquals(group), "細分類不可漏掉物品。");
        }
        Require(union.SetEquals(all), "分類不可漏掉圖鑑項目。");
        category.SelectedItem = "武器";
        detail.SelectedItem = "拳套";
        search.Text = "亚麻拳套";
        Require(items.Items.Count == 1 && Equals(detail.SelectedItem,"拳套"), "應能用原始 ID 搜尋拳套。");
        items.SelectedIndex = 0;
        Require(add.IsEnabled, "選取有效項目應能加入。");
        category.SelectedItem = "材料／雜物";
        Require(items.Items.Count == 0 && !add.IsEnabled && items.SelectedIndex == -1 && detail.SelectedIndex == 0 &&
            !editor.Dirty, "換類應清除無效選取並保留搜尋，不得修改草稿。");
        detail.SelectedItem = "建材";
        search.Text = "Wood";
        Require(items.Items.Count > 0, "應能在建材中搜尋英文。");
        search.Text = "木頭";
        Require(items.Items.Count == 1 && !add.IsEnabled, "應能在建材中搜尋繁中名稱。");
        items.SelectedIndex = 0;
        int Count(string id) => InventoryRules.Rows(editor.Bag).Where(r => r.Id == id).Sum(r => r.Count);
        int wood = Count("木头"), gloves = Count("亚麻拳套");
        add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Require(Count("木头") == wood + 1 && Count("亚麻拳套") == gloves && editor.Count == 1, "只應加入選中的木頭。");
        var refreshed = Page();
        Require(Equals(Find<ComboBox>(refreshed,"物品分類").SelectedItem,"材料／雜物") &&
            Equals(Find<ComboBox>(refreshed,"物品細分類").SelectedItem,"建材") &&
            Find<ComboBox>(refreshed,"加入的物品").SelectedIndex == 0, "重繪後應保留分類和正確物品。");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
        {
            var child=VisualTreeHelper.GetChild(node,i);
            yield return child;
            foreach(var descendant in Descendants(child)) yield return descendant;
        }
    }
}
