using System.Globalization;
using System.IO;
using System.Text;

namespace StickmanStrikes;

internal static class LiveWire
{
    public const string Version = "1";
    public const string Marker = ".stickmanstrikes-live";
    public const string StateFolder = "LiveBridge";
    public const string DataFolder = "IsolatedData";
    public const string Request = "request.txt";
    public const string Response = "response.txt";

    public static Dictionary<string, string> Read(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 65_536)
                throw new InvalidDataException("即時訊息超出長度限制。");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
            {
                int split = line.IndexOf('=');
                if (split < 1 || !values.TryAdd(line.Substring(0, split),
                        Encoding.UTF8.GetString(Convert.FromBase64String(line.Substring(split + 1)))))
                    throw new InvalidDataException("即時訊息格式不正確。");
            }
        }
        catch (FileNotFoundException)
        {
        }
        catch (FormatException error)
        {
            throw new InvalidDataException("即時訊息無法解碼。", error);
        }
        return values;
    }

    public static void Write(string path, Dictionary<string, string> values)
    {
        var output = new StringBuilder();
        foreach (var entry in values)
        {
            output.Append(entry.Key).Append('=')
                .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(entry.Value))).Append('\n');
        }

        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, output.ToString());
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    public static string Value(this Dictionary<string, string> values, string key) =>
        values.TryGetValue(key, out string? value) ? value : "";

    public static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    public static long Integer(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) ? number : 0;

    public static float Factor(this Dictionary<string, string> values, string key, float min, float max)
    {
        if (float.TryParse(values.Value(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            && !float.IsNaN(number) && !float.IsInfinity(number) && number >= min && number <= max)
            return number;
        return 1;
    }

    public static bool Fresh(this Dictionary<string, string> values, long milliseconds)
    {
        long sent = Integer(values.Value("time"));
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return sent >= now - milliseconds && sent <= now + 250;
    }

    public static string Timestamp() =>
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    public static bool Within(string directory, string path)
    {
        string prefix = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string child = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return child.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || child.StartsWith(prefix + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    public static void RequireDirectPath(string path)
    {
        string? current = Path.GetFullPath(path);
        while (current != null)
        {
            if ((Directory.Exists(current) || File.Exists(current))
                && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("隔離資料路徑包含連結或重新分析點。");
            current = Path.GetDirectoryName(current);
        }
    }
}
