namespace Portal.Core.Tray;

/// <summary>
/// Order and visibility of the tray pop-up tiles. Stored as one string in the settings: tile ids in order,
/// comma separated, a leading '-' marks a hidden tile ("limit,battery,-heat,topup,health").
/// </summary>
public sealed class TrayTileLayout
{
    public const string Battery = "battery";
    public const string Limit = "limit";
    public const string TopUp = "topup";
    public const string Heat = "heat";
    public const string Health = "health";

    public static readonly string[] DefaultOrder = { Battery, Limit, TopUp, Heat, Health };

    private readonly List<(string Id, bool Visible)> _items;

    private TrayTileLayout(List<(string, bool)> items) => _items = items;

    public IReadOnlyList<(string Id, bool Visible)> Items => _items;

    public static TrayTileLayout Default() => Parse(null);

    /// <summary>Unknown and repeated ids are dropped; tiles missing from the text are appended visible.</summary>
    public static TrayTileLayout Parse(string? text)
    {
        var items = new List<(string, bool)>(DefaultOrder.Length);
        ReadOnlySpan<char> remaining = text.AsSpan();
        while (!remaining.IsEmpty && items.Count < DefaultOrder.Length)
        {
            int comma = remaining.IndexOf(',');
            ReadOnlySpan<char> raw = (comma >= 0 ? remaining[..comma] : remaining).Trim();
            remaining = comma >= 0 ? remaining[(comma + 1)..] : ReadOnlySpan<char>.Empty;
            if (raw.IsEmpty) continue;
            bool visible = raw[0] != '-';
            ReadOnlySpan<char> idSpan = raw.TrimStart('-');
            if (idSpan.IsEmpty) continue;
            string? known = FindKnownId(idSpan);
            if (known is null || items.Exists(i => i.Item1 == known)) continue;
            items.Add((known, visible));
        }
        foreach (string id in DefaultOrder)
            if (!items.Exists(i => i.Item1 == id)) items.Add((id, true));
        return new TrayTileLayout(items);
    }

    private static string? FindKnownId(ReadOnlySpan<char> candidate)
    {
        foreach (string id in DefaultOrder)
            if (candidate.Equals(id.AsSpan(), StringComparison.Ordinal)) return id;
        return null;
    }

    public string Serialize() => string.Join(',', _items.Select(i => (i.Visible ? "" : "-") + i.Id));

    public bool IsVisible(string id) => _items.Find(i => i.Id == id).Visible;

    public void SetVisible(string id, bool visible)
    {
        int at = _items.FindIndex(i => i.Id == id);
        if (at >= 0) _items[at] = (id, visible);
    }

    /// <summary>Moves a tile among the tiles in <paramref name="shown"/> (the ones currently on screen); returns false at either end.</summary>
    public bool Move(string id, int direction, IReadOnlyCollection<string> shown)
    {
        int from = _items.FindIndex(i => i.Id == id);
        if (from < 0 || direction == 0) return false;
        int step = direction < 0 ? -1 : 1;
        for (int to = from + step; to >= 0 && to < _items.Count; to += step)
        {
            if (!shown.Contains(_items[to].Id)) continue;
            (string, bool) moving = _items[from];
            _items.RemoveAt(from);
            _items.Insert(to, moving);
            return true;
        }
        return false;
    }
}
