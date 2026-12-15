using System.IO;
using Mono.Cecil;

namespace StickmanStrikes;

internal static class LiveChecks
{
    public static void Run(string gameRoot, string temp)
    {
        string scope = Path.Combine(temp, "LiveChecks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scope);
        string protocolPath = Path.Combine(scope, "wire.txt");
        WireRoundTrip(protocolPath);
        VerifyConfiguredPatch(gameRoot, scope);
    }

    private static void WireRoundTrip(string protocolPath)
    {
        const string text = "火柴人\n第一行=空白：";
        var heartbeat = new Dictionary<string, string>
        {
            ["version"] = LiveWire.Version, ["time"] = LiveWire.Timestamp(),
            ["token"] = text, ["ratio"] = "3.5", ["badRatio"] = "Infinity"
        };
        LiveWire.Write(protocolPath, heartbeat);
        var result = LiveWire.Read(protocolPath);
        Require(result.Fresh(1800) && result.Value("token") == text, "橋接訊息保留 UTF-8 和內部換行。");
        Require(result.Factor("ratio", 0, 5) == 3.5f && result.Factor("badRatio", 0, 5) == 1
            && result.Factor("ratio", 0, 2) == 1, "倍率須在指定範圍且為有限數字。");
        heartbeat["token"] = "";
        heartbeat["time"] = "0";
        LiveWire.Write(protocolPath, heartbeat);
        result = LiveWire.Read(protocolPath);
        Require(!result.Fresh(1800) && result.Value("token") == "", "訊息可以替換且會因租期過期失效。");
        File.WriteAllText(protocolPath, "version=????");
        try
        {
            LiveWire.Read(protocolPath);
            throw new InvalidOperationException("橋接訊息應拒絕不合法的編碼。");
        }
        catch (InvalidDataException)
        {
        }
    }

    private static void VerifyConfiguredPatch(string gameRoot, string scope)
    {
        string origin = Path.Combine(gameRoot, "speak_Data", "Managed", "Assembly-CSharp.dll");
        string settings = Path.Combine(gameRoot, "speak_Data", "globalgamemanagers");
        string fixture = Path.Combine(scope, "fixture");
        string fixtureManaged = Path.Combine(fixture, "speak_Data", "Managed");
        Directory.CreateDirectory(fixtureManaged);
        foreach (string library in Directory.EnumerateFiles(Path.GetDirectoryName(origin)!, "*.dll"))
            File.Copy(library, Path.Combine(fixtureManaged, Path.GetFileName(library)));
        File.Copy(settings, Path.Combine(fixture, "speak_Data", "globalgamemanagers"));
        File.Copy(Path.Combine(gameRoot, "speak.exe"), Path.Combine(fixture, "speak.exe"));
        var installed = LiveSandbox.Create(fixture, Path.Combine(scope, "clones"));
        Require(Directory.Exists(installed.SaveFolder) && !Directory.EnumerateFiles(installed.SaveFolder).Any(),
            "建立隔離副本時只準備空白存檔資料夾。");
        Require(LiveSandbox.Open(installed.Root, Path.Combine(scope, "clones")) == installed,
            "重新開啟能核對副本標記與組件雜湊。");
        var launch = installed.BuildLaunchInfo();
        Require(launch.WorkingDirectory == installed.Root && launch.FileName == Path.Combine(installed.Root, "speak.exe")
            && launch.ArgumentList.SequenceEqual(new[] { "-logFile", Path.Combine(installed.StateFolder, "UnityPlayer.log") }),
            "啟動設定使用副本執行檔、工作目錄和日誌位置。");
        Require(File.ReadAllBytes(Path.Combine(installed.Root, "steam_appid.txt")).AsSpan().SequenceEqual("2924170"u8)
            && !File.Exists(Path.Combine(fixture, "steam_appid.txt")),
            "Steam AppID 測試設定只寫在副本，ASCII 不含 BOM。");
        try
        {
            LiveSandbox.Create(fixture, Path.Combine(fixture, "nested"));
            throw new InvalidOperationException("隔離副本應拒絕原版安裝的子目錄。");
        }
        catch (IOException)
        {
        }

        using var original = ModuleDefinition.ReadModule(origin);
        string patchedPath = Path.Combine(installed.Root, "speak_Data", "Managed", "Assembly-CSharp.dll");
        using var patched = ModuleDefinition.ReadModule(patchedPath);
        var steamBefore = original.GetType("SteamManager").Methods.Single(method => method.Name == "Awake");
        var steamAfter = patched.GetType("SteamManager").Methods.Single(method => method.Name == "Awake");
        Require(steamBefore.Body.Instructions.Select(i => i.ToString())
            .SequenceEqual(steamAfter.Body.Instructions.Select(i => i.ToString())),
            "隔離組件應保留 Steam 的原始啟動及驗證。");
        var calls = patched.GetTypes().SelectMany(type => type.Methods).Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions).Select(instruction => instruction.Operand)
            .OfType<MethodReference>().ToArray();
        Require(calls.Count(call => call.FullName == "System.String StickmanStrikes.Bridge::PersistentRoot()") == 6
            && calls.All(call => call.FullName != "System.String UnityEngine.Application::get_persistentDataPath()"),
            "已知六個遊戲和在地化儲存路徑呼叫全部改讀獨立資料。");
        foreach (string hook in new[] { "Tick", "Invalidate", "WorldSaved", "Damage", "PreventSpend", "Experience", "Movement", "Carry", "WorldTime", "CraftSpeed", "HoldMoney", "HoldMoneyAmount" })
        {
            Require(calls.Any(call => call.DeclaringType.FullName == "StickmanStrikes.Bridge" && call.Name == hook),
                $"缺少遊戲端的 {hook} 呼叫。");
        }
        foreach (string name in new[] { "ChangePropertyDynamic", "SetPropertyDynamic" })
        {
            var method = patched.GetType("PropertyHolder`1").Methods.Single(m => m.Name == name);
            var guard = method.Body.Instructions.Single(i => i.Operand is MethodReference call && call.Name == "PreventSpend");
            Require(guard.Next.OpCode == Mono.Cecil.Cil.OpCodes.Brfalse && guard.Next.Operand == guard.Next.Next.Next &&
                guard.Next.Next.OpCode == Mono.Cecil.Cil.OpCodes.Ret &&
                guard.Previous.OpCode == (name == "SetPropertyDynamic" ? Mono.Cecil.Cil.OpCodes.Ldc_I4_1 : Mono.Cecil.Cil.OpCodes.Ldc_I4_0),
                "扣除和直接設值須在寫入前獨立判斷，未啟用時保留原流程。");
        }
        VerifyStagger(original, patched);
        var damage = patched.GetType("BattleUnit").Methods.Single(method => method.Name == "OnDamage");
        var damageCall = damage.Body.Instructions.Single(instruction =>
            instruction.Operand is MethodReference called && called.DeclaringType.FullName == "StickmanStrikes.Bridge"
            && called.Name == "Damage");
        var damageEntry = damageCall.Previous.Previous.Previous;
        Require(damageEntry.OpCode == Mono.Cecil.Cil.OpCodes.Ldarg_0
            && damage.Body.Instructions.Any(instruction => ReferenceEquals(instruction.Operand, damageEntry)),
            "普通傷害和固定傷害都從同一個橋接入口結算。");
        Require(File.ReadAllText(Path.Combine(installed.Root, "speak_Data", "app.info")).StartsWith("S" + installed.Id[..5], StringComparison.Ordinal)
            && !File.Exists(Path.Combine(gameRoot, LiveWire.Marker)),
            "獨立 Unity 身分及副本標記只建立在隔離位置。");
        string marker = Path.Combine(installed.Root, LiveWire.Marker);
        var manifest = LiveWire.Read(marker);
        manifest["root"] = fixture;
        LiveWire.Write(marker, manifest);
        try
        {
            LiveSandbox.Open(installed.Root, Path.Combine(scope, "clones"));
            throw new InvalidOperationException("隔離副本應拒絕指向不同位置的標記。");
        }
        catch (IOException)
        {
        }
    }

