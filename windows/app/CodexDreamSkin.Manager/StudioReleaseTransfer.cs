using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace CodexDreamSkin.Manager;

internal readonly record struct ReleaseTransfer(long Received, double BytesPerSecond, bool Mirror, bool Retrying);

// A change interrupts network reads, never a file write. Each reader resumes
// at its own last committed offset and completed readers stay completed.
internal sealed class ReleaseRouteChoice(bool mirror) : IDisposable
{
  private readonly object _gate = new();
  private CancellationTokenSource _changed = new();
  internal (bool Mirror, CancellationToken Changed) Current
  {
    get { lock (_gate) return (mirror, _changed.Token); }
  }

  internal void Select(bool value)
  {
    CancellationTokenSource old;
    lock (_gate)
    {
      if (value == mirror) return;
      mirror = value;
      old = _changed;
      _changed = new();
    }
    old.Cancel();
    old.Dispose();
  }
  public void Dispose() => _changed.Dispose();
}

internal sealed partial class StudioReleaseClient
{
  private const int ParallelThreshold = 16 * 1024 * 1024;
  private const int Parts = 3;
  private const int Attempts = 3;

  public async Task DownloadAsync(StudioRelease release, string destination, IProgress<int> progress,
    CancellationToken token, bool useMirror = false, IProgress<ReleaseTransfer>? transfer = null,
    ReleaseRouteChoice? choice = null)
  {
    ValidateSize(release.Size);
    if (!Digest.IsMatch(release.Sha256)) throw new InvalidDataException("Invalid installer checksum.");
    var name = FileName(release.Version);
    token.ThrowIfCancellationRequested();
    var created = false;
    try
    {
      await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite,
        FileShare.None, 65536, FileOptions.Asynchronous);
      created = true;
      var meter = new TransferMeter(release.Size, progress, transfer);
      using var fixedRoute = choice == null ? new ReleaseRouteChoice(useMirror) : null;
      var download = new Download(this, release, name, output.SafeFileHandle, meter, choice ?? fixedRoute!);
      try { await download.RunAsync(release.Size >= ParallelThreshold, token).ConfigureAwait(false); }
      catch (RangeUnsupportedException)
      {
        // All range writers have stopped. Some gateways ignore Range or reject
        // it even when the first request worked. Never append a full response.
        token.ThrowIfCancellationRequested();
        output.SetLength(0);
        meter.Reset();
        await download.RunAsync(false, token).ConfigureAwait(false);
      }

      token.ThrowIfCancellationRequested();
      progress.Report(-1);
      output.Position = 0;
      if (output.Length != release.Size || !CryptographicOperations.FixedTimeEquals(
          await SHA256.HashDataAsync(output, token).ConfigureAwait(false), Convert.FromHexString(release.Sha256)))
        throw new InvalidDataException("Installer checksum or size mismatch.");
      token.ThrowIfCancellationRequested();
      progress.Report(100);
    }
    catch { if (created) File.Delete(destination); throw; }
  }

  private sealed class RangeUnsupportedException : Exception;

  private sealed class Download(StudioReleaseClient owner, StudioRelease release, string name,
    SafeFileHandle file, TransferMeter meter, ReleaseRouteChoice choice)
  {
    private enum Route { Web, Api, Mirror }
    private readonly Uri _web = ReleaseAsset(release.Version, name);

    private Route Official => release.InstallerAssetId is > 0 ? Route.Api : Route.Web;

    private Route Next(Route route) => route == Route.Web ? Official : Route.Web;

    internal async Task RunAsync(bool split, CancellationToken token)
    {
      using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
      var selected = choice.Current;
      // The public mirror serves cached whole files much more reliably than
      // several cold byte ranges. Request a range there only when resuming.
      if (selected.Mirror) split = false;
      var initial = selected.Mirror ? Route.Mirror : Official;
      long block = split ? release.Size / Parts : release.Size;
      // The first request doubles as a capability probe. A 200 here is a
      // usable single stream, so don't start other readers until a valid 206.
      Task[] others = [];
      Exception? failure = null;
      async Task Worker(long from, long end, Route route, Uri? resolved, bool first)
      {
        try
        {
          await CopyAsync(from, end, route, resolved, selected.Changed, stop.Token, first && split ? StartOthers : null)
            .ConfigureAwait(false);
        }
        catch (Exception error)
        {
          if (Interlocked.CompareExchange(ref failure, error, null) == null) stop.Cancel();
        }
      }

      void StartOthers(Route route, Uri? resolved)
      {
        others = new Task[Parts - 1];
        for (int i = 1; i < Parts; ++i)
          others[i - 1] = Worker(i * block, i == Parts - 1 ? release.Size - 1 : (i + 1) * block - 1,
            route, resolved, false);
      }

      await Worker(0, block - 1, initial, null, true).ConfigureAwait(false);
      await Task.WhenAll(others).ConfigureAwait(false);
      token.ThrowIfCancellationRequested();
      if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private async Task<HttpResponseMessage> OpenAsync(Route route, Uri? resolved, RangeHeaderValue? range,
      CancellationToken token)
    {
      using var connect = CancellationTokenSource.CreateLinkedTokenSource(token);
      connect.CancelAfter(owner._connectBudget);
      if (route == Route.Mirror)
        return await owner.MirrorAsync(release.Version, name, range, connect.Token).ConfigureAwait(false);
      // The resolved CDN URL is reused only for sibling requests in this
      // download. A reconnect always starts at an official release endpoint.
      var uri = resolved ?? (route == Route.Api ? ApiAsset(release.InstallerAssetId!.Value) : _web);
      return await owner.SendAsync(HttpMethod.Get, uri, connect.Token, range: range).ConfigureAwait(false);
    }

    private async Task CopyAsync(long from, long end, Route route, Uri? resolved, CancellationToken changed, CancellationToken token,
      Action<Route, Uri?>? startOthers)
    {
      var offset = from;
      var buffer = new byte[65536];
      for (int attempt = 0; ; attempt++)
      {
        token.ThrowIfCancellationRequested();
        var selection = choice.Current;
        if (changed != selection.Changed)
        {
          changed = selection.Changed;
          route = selection.Mirror ? Route.Mirror : Official;
          if (selection.Mirror && startOthers != null)
          {
            // The user switched while the first official connection was pending.
            startOthers = null;
            end = release.Size - 1;
          }
          resolved = null;
          attempt = 0;
        }
        using var network = CancellationTokenSource.CreateLinkedTokenSource(token, changed);
        var range = offset == 0 && end == release.Size - 1 ? null : new RangeHeaderValue(offset, end);
        try
        {
          using var response = await OpenAsync(route, resolved, range, network.Token).ConfigureAwait(false);
          if (range != null && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            throw new RangeUnsupportedException();
          response.EnsureSuccessStatusCode();
          var headers = response.Content.Headers;
          if (headers.ContentEncoding.Any(value => !value.Equals("identity", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Encoded installer response.");
          if (response.StatusCode == HttpStatusCode.PartialContent)
          {
            var part = headers.ContentRange;
            if (range == null || part == null || !part.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase)
                || part.From != offset || part.To != end || part.Length != release.Size)
              throw new InvalidDataException("Invalid installer byte range.");
          }
          else if (response.StatusCode == HttpStatusCode.OK && headers.ContentRange == null)
          {
            if (from != 0 || (startOthers == null && end != release.Size - 1)) throw new RangeUnsupportedException();
            if (offset != 0) meter.Reset();
            offset = 0;
            end = release.Size - 1;
            startOthers = null;
          }
          else throw new InvalidDataException("Unexpected installer response.");
          if (headers.ContentLength is long length && length != end - offset + 1)
            throw new InvalidDataException("Installer size does not match.");
          startOthers?.Invoke(route, response.RequestMessage?.RequestUri);
          startOthers = null;

          using var idle = CancellationTokenSource.CreateLinkedTokenSource(network.Token);
          idle.CancelAfter(owner._idleBudget);
          await using var input = await NetworkStreamAsync(response, idle.Token).ConfigureAwait(false);
          while (true)
          {
            idle.CancelAfter(owner._idleBudget);
            int count = await ReadNetworkAsync(input, buffer, idle.Token).ConfigureAwait(false);
            if (count == 0) throw new HttpRequestException("Incomplete download.");
            if (count > end - offset + 1) throw new InvalidDataException("Installer exceeds expected size.");
            if (count == end - offset + 1 && headers.ContentLength == null)
            {
              // Require EOF on chunked responses. Keep the final block
              // uncommitted so even a lost terminator can be retried.
              idle.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(2000, owner._idleBudget.TotalMilliseconds)));
              if (await ReadNetworkAsync(input, new byte[1], idle.Token).ConfigureAwait(false) != 0)
                throw new InvalidDataException("Trailing installer data.");
            }
            await RandomAccess.WriteAsync(file, buffer.AsMemory(0, count), offset, token).ConfigureAwait(false);
            offset += count;
            meter.Add(count, route == Route.Mirror);
            if (offset > end) return;
          }
        }
        catch (Exception error) when (IsTransportError(error, token) && changed.IsCancellationRequested && offset <= end)
        {
          // Route changes are explicit user actions, not failed attempts.
          continue;
        }
        catch (Exception error) when (IsTransportError(error, token) && offset <= end && attempt + 1 < Attempts)
        {
          route = Next(route);
          resolved = null;
          meter.Retry(route == Route.Mirror);
          if (attempt > 0) await Task.Delay(400, token).ConfigureAwait(false);
        }
      }
    }
  }

  private sealed class TransferMeter(long size, IProgress<int> progress, IProgress<ReleaseTransfer>? details)
  {
    private readonly Stopwatch _window = Stopwatch.StartNew();
    private long _received, _previous;
    private double _speed;
    internal void Reset()
    {
      _received = _previous = 0;
      _speed = 0;
      _window.Restart();
      progress.Report(0);
    }
    internal void Retry(bool mirror)
    {
      lock (_window) details?.Report(new(_received, 0, mirror, true));
    }
    internal void Add(int count, bool mirror)
    {
      lock (_window)
      {
        _received += count;
        if (_received != count && _window.ElapsedMilliseconds < 250 && _received != size) return;
        if (_window.ElapsedMilliseconds >= 250)
        {
          var rate = (_received - _previous) / _window.Elapsed.TotalSeconds;
          _speed = _speed == 0 ? rate : .65 * _speed + .35 * rate;
          _previous = _received;
          _window.Restart();
        }
        progress.Report((int)Math.Min(99, _received * 100 / size));
        details?.Report(new(_received, _speed, mirror, false));
      }
    }
  }
}
