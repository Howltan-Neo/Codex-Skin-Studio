using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using CodexDreamSkin.Manager;

internal static class ReleaseClientTests
{
  private const string Name = "CodexSkinStudio-Setup-v2.1.0.exe";
  private static readonly byte[] Content = Encoding.UTF8.GetBytes("installer fixture");
  private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();

  internal static async Task RunAsync()
  {
    var handler = new FakeHandler();
    var client = new StudioReleaseClient(handler);
    var release = await client.CheckAsync(new Version(2, 0, 4), default);
    Check(release is { Size: > 0 } && release.Sha256 == Hash, "API release with matching digests");
    Check(await client.CheckAsync(new Version(2, 1, 0), default) == null, "current version");
    handler.RateLimited = true;
    release = await client.CheckAsync(new Version(2, 0, 4), default);
    Check(release?.Version == new Version(2, 1, 0), "rate limit fallback");
    handler.BadRedirect = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "untrusted redirect");
    handler.BadRedirect = false; handler.RateLimited = false; handler.Mismatch = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "checksum mismatch");
    handler.Mismatch = false; handler.Duplicate = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "duplicate installer asset");
    handler.Duplicate = false; handler.Prerelease = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "prerelease");
    handler.Prerelease = false; handler.DuplicateProperty = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "duplicate metadata property");
    handler.DuplicateProperty = false; handler.RedirectLoop = true;
    await Fails(() => client.CheckAsync(new Version(2, 0, 4), default), "redirect loop");
    handler.RedirectLoop = false;
    var file = Path.Combine(Path.GetTempPath(), "studio-release-test-" + Guid.NewGuid().ToString("N"));
    try
    {
      var result = await client.CheckAsync(new Version(2, 0, 4), default) ?? throw new Exception("Missing fixture.");
      await client.DownloadAsync(result, file, new Progress<int>(), default);
      Check(File.ReadAllBytes(file).SequenceEqual(Content), "download checksum");
      await Fails(() => client.DownloadAsync(result, file, new Progress<int>(), default), "existing file");
      Check(File.ReadAllBytes(file).SequenceEqual(Content), "existing file preserved");
      File.Delete(file);
      handler.BadBody = true;
      await Fails(() => client.DownloadAsync(result, file, new Progress<int>(), default), "corrupt download");
      Check(!File.Exists(file), "corrupt download removed");
      using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
      await Fails(() => client.DownloadAsync(result, file, new Progress<int>(), cancelled.Token), "cancel");
      Check(!File.Exists(file), "cancelled download removed");
    }
    finally { if (File.Exists(file)) File.Delete(file); }
  }

  private static async Task Fails(Func<Task> action, string name)
  {
    try { await action(); } catch (Exception e) when (e is not OutOfMemoryException) { return; }
    throw new Exception("Expected failure: " + name);
  }
  private static void Check(bool condition, string name) { if (!condition) throw new Exception(name); }

  private sealed class FakeHandler : HttpMessageHandler
  {
    public bool RateLimited, BadRedirect, Mismatch, BadBody, Duplicate, Prerelease, RedirectLoop, DuplicateProperty;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
      token.ThrowIfCancellationRequested();
      var url = request.RequestUri!.AbsoluteUri;
      HttpResponseMessage response;
      if (RedirectLoop)
      {
        response = new(HttpStatusCode.Redirect);
        response.Headers.Location = request.RequestUri;
      }
      else if (url.Contains("api.github.com"))
      {
        if (RateLimited) response = new(HttpStatusCode.TooManyRequests);
        else
        {
          var asset = "{\"name\":\"" + Name + "\",\"size\":" + Content.Length + ",\"digest\":\"sha256:" + (Mismatch ? new string('0', 64) : Hash) + "\"}";
          response = new(HttpStatusCode.OK) { Content = new StringContent(
            "{\"draft\":false," + (DuplicateProperty ? "\"draft\":false," : "") + "\"prerelease\":" + (Prerelease ? "true" : "false") + ",\"tag_name\":\"v2.1.0\",\"body\":\"Fixes\",\"assets\":[" + asset + (Duplicate ? "," + asset : "") + "]}") };
        }
      }
      else if (url.EndsWith("/latest", StringComparison.Ordinal))
      {
        response = new(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(BadRedirect ? "https://evil.test/x" : "https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.1.0");
      }
      else if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
        response = new(HttpStatusCode.OK) { Content = new StringContent(Hash + "  " + Name + "\n") };
      else
        response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(BadBody ? Encoding.UTF8.GetBytes("bad") : Content) };
      return Task.FromResult(response);
    }
  }
}
