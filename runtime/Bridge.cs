using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace StickmanStrikes;

public static class Bridge
{
    private const long Lease = 1800;
    private static readonly string Session = Guid.NewGuid().ToString("N");
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly Dictionary<(Type Type, string Name), MemberInfo> Members = new();
    private static readonly Dictionary<(Type Type, string Name, int Count), MethodInfo> Methods = new();
    private static readonly Dictionary<string, string> Empty = new(StringComparer.Ordinal);
    private static readonly Dictionary<object, object> battleHolders = new();
    private static Dictionary<string, string> active = Empty;
    private static Assembly? game;
    private static Type? property;
    private static MethodInfo? hasItemDefinition;
    private static MethodInfo? itemDefinition;
    private static object? worldSave;
    private static object? team;
    private static object? mainRole;
    private static object? battle;
    private static object? battleData;
    private static object? gameBase;
    private static Type? unityTime;
    private static float? ownedSpeed;
    private static float baseSpeed;
    private static string hookError = "";
    private static string sceneKey = "";
    private static string stage = "menu";
    private static string generation = Guid.NewGuid().ToString("N");
    private static string owner = "";
    private static long nextPoll;
    private static long leaseUntil;
    private static string applied = "";
    private static string commandId = "";
    private static string commandResult = "";
    private static string commandSave = "";
    private static float? pointFloor;
    private static string heldItem = "";
    private static int itemFloor;
    private static string? root;

    public static string PersistentRoot()
    {
        if (root == null)
        {
            DirectoryInfo? folder = Directory.GetParent(typeof(Bridge).Assembly.Location)?.Parent?.Parent;
            if (folder == null)
                throw new InvalidOperationException("找不到即時修改副本。");
            string candidateRoot = folder.FullName;
            string marker = Path.Combine(candidateRoot, LiveWire.Marker);
            LiveWire.RequireDirectPath(marker);
            var manifest = LiveWire.Read(marker);
            if (manifest.Value("version") != LiveWire.Version
                || !string.Equals(manifest.Value("root"), candidateRoot, StringComparison.OrdinalIgnoreCase)
                || !Guid.TryParseExact(manifest.Value("id"), "N", out _))
                throw new InvalidOperationException("即時修改只能使用已驗證的隔離副本。");
            root = candidateRoot;
        }
        string path = Path.Combine(root, LiveWire.DataFolder);
        LiveWire.RequireDirectPath(Path.Combine(path, "saves", "Saves"));
        if (!Directory.Exists(path))
            throw new InvalidOperationException("找不到隔離存檔資料夾。");
        return path;
    }

    public static void Invalidate()
    {
        battleHolders.Clear();
        generation = Guid.NewGuid().ToString("N");
        active = Empty;
        leaseUntil = 0;
        applied = "";
        pointFloor = null;
        heldItem = "";
        itemFloor = 0;
        if (ownedSpeed.HasValue && gameBase != null)
        {
            try
            {
                MaintainSpeed(1);
            }
            catch (Exception error)
            {
                hookError = Unwrap(error).Message;
                ownedSpeed = null;
            }
        }
    }