    private static void VerifyStagger(ModuleDefinition original, ModuleDefinition patched)
    {
        foreach (var (type,name) in new[] { ("WorldManager","NoHitBack"), ("BattleUnit","HitDiz"),
            ("BattleUnit","HitDown"), ("BattleUnit","HitPush"), ("DizBuff","OnUpdate"), ("PlayerController","Update") })
        {
            var before = original.GetType(type).Methods.Single(m => m.Name == name);
            var after = patched.GetType(type).Methods.Single(m => m.Name == name);
            Require(before.Body.Instructions.Select(i => i.ToString()).SequenceEqual(after.Body.Instructions.Select(i => i.ToString())),
                $"取消硬直不應改動 {type}.{name}。");
        }
        foreach (var (type,name,count) in new[] { ("SkillManager","ApplyAttack",10), ("BattleUnit","HitPushBreak",3) })
        {
            var method = patched.GetType(type).Methods.Single(m => m.Name == name);
            var instructions = method.Body.Instructions;
            var guards = instructions.Where(i => i.OpCode == Mono.Cecil.Cil.OpCodes.Brtrue &&
                (i.Previous.Operand == method.Body.Variables.Last() ||
                 i.Previous.Operand is MethodReference { Name: "NoStagger" })).ToArray();
            Require(guards.Length == count, $"受擊判定數量錯誤 {name}。");
            var skipped = guards.SelectMany(g => instructions.SkipWhile(i => i != g.Next)
                .TakeWhile(i => i != g.Operand)).ToHashSet();
            foreach (var i in instructions)
            {
                if (i.Operand is not MethodReference call) continue;
                if (call.Name is "HitPush" or "HitDown" or "HitDiz" or "OnDamage" or "AddBuff" or "JumpHit" or "OnJump")
                    Require(!skipped.Contains(i), $"保留 {call.Name} 的遊戲結算。");
                if (call.Name is "set_hitLock" or "set_actionLock" or "SetLock" or "OnBreak" or "SetTrigger")
                    Require(skipped.Contains(i), $"必須能略過 {name} 內的 {call.Name}。");
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
