using CodexDreamSkin.Manager;
using System.Collections.Concurrent;

internal static class InventoryLoadCoordinatorTests
{
  public static async Task RunAsync()
  {
    using var lifetime = new CancellationTokenSource();
    var started = new ConcurrentQueue<(bool Refresh, TaskCompletionSource<int> Result)>();
    using var signal = new SemaphoreSlim(0);
    using var coordinator = new InventoryLoadCoordinator<int>((refresh, token) =>
    {
      var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
      started.Enqueue((refresh, source));
      signal.Release();
      return source.Task.WaitAsync(token);
    }, lifetime.Token);

    async Task<(bool Refresh, TaskCompletionSource<int> Result)> NextFlight()
    {
      await signal.WaitAsync(TimeSpan.FromSeconds(5));
      if (!started.TryDequeue(out var flight)) throw new Exception("inventory load did not start");
      return flight;
    }
    static void Check(bool condition, string reason)
    {
      if (!condition) throw new Exception(reason);
    }

    using var oneCaller = new CancellationTokenSource();
    var first = coordinator.LoadAsync(false, oneCaller.Token);
    var firstFlight = await NextFlight();
    var second = coordinator.LoadAsync(false, default);
    var forced = coordinator.LoadAsync(true, default);
    var sameForce = coordinator.LoadAsync(true, default);
    oneCaller.Cancel();
    try { await first; throw new Exception("cancelled waiter completed"); }
    catch (OperationCanceledException) { }
    Check(!second.IsCompleted && !forced.IsCompleted && !sameForce.IsCompleted, "one cancelled caller does not stop other callers");
    firstFlight.Result.SetResult(1);
    Check(await second == 1, "ordinary concurrent requests share one inventory read");
    var forcedFlight = await NextFlight();
    Check(forcedFlight.Refresh, "refresh requested during a scan starts a later forced scan");
    var laterForce = coordinator.LoadAsync(true, default);
    forcedFlight.Result.SetResult(2);
    Check(await forced == 2 && await sameForce == 2, "refreshes queued before the forced read starts coalesce");
    var laterFlight = await NextFlight();
    Check(laterFlight.Refresh && !laterForce.IsCompleted, "a refresh requested during a forced read gets a new read");
    laterFlight.Result.SetResult(3);
    Check(await laterForce == 3, "later refresh receives its own result");

    var failed = coordinator.LoadAsync(false, default);
    var failedFlight = await NextFlight();
    var afterFailure = coordinator.LoadAsync(true, default);
    failedFlight.Result.SetException(new IOException("fixture error"));
    try { await failed; throw new Exception("read error was hidden"); }
    catch (IOException) { }
    var recoveryFlight = await NextFlight();
    recoveryFlight.Result.SetResult(4);
    Check(await afterFailure == 4, "a queued refresh runs after a failed read");

    var active = coordinator.LoadAsync(false, default);
    var activeFlight = await NextFlight();
    var queued = coordinator.LoadAsync(true, default);
    lifetime.Cancel();
    coordinator.Dispose();
    try { await queued; throw new Exception("queued read outlived disposal"); }
    catch (OperationCanceledException) { }
    try { await active; throw new Exception("active read outlived lifetime"); }
    catch (OperationCanceledException) { }
    activeFlight.Result.TrySetResult(5);
    try { _ = coordinator.LoadAsync(false, default); throw new Exception("disposed coordinator accepted a request"); }
    catch (ObjectDisposedException) { }
    Console.WriteLine("PASS inventory single-flight, independent cancellation, refresh ordering and shutdown");
  }
}
