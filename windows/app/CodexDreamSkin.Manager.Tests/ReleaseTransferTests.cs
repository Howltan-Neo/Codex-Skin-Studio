using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CodexDreamSkin.Manager;

internal static class ReleaseTransferTests
{
  internal static async Task RunAsync()
  {
    var dir = Path.Combine(Path.GetTempPath(), "studio-transfer-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
      var large = Fixture(16 * 1024 * 1024 + 123);
      var small = Fixture(128 * 1024 + 31);
      await ParallelRanges(dir, large);
      await IgnoredInitialRange(dir, large);
      await RangeRejected(dir, large);
      await PreselectedRoute(dir, small);
      await SwitchBeforeHeaders(dir, large);
      await Resume(dir, small, false, false);
      await Resume(dir, small, true, false);
      await Resume(dir, small, false, true);
      await InvalidRange(dir, small);
      await ChunkedTermination(dir, small);
      await FailureAndCancellation(dir, small);
      await Mirror(dir, small);
      await MirrorWholeFile(dir, large);
      await StalledTransfer(dir, small, switchRoute: false);
      await StalledTransfer(dir, small, switchRoute: true);
      await MirrorTamper(dir, small);
      await ReleaseSources();
      await ConnectionRecovery();
      Console.WriteLine("PASS update routes, timeouts, ranges, switching, cancellation and integrity checks");
    }
    finally { Directory.Delete(dir, true); }
  }

  private static async Task ParallelRanges(string dir, byte[] data)
  {
    var ranges = new ConcurrentBag<(long Start, long End)>();
    var active = 0; var maxActive = 0;
    using var handler = new Handler(async (request, token) =>
    {
      var range = SingleRange(request, data.Length);
      Check(range.HasValue && range.Value.End.HasValue, "large transfer uses closed ranges");
      var (start, end) = (range!.Value.Start, range.Value.End!.Value);
      ranges.Add((start, end));
      var now = Interlocked.Increment(ref active);
      int observed;
      do { observed = maxActive; if (observed >= now) break; }
      while (Interlocked.CompareExchange(ref maxActive, now, observed) != observed);
      try { await Task.Delay(30, token); return Partial(data, start, end); }
      finally { Interlocked.Decrement(ref active); }
    });
    await Download(handler, data, Path.Combine(dir, "parallel"));
    var sorted = ranges.OrderBy(x => x.Start).ToArray();
    Check(sorted.Length > 1 && sorted.Length <= 32 && maxActive > 1, "bounded parallel requests");
    long next = 0;
    foreach (var range in sorted) { Check(range.Start == next && range.End >= range.Start, "ranges cover without overlap"); next = range.End + 1; }
    Check(next == data.Length, "ranges cover entire file");
  }

  private static async Task IgnoredInitialRange(string dir, byte[] data)
  {
    var calls = 0;
    using var handler = new Handler((request, _) =>
    {
      Interlocked.Increment(ref calls);
      Check(SingleRange(request, data.Length).HasValue, "large first request has range");
      return Task.FromResult(Full(data));
    });
    await Download(handler, data, Path.Combine(dir, "ignored-initial"));
    Check(calls == 1, "ignored initial range uses one response");
  }

  private static async Task RangeRejected(string dir, byte[] data)
  {
    var calls = 0;
    using var handler = new Handler((request, _) =>
    {
      var range = SingleRange(request, data.Length);
      if (++calls == 1 && range != null)
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
      Check(calls == 2 && range == null, "retry whole file after 416");
      return Task.FromResult(Full(data));
    });
    await Download(handler, data, Path.Combine(dir, "rejected-range"));
    Check(calls == 2, "one full retry after 416");
  }

