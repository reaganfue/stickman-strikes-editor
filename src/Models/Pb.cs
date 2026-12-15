using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace StickmanStrikes;

// 保留每一筆原始 wire 資料及順序。只重新編碼被改動的欄位與其容器長度。
internal sealed class Pb
{
    private sealed class Field(int tag, int wire, ReadOnlyMemory<byte> raw, ReadOnlyMemory<byte> payload)
    {
        internal readonly int Tag = tag, Wire = wire;
        internal readonly ReadOnlyMemory<byte> Raw = raw, Payload = payload;
        internal Pb? Child;
    }

    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly List<Field> fields = [];
    private readonly ReadOnlyMemory<byte> original;
    private bool changed;
    public Pb() { }
    public static Pb Parse(byte[] bytes) => new(bytes);
    public Pb Clone() => Parse(Bytes());

    private Pb(ReadOnlyMemory<byte> buffer)
    {
        original = buffer;
        var span = buffer.Span;
        int pos = 0;
        while (pos < span.Length)
        {
            int start = pos;
            ulong key = ReadVar(span, ref pos);
            int tag = checked((int)(key >> 3)), wire = (int)(key & 7);
            if (tag is <= 0 or > 536870911 || fields.Count >= 1_000_000)
                throw new InvalidDataException("存檔欄位編號或數量超出可解析範圍。");
            int data = pos;
            switch (wire)
            {
                case 0: ReadVar(span, ref pos); break;
                case 1: pos += 8; break;
                case 2:
                    int length = checked((int)ReadVar(span, ref pos));
                    data = pos;
                    pos = checked(pos + length);
                    break;
                case 5: pos += 4; break;
                default: throw new InvalidDataException($"不支援的 Protobuf 型別 {wire}。");
            }
            if (pos > span.Length) throw new InvalidDataException($"欄位 {tag} 不完整。");
            fields.Add(new(tag, wire, buffer[start..pos], buffer[data..pos]));
        }
    }

    private static ulong ReadVar(ReadOnlySpan<byte> s, ref int pos)
    {
        ulong result = 0;
        for (int shift = 0; shift <= 63 && pos < s.Length; shift += 7)
        {
            byte b = s[pos++];
            if (shift == 63 && b > 1) break;
            result |= (ulong)(b & 127) << shift;
            if (b < 128) return result;
        }
        throw new InvalidDataException("整數欄位截斷或溢位。");
    }

    private static void WriteVar(Stream stream, ulong value)
    {
        while (value >= 128)
        {
            stream.WriteByte((byte)(value | 128));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static byte[] Var(long value)
    {
        using var s = new MemoryStream(10);
        WriteVar(s, unchecked((ulong)value));
        return s.ToArray();
    }

    private bool Dirty => changed || fields.Any(f => f.Child?.Dirty == true);
    public byte[] Bytes()
    {
        if (!Dirty) return original.ToArray();
        using var stream = new MemoryStream(original.Length);
        foreach (var f in fields)
        {
            if (f.Raw.Length > 0 && f.Child?.Dirty != true)
            {
                stream.Write(f.Raw.Span);
                continue;
            }
            WriteVar(stream, ((ulong)f.Tag << 3) | (uint)f.Wire);
            ReadOnlyMemory<byte> data = f.Child is null ? f.Payload : f.Child.Bytes();
            if (f.Wire == 2) WriteVar(stream, (ulong)data.Length);
            stream.Write(data.Span);
        }
        return stream.ToArray();
    }

    private static Field Check(Field f, int wire) => f.Wire == wire ? f :
        throw new InvalidDataException($"欄位 {f.Tag} 的型別與已知版本不同。");
    private Field? One(int tag, int wire)
    {
        Field? found = null;
        foreach (var f in fields)
        {
            if (f.Tag != tag) continue;
            if (found != null) throw new InvalidDataException($"單值欄位 {tag} 重複，不能安全定位。");
            found = Check(f, wire);
        }
        return found;
    }

    public bool Has(int tag) => fields.Any(f => f.Tag == tag);
    public long Long(int tag)
    {
        if (One(tag, 0) is not { } f) return 0;
        int p = 0;
        return unchecked((long)ReadVar(f.Payload.Span, ref p));
    }
    public int Int(int tag) => unchecked((int)Long(tag));
    public float Float(int tag) => One(tag, 5) is { } f ? BinaryPrimitives.ReadSingleLittleEndian(f.Payload.Span) : 0;
    public string Text(int tag) => One(tag, 2) is { } f ? Utf8.GetString(f.Payload.Span) : "";
    private static Pb Message(Field f) => f.Child ??= new Pb(Check(f, 2).Payload);
    public Pb? Child(int tag) => One(tag, 2) is { } f ? Message(f) : null;
    public Pb Need(int tag) => Child(tag) ?? throw new InvalidDataException($"缺少必要資料欄位 {tag}。");
    public List<Pb> All(int tag) => fields.Where(f => f.Tag == tag).Select(Message).ToList();
    public List<string> Texts(int tag) => fields.Where(f => f.Tag == tag)
        .Select(f => Utf8.GetString(Check(f, 2).Payload.Span)).ToList();

    public List<int> Ints(int tag)
    {
        List<int> values = [];
        foreach (var f in fields.Where(x => x.Tag == tag))
        {
            if (f.Wire != 0) Check(f, 2);
            int p = 0;
            while (p < f.Payload.Length) values.Add(unchecked((int)ReadVar(f.Payload.Span, ref p)));
        }
        return values;
    }

    private void Put(int tag, int wire, byte[] bytes, Pb? child = null, bool append = false)
    {
        if (tag is <= 0 or > 536870911 || child == this) throw new ArgumentException("欄位或子資料無效。");
        var old = append ? null : One(tag, wire);
        if (old != null && child == null && old.Child == null && old.Payload.Span.SequenceEqual(bytes)) return;
        var next = new Field(tag, wire, default, bytes) { Child = child };
        if (old != null) fields[fields.IndexOf(old)] = next;
        else fields.Add(next);
        changed = true;
    }
    public void Set(int tag, int value) => Set(tag, (long)value);
    public void Set(int tag, long value) => Put(tag, 0, Var(value));
    public void Set(int tag, float value)
    {
        if (!float.IsFinite(value)) throw new ArgumentException("數值必須是有限數。");
        var bytes = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        Put(tag, 5, bytes);
    }
    public void Set(int tag, string value) => Put(tag, 2, Utf8.GetBytes(value));
    public void Set(int tag, Pb value) => Put(tag, 2, [], value);
    public void Add(int tag, int value) => Put(tag, 0, Var(value), append: true);
    public void Add(int tag, string value) => Put(tag, 2, Utf8.GetBytes(value), append: true);
    public void Add(int tag, Pb value) => Put(tag, 2, [], value, true);
    public void Remove(int tag) => changed |= fields.RemoveAll(f => f.Tag == tag) > 0;
    public void Remove(int tag, Pb instance)
    {
        int i = fields.FindIndex(f => f.Tag == tag && f.Child == instance);
        if (i < 0) throw new InvalidOperationException("選取的資料已變動，請重選。");
        fields.RemoveAt(i);
        changed = true;
    }
}
