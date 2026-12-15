using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace StickmanStrikes;

internal sealed record LiveSandbox(string Root, string Id)
{
    internal const string GameHash = "BD20D3620479E4E0124780443849745A1028E0840D9FD4C4FD6FFB495CFE8F37";
    internal const string SettingsHash = "FF4331C98393D04AB9B2FA0325A3EDD7F0C98A589232579A1BA15071E28D59AD";
    private const string ExecutableHash = "99CB21A12D685D9AB61681585847B9C04FB545A9CEF421900BF76F0816E9C638";
    private const string SteamId = "2924170";
    internal const string LiveAssembly = "StickmanStrikes.Live.dll";
    private const string Managed = "speak_Data/Managed";
    private const string GameAssembly = "Assembly-CSharp.dll";
    private const string Settings = "speak_Data/globalgamemanagers";
    internal static readonly string Workspace = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickmanStrikes", "Live");
    public string SaveFolder => Path.Combine(Root, LiveWire.DataFolder, "saves", "Saves");
    public string StateFolder => Path.Combine(Root, LiveWire.StateFolder);

    public static LiveSandbox Create(string source, string workspace, IProgress<string>? status = null)
    {
        string gameRoot = Path.GetFullPath(source);
        string workspaceRoot = Path.GetFullPath(workspace);
        LiveWire.RequireDirectPath(gameRoot);
        LiveWire.RequireDirectPath(workspaceRoot);
        if (LiveWire.Within(gameRoot, workspaceRoot) || LiveWire.Within(workspaceRoot, gameRoot))
            throw new IOException("原版安裝和隔離副本必須使用互不包含的資料夾。");
        if (File.Exists(Path.Combine(gameRoot, LiveWire.Marker)) || !File.Exists(Path.Combine(gameRoot, "speak.exe")))
            throw new IOException("請選擇含 speak.exe 的原版遊戲安裝資料夾。");

        string sourceAssembly = Path.Combine(gameRoot, Managed, GameAssembly);
        string sourceSettings = Path.Combine(gameRoot, Settings);
        RequireHash(sourceAssembly, GameHash);
        RequireHash(sourceSettings, SettingsHash);
        RequireHash(Path.Combine(gameRoot, "speak.exe"), ExecutableHash);
        string payload = Path.Combine(AppContext.BaseDirectory, LiveAssembly);
        if (!File.Exists(payload))
            throw new FileNotFoundException("發行包缺少遊戲端橋接組件。", payload);

        string id = Guid.NewGuid().ToString("N");
        string destination = Path.Combine(workspaceRoot, id);
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("無法保留新的隔離副本位置。");
        var sandbox = new LiveSandbox(destination, id);
        status?.Report("正在複製本機遊戲。檔案數量較多，請稍候。");
        Directory.CreateDirectory(destination);
        try
        {
            long total = CopyDirectory(gameRoot, destination);
            status?.Report($"已複製 {total / (1024 * 1024):N0} MB，正在安裝隔離橋接。");

            string gameAssembly = Path.Combine(destination, Managed, GameAssembly);
            string settings = Path.Combine(destination, Settings);
            string bridge = Path.Combine(destination, Managed, LiveAssembly);
            RequireHash(gameAssembly, GameHash);
            RequireHash(settings, SettingsHash);
            File.Copy(payload, bridge, false);
            PatchAssembly(gameAssembly, bridge);
            string company = "S" + id[..5];
            PatchUnityIdentity(settings, company);
            string info = Path.Combine(destination, "speak_Data", "app.info");
            File.WriteAllText(info, company + "\nspeak\n", Encoding.ASCII);
            File.WriteAllText(Path.Combine(destination, "steam_appid.txt"), SteamId, Encoding.ASCII);
            Directory.CreateDirectory(sandbox.SaveFolder);
            Directory.CreateDirectory(sandbox.StateFolder);
            LiveWire.Write(Path.Combine(destination, LiveWire.Marker), new Dictionary<string, string>
            {
                ["version"] = LiveWire.Version, ["id"] = id, ["root"] = destination,
                ["game"] = Hash(gameAssembly), ["settings"] = Hash(settings), ["bridge"] = Hash(bridge),
                ["unityIdentity"] = Hash(info)
            });
            return Open(destination, workspaceRoot);
        }
        catch (Exception error)
        {
            string marker = Path.Combine(destination, LiveWire.Marker);
            if (File.Exists(marker))
                File.Delete(marker);
            throw new IOException($"隔離副本建立未完成。部份複本位於 {destination}。{error.Message}", error);
        }
    }