    public static void Tick(object instance)
    {
        if (Clock.ElapsedMilliseconds < nextPoll)
            return;
        nextPoll = Clock.ElapsedMilliseconds + 160;
        try
        {
            game ??= instance.GetType().Assembly;
            gameBase = instance;
            property ??= game.GetType("RpcData.Property", true);
            string state = Path.Combine(Path.GetDirectoryName(PersistentRoot())!, LiveWire.StateFolder);
            LiveWire.RequireDirectPath(state);
            RefreshContext(instance);
            var request = LiveWire.Read(Path.Combine(state, LiveWire.Request));
            var response = ReadRequest(request);
            LiveWire.Write(Path.Combine(state, LiveWire.Response), response);
        }
        catch (Exception error)
        {
            Invalidate();
            if (root == null)
                return;
            try
            {
                string state = Path.Combine(root, LiveWire.StateFolder);
                LiveWire.RequireDirectPath(state);
                LiveWire.Write(Path.Combine(state, LiveWire.Response), new Dictionary<string, string>
                {
                    ["version"] = LiveWire.Version,
                    ["time"] = LiveWire.Timestamp(),
                    ["error"] = Unwrap(error).Message
                });
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public static float Damage(object victim, object action, float amount)
    {
        if (!Enabled || stage != "battle" || amount <= 0)
            return amount;
        try
        {
            bool ownVictim = OwnBattleUnit(victim);
            if (ownVictim && ChosenBattleUnit(victim) && Set("hp"))
                return 0;
            if (ownVictim && ChosenBattleUnit(victim))
                return amount * active.Factor("incoming", 0, 5);
            object? attacker = Get(action, "owner");
            if (!ownVictim && attacker != null && OwnBattleUnit(attacker) && ChosenBattleUnit(attacker)
                && (bool)Call(attacker, "IsEnemy", victim)!)
                return amount * active.Factor("outgoing", 0, 10);
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
        }
        return amount;
    }

    public static bool NoStagger(object unit)
    {
        if (!Enabled || stage != "battle" || !Set("noStagger"))
            return false;
        try
        {
            return OwnBattleUnit(unit) && ChosenBattleUnit(unit);
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
            return false;
        }
    }

    public static bool PreventSpend(object holder, object key, float value, bool absolute)
    {
        if (!Enabled || stage != "battle" || (!absolute && value >= 0) || key.GetType() != property ||
            !battleHolders.TryGetValue(holder, out var unit))
            return false;
        try
        {
            bool protect = Convert.ToInt32(key) switch
            {
                11 => Set("mana"),
                12 => Set("stamina"),
                14 or 15 => Set("anger"),
                _ => false
            };
            if (!protect || !ReferenceEquals(Get(unit, "Propertys"), holder) || !OwnBattleUnit(unit) || !ChosenBattleUnit(unit))
                return false;
            return absolute ? value < (float)Call(holder, "GetPropertyDynamic", key)! : value < 0;
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
            return false;
        }
    }

    public static float Experience(object role, float amount)
    {
        try
        {
            return Enabled && amount > 0 && OwnRole(role) && ChosenRole(role)
                ? amount * active.Factor("experience", 0, 10)
                : amount;
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
            return amount;
        }
    }

    public static float Movement(float speed, object mover)
    {
        try
        {
            if (Enabled && stage == "map" && Get(mover, "owner") is { } unit && ReferenceEquals(Get(unit, "data"), team))
                return speed * active.Factor("movement", 0.1f, 5);
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
        }
        return speed;
    }

    public static float Carry(float weight, object holder, object key)
    {
        try
        {
            if (Enabled && stage != "battle" && property == key.GetType() && Convert.ToInt32(key) == 7
                && ReferenceEquals(holder, Get(team!, "propertys")))
                return weight * active.Factor("carry", 0.1f, 10);
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
        }
        return weight;
    }

    public static float CraftSpeed(float value) =>
        Enabled && stage != "battle" ? value * active.Factor("craft", 0.1f, 10) : value;

    public static float WorldTime(float delta) =>
        Enabled && stage == "map" && Set("freeze") ? 0 : delta;

    public static bool HoldMoney(object target, object price, bool minus)
    {
        if (!Enabled || !Set("moneyHold"))
            return false;
        try
        {
            return HoldMoneyAmount(target, MoneyTotal(price), minus);
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
            return false;
        }
    }

    public static bool HoldMoneyAmount(object target, long price, bool minus)
    {
        if (!Enabled || !Set("moneyHold"))
            return false;
        try
        {
            return (minus ? price > 0 : price < 0) && ReferenceEquals(target, Money());
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
            return false;
        }
    }

    public static void WorldSaved()
    {
        try
        {
            if (worldSave != null && commandResult.StartsWith("當局已生效", StringComparison.Ordinal))
            {
                string path = SavePath();
                if (File.Exists(path) && File.GetLastWriteTimeUtc(path).Ticks > LiveWire.Integer(commandSave))
                    commandSave = "yes";
            }
        }
        catch (Exception error)
        {
            StopAfterHookError(error);
        }
    }

    private static bool Enabled => Clock.ElapsedMilliseconds < leaseUntil && team != null;
    private static bool Set(string key) => active.Value(key) == "1";

    private static void RefreshContext(object instance)
    {
        object world = Manager("WorldManager");
        battle = Manager("BattleManager");
        object? newWorldSave = Get(world, "save");
        object? newBattleData = (bool)Get(battle, "inBattle")! ? Get(battle, "data") : null;
        string scene = ActiveScene(instance);
        object? newPlayer = newWorldSave != null ? Manager("PlayerManager") : null;
        object? newTeam = newPlayer != null ? Get(newPlayer, "teamData") : null;
        object? newMain = newTeam != null ? Call(newPlayer!, "PlayerUnit") : null;
        string location = newTeam != null ? Get(newTeam, "location") as string ?? "" : "";
        string nextStage = newWorldSave == null || newTeam == null || newMain == null ? "menu"
            : newBattleData != null ? "battle"
            : ActiveObject(Get(instance, "worldMap")) && location.Length == 0 ? "map" : "world";
        string nextKey = scene + "\n" + location + "\n" + nextStage;
        if (!ReferenceEquals(worldSave, newWorldSave) || !ReferenceEquals(team, newTeam)
            || !ReferenceEquals(mainRole, newMain) || !ReferenceEquals(battleData, newBattleData) || nextKey != sceneKey)
        {
            Invalidate();
            if (!ReferenceEquals(worldSave, newWorldSave))
            {
                commandResult = "";
                commandSave = "";
            }
            worldSave = newWorldSave;
            team = newTeam;
            mainRole = newMain;
            battleData = newBattleData;
            sceneKey = nextKey;
            stage = nextStage;
        }
    }

    private static Dictionary<string, string> ReadRequest(Dictionary<string, string> request)
    {
        battleHolders.Clear();
        string requestOwner = request.Value("owner");
        bool fresh = request.Value("version") == LiveWire.Version && request.Fresh(Lease)
            && Guid.TryParseExact(requestOwner, "N", out _);
        if (!fresh || requestOwner != owner)
        {
            active = Empty;
            leaseUntil = 0;
            applied = "";
            pointFloor = null;
            heldItem = "";
            itemFloor = 0;
        }
        if (fresh && requestOwner != owner)
        {
            owner = requestOwner;
            commandId = "";
            commandResult = "";
            commandSave = "";
        }
        bool contextMatches = hookError.Length == 0 && fresh && request.Value("session") == Session
            && request.Value("generation") == generation && stage != "menu";
        if (contextMatches)
        {
            active = request;
            leaseUntil = Clock.ElapsedMilliseconds + Lease;
            applied = ApplyControls();
        }
        else
        {
            active = Empty;
            leaseUntil = 0;
            applied = "";
            MaintainSpeed(1);
        }

        string incomingId = request.Value("command");
        if (fresh && Guid.TryParseExact(incomingId, "N", out _) && incomingId != commandId)
        {
            commandId = incomingId;
            commandSave = "";
            try
            {
                commandResult = contextMatches ? Execute(request) : "未套用。場景或當局已變更。";
            }
            catch (Exception error)
            {
                commandResult = "請核對當局。操作中斷。 " + Unwrap(error).Message;
            }
        }

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["version"] = LiveWire.Version, ["time"] = LiveWire.Timestamp(),
            ["session"] = Session, ["generation"] = generation, ["owner"] = owner,
            ["stage"] = stage, ["world"] = worldSave != null ? Get(worldSave, "Uid")!.ToString()! : "",
            ["role"] = mainRole != null ? (string)Call(mainRole, "Name", 0)! : "",
            ["money"] = team != null ? FormatMoney(MoneyTotal(Money())) : "",
            ["applied"] = applied,
            ["command"] = commandId, ["result"] = commandResult, ["saved"] = commandSave == "yes" ? "1" : "",
            ["error"] = hookError
        };
    }

    private static string ApplyControls()
    {
        var effects = new List<string>();
        if (stage == "map")
        {
            object holder = Get(team!, "propertys")!;
            Fill(holder, "sleep", "Sleep", effects);
            Fill(holder, "hunger", "Hunger", effects);
            Fill(holder, "water", "Water", effects);
            Fill(holder, "morale", "Morale", effects);
            AddFactor("movement", "大地圖移速", effects);
            if (Set("freeze"))
                effects.Add("大地圖自然時間暫停");
        }
        if (stage == "battle" && Get(battle!, "units") is IDictionary units)
        {
            var abilities = new List<string>();
            foreach (object unit in units.Values)
            {
                if (!OwnBattleUnit(unit) || !ChosenBattleUnit(unit))
                    continue;
                var holder = Get(unit, "Propertys")!;
                battleHolders[holder] = unit;
                Fill(holder, "hp", "Hp", abilities);
                Fill(holder, "mana", "Mana", abilities);
                Fill(holder, "stamina", "Stm", abilities);
                // Fill spendable charges first so filling the gauge cannot trigger another conversion.
                Fill(holder, "anger", "Power", abilities);
                Fill(holder, "anger", "Anger", abilities);
                if (Set("noStagger"))
                    abilities.Add("noStagger");
                if (Set("cooldown") && Get(unit, "magics") is IEnumerable magics)
                {
                    foreach (object magic in magics)
                        Assign(magic, "coolDown", 0f);
                    abilities.Add("cooldown");
                }
            }
            effects.AddRange(abilities.Distinct(StringComparer.Ordinal));
            AddFactor("incoming", "承傷倍率", effects);
            AddFactor("outgoing", "傷害倍率", effects);
        }
        AddFactor("experience", "角色經驗倍率", effects);
        float speed = active.Factor("speed", 0.1f, 5);
        MaintainSpeed(speed);
        if (speed != 1)
            effects.Add("正常遊戲速度倍率");
        if (stage != "battle")
        {
            AddFactor("craft", "製作速度倍率", effects);
            if (active.Factor("carry", 0.1f, 10) != 1)
                effects.Add("隊伍負重上限倍率");
        }
        HoldResources(effects);
        return string.Join("、", effects);
    }

    private static void HoldResources(List<string> effects)
    {
        if (Set("moneyHold"))
            effects.Add("阻止隊伍金錢扣除");

        if (Set("pointsHold") && mainRole != null)
        {
            object key = PropertyKey("Point");
            float points = (float)Call(Get(mainRole, "baseProperty")!, "GetProperty", key)!;
            if (pointFloor is float floor && points < floor)
                Call(mainRole, "SetProperty", key, floor);
            else
                pointFloor = points;
            effects.Add("主角配點保留下限");
        }
        else
            pointFloor = null;

        string candidate = active.Value("itemHold");
        if (candidate.Length == 0 || stage == "battle")
        {
            heldItem = "";
            itemFloor = 0;
            return;
        }
        int count = ItemCount(candidate);
        if (candidate != heldItem)
        {
            heldItem = "";
            itemFloor = 0;
            if (count <= 0 || !HoldableItem(candidate))
                return;
            heldItem = candidate;
            itemFloor = count;
        }
        if (count < itemFloor)
            Call(Bag(), "AddItem", heldItem, Math.Min(itemFloor - count, 100), true);
        else
            itemFloor = count;
        effects.Add("堆疊物品 " + heldItem + " 保留下限");
    }

    private static bool HoldableItem(string id)
    {
        object? config = ExactItemDefinition(id);
        return config != null && (int)Get(config, "Stack")! > 1;
    }

    private static object? ExactItemDefinition(string id)
    {
        var manager = game!.GetType("ConfigManager", true)!;
        var config = game.GetType("ItemCfg", true)!;
        hasItemDefinition ??= manager.GetMethod("CheckConfigByID")!.MakeGenericMethod(config);
        itemDefinition ??= manager.GetMethod("GetConfigByID")!.MakeGenericMethod(config);
        object[] args = [id];
        return (bool)hasItemDefinition.Invoke(null, args)! ? itemDefinition.Invoke(null, args) : null;
    }

    private static string Execute(Dictionary<string, string> request)
    {
        if (stage == "battle")
            return "未套用。戰鬥結束後再修改隊伍背包或金錢。";
        long amount = LiveWire.Integer(request.Value("amount"));
        string operation = request.Value("operation");
        string path = SavePath();
        commandSave = File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture) : "0";
        if (operation == "money")
        {
            if (amount < 0 || amount >= 1_500_000_000 || request.Value("amount") != amount.ToString(CultureInfo.InvariantCulture))
                return "未套用。金錢必須在 0 銅至 149,999 金 99 銀 99 銅之間。";
            object money = Money();
            ApplyMoney(money, amount);
            return "當局已生效。隊伍金錢為 " + FormatMoney(MoneyTotal(money)) + "。";
        }
        if (operation == "item")
        {
            string id = request.Value("item");
            if (id.Length == 0 || id.Length > 120 || amount <= 0 || amount > 1000
                || ExactItemDefinition(id) == null)
                return "未套用。請輸入遊戲的物品代碼和 1 至 1,000 的數量。";
            int before = ItemCount(id);
            Call(Bag(), "AddItem", id, (int)amount, true);
            long gained = (long)ItemCount(id) - before;
            return gained > 0
                ? $"當局已生效。{id} 實際加入 {gained} 個，已檢查隊伍背包。"
                : "未套用。遊戲未增加該物品，請檢查背包。";
        }
        return "未套用。找不到即時操作。";
    }

    private static void Fill(object holder, string setting, string propertyName, List<string> effects)
    {
        if (!Set(setting))
            return;
        object key = PropertyKey(propertyName);
        float max = (float)Call(holder, "GetProperty", key)!;
        float current = (float)Call(holder, "GetPropertyDynamic", key)!;
        if (float.IsInfinity(max) || !(max > 0))
            return;
        if (current < max)
            Call(holder, "ChangePropertyDynamic", key, max - current, true);
        effects.Add(setting);
    }

    private static void MaintainSpeed(float factor)
    {
        if (factor == 1 && !ownedSpeed.HasValue)
            return;
        object instance = gameBase!;
        float current = (float)Get(instance, "timeSpeed")!;
        if (!ownedSpeed.HasValue || current != ownedSpeed.Value)
            baseSpeed = current;
        float next = baseSpeed * factor;
        if (current != next)
        {
            unityTime ??= UnityAssembly(instance.GetType()).GetType("UnityEngine.Time", true);
            float currentTime = (float)CallStatic(unityTime!, "get_timeScale")!;
            Assign(instance, "timeSpeed", next);
            if (currentTime == current && currentTime > 0)
                CallStatic(unityTime!, "set_timeScale", next);
        }
        ownedSpeed = factor == 1 ? null : next;
    }

    private static void StopAfterHookError(Exception error)
    {
        hookError = Unwrap(error).Message;
        Invalidate();
    }

    private static void AddFactor(string key, string label, List<string> effects)
    {
        if (active.Factor(key, 0, 10) != 1)
            effects.Add(label);
    }

    private static bool OwnBattleUnit(object unit) =>
        (bool)Get(unit, "alive")! && (bool)Get(unit, "inBattle")!
        && Get(unit, "data") is { } role && OwnRole(role)
        && Get(unit, "center") is { } center && ReferenceEquals(Get(center, "data"), team);

    private static bool ChosenBattleUnit(object unit) => ChosenRole(Get(unit, "data"));
    private static bool ChosenRole(object? role) => active.Value("target") == "team" || ReferenceEquals(mainRole, role);
    private static bool OwnRole(object role) => team != null && Get(team, "roleDatas") is IList all && all.Contains(role);
    private static object PropertyKey(string name) => Enum.Parse(property!, name);
    private static object Bag() => Get(team!, "bag")!;
    private static object Money() => Get(Bag(), "money")!;
    private static int ItemCount(string id) => (int)Call(Bag(), "ItemCount", id)!;
    private static long MoneyTotal(object money) =>
        10000L * (int)Get(money, "gold")! + 100L * (int)Get(money, "silver")! + (int)Get(money, "copper")!;
    private static string FormatMoney(long value) => $"{value / 10000:N0} 金 {value / 100 % 100} 銀 {value % 100} 銅";
    private static string SavePath() => Path.Combine(PersistentRoot(), "saves", "Saves", "world_" + Get(worldSave!, "Uid") + ".dat");

    private static void ApplyMoney(object money, long value)
    {
        Assign(money, "gold", checked((int)(value / 10000)));
        Assign(money, "silver", (int)(value / 100 % 100));
        Assign(money, "copper", (int)(value % 100));
        Call(Manager("MsgManager"), "SendMessage", "player_money_change");
    }

    private static string ActiveScene(object instance)
    {
        Assembly core = UnityAssembly(instance.GetType());
        Type sceneManager = core.GetType("UnityEngine.SceneManagement.SceneManager", true)!;
        return Get(CallStatic(sceneManager, "GetActiveScene")!, "handle")!.ToString()!;
    }

    private static bool ActiveObject(object? target) =>
        target != null && (bool)CallStatic(UnityAssembly(target.GetType()).GetType("UnityEngine.Object", true)!, "op_Implicit", target)!
        && (bool)Get(target, "activeInHierarchy")!;

    private static Assembly UnityAssembly(Type type)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            if (current.Assembly.GetName().Name == "UnityEngine.CoreModule")
                return current.Assembly;
        }
        throw new InvalidOperationException("找不到 Unity 核心。");
    }

    private static object Manager(string name) =>
        CallStatic(game!.GetType("Singleton`1", true)!.MakeGenericType(game.GetType(name, true)!), "get_Instance")!;

    private static object? Get(object target, string name)
    {
        MemberInfo member = Member(target.GetType(), name);
        return member is FieldInfo field ? field.GetValue(target) : ((PropertyInfo)member).GetValue(target);
    }

    private static void Assign(object target, string name, object value) =>
        ((FieldInfo)Member(target.GetType(), name)).SetValue(target, value);

    private static MemberInfo Member(Type type, string name)
    {
        if (!Members.TryGetValue((type, name), out MemberInfo member))
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            member = (MemberInfo?)type.GetField(name, flags) ?? type.GetProperty(name, flags)
                ?? throw new MissingMemberException(type.FullName, name);
            Members.Add((type, name), member);
        }
        return member;
    }

    private static object? Call(object target, string name, params object[] args) =>
        Method(target.GetType(), name, args).Invoke(target, args);

    private static object? CallStatic(Type type, string name, params object[] args) =>
        Method(type, name, args).Invoke(null, args);

    private static MethodInfo Method(Type type, string name, object[] args)
    {
        var key = (type, name, args.Length);
        if (!Methods.TryGetValue(key, out MethodInfo value))
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            value = type.GetMethods(flags).Single(method => method.Name == name && !method.IsGenericMethod
                && method.GetParameters().Length == args.Length
                && method.GetParameters().Select((parameter, index) => parameter.ParameterType.IsInstanceOfType(args[index])).All(match => match));
            Methods.Add(key, value);
        }
        return value;
    }

    private static Exception Unwrap(Exception error) =>
        error is TargetInvocationException { InnerException: { } inner } ? inner : error;
}
