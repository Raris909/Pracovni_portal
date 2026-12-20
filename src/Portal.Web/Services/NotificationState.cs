namespace Portal.Web.Services;

public sealed class NotificationState
{
    public event Action? Changed;
    public event Action? RemoteChanged;

    public void Sync()
    {
        Refresh();
        RemoteChanged?.Invoke();
    }

    public event Action<Guid?>? Read;

    public void MarkRead(Guid? id)
    {
        Read?.Invoke(id);
        Refresh();
    }

    public void Refresh() => Changed?.Invoke();
}
