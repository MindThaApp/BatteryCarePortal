namespace Portal.Core.Services;

/// <summary>
/// The block at the network call for one start of the crash library. The library still works through its queue after the
/// user switched reports off, so what is queued is stopped here. Once closed a gate stays closed: every start gets its own.
/// </summary>
public sealed class CrashSendGate
{
    private readonly CancellationTokenSource _closed = new();

    public bool IsOpen => !_closed.IsCancellationRequested;

    /// <summary>From this call on no request starts, and one under way is cancelled. Returns without waiting for either.</summary>
    public void Close() => _ = _closed.CancelAsync();

    public HttpMessageHandler Guard(HttpMessageHandler network) => new Handler(this, network);

    private sealed class Handler(CrashSendGate gate, HttpMessageHandler network) : DelegatingHandler(network)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, gate._closed.Token);
            both.Token.ThrowIfCancellationRequested();
            return await base.SendAsync(request, both.Token).ConfigureAwait(false);
        }
    }
}
