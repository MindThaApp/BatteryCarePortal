namespace Portal.Core.Battery;

/// <summary>A message the app gave about the battery (limit reached, unplug, top-up ended, a failed action).</summary>
public sealed record AppMessage(DateTimeOffset Time, string Title, string Text, string Page, bool Warning);

/// <summary>
/// Every battery message, also kept inside the app so it never depends on Windows notifications (switched off, not
/// registered, or not supported). Newest first, at most <see cref="Capacity"/>; the newest shows in a bar until it is
/// closed. Thread-safe; <see cref="Changed"/> is raised on the thread that added or closed a message.
/// </summary>
public sealed class AppMessageLog
{
    public const int Capacity = 20;

    private readonly List<AppMessage> _messages = new();
    private AppMessage? _closed;

    public event Action? Changed;

    public void Add(AppMessage message)
    {
        lock (_messages)
        {
            _messages.Insert(0, message);
            if (_messages.Count > Capacity) _messages.RemoveAt(_messages.Count - 1);
        }
        Changed?.Invoke();
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<AppMessage> Recent
    {
        get { lock (_messages) return _messages.ToArray(); }
    }

    /// <summary>The newest message while its bar is open, or null after the user closed it (until a newer one comes).</summary>
    public AppMessage? Open
    {
        get
        {
            lock (_messages)
            {
                AppMessage? newest = _messages.Count > 0 ? _messages[0] : null;
                return newest is null || ReferenceEquals(newest, _closed) ? null : newest;
            }
        }
    }

    /// <summary>The user closed the bar of <paramref name="message"/>; it stays in <see cref="Recent"/>.</summary>
    public void Close(AppMessage message)
    {
        lock (_messages) _closed = message;
        Changed?.Invoke();
    }
}
