using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;

namespace StickmanStrikes;

internal sealed record CatalogItem(string Id, string NameTerm, string DescriptionTerm, int Type, int Stack,
    double Weight, int Rare, string Category, string Subcategory);

internal sealed record CatalogGear(int Type, int Subtype, Dictionary<int, float> Properties, string[] RandomEntries);

internal sealed record CatalogPlug(string Id, string NameTerm, int[] Types, int[] Subtypes, int Rare,
    float MainBonus, Dictionary<int, float> Properties, string Unlock);

internal sealed class InventoryCatalog
{
    private static readonly ConcurrentDictionary<string, CatalogSource> Sources = new(StringComparer.OrdinalIgnoreCase);

    private InventoryCatalog()
    {
    }

    private InventoryCatalog(CatalogSource source)
    {
        Translations = source.Translations;
        try
        {
            foreach (var row in source.Table("EquipCfg"))
            {
                if (row.Length < 17) throw new InvalidDataException("裝備圖鑑欄位不完整。");
                Gear.TryAdd(row[0], new(Number(row[1]), Number(row[2]), Properties(row[8]), Cells(row[15])));
            }
            foreach (var row in source.Table("ItemCfg"))
            {
                if (row.Length < 17) throw new InvalidDataException("物品圖鑑欄位不完整。");
                int type = Number(row[5]);
                var (category, subcategory) = Classify(row, type, Gear.GetValueOrDefault(row[0]));
                var item = new CatalogItem(row[0], row[2], row[3], type, Number(row[10]), Value(row[9]),
                    Number(row[11]), category, subcategory);
                if (item.Id.Length != 0 && item.Stack > 0 && item.Weight >= 0) Items.TryAdd(item.Id, item);
            }
            foreach (var row in source.Table("EquipPlugCfg"))
            {
                if (row.Length < 11) throw new InvalidDataException("詞綴圖鑑欄位不完整。");
                Plugs.TryAdd(row[0], new(row[0], row[1], Cells(row[3]).Select(Number).ToArray(),
                    Cells(row[5]).Select(Number).ToArray(), Number(row[4]), Value(row[6]), Properties(row[8]), row[10]));
            }
            foreach (var row in source.Table("TraitCfg"))
                if (row.Length >= 2) Traits.TryAdd(row[0], row[1]);
        }
        catch (Exception error) when (IsCatalogError(error))
        {
            Items.Clear();
            Gear.Clear();
            Plugs.Clear();
            Traits.Clear();
            Error = $"無法讀取本機物品圖鑑。{error.Message}";
            return;
        }
        Error = Items.Count == 0 ? "本機遊戲資料中找不到物品圖鑑。" : "";
    }

