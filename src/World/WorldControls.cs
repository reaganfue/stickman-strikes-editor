using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StickmanStrikes;

internal static partial class WorldPages
{
    private static StackPanel Page(string summary)
    {
        var panel = Section();
        panel.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(Label(summary, muted: true));
        return panel;
    }

    private static StackPanel Section() => new();

    private static Border Frame(UIElement content) => new()
    {
        Child = content,
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        Background = Brushes.White,
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(14),
        VerticalAlignment = VerticalAlignment.Top
    };

    private static TextBlock Label(string text, bool bold = false, bool muted = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        Foreground = muted ? Muted : Ink,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0, 4, 0, 4)
    };

    private static TextBlock Title(string text, int size = 20)
    {
        TextBlock title = Label(text, bold: true);
        title.FontSize = size;
        return title;
    }

    private static Button Button(string text, Action clicked)
    {
        var button = new Button
        {
            Content = text,
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(11, 5, 11, 5),
            Margin = new Thickness(0, 5, 8, 4),
            Background = Canvas,
            Foreground = Ink,
            BorderBrush = Line
        };
        button.Click += (_, _) => Ui.Try(clicked);
        return button;
    }

    private static void AddTextList(StackPanel view, string name, IEnumerable<string> source)
    {
        string[] entries = source.ToArray();
        if (entries.Length == 0)
            return;
        var list = new ListBox
        {
            ItemsSource = entries,
            MaxHeight = 240
        };
        view.Children.Add(new Expander
        {
            Header = $"{name}（{entries.Length}）",
            Content = list,
            Margin = new Thickness(0, 8, 0, 3)
        });
    }

    private static void NumberForm(Editor e, StackPanel view, string title, string target, params Field[] fields)
    {
        var form = Section();
        form.Children.Add(Label(title, bold: true));
        var inputs = new List<(Field Field, TextBox Box)>();
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        AddRow(Label("項目", muted: true), Label("原值", muted: true), Label("新值", muted: true));
        foreach (Field field in fields)
        {
            var input = new TextBox
            {
                Text = field.Original,
                ToolTip = field.Label,
                Padding = new Thickness(5),
                Margin = new Thickness(0, 2, 0, 2)
            };
            inputs.Add((field, input));
            AddRow(Label(field.Label), Label(field.Original), input);
        }
        form.Children.Add(layout);
        var summary = Label("變更只會加入目前草稿。", muted: true);
        form.Children.Add(summary);
        IEnumerable<(Field Field, TextBox Box)> Changes() =>
            inputs.Where(item => item.Box.Text.Trim() != item.Field.Original);
        var apply = Button("套用至草稿", () =>
        {
            var changes = Changes().ToArray();
            if (changes.Length == 0)
                return;
            e.Apply($"{target} · {Describe(changes)}", () =>
            {
                Action?[] edits = changes.Select(item => item.Field.Parse(item.Box.Text.Trim())).ToArray();
                foreach (Action? edit in edits)
                    edit?.Invoke();
            });
        });
        apply.IsEnabled = false;
        foreach (var item in inputs)
            item.Box.TextChanged += (_, _) =>
            {
                var changes = Changes().ToArray();
                apply.IsEnabled = changes.Length != 0;
                summary.Text = changes.Length == 0 ? "變更只會加入目前草稿。" : Describe(changes);
            };
        form.Children.Add(apply);
        Border frame = Frame(form);
        frame.Margin = new Thickness(0, 8, 0, 3);
        view.Children.Add(frame);

        void AddRow(UIElement name, UIElement original, UIElement updated)
        {
            int row = layout.RowDefinitions.Count;
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(name, row);
            Grid.SetRow(original, row);
            Grid.SetRow(updated, row);
            Grid.SetColumn(original, 1);
            Grid.SetColumn(updated, 2);
            layout.Children.Add(name);
            layout.Children.Add(original);
            layout.Children.Add(updated);
        }
    }

    private static string Describe(IEnumerable<(Field Field, TextBox Box)> changes) =>
        string.Join("、", changes.Select(item => $"{item.Field.Label} {item.Field.Original} → {item.Box.Text.Trim()}"));

    private static Field MapFloat(Pb map, int field, int key, string label, float min, float max) =>
        FloatField(label, WorldRules.IntEntry(map, field, key)?.Float(2) ?? 0, min, max,
            value => WorldRules.SetIntMapFloat(map, field, key, value));

    private static Field FloatField(Pb node, int field, string label, float min, float max) =>
        FloatField(label, node.Float(field), min, max, value => node.Set(field, value));

    private static Field FloatField(string label, float old, float min, float max, Action<float> edit) =>
        new(label, Fmt(old), text =>
        {
            WorldRules.Require(float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                float.IsFinite(value) && value >= min && value <= max,
                $"{label}須為 {Fmt(min)} 至 {Fmt(max)} 的數字。");
            return value == old ? null : () => edit(value);
        });

    private static Field IntField(Pb node, int field, string label, int min, int max) =>
        new(label, Fmt(node.Int(field)), text =>
        {
            int value = ParseInt(text, label, min, max);
            return value == node.Int(field) ? null : () => node.Set(field, value);
        });

    private static Field LongField(string label, long old, long min, long max, Action<long> edit) =>
        new(label, Fmt(old), text =>
        {
            WorldRules.Require(long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) &&
                value >= min && value <= max, $"{label}須為 {Fmt(min)} 至 {Fmt(max)} 的整數。");
            return value == old ? null : () => edit(value);
        });

    private static int ParseInt(string text, string label, int min, int max)
    {
        WorldRules.Require(int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) &&
            value >= min && value <= max, $"{label}須為 {Fmt(min)} 至 {Fmt(max)} 的整數。");
        return value;
    }

    private static string Fmt(float value) => value.ToString("G", CultureInfo.InvariantCulture);
    private static string Fmt(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Fmt(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Display(string value) => value.Length == 0 ? "—" : Ui.T(value);
    private static string DisplayId(int value) => value == 0 ? "—" : Fmt(value);

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