  private static async Task PreselectedRoute(string dir, byte[] data)
  {
    // The dialog passes a live route choice, not the fixed useMirror argument.
    // A successful first request must never probe the unselected service.
    var release = new StudioRelease(new Version(9, 8, 7), "", data.Length,
      Convert.ToHexString(SHA256.HashData(data))) { InstallerAssetId = 123 };
    foreach (var mirror in new[] { false, true })
    {
      using var choice = new ReleaseRouteChoice(mirror);
      var requests = new ConcurrentQueue<string>();
      using var client = new StudioReleaseClient(new Handler((request, _) =>
      {
        requests.Enqueue(request.RequestUri!.Host);
        return Task.FromResult(Full(data));
      }));
      await client.DownloadAsync(release, Path.Combine(dir, $"preselected-{mirror}"), new Progress<int>(),
        CancellationToken.None, choice: choice);
      Check(requests.SequenceEqual([mirror ? "gh-proxy.com" : "api.github.com"]), "preselected route only");
    }
  }

  private static async Task SwitchBeforeHeaders(string dir, byte[] data)
  {
    using var choice = new ReleaseRouteChoice(false);
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    using var handler = new Handler(async (request, token) =>
    {
      if (request.RequestUri!.Host != "gh-proxy.com")
      {
        started.TrySetResult();
        await Task.Delay(Timeout.Infinite, token);
      }
      Check(request.Headers.Range == null, "switch before byte zero should request a whole file from mirror");
      return Full(data);
    });
    var path = Path.Combine(dir, "switch-connecting");
    using var client = new StudioReleaseClient(handler);
    var release = new StudioRelease(new Version(9, 8, 7), "", data.Length, Convert.ToHexString(SHA256.HashData(data)));
    var transfer = client.DownloadAsync(release, path, new Progress<int>(), deadline.Token, choice: choice);
    await started.Task.WaitAsync(deadline.Token);
    choice.Select(true);
    await transfer;
    Check(File.ReadAllBytes(path).SequenceEqual(data), "switch during pending connection");
  }

