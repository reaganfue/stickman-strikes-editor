using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickmanStrikes;

internal static class Ui
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int length,
        [Out] char[] target, int size, IntPtr reserved, IntPtr sort, IntPtr handle);
    public static string T(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var buffer = new char[value.Length * 2 + 4];
        int count = LCMapStringEx("zh-TW", 0x04000000, value, value.Length, buffer, buffer.Length,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return count > 0 ? new string(buffer, 0, count) : value;
    }
    public static bool Matches(string text, string query) => string.IsNullOrWhiteSpace(query) ||
        T(text).Contains(T(query.Trim()), StringComparison.OrdinalIgnoreCase);

    public static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public static TextBlock Label(string text, double size = 14, string color = "#244153", bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = Ink(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 4, 8, 4) };
    public static TextBlock Note(string text) => Label(text, 13, "#536D7E");
    public static Button Button(string title, Action run, bool primary = false)
    {
        var b = new Button { Content = title, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (primary) { b.Background = Ink("#007B70"); b.Foreground = Brushes.White; b.BorderBrush = b.Background; }
        b.Click += (_, _) => Try(run);
        return b;
    }
    public static void Try(Action run)
    {
        try { run(); }
        catch (Exception ex) { MessageBox.Show(ex.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    public static bool Confirm(string message) => MessageBox.Show(message, "確認操作", MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    public static StackPanel Stack(params UIElement[] nodes)
    {
        var p = new StackPanel();
        foreach (var item in nodes) p.Children.Add(item);
        return p;
    }
    public static WrapPanel Row(params UIElement[] nodes)
    {
        var row = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var item in nodes) row.Children.Add(item);
        return row;
    }
    public static Border Card(params UIElement[] nodes) => new()
    {
        Background = Brushes.White, CornerRadius = new(10), BorderThickness = new(1), BorderBrush = Ink("#DCE6EB"),
        Padding = new(18, 14, 16, 14), Margin = new(0, 0, 6, 12), Child = Stack(nodes)
    };
    public static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    public static string Num(float n) => n.ToString("R", CultureInfo.InvariantCulture);
    public static float ReadNumber(string text, string name, float min = 0, float max = float.MaxValue, bool integer = false)
    {
        if (!float.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out var n) || !float.IsFinite(n) || n < min || n > max ||
            (integer && (n != MathF.Truncate(n) || n > 16_777_216)))
            throw new ArgumentException($"{name} 請輸入有效{(integer ? "整數" : "數值")}，最低 {min}" +
                (max == float.MaxValue ? "。" : $"，最高 {max}。"));
        return n;
    }
}