    public static LiveSandbox Open(string path, string workspace)
    {
        string root = Path.GetFullPath(path);
        string parent = Path.GetFullPath(workspace);
        string id = Path.GetFileName(root);
        if (!Guid.TryParseExact(id, "N", out _) || !LiveWire.Within(parent, root)
            || !string.Equals(Path.GetDirectoryName(root), parent, StringComparison.OrdinalIgnoreCase))
            throw new IOException("這個資料夾沒有有效的隔離副本識別。");
        string marker = Path.Combine(root, LiveWire.Marker);
        LiveWire.RequireDirectPath(marker);
        var values = LiveWire.Read(marker);
        if (values.Value("version") != LiveWire.Version || values.Value("id") != id
            || !string.Equals(values.Value("root"), root, StringComparison.OrdinalIgnoreCase))
            throw new IOException("隔離副本已移動或尚未完成。");
        ValidateCloneFile(Path.Combine(root, Managed, GameAssembly), values.Value("game"));
        ValidateCloneFile(Path.Combine(root, Managed, LiveAssembly), values.Value("bridge"));
        ValidateCloneFile(Path.Combine(root, Settings), values.Value("settings"));
        ValidateCloneFile(Path.Combine(root, "speak_Data", "app.info"), values.Value("unityIdentity"));
        RequireHash(Path.Combine(root, "speak.exe"), ExecutableHash);
        string steamId = Path.Combine(root, "steam_appid.txt");
        LiveWire.RequireDirectPath(steamId);
        if (!File.Exists(steamId) || new FileInfo(steamId).Length != SteamId.Length
            || !File.ReadAllBytes(steamId).SequenceEqual(Encoding.ASCII.GetBytes(SteamId)))
            throw new IOException("隔離副本缺少正確的 Steam 測試啟動設定。");
        var sandbox = new LiveSandbox(root, id);
        LiveWire.RequireDirectPath(sandbox.SaveFolder);
        LiveWire.RequireDirectPath(sandbox.StateFolder);
        if (!Directory.Exists(sandbox.SaveFolder) || !Directory.Exists(sandbox.StateFolder))
            throw new IOException("缺少隔離存檔或連線資料夾。");
        return sandbox;
    }

    internal ProcessStartInfo BuildLaunchInfo()
    {
        string parent = Path.GetDirectoryName(Root) ?? throw new IOException("找不到隔離工作區。");
        if (Open(Root, parent) != this)
            throw new IOException("隔離副本身分已變更。");
        string executable = Path.Combine(Root, "speak.exe");
        string log = Path.Combine(StateFolder, "UnityPlayer.log");
        LiveWire.RequireDirectPath(log);
        var start = new ProcessStartInfo(executable) { WorkingDirectory = Root, UseShellExecute = false };
        start.ArgumentList.Add("-logFile");
        start.ArgumentList.Add(log);
        return start;
    }