  private static async Task Resume(string dir, byte[] data, bool shortRead, bool ignoreRange)
  {
    var calls = 0;
    using var handler = new Handler((request, _) =>
    {
      var call = Interlocked.Increment(ref calls);
      var range = SingleRange(request, data.Length);
      if (call == 1)
      {
        Check(!range.HasValue, "small transfer starts without range");
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedStream(data, data.Length / 3, shortRead)) };
        response.Content.Headers.ContentLength = data.Length;
        return Task.FromResult(response);
      }
      Check(call <= 8 && range.HasValue && range.Value.Start > 0 && range.Value.Start < data.Length, "resume from written offset");
      return Task.FromResult(ignoreRange ? Full(data) : Partial(data, range!.Value.Start, range.Value.End ?? data.Length - 1));
    });
    await Download(handler, data, Path.Combine(dir, $"resume-{shortRead}-{ignoreRange}"));
    Check(calls >= 2, "interrupted transfer retried");
  }

  private static async Task ChunkedTermination(string dir, byte[] data)
  {
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    int calls = 0;
    using var handler = new Handler((request, _) =>
    {
      if (++calls == 1)
      {
        var body = new StreamContent(new LostTerminator(data));
        body.Headers.ContentLength = null;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
      }
      var range = SingleRange(request, data.Length);
      Check(range?.Start == 131072 && range?.End == data.Length - 1, "retry final uncommitted block");
      return Task.FromResult(Partial(data, 131072, data.Length - 1));
    });
    using var client = new StudioReleaseClient(handler, idleBudget: TimeSpan.FromMilliseconds(120));
    var path = Path.Combine(dir, "chunked");
    var release = new StudioRelease(new Version(9, 8, 7), "", data.Length, Convert.ToHexString(SHA256.HashData(data)));
    await client.DownloadAsync(release, path, new Progress<int>(), deadline.Token);
    Check(calls == 2 && File.ReadAllBytes(path).SequenceEqual(data), "missing chunk terminator recovered");

    using var extra = new Handler((_, _) =>
    {
      var body = new StreamContent(new MemoryStream([.. data, 1]));
      body.Headers.ContentLength = null;
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
    });
    await Fails<InvalidDataException>(() => Download(extra, data, path + "-extra"), "extra data without length");
    Check(!File.Exists(path + "-extra"), "reject oversized chunked installer");
  }

  private sealed class LostTerminator(byte[] data) : MemoryStream(data)
  {
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
      if (Position == Length) await Task.Delay(Timeout.Infinite, token);
      return await base.ReadAsync(buffer, token);
    }
  }

  private static async Task InvalidRange(string dir, byte[] data)
  {
    var calls = 0; var file = Path.Combine(dir, "invalid-range");
    using var handler = new Handler((request, _) =>
    {
      if (Interlocked.Increment(ref calls) == 1)
      {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new InterruptedStream(data, data.Length / 3, false)) };
        response.Content.Headers.ContentLength = data.Length;
        return Task.FromResult(response);
      }
      var range = SingleRange(request, data.Length);
      Check(range.HasValue, "invalid range fixture expects resume");
      var result = Partial(data, range!.Value.Start, data.Length - 1);
      result.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, data.Length - 1, data.Length);
      return Task.FromResult(result);
    });
    await Fails<InvalidDataException>(() => Download(handler, data, file), "invalid Content-Range");
    Check(!File.Exists(file), "invalid range leaves no installer");
  }

  private static async Task FailureAndCancellation(string dir, byte[] data)
  {
    var file = Path.Combine(dir, "failure");
    using var handler = new Handler((_, _) => throw new HttpRequestException("fixture network failure"));
    await Fails<HttpRequestException>(() => Download(handler, data, file), "network failure");
    Check(!File.Exists(file), "failure leaves no installer");
    using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
    await Fails<OperationCanceledException>(() => Download(handler, data, file, token: cancelled.Token), "cancellation");
    Check(!File.Exists(file), "cancellation leaves no installer");
  }

  private static async Task Mirror(string dir, byte[] data)
  {
    var urls = new ConcurrentQueue<Uri>();
    using var fallback = new Handler((request, _) =>
    {
      var uri = request.RequestUri!; urls.Enqueue(uri);
      Check(!request.Headers.Contains("Authorization"), "no authorization on download");
      if (uri.Host == "gh-proxy.com") throw new HttpRequestException("fixture mirror failure");
      Check(uri.Host == "github.com" || uri.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal), "fallback stays official");
      return Task.FromResult(Full(data));
    });
    await Download(fallback, data, Path.Combine(dir, "mirror-fallback"), mirror: true);
    var visited = urls.ToArray();
    Check(visited.Length >= 2 && visited[0].AbsoluteUri.StartsWith("https://gh-proxy.com/https://github.com/", StringComparison.Ordinal), "mirror first and official fallback");

    var redirectCalls = 0; var untrustedVisited = false; var file = Path.Combine(dir, "mirror-redirect");
    using var redirect = new Handler((request, _) =>
    {
      Interlocked.Increment(ref redirectCalls);
      if (request.RequestUri!.Host == "evil.test") untrustedVisited = true;
      if (request.RequestUri.Host == "gh-proxy.com")
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://evil.test/steal") } });
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
    });
    await Fails<HttpRequestException>(() => Download(redirect, data, file, mirror: true), "untrusted mirror redirect");
    Check(redirectCalls > 0 && !untrustedVisited && !File.Exists(file), "untrusted redirect is not followed and leaves no installer");
  }

  private static async Task MirrorWholeFile(string dir, byte[] data)
  {
    using var handler = new Handler((request, _) =>
    {
      Check(request.RequestUri!.Host == "gh-proxy.com" && request.Headers.Range == null,
        "mirror starts with a cacheable whole file");
      return Task.FromResult(Full(data));
    });
    await Download(handler, data, Path.Combine(dir, "mirror-whole"), mirror: true);
  }

  private static async Task StalledTransfer(string dir, byte[] data, bool switchRoute)
  {
    var path = Path.Combine(dir, switchRoute ? "switch" : "timeout");
    using var choice = new ReleaseRouteChoice(false);
    var stalled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var calls = 0;
    using var handler = new Handler((request, _) =>
    {
      var uri = request.RequestUri!;
      if (++calls == 1)
      {
        Check(uri.Host == "api.github.com" && uri.AbsolutePath.EndsWith("/assets/123") &&
          request.Headers.Accept.Single().MediaType == "application/octet-stream", "official binary API");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
          { Headers = { Location = new Uri("https://release-assets.githubusercontent.com/file?secret=fixture") } });
      }
      if (calls == 2)
      {
        Check(uri.Host == "release-assets.githubusercontent.com", "approved redirect");
        var body = new StreamContent(new StallAfterBlock(data, stalled));
        body.Headers.ContentLength = data.Length;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = body });
      }
      Check(calls == 3 && uri.Query.Length == 0 &&
        uri.Host == (switchRoute ? "gh-proxy.com" : "github.com"), "route change discards signed address");
      var range = SingleRange(request, data.Length);
      Check(range?.Start == 4096 && range?.End == data.Length - 1, "resume exactly at last committed byte");
      return Task.FromResult(Partial(data, 4096, data.Length - 1));
    });
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    using var client = new StudioReleaseClient(handler,
      idleBudget: switchRoute ? TimeSpan.FromSeconds(15) : TimeSpan.FromMilliseconds(100));
    var release = new StudioRelease(new Version(9, 8, 7), "", data.Length,
      Convert.ToHexString(SHA256.HashData(data))) { InstallerAssetId = 123 };
    var transfer = client.DownloadAsync(release, path, new Progress<int>(), deadline.Token, choice: choice);
    await stalled.Task.WaitAsync(deadline.Token);
    if (switchRoute) choice.Select(true);
    await transfer;
    Check(calls == 3 && File.ReadAllBytes(path).SequenceEqual(data), "stalled download restored");
  }

  private static async Task MirrorTamper(string dir, byte[] data)
  {
    var path = Path.Combine(dir, "tampered");
    var altered = data.ToArray();
    altered[^1] ^= 1;
    using var handler = new Handler((_, _) => Task.FromResult(Full(altered)));
    try { await Download(handler, data, path, mirror: true); throw new Exception("Accepted modified mirror bytes."); }
    catch (InvalidDataException) { Check(!File.Exists(path), "same-length tampering is rejected"); }
  }

  private static async Task ConnectionRecovery()
  {
    int calls = 0;
    using var handler = new Handler(async (request, token) =>
    {
      var uri = request.RequestUri!;
      if (++calls == 1) await Task.Delay(Timeout.Infinite, token);
      if (calls == 2)
      {
        Check(uri.Host == "github.com" && request.Method == HttpMethod.Head, "timeout falls back to official web");
        throw new HttpRequestException("web unavailable");
      }
      Check(calls == 3 && uri.Host == "api.github.com", "temporary outage retried once");
      return new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent("""{"draft":false,"prerelease":false,"tag_name":"v9.8.7"}""") };
    });
    using var client = new StudioReleaseClient(handler, connectBudget: TimeSpan.FromMilliseconds(150));
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
    var current = new Version(9, 8, 7);
    Check(await client.CheckAsync(current, deadline.Token, true) == null && calls == 3, "official metadata recovery");
  }

  private static async Task ReleaseSources()
  {
    const string name = "CodexSkinStudio-Setup-v9.8.7.exe";
    var hash = new string('b', 64);
    var sums = System.Text.Encoding.UTF8.GetBytes(hash + "  " + name + "\n");
    var json = System.Text.Json.JsonSerializer.Serialize(new
    {
      tag_name = "v9.8.7", draft = false, prerelease = false,
      assets = new[] { new { name, id = 123, size = 200, digest = "sha256:" + hash },
        new { name = "SHA256SUMS.txt", id = 124, size = sums.Length,
          digest = "sha256:" + Convert.ToHexString(SHA256.HashData(sums)) } }
    });
    int mirrors = 0, checks = 0;
    bool blocked = false, tamper = false;
    using var handler = new Handler((request, _) =>
    {
      var uri = request.RequestUri!;
      if (uri.Host == "api.github.com" && uri.AbsolutePath.EndsWith("/latest"))
      {
        checks++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
      }
      if (uri.Host == "gh-proxy.com")
      {
        mirrors++;
        Check(uri.AbsolutePath.EndsWith("/SHA256SUMS.txt") && uri.Query.Length == 0, "only checksum file on mirror");
        // A newline preserves the installer checksum but violates the API's manifest digest.
        return Task.FromResult(Full(tamper ? [.. sums, 10] : sums));
      }
      if (blocked) throw new HttpRequestException("fixture unavailable");
      Check(uri.Host == "api.github.com" && uri.AbsolutePath.EndsWith("/assets/124"), "checksum via API");
      return Task.FromResult(Full(sums));
    });
    using var client = new StudioReleaseClient(handler);
    var current = new Version(9, 8, 6);
    Check((await client.CheckAsync(current, default))?.InstallerAssetId == 123, "installer ID from official metadata");
    blocked = true;
    try { await client.CheckAsync(current, default); throw new Exception("Missing official checksum accepted"); }
    catch (ChecksumUnavailableException) { Check(mirrors == 0, "no unsolicited mirror requests"); }
    Check((await client.CheckAsync(current, default, true))?.Sha256 == hash, "verified mirror manifest");
    tamper = true;
    try { await client.CheckAsync(current, default, true); throw new Exception("Modified manifest accepted"); }
    catch (InvalidDataException) { Check(checks == 4 && mirrors == 2, "no bypass after digest mismatch"); }
  }

  private sealed class StallAfterBlock(byte[] bytes, TaskCompletionSource stalled) : MemoryStream(bytes)
  {
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
      if (Position == 0) return await base.ReadAsync(buffer[..4096], token);
      stalled.TrySetResult();
      await Task.Delay(Timeout.Infinite, token);
      return 0;
    }
  }

  private static async Task Download(HttpMessageHandler handler, byte[] data, string path, bool mirror = false, CancellationToken token = default)
  {
    var hash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    var release = new StudioRelease(new Version(9, 8, 7), "", data.Length, hash) { InstallerAssetId = 123 };
    using var client = new StudioReleaseClient(handler);
    await client.DownloadAsync(release, path, new Progress<int>(), token, useMirror: mirror);
    Check(File.ReadAllBytes(path).SequenceEqual(data), "downloaded bytes and hash");
  }

  private static (long Start, long? End)? SingleRange(HttpRequestMessage request, int length)
  {
    var header = request.Headers.Range;
    if (header == null) return null;
    Check(header.Unit == "bytes" && header.Ranges.Count == 1, "single byte range");
    var range = header.Ranges.Single();
    Check(range.From.HasValue && range.From.Value >= 0 && range.From.Value < length && (!range.To.HasValue || (range.To.Value >= range.From.Value && range.To.Value < length)), "valid requested range");
    return (range.From!.Value, range.To);
  }
  private static HttpResponseMessage Full(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
  private static HttpResponseMessage Partial(byte[] data, long start, long end)
  {
    var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(data, checked((int)start), checked((int)(end - start + 1))) };
    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, data.Length);
    return response;
  }
  private static byte[] Fixture(int size) { var bytes = new byte[size]; new Random(12345).NextBytes(bytes); return bytes; }
  private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
  private static async Task Fails<T>(Func<Task> action, string name) where T : Exception
  {
    try { await action(); } catch (T) { return; }
    throw new Exception("Expected failure: " + name);
  }
  private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
  {
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token);
  }
  private sealed class InterruptedStream(byte[] bytes, int limit, bool shortRead) : Stream
  {
    private int position;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => bytes.Length;
    public override long Position { get => position; set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count)
    {
      if (position >= limit) { if (shortRead) return 0; throw new IOException("fixture interruption"); }
      var n = Math.Min(count, limit - position); Array.Copy(bytes, position, buffer, offset, n); position += n; return n;
    }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
    {
      token.ThrowIfCancellationRequested();
      if (position >= limit) { if (shortRead) return ValueTask.FromResult(0); throw new IOException("fixture interruption"); }
      var n = Math.Min(buffer.Length, limit - position); bytes.AsMemory(position, n).CopyTo(buffer); position += n; return ValueTask.FromResult(n);
    }
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
  }
}