    public Dictionary<string, CatalogItem> Items { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, CatalogGear> Gear { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, CatalogPlug> Plugs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Traits { get; } = new(StringComparer.Ordinal);
    private Dictionary<string, (string Traditional, string English)> Translations { get; } = new(StringComparer.Ordinal);
    public string Error { get; private init; } = "";

    public static InventoryCatalog Read(string gameRoot)
    {
        try { return Source(gameRoot).Inventory.Value; }
        catch (Exception error) when (IsCatalogError(error))
        {
            return new InventoryCatalog { Error = "找不到可讀取的本機遊戲資料。請核對遊戲安裝目錄。" };
        }
    }

    public static string[][] GameTextTable(string gameRoot, string table)
    {
        try { return Source(gameRoot).Table(table); }
        catch (Exception error) when (IsCatalogError(error)) { return []; }
    }

    public string Name(string term) => Translations.TryGetValue(term, out var names) && names.Traditional.Length > 0
        ? names.Traditional : Ui.T(term);

    public string English(string term) => Translations.GetValueOrDefault(term).English ?? "";

    public string ItemName(string id)
    {
        if (!Items.TryGetValue(id, out var item)) return Ui.T(id);
        return DisplayName(item.NameTerm, id);
    }

    public string PlugName(string id) => id.Length == 0 ? "無詞綴" : Plugs.TryGetValue(id, out var plug)
        ? DisplayName(plug.NameTerm, id) : Ui.T(id);

    public string DisplayName(string term, string id)
    {
        if (Translations.TryGetValue(term, out var names) && names.Traditional.Length > 0) return names.Traditional;
        int separator = term.IndexOf('_');
        return Ui.T(separator >= 0 ? term[(separator + 1)..] : id);
    }

    private static (string Category, string Subcategory) Classify(string[] row, int type, CatalogGear? gear)
    {
        // ItemCfg can have several shop and usage tags. Prefer a single material or use per item.
        string[] tags = Cells(row[6]);
        switch (type)
        {
            case 0:
                return ("尋寶", row[0] switch
                {
                    var id when id.EndsWith("藏宝图", StringComparison.Ordinal) => "藏寶圖",
                    var id when id.EndsWith("宝箱", StringComparison.Ordinal) => "寶箱",
                    var id when id.EndsWith("钥匙", StringComparison.Ordinal) => "鑰匙",
                    _ => "其他"
                });
            case 1:
                string[] materials = ["矿物", "铸锭", "建材", "织物", "皮革", "零件", "工具", "家具", "抓捕道具",
                    "燃料", "调料", "油类", "书籍"];
                string? tag = materials.FirstOrDefault(tags.Contains);
                return ("材料／雜物", tag != null ? Ui.T(tag) : tags.Contains("炼金药剂提示") ? "煉金材料" : "其他雜物");
            case 2:
                if (row[0].EndsWith("药剂", StringComparison.Ordinal)) return ("消耗品", "藥劑");
                if (tags.Contains("药品")) return ("消耗品", "藥品與繃帶");
                if (tags.Contains("饮品")) return ("消耗品", "飲品");
                if (tags.Contains("食物") || row[14] == "Common/eat") return ("消耗品", "食物");
                return ("消耗品", "其他消耗品");
            case 3 when gear is { Type: 1 }:
                return ("武器", gear.Subtype switch
                {
                    1 => "手斧", 2 => "巨斧", 3 => "弓", 4 => "弩", 5 => "長劍", 6 => "巨劍",
                    7 => "拳套", 8 => "法杖", 9 => "棍棒", 10 => "釘錘", 11 => "巨錘", 12 => "長槍",
                    13 => "盾牌", 14 => "短劍", 15 => "長刀", 16 => "短刀", 17 => "爪刺", _ => "其他武器"
                });
            case 3 when gear is { Type: >= 2 and <= 11 }:
                return (gear.Type <= 8 ? "防具" : "飾品", gear.Type switch
                {
                    2 => "頭部", 3 => "胸甲", 4 => "腿部", 5 => "鞋", 6 => "肩部", 7 => "腰帶",
                    8 => "手部", 9 => "項鍊", 10 => "戒指", _ => "其他飾品"
                });
            case 3: return ("其他裝備", "");
            case 4:
                if (row[13].StartsWith("9:", StringComparison.Ordinal)) return ("書籍／道具", "法術書");
                if (row[2].StartsWith("Trait/", StringComparison.Ordinal)) return ("書籍／道具", "特性書");
                if (tags.Contains("人物传记")) return ("書籍／道具", "人物傳記");
                if (tags.Contains("书籍")) return ("書籍／道具", "屬性書");
                if (row[13].StartsWith("18:", StringComparison.Ordinal)) return ("書籍／道具", "採礦密令與證書");
                return ("書籍／道具", row[13].StartsWith("8:", StringComparison.Ordinal) ? "執照與證書" : "其他道具");
            case 5: return ("背包", "");
            default: return ("其他物品", "");
        }
    }

    internal static int Number(string text) => text.Length == 0 ? 0 : int.Parse(text, CultureInfo.InvariantCulture);
    internal static float Value(string text)
    {
        float result = text.Length == 0 ? 0 : float.Parse(text, CultureInfo.InvariantCulture);
        return float.IsFinite(result) ? result : throw new InvalidDataException("圖鑑包含無效數值。");
    }

    private static Dictionary<int, float> Properties(string text)
    {
        var result = new Dictionary<int, float>();
        foreach (string cell in Cells(text))
        {
            var pair = cell.Split(':');
            if (pair.Length < 2) throw new InvalidDataException("圖鑑屬性的格式不完整。");
            result.TryAdd(Number(pair[0]), Value(pair[1]));
        }
        return result;
    }

    private static string[] Cells(string text) => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static bool IsCatalogError(Exception error) => error is IOException or InvalidDataException
        or UnauthorizedAccessException or FormatException or OverflowException or ArgumentException;

    private static CatalogSource Source(string gameRoot)
    {
        if (string.IsNullOrWhiteSpace(gameRoot)) throw new DirectoryNotFoundException();
        string root = Path.GetFullPath(gameRoot);
        string file = Path.Combine(root, "speak_Data", "resources.assets");
        if (!File.Exists(file)) file = Path.Combine(root, "resources.assets");
        var info = new FileInfo(file);
        long length = info.Length;
        DateTime modified = info.LastWriteTimeUtc;
        return Sources.AddOrUpdate(file, _ => new CatalogSource(file, length, modified), (_, source) =>
            source.Length == length && source.Modified == modified ? source : new CatalogSource(file, length, modified));
    }

    private sealed class CatalogSource
    {
        private const int Chunk = 2 * 1024 * 1024;
        private static readonly UTF8Encoding Utf8 = new(false, true);
        private readonly string file;
        private readonly Lazy<Dictionary<string, long>> offsets;
        private readonly ConcurrentDictionary<string, string[][]> tables = new(StringComparer.Ordinal);
        private readonly Lazy<Dictionary<string, (string Traditional, string English)>> translations;

        public CatalogSource(string file, long length, DateTime modified)
        {
            this.file = file;
            Length = length;
            Modified = modified;
            offsets = new(FindResources);
            translations = new(ReadTranslations);
            Inventory = new(() => new InventoryCatalog(this));
        }

        public long Length { get; }
        public DateTime Modified { get; }
        public Lazy<InventoryCatalog> Inventory { get; }
        public Dictionary<string, (string Traditional, string English)> Translations => translations.Value;

        public string[][] Table(string table) => tables.GetOrAdd(table, name =>
        {
            if (!offsets.Value.TryGetValue(name, out long offset)) return [];
            using var reader = OpenAt(offset);
            string contents = ReadString(reader, maximum: 8 * 1024 * 1024);
            return contents.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(row => row.TrimEnd('\r').Split('|')).Where(row => row.Length > 1).ToArray();
        });

        private Dictionary<string, long> FindResources()
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            // Unity serialized-file v22 uses a big-endian 64-bit offset in the extended header.
            Span<byte> header = stackalloc byte[48];
            stream.ReadExactly(header);
            if (BinaryPrimitives.ReadInt32BigEndian(header[8..]) != 22 || header[16] != 0)
                throw new InvalidDataException("無法辨識此版本的 Unity 資源格式。");
            long position = BinaryPrimitives.ReadInt64BigEndian(header[32..]);
            if (position < header.Length || position >= stream.Length)
                throw new InvalidDataException("Unity 資源檔的資料位置不正確。");

            var result = new Dictionary<string, long>(StringComparer.Ordinal);
            const int overlap = 128;
            var buffer = new byte[Chunk + 2 * overlap];
            long begin = position;
            while (position < stream.Length)
            {
                stream.Position = Math.Max(begin, position - overlap);
                long blockStart = stream.Position;
                int count = (int)Math.Min(buffer.Length, stream.Length - blockStart);
                stream.ReadExactly(buffer.AsSpan(0, count));
                var block = buffer.AsSpan(0, count);
                FindConfigNames(block, blockStart, position, result);
                int language = block.IndexOf("\x0b\0\0\0I2Languages\0"u8);
                if (language >= 0 && ((blockStart + language) & 3) == 0)
                    result.TryAdd("I2Languages", blockStart + language + 16);
                position += Chunk;
            }
            return result;
        }

        private static void FindConfigNames(ReadOnlySpan<byte> block, long blockStart, long position,
            Dictionary<string, long> result)
        {
            int offset = 4;
            while (offset < block.Length)
            {
                int match = block[offset..].IndexOf("Cfg"u8);
                if (match < 0) break;
                int end = offset + match + 3;
                offset = end;
                int start = end - 3;
                while (start > 4 && end - start < 80 && IsNameByte(block[start - 1])) start--;
                int nameLength = end - start;
                long location = blockStart + start;
                if (nameLength <= 3 || (location & 3) != 0 || location < position || location >= position + Chunk
                    || BinaryPrimitives.ReadInt32LittleEndian(block[(start - 4)..]) != nameLength) continue;
                int afterName = start + Align(nameLength);
                if (afterName + 4 > block.Length) continue;
                if (block[end..afterName].IndexOfAnyExcept((byte)0) >= 0) continue;
                int length = BinaryPrimitives.ReadInt32LittleEndian(block[afterName..]);
                if (length <= 0 || length > 8 * 1024 * 1024) continue;
                result.TryAdd(Utf8.GetString(block[start..end]), blockStart + afterName);
            }
        }

        private Dictionary<string, (string Traditional, string English)> ReadTranslations()
        {
            var result = new Dictionary<string, (string Traditional, string English)>(StringComparer.Ordinal);
            if (!offsets.Value.TryGetValue("I2Languages", out long offset)) return result;
            try
            {
                using var reader = OpenAt(offset + 12);
                int count = ReadCount(reader, 50000);
                var entries = new List<(string Term, string[] Languages)>(count);
                for (int index = 0; index < count; index++)
                {
                    string term = ReadString(reader);
                    reader.ReadInt32(); // I2.Loc.eTermType
                    entries.Add((term, ReadStrings(reader)));
                    Skip(reader, Align(ReadCount(reader, 64))); // I2.Loc.TermData.Flags
                    ReadStrings(reader); // touch-specific translations
                }
                Skip(reader, 8); // CaseInsensitiveTerms (aligned) and OnMissingTranslation
                ReadString(reader); // mTerm_AppName
                int languageCount = ReadCount(reader, 64);
                var codes = new string[languageCount];
                for (int index = 0; index < codes.Length; index++)
                {
                    ReadString(reader); // language name
                    codes[index] = ReadString(reader);
                    Skip(reader, 4); // flags (aligned)
                }
                int traditional = Array.IndexOf(codes, "zh-TW");
                int english = Array.IndexOf(codes, "en");
                int simplified = Array.IndexOf(codes, "zh-CN");
                foreach (var (term, langs) in entries)
                {
                    string chinese = At(langs, traditional);
                    if (chinese.Length == 0) chinese = Ui.T(At(langs, simplified));
                    result.TryAdd(term, (chinese, At(langs, english)));
                }
            }
            catch (Exception error) when (IsCatalogError(error))
            {
                result.Clear();
            }
            return result;
        }

        private static string At(string[] values, int index) => index >= 0 && index < values.Length
            ? values[index].Trim('\u200b', ' ', '\r', '\n') : "";

        private BinaryReader OpenAt(long offset)
        {
            var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            stream.Position = offset;
            return new BinaryReader(stream, Utf8);
        }

        private static bool IsNameByte(byte value) => value is >= (byte)'A' and <= (byte)'Z'
            or >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'_';

        private static int Align(int count) => (count + 3) & ~3;

        private static void Skip(BinaryReader reader, int count)
        {
            if (count > reader.BaseStream.Length - reader.BaseStream.Position) throw new EndOfStreamException();
            reader.BaseStream.Position += count;
        }

        private static int ReadCount(BinaryReader reader, int maximum)
        {
            int count = reader.ReadInt32();
            return count >= 0 && count <= maximum ? count : throw new InvalidDataException("Unity 資源的長度不正確。");
        }

        private static string ReadString(BinaryReader reader, int maximum = 128 * 1024)
        {
            int count = ReadCount(reader, maximum);
            byte[] bytes = reader.ReadBytes(count);
            if (bytes.Length != count) throw new EndOfStreamException();
            Skip(reader, Align(count) - count);
            return Utf8.GetString(bytes);
        }

        private static string[] ReadStrings(BinaryReader reader)
        {
            var values = new string[ReadCount(reader, 64)];
            for (int index = 0; index < values.Length; index++) values[index] = ReadString(reader);
            return values;
        }
    }
}
