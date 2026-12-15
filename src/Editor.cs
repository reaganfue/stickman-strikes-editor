namespace StickmanStrikes;

internal sealed class Editor
{
    private readonly List<(byte[] Before, string What)> steps = [];
    private readonly Action<string> refresh;
    public SaveStore Store { get; }
    public string GameRoot { get; }
    public Pb World { get; private set; }
    public Pb Team => World.Need(17).Need(4);
    public Pb Bag => Team.Need(8);
    public Dictionary<string,string> State { get; } = new();
    public bool Dirty => steps.Count > 0;
    public string Summary => string.Join(Environment.NewLine, steps.Select((s,i) => $"{i+1}. {s.What}"));
    public int Count => steps.Count;
    public Editor(SaveStore store, string gameRoot, Action<string> onChange)
    {
        Store = store;
        GameRoot = gameRoot;
        World = Pb.Parse(store.Original);
        refresh = onChange;
    }

    public void Apply(string description, Action edit)
    {
        if (Store.Settled) throw new InvalidOperationException("請先重新載入世界。");
        byte[] before = World.Bytes();
        try
        {
            edit();
            byte[] after = World.Bytes();
            if (before.AsSpan().SequenceEqual(after)) { refresh("資料未改變。"); return; }
            World = SaveStore.CheckWorld(after, Store.Uid);
            if (after.AsSpan().SequenceEqual(Store.Original)) steps.Clear();
            else steps.Add((before, description));
        }
        catch (Exception ex)
        {
            World = Pb.Parse(before);
            refresh("未套用，已保留先前草稿。");
            throw new InvalidOperationException(ex.Message, ex);
        }
        refresh("已更新草稿  ·  " + description);
    }
    public void Undo()
    {
        if (!Dirty) return;
        var step = steps[^1];
        steps.RemoveAt(steps.Count - 1);
        World = Pb.Parse(step.Before);
        refresh("已撤銷  ·  " + step.What);
    }
}
