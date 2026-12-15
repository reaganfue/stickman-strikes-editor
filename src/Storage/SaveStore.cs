using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace StickmanStrikes;

internal sealed class SaveCodec
{
    public const string Build = "25365143";
    public const string KnownHash = "BD20D3620479E4E0124780443849745A1028E0840D9FD4C4FD6FFB495CFE8F37";
    public const string DefaultGame = @"D:\SteamLibrary\steamapps\common\火柴人征战异世界";
    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "AppData", "LocalLow", "kaierd", "speak", "saves", "Saves");
    public static string BackupRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "StickmanStrikes", "Backups");
    public string Root { get; }
    private readonly byte[] key;
    public SaveCodec(string gameRoot)
    {
        Root = Path.GetFullPath(gameRoot);
        string dll = Path.Combine(Root, "speak_Data", "Managed", "Assembly-CSharp.dll");
        using var stream = File.OpenRead(dll);
        if (Convert.ToHexString(SHA256.HashData(stream)) != KnownHash)
            throw new InvalidDataException("遊戲組件與已確認的 Build 25365143 不符。請選原版安裝目錄，更新版須先核對格式。");
        stream.Position = 0;
        using var module = ModuleDefinition.ReadModule(stream);
        var decode = module.GetType("XmlSaver").Methods.Single(m => m.Name == "DecryptBytes");
        key = Encoding.UTF8.GetBytes((string)decode.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldstr).Operand);
    }

    public byte[] Open(byte[] file)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        var encoded = Encoding.UTF8.GetString(file).TrimStart('\uFEFF');
        try { return aes.DecryptEcb(Convert.FromBase64String(encoded), PaddingMode.PKCS7); }
        catch (Exception ex) when (ex is FormatException or CryptographicException)
        { throw new InvalidDataException("無法解析存檔封裝。請檢查版本或使用未損壞的備份。", ex); }
    }

    public byte[] Pack(byte[] payload)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] file = Encoding.ASCII.GetBytes(Convert.ToBase64String(aes.EncryptEcb(payload, PaddingMode.PKCS7)));
        if (!Open(file).AsSpan().SequenceEqual(payload)) throw new InvalidDataException("候選檔案回讀不一致。");
        return file;
    }
}

internal sealed record WorldRow(string Path, int Id, int Day, int Count, int Gold, DateTime Time, string? Error)
{
    public override string ToString() => Error == null
        ? $"第 {Day} 天  ·  {Count} 人  ·  {Gold:N0} 金    {Time:yyyy/MM/dd HH:mm}    #{Id}"
        : $"{System.IO.Path.GetFileName(Path)}  ·  {Error}";
}

internal sealed record BackupInfo(string Folder, string Target, int Uid, string Before, string After, string Account, string Action, DateTime Time)
{
    public override string ToString() => $"{Time:yyyy/MM/dd HH:mm:ss}   {Action}   #{Uid}";
}

internal sealed class SaveStore
{
    private readonly SaveCodec codec;
    private readonly string backups;
    private readonly byte[] source, account;
    public readonly string FilePath, AccountPath;
    public readonly byte[] Original;
    public int Uid { get; }
    public string Edition { get; }
    public bool Settled { get; private set; }
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    internal static Pb CheckWorld(byte[] raw, int uid)
    {
        var world = Pb.Parse(raw);
        if (world.Int(1) != uid || world.Int(27) != 1 || world.Int(24) != 0)
            throw new InvalidDataException("世界識別碼不符、資料已損壞或格式版本尚未支援。");
        var player = world.Need(17);
        var team = player.Need(4);
        if (player.Int(1) != team.Int(1)) throw new InvalidDataException("隊伍與玩家的識別碼不符。");
        var bag = team.Need(8);
        _ = (bag.Int(2), bag.Int(3), bag.Int(4), world.Int(9), player.Int(8));
        return world;
    }

    private static int FileUid(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        if (!name.StartsWith("world_", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(name.AsSpan(6), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int id))
            throw new InvalidDataException("請選擇檔名含世界 UID 的 world_*.dat。");
        return id;
    }

    public static List<WorldRow> Find(SaveCodec codec, string directory)
    {
        List<WorldRow> list = [];
        foreach (string file in Directory.EnumerateFiles(directory, "world_*.dat"))
        {
            try
            {
                int uid = FileUid(file);
                var world = CheckWorld(codec.Open(File.ReadAllBytes(file)), uid);
                var team = world.Need(17).Need(4);
                list.Add(new(file, uid, world.Int(9), team.All(7).Count, team.Need(8).Int(2), File.GetLastWriteTime(file), null));
            }
            catch (Exception ex) { list.Add(new(file, 0, 0, 0, 0, DateTime.MinValue, ex.Message)); }
        }
        return list.OrderByDescending(x => x.Time).ToList();
    }

    public SaveStore(SaveCodec codec, string path, string? backupRoot = null)
    {
        this.codec = codec;
        backups = Path.GetFullPath(backupRoot ?? SaveCodec.BackupRoot);
        FilePath = Path.GetFullPath(path);
        AccountPath = Path.Combine(Path.GetDirectoryName(FilePath)!, "save.dat");
        Uid = FileUid(FilePath);
        source = File.ReadAllBytes(FilePath);
        Original = codec.Open(source);
        CheckWorld(Original, Uid);
        account = File.Exists(AccountPath) ? File.ReadAllBytes(AccountPath) : [];
        Edition = account.Length == 0 ? "未附帳戶檔" : Pb.Parse(codec.Open(account)).Text(1);
    }

    private byte[] Candidate(Pb world)
    {
        byte[] raw = world.Bytes();
        CheckWorld(raw, Uid);
        return Equivalent(raw) ? source : codec.Pack(raw);
    }
    private bool Equivalent(byte[] raw) => raw.AsSpan().SequenceEqual(Original);

    private static void WriteNew(string path, byte[] data)
    {
        using (var f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            f.Write(data);
            f.Flush(true);
        }
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(data))
            throw new IOException($"寫後比對失敗，請檢查 {path}");
    }