    public void Launch()
    {
        ProcessStartInfo start = BuildLaunchInfo();
        foreach (Process process in Process.GetProcessesByName("speak"))
        {
            using (process)
            {
                string? current;
                try
                {
                    current = process.MainModule?.FileName;
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    continue;
                }
                if (string.Equals(start.FileName, current, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("已啟動這個隔離副本。");
            }
        }
        using Process? launched = Process.Start(start);
        if (launched == null)
            throw new IOException("Windows 未能啟動隔離遊戲。");
    }

    private static void ValidateCloneFile(string path, string hash)
    {
        LiveWire.RequireDirectPath(path);
        if (hash.Length != 64 || !File.Exists(path) || Hash(path) != hash)
            throw new IOException($"隔離副本的 {Path.GetFileName(path)} 已變更。");
    }

    private static long CopyDirectory(string source, string destination)
    {
        LiveWire.RequireDirectPath(source);
        Directory.CreateDirectory(destination);
        long total = 0;
        foreach (string file in Directory.EnumerateFiles(source))
        {
            LiveWire.RequireDirectPath(file);
            string target = Path.Combine(destination, Path.GetFileName(file));
            File.Copy(file, target, false);
            File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
            total += new FileInfo(target).Length;
        }
        foreach (string child in Directory.EnumerateDirectories(source))
            total += CopyDirectory(child, Path.Combine(destination, Path.GetFileName(child)));
        return total;
    }

    private static void PatchUnityIdentity(string path, string company)
    {
        byte[] bytes = File.ReadAllBytes(path);
        byte[] needle = "\u0006\0\0\0kaierd\0\0\u0005\0\0\0speak"u8.ToArray();
        int index = bytes.AsSpan().IndexOf(needle);
        if (index != 4132 || bytes.AsSpan(index + needle.Length).IndexOf(needle) >= 0)
            throw new InvalidDataException("無法確認 Unity 公司名稱與產品名稱。");
        Encoding.ASCII.GetBytes(company).CopyTo(bytes, index + 4);
        File.WriteAllBytes(path, bytes);
    }

    internal static void PatchAssembly(string path, string bridgePath)
    {
        RequireHash(path, GameHash);
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(path)!);
        using var payload = ModuleDefinition.ReadModule(bridgePath);
        using var game = ModuleDefinition.ReadModule(path, new ReaderParameters { InMemory = true, AssemblyResolver = resolver });
        var bridge = payload.GetType("StickmanStrikes.Bridge");

        MethodReference Hook(string name) => game.ImportReference(bridge.Methods.Single(m => m.Name == name));
        MethodDefinition Method(string type, string name) =>
            game.GetType(type).Methods.Single(method => method.Name == name);
        void After(MethodDefinition method, Instruction position, params Instruction[] instructions)
        {
            var builder = method.Body.GetILProcessor();
            foreach (var instruction in instructions)
            {
                builder.InsertAfter(position, instruction);
                position = instruction;
            }
        }
        void InsertEntry(MethodDefinition method, params Instruction[] instructions)
        {
            var builder = method.Body.GetILProcessor();
            Instruction first = method.Body.Instructions[0];
            foreach (var instruction in instructions)
                builder.InsertBefore(first, instruction);
        }
        void BeforeReturn(MethodDefinition method, Func<Instruction[]> makeInstructions)
        {
            foreach (Instruction exit in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToArray())
            {
                // Preserve existing branches to this return.
                exit.OpCode = OpCodes.Nop;
                After(method, exit, makeInstructions().Append(Instruction.Create(OpCodes.Ret)).ToArray());
            }
        }

        int persistentPaths = 0;
        foreach (var type in game.GetTypes())
        foreach (var method in type.Methods)
        {
            if (!method.HasBody)
                continue;
            foreach (var instruction in method.Body.Instructions)
            {
                if (instruction.Operand is MethodReference original
                    && original.FullName == "System.String UnityEngine.Application::get_persistentDataPath()")
                {
                    instruction.Operand = Hook("PersistentRoot");
                    persistentPaths++;
                }
            }
        }
        if (persistentPaths != 6)
            throw new InvalidDataException("找不到已核對的六個遊戲持久化路徑呼叫。");

        var update = Method("GameBase", "Update");
        var late = update.Body.Instructions.Single(i => i.Operand is MethodReference called
            && called.FullName == "System.Void TeamData::LateFreshUpdate()");
        After(update, late, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, Hook("Tick")));
        foreach ((string type, string method) in new[]
        {
            ("WorldManager", "Load"), ("WorldManager", "OnWorldExit"), ("BattleManager", "Clear")
        })
            InsertEntry(Method(type, method), Instruction.Create(OpCodes.Call, Hook("Invalidate")));
        var save = Method("WorldManager", "Save");
        BeforeReturn(save, () => [Instruction.Create(OpCodes.Call, Hook("WorldSaved"))]);

        var xp = Method("UnitData", "ChangeExp");
        InsertEntry(xp, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Call, Hook("Experience")), Instruction.Create(OpCodes.Starg, xp.Parameters[0]));

