namespace LiveryCatalog.App;

/// <summary>Запуск кода в потоке интерфейса из любого потока и ожидание результата.</summary>
public sealed class UiThread
{
    private readonly Control _owner;
    public UiThread(Control owner) { _owner = owner; }

    public Task<T> RunAsync<T>(Func<Task<T>> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Go()
        {
            try { work().ContinueWith(t =>
                {
                    if (t.IsFaulted) tcs.TrySetException(t.Exception!.InnerExceptions);
                    else if (t.IsCanceled) tcs.TrySetCanceled();
                    else tcs.TrySetResult(t.Result);
                }, TaskScheduler.Default); }
            catch (Exception e) { tcs.TrySetException(e); }
        }
        if (_owner.IsDisposed) { tcs.TrySetCanceled(); return tcs.Task; }
        if (_owner.InvokeRequired) { try { _owner.BeginInvoke(Go); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { tcs.TrySetCanceled(); } }
        else Go();
        return tcs.Task;
    }

    public Task RunAsync(Func<Task> work) => RunAsync<bool>(async () => { await work(); return true; });
    public Task<T> Run<T>(Func<T> work) => RunAsync(() => Task.FromResult(work()));
    public Task Run(Action work) => Run<bool>(() => { work(); return true; });
    public void Post(Action work)
    {
        if (_owner.IsDisposed || !_owner.IsHandleCreated) return;
        try { _owner.BeginInvoke(work); } catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }
}
