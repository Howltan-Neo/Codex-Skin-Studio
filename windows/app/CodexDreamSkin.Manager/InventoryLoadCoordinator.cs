namespace CodexDreamSkin.Manager;

// One underlying read serves concurrent consumers. A refresh requested after
// a read starts gets its own later read, while queued refreshes can coalesce.
internal sealed class InventoryLoadCoordinator<T> : IDisposable
{
  private sealed class Flight(bool refresh)
  {
    public bool Refresh { get; } = refresh;
    public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
  }

  private readonly object _sync = new();
  private readonly Func<bool, CancellationToken, Task<T>> _load;
  private readonly CancellationToken _lifetime;
  private Flight? _active;
  private Flight? _queuedRefresh;
  private bool _disposed;

  public InventoryLoadCoordinator(Func<bool, CancellationToken, Task<T>> load, CancellationToken lifetime)
  {
    _load = load;
    _lifetime = lifetime;
  }

  public Task<T> LoadAsync(bool refresh, CancellationToken caller)
  {
    caller.ThrowIfCancellationRequested();
    Flight? start = null;
    Flight selected;
    lock (_sync)
    {
      ObjectDisposedException.ThrowIf(_disposed, this);
      if (_active is null)
      {
        selected = _active = start = new Flight(refresh);
      }
      else if (refresh)
      {
        selected = _queuedRefresh ??= new Flight(true);
      }
      else
      {
        selected = _active;
      }
    }
    if (start is not null) _ = RunAsync(start);
    return selected.Completion.Task.WaitAsync(caller);
  }

  private async Task RunAsync(Flight flight)
  {
    T? result = default;
    Exception? failure = null;
    bool cancelled = false;
    try
    {
      _lifetime.ThrowIfCancellationRequested();
      result = await _load(flight.Refresh, _lifetime).WaitAsync(_lifetime);
      _lifetime.ThrowIfCancellationRequested();
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
    {
      cancelled = true;
    }
    catch (Exception error)
    {
      failure = error;
    }
    Flight? next;
    lock (_sync)
    {
      next = _disposed ? null : _queuedRefresh;
      _active = next;
      _queuedRefresh = null;
    }
    if (cancelled) flight.Completion.TrySetCanceled(_lifetime);
    else if (failure is not null)
    {
      flight.Completion.TrySetException(failure);
      // An individual caller may already have cancelled its independent wait.
      _ = flight.Completion.Task.Exception;
    }
    else flight.Completion.TrySetResult(result!);
    if (next is not null) _ = RunAsync(next);
  }

  public void Dispose()
  {
    Flight? queued;
    lock (_sync)
    {
      if (_disposed) return;
      _disposed = true;
      queued = _queuedRefresh;
      _queuedRefresh = null;
    }
    queued?.Completion.TrySetCanceled();
  }
}