        var damage = Method("BattleUnit", "OnDamage");
        var amount = damage.Body.Variables[4];
        var finalDamage = damage.Body.Instructions.Single(i => i.Offset == 0x086b);
        if (finalDamage.OpCode != OpCodes.Ldloc_S || finalDamage.Operand != amount)
            throw new InvalidDataException("找不到戰鬥傷害結算。");
        // Both ordinary damage and the game's one-point override converge here.
        finalDamage.OpCode = OpCodes.Ldarg_0;
        finalDamage.Operand = null;
        After(damage, finalDamage, Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Ldloc, amount), Instruction.Create(OpCodes.Call, Hook("Damage")),
            Instruction.Create(OpCodes.Stloc, amount), Instruction.Create(OpCodes.Ldloc, amount));

        // NoHitBack also suppresses HitDiz and HitDown. Guard only the interruption blocks.
        void GuardReactions(MethodDefinition method, Instruction? after, OpCode loadUnit,
            params (int Start, int Resume)[] ranges)
        {
            var at = method.Body.Instructions.ToDictionary(i => i.Offset);
            var keepAction = new VariableDefinition(game.TypeSystem.Boolean);
            method.Body.Variables.Add(keepAction);
            foreach (var (start, resume) in ranges)
            {
                // Preserve incoming branches by making the original load the guard entry.
                var entry = at[start];
                var load = entry.OpCode;
                if (load != OpCodes.Ldloc_1 && load != OpCodes.Ldarg_0 && load != OpCodes.Ldarg_1)
                    throw new InvalidDataException("找不到受擊動作鎖定的起點。");
                entry.OpCode = OpCodes.Ldloc;
                entry.Operand = keepAction;
                After(method, entry, Instruction.Create(OpCodes.Brtrue, at[resume]), Instruction.Create(load));
            }
            Instruction[] check = [Instruction.Create(loadUnit), Instruction.Create(OpCodes.Call, Hook("NoStagger")),
                Instruction.Create(OpCodes.Stloc, keepAction)];
            if (after == null) InsertEntry(method, check);
            else After(method, after, check);
            ExpandShortBranches(method.Body);
        }

        var attack = Method("SkillManager", "ApplyAttack");
        var attackAt = attack.Body.Instructions.ToDictionary(i => i.Offset);
        if (attackAt[0x0cbb].Operand is not MethodReference { Name: "NoHitBack" } ||
            attack.Body.Variables[1].VariableType.FullName != "BattleUnit" ||
            attackAt[0x0794].Operand is not FieldReference { Name: "owner" } attacker)
            throw new InvalidDataException("找不到攻擊者和受擊者的判定。");
        GuardReactions(attack, attackAt[0x0cc0], OpCodes.Ldloc_1,
            (0x0cda, 0x0ce5), // stop movement
            (0x0d35, 0x0d45), (0x0d4c, 0x0d61), // guard break animation, retain push duration
            (0x0d6e, 0x0d7e), (0x0db1, 0x0dc1), // block reactions
            (0x0e40, 0x0e63), (0x0ea7, 0x0ee4), // hit animation and locks, either side of stun/knockdown
            (0x0f11, 0x0f37), (0x101a, 0x1025)); // forced turn and combo interruption
        // A parry can interrupt the attacker independently of the target.
        After(attack, attackAt[0x0793], Instruction.Create(OpCodes.Ldfld, attacker),
            Instruction.Create(OpCodes.Call, Hook("NoStagger")), Instruction.Create(OpCodes.Brtrue, attackAt[0x0829]),
            Instruction.Create(OpCodes.Ldarg_1));
        var pushBreak = Method("BattleUnit", "HitPushBreak");
        GuardReactions(pushBreak, null, OpCodes.Ldarg_0,
            (0x0000, 0x001e), (0x0026, 0x0061), (0x0085, 0x008b));

        foreach (string name in new[] { "ChangePropertyDynamic", "SetPropertyDynamic" })
        {
            var change = Method("PropertyHolder`1", name);
            InsertEntry(change, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
                Instruction.Create(OpCodes.Box, change.DeclaringType.GenericParameters[0]),
                Instruction.Create(OpCodes.Ldarg_2),
                Instruction.Create(name == "SetPropertyDynamic" ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0),
                Instruction.Create(OpCodes.Call, Hook("PreventSpend")),
                Instruction.Create(OpCodes.Brfalse, change.Body.Instructions[0]), Instruction.Create(OpCodes.Ret));
        }

        var movement = Method("TeamMover", "FixedUpdate");
        var maxSpeeds = movement.Body.Instructions.Where(i => i.Operand is FieldReference f
            && i.OpCode == OpCodes.Ldfld && f.FullName == "System.Single TeamMover::maxSpeed").ToArray();
        if (maxSpeeds.Length != 2)
            throw new InvalidDataException("找不到隊伍移速結算。");
        foreach (var field in maxSpeeds)
            After(movement, field, Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Call, Hook("Movement")));

        var holder = Method("PropertyHolder`1", "GetProperty");
        BeforeReturn(holder, () =>
        [
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Box, holder.DeclaringType.GenericParameters[0]),
            Instruction.Create(OpCodes.Call, Hook("Carry"))
        ]);

        var craft = Method("CraftData", "Update");
        var craftSpeed = craft.Body.Instructions.Single(i => i.Operand is FieldReference f
            && f.FullName == "System.Single WorldManager::craftSpeed");
        After(craft, craftSpeed, Instruction.Create(OpCodes.Call, Hook("CraftSpeed")));
        var time = Method("WorldManager", "OnUpdate");
        var timeScale = time.Body.Instructions.Single(i => i.Offset == 0x00f1);
        if (timeScale.OpCode != OpCodes.Mul)
            throw new InvalidDataException("找不到大地圖的自然時間流逝。");
        After(time, timeScale, Instruction.Create(OpCodes.Call, Hook("WorldTime")));

        foreach (var method in game.GetType("Money").Methods.Where(m => m.Name is "Change" or "Remove"))
        {
            bool moneyObject = method.Parameters[0].ParameterType.FullName == "Money";
            var instructions = new List<Instruction> { Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1) };
            if (!moneyObject && method.Parameters[0].ParameterType.MetadataType == MetadataType.Int32)
                instructions.Add(Instruction.Create(OpCodes.Conv_I8));
            instructions.Add(Instruction.Create(method.Name == "Remove" ? OpCodes.Ldc_I4_1 : OpCodes.Ldarg_2));
            instructions.Add(Instruction.Create(OpCodes.Call, Hook(moneyObject ? "HoldMoney" : "HoldMoneyAmount")));
            instructions.Add(Instruction.Create(OpCodes.Brfalse, method.Body.Instructions[0]));
            instructions.Add(Instruction.Create(OpCodes.Ret));
            InsertEntry(method, instructions.ToArray());
        }

        foreach (var method in new[] { update, save, xp, damage, movement, holder, craft, time })
            ExpandShortBranches(method.Body);
        game.Write(path);
    }

    private static void ExpandShortBranches(Mono.Cecil.Cil.MethodBody body)
    {
        foreach (Instruction instruction in body.Instructions)
        {
            instruction.OpCode = instruction.OpCode.Code switch
            {
                Code.Br_S => OpCodes.Br, Code.Brfalse_S => OpCodes.Brfalse, Code.Brtrue_S => OpCodes.Brtrue,
                Code.Beq_S => OpCodes.Beq, Code.Bge_S => OpCodes.Bge, Code.Bgt_S => OpCodes.Bgt,
                Code.Ble_S => OpCodes.Ble, Code.Blt_S => OpCodes.Blt, Code.Bne_Un_S => OpCodes.Bne_Un,
                Code.Bge_Un_S => OpCodes.Bge_Un, Code.Bgt_Un_S => OpCodes.Bgt_Un, Code.Ble_Un_S => OpCodes.Ble_Un,
                Code.Blt_Un_S => OpCodes.Blt_Un, Code.Leave_S => OpCodes.Leave,
                _ => instruction.OpCode
            };
        }
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void RequireHash(string path, string expected)
    {
        LiveWire.RequireDirectPath(path);
        if (!File.Exists(path) || Hash(path) != expected)
            throw new InvalidDataException($"不支援這個遊戲版本的 {Path.GetFileName(path)}。即時橋接只辨識 Build 25365143。");
    }
}
