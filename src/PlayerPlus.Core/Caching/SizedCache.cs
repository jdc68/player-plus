namespace PlayerPlus.Core.Caching;

public sealed class SizedCache<T>
{
    private readonly Dictionary<string, LinkedListNode<Entry>> map = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> order = new();

    public SizedCache(long budget) => Budget = budget;

    public long Budget { get; set; }

    public long Total { get; private set; }

    public int Count => map.Count;

    public bool Contains(string key) => map.ContainsKey(key);

    // a hit becomes the most recent
    public bool TryGet(string key, out T value)
    {
        if (!map.TryGetValue(key, out var node))
        {
            value = default!;
            return false;
        }
        order.Remove(node);
        order.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public void Add(string key, T value, long size)
    {
        Remove(key);
        map[key] = order.AddFirst(new Entry(key, value, size));
        Total += size;
    }

    public void Remove(string key)
    {
        if (!map.Remove(key, out var node)) return;
        order.Remove(node);
        Total -= node.Value.Size;
    }

    public void Clear()
    {
        map.Clear();
        order.Clear();
        Total = 0;
    }

    // drops the least recent entries until the budget holds; kept keys stay even above it
    public int Trim(IReadOnlyCollection<string> keep)
    {
        var removed = 0;
        var node = order.Last;
        while (Total > Budget && node != null)
        {
            var older = node.Previous;
            if (!keep.Contains(node.Value.Key, StringComparer.OrdinalIgnoreCase))
            {
                Remove(node.Value.Key);
                removed++;
            }
            node = older;
        }
        return removed;
    }

    public long SizeOf(IEnumerable<string> keys) =>
        keys.Distinct(StringComparer.OrdinalIgnoreCase).Sum(k => map.TryGetValue(k, out var n) ? n.Value.Size : 0);

    private sealed record Entry(string Key, T Value, long Size);
}
