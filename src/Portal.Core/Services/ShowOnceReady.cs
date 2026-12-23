namespace Portal.Core.Services;

/// <summary>
/// Shows something once: at once when it can be shown, otherwise as soon as it can (a window that was never opened has no
/// content to show a dialog over yet). A request is never dropped, and several requests while waiting show it once.
/// </summary>
public sealed class ShowOnceReady(Func<bool> ready, Action show)
{
    public bool Waiting { get; private set; }

    public void Request()
    {
        Waiting = true;
        BecameReady();
    }

    public void BecameReady()
    {
        if (!Waiting || !ready()) return;
        Waiting = false;
        show();
    }
}