    public string Export(Pb world, string parent)
    {
        byte[] data = Candidate(world);
        var destination = Path.Combine(parent, $"World_{Uid}_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(destination);
        string path = Path.Combine(destination, Path.GetFileName(FilePath));
        WriteNew(path, data);
        CheckWorld(codec.Open(File.ReadAllBytes(path)), Uid);
        return path;
    }

    public IEnumerable<BackupInfo> History()
    {
        if (!Directory.Exists(backups)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(backups, $"W{Uid}_*").OrderDescending())
        {
            var manifest = Path.Combine(dir, "backup.json");
            if (!File.Exists(manifest)) continue;
            var item = JsonSerializer.Deserialize<BackupInfo>(File.ReadAllBytes(manifest));
            if (item != null && item.Uid == Uid && SamePath(item.Target, FilePath))
                yield return item with { Folder = dir };
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public string? Restore(BackupInfo backup)
    {
        if (backup.Uid != Uid || !SamePath(backup.Target, FilePath) ||
            !SamePath(Path.GetDirectoryName(backup.Folder)!, backups)) throw new IOException("還原點不屬於此世界。");
        var data = File.ReadAllBytes(Path.Combine(backup.Folder, Path.GetFileName(FilePath)));
        if (Hash(data) != backup.Before) throw new IOException("備份內容已改變，已取消還原。");
        CheckWorld(codec.Open(data), Uid);
        return Replace(data, "還原前");
    }
    public string? Commit(Pb world) => Replace(Candidate(world), "寫回前");
    private static FileStream Guard(string path, byte[] expected, bool replacing)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("無法安全替換連結檔案，請選實際的存檔。");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, replacing ? FileShare.Read | FileShare.Delete : FileShare.Read);
        try
        {
            if (!SHA256.HashData(stream).AsSpan().SequenceEqual(SHA256.HashData(expected)))
                throw new IOException($"外部已更動 {Path.GetFileName(path)}。請先另存草稿，再重新載入核對。");
            return stream;
        }
        catch { stream.Dispose(); throw; }
    }

    private string? Replace(byte[] next, string action)
    {
        if (Settled) throw new InvalidOperationException("這次操作已提交，請重新開啟世界以核對。");
        if (source.AsSpan().SequenceEqual(next)) return null;
        if (account.Length == 0) throw new IOException("缺少同資料夾的 save.dat。仍可另存世界副本。");
        using var shared = Guard(AccountPath, account, false);
        using var world = Guard(FilePath, source, true);
        var stamp = DateTime.Now;
        string dir = Path.Combine(backups, $"W{Uid}_{stamp:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        WriteNew(Path.Combine(dir, Path.GetFileName(FilePath)), source);
        WriteNew(Path.Combine(dir, "save.dat"), account);
        var info = new BackupInfo(dir, FilePath, Uid, Hash(source), Hash(next), Hash(account), action, stamp);
        WriteNew(Path.Combine(dir, "backup.json"), JsonSerializer.SerializeToUtf8Bytes(info));
        string tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        string previous = tmp + ".previous";
        try
        {
            WriteNew(tmp, next);
            using var check = Guard(FilePath, source, true);
            File.Replace(tmp, FilePath, previous);
            Settled = true;
            if (!File.ReadAllBytes(previous).AsSpan().SequenceEqual(source))
            {
                using var current = Guard(FilePath, next, true);
                File.Replace(previous, FilePath, null);
                throw new IOException("替換期間偵測到外部更新，已恢復外部版本。請重讀。");
            }
            using var verify = Guard(FilePath, next, false);
            CheckWorld(codec.Open(File.ReadAllBytes(FilePath)), Uid);
            File.Delete(previous);
            return dir;
        }
        catch (Exception ex) when (Settled || File.Exists(previous))
        {
            Settled = true;
            throw new IOException($"已進入替換階段，請先重讀核對，勿重送。備份位置 {dir}。{ex.Message}", ex);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
