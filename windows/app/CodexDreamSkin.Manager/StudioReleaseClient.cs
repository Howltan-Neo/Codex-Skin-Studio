using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodexDreamSkin.Manager;

internal static class ReleaseNotesParser
{
  internal const string Missing = "暂时无法显示此版本的更新说明。";

  internal static (List<string> Blocks, HashSet<int> Headings, string Summary) ForDisplay(
    string raw, Version? target, ReleaseHistory? history)
  {
    var latest = ParseContent(raw);
    var summary = latest.Intro ?? latest.Blocks.Where((_, i) => !latest.Headings.Contains(i))
      .FirstOrDefault()?.TrimStart('•', ' ') ?? Missing;
    if (target == null || history == null) return (latest.Blocks, latest.Headings, summary);

    var blocks = new List<string>();
    var headings = new HashSet<int>();
    void Append(Version version, List<string> lines, HashSet<int> titles)
    {
      headings.Add(blocks.Count);
      blocks.Add($"v{version}");
      foreach (int i in titles) headings.Add(blocks.Count + i);
      if (lines.Count == 0) blocks.Add(Missing);
      else blocks.AddRange(lines);
    }

    // Each release has its own download footer. Parse it before joining sections.
    Append(target, latest.Blocks, latest.Headings);
    foreach (var note in history.Earlier)
    {
      var section = ParseContent(note.Body);
      Append(note.Version, section.Blocks, section.Headings);
    }
    if (!history.Complete) blocks.Add("部分历史公告暂时无法加载。");
    return (blocks, headings, summary);
  }

  internal static (List<string> Blocks, HashSet<int> Headings, string? Intro) ParseContent(string raw)
  {
    var blocks = new List<string>();
    var headings = new HashSet<int>();
    string? intro = null;
    string? pendingHeading = null;
    foreach (var text in raw.Split('\n'))
    {
      var line = text.Trim();
      if (line.StartsWith("## 下载") || line.StartsWith("## Downloads")) break;
      if (line.Length == 0 || line.StartsWith("# ") || line.StartsWith('|') || line.StartsWith('<') ||
          line.StartsWith("[完整变更")) continue;
      // Keep the label of ordinary inline links, never their destination. Images,
      // raw URLs and HTML are not release-note text and remain excluded.
      line = Regex.Replace(line, @"!?\[([^\[\]\r\n]*)\]\([^()\r\n]*\)",
        m => m.Value.StartsWith('!') ? "" : m.Groups[1].Value, RegexOptions.NonBacktracking);
      if (line.Contains('<') || line.Contains('>') ||
          Regex.IsMatch(line, @"(?:[a-z][a-z0-9+.-]*://|www\.)", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)) continue;
      line = line.Replace("**", "").Replace("`", "").Trim();
      // The bilingual header is navigation, not the one-line update summary.
      if (line is "中文 · English" or "English · 中文" or "-" or "*") continue;
      if (line.StartsWith("## ")) { pendingHeading = line.TrimStart('#', ' '); continue; }
      else if (line.StartsWith("- ")) line = "•  " + line[2..];
      if (string.IsNullOrWhiteSpace(line) || line == "•  ") continue;
      // Upgrade instructions after a list or heading are not a release summary.
      if (blocks.Count == 0 && pendingHeading == null && !line.StartsWith('•')) intro = line;
      if (pendingHeading != null)
      {
        headings.Add(blocks.Count);
        blocks.Add(pendingHeading);
        pendingHeading = null;
      }
      blocks.Add(line);
    }
    return (blocks, headings, intro);
  }
}

internal sealed record ReleaseNotice(Version Version, string Body);
internal sealed record ReleaseHistory(IReadOnlyList<ReleaseNotice> Earlier, bool Complete);

internal sealed record StudioRelease(Version Version, string Notes, long Size, string Sha256)
{
  // Never use a download URL supplied by a manifest, a feed, or a mirror.
  internal long? InstallerAssetId { get; init; }
}

internal sealed class ChecksumUnavailableException(Exception inner)
  : HttpRequestException("Could not reach the release checksum.", inner);

internal sealed partial class StudioReleaseClient : IDisposable
{
  private const string Repository = "Howltan-Neo/Codex-Skin-Studio";
  private const long MaximumInstaller = 512L * 1024 * 1024;
  private static readonly Regex StableTag = new(@"\Av(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z", RegexOptions.CultureInvariant);
  private static readonly Regex Digest = new(@"\A[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
  private readonly HttpClient client;
  private readonly TimeSpan _connectBudget;
  private readonly TimeSpan _idleBudget;

  private static Uri ApiAsset(long id) => new($"https://api.github.com/repos/{Repository}/releases/assets/{id}");
  private static readonly Uri LatestApi = new($"https://api.github.com/repos/{Repository}/releases/latest");
  internal const string MirrorHost = "gh-proxy.com";

  public StudioReleaseClient() : this(new SocketsHttpHandler
  {
    AllowAutoRedirect = false, UseCookies = false, Credentials = null,
    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20), MaxConnectionsPerServer = 4,
    ConnectTimeout = TimeSpan.FromSeconds(6), MaxResponseDrainSize = 0
  }) { }

  public void Dispose() => client.Dispose();

  internal StudioReleaseClient(HttpMessageHandler handler, TimeSpan? connectBudget = null, TimeSpan? idleBudget = null)
  {
    _connectBudget = connectBudget ?? TimeSpan.FromSeconds(9);
    _idleBudget = idleBudget ?? TimeSpan.FromSeconds(12);
    client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CodexSkinStudio");
  }

  private static string Tag(Version version)
  {
    if (version.Major < 0 || version.Minor < 0 || version.Build < 0 || version.Revision >= 0 ||
        !StableTag.IsMatch($"v{version.Major}.{version.Minor}.{version.Build}"))
      throw new InvalidDataException("Invalid stable release version.");
    return $"v{version.Major}.{version.Minor}.{version.Build}";
  }

  private static Version ParseTag(string value)
  {
    if (!StableTag.IsMatch(value) || !Version.TryParse(value[1..], out var parsed) || parsed.Revision >= 0)
      throw new InvalidDataException("Invalid stable release tag.");
    return parsed;
  }

  private static string FileName(Version version) => $"CodexSkinStudio-Setup-{Tag(version)}.exe";
  private static Uri ReleaseAsset(Version version, string name) =>
    new($"https://github.com/{Repository}/releases/download/{Tag(version)}/{name}");

  private static bool Allowed(Uri uri)
  {
    return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
      uri.Fragment.Length == 0 &&
      ((uri.IdnHost.Equals("github.com", StringComparison.OrdinalIgnoreCase) &&
        uri.AbsolutePath.StartsWith($"/{Repository}/releases/", StringComparison.Ordinal)) ||
       (uri.IdnHost.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) &&
        (uri.AbsolutePath == LatestApi.AbsolutePath || IsApiAsset(uri)) && uri.Query.Length == 0) ||
       uri.IdnHost.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
       uri.IdnHost.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
       uri.IdnHost.Equals("github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
  }

  private static bool IsApiAsset(Uri uri)
  {
    const string prefix = "/repos/" + Repository + "/releases/assets/";
    return uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal) &&
      long.TryParse(uri.AbsolutePath.AsSpan(prefix.Length), out var id) && id > 0 && uri == ApiAsset(id);
  }

  private static bool IsTransportError(Exception error, CancellationToken token) =>
    !token.IsCancellationRequested && error is HttpRequestException or OperationCanceledException;

  private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, CancellationToken token,
    bool follow = true, RangeHeaderValue? range = null)
  {
    for (var redirects = 0; redirects <= 5; redirects++)
    {
      if (!Allowed(uri)) throw new InvalidDataException("Untrusted release URL.");
      using var request = new HttpRequestMessage(method, uri);
      request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(uri == LatestApi
        ? "application/vnd.github+json" : "application/octet-stream"));
      request.Headers.Range = range;
      var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
      if (!follow || (int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
        return response;
      var next = response.Headers.Location;
      response.Dispose();
      if (next is null) throw new InvalidDataException("Missing release redirect.");
      uri = next.IsAbsoluteUri ? next : new Uri(uri, next);
    }
    throw new InvalidDataException("Too many release redirects.");
  }

  // User opt-in only. Send just the public canonical asset path. Never send a
  // signed redirect, follow a mirror redirect, or let the mirror choose a version.
  private async Task<HttpResponseMessage> MirrorAsync(Version version, string name, RangeHeaderValue? range, CancellationToken token)
  {
    var uri = new Uri($"https://{MirrorHost}/{ReleaseAsset(version, name).AbsoluteUri}");
    using var request = new HttpRequestMessage(HttpMethod.Get, uri);
    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
    request.Headers.Range = range;
    var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
    if ((int)response.StatusCode is >= 300 and < 400)
    {
      response.Dispose();
      throw new HttpRequestException("Mirror redirect refused.");
    }
    return response;
  }

  private static async Task<Stream> NetworkStreamAsync(HttpResponseMessage response, CancellationToken token)
  {
    try { return await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false); }
    catch (IOException error) { throw new HttpRequestException("Could not open response stream.", error); }
  }

  // Classify failed reads as transport errors without catching disk writes.
  private static async ValueTask<int> ReadNetworkAsync(Stream input, Memory<byte> buffer, CancellationToken token)
  {
    try { return await input.ReadAsync(buffer, token).ConfigureAwait(false); }
    catch (IOException error)
    {
      token.ThrowIfCancellationRequested();
      throw new HttpRequestException("Interrupted network response.", error);
    }
  }

  private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken token)
  {
    if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Release metadata is too large.");
    await using var input = await NetworkStreamAsync(response, token).ConfigureAwait(false);
    using var output = new MemoryStream();
    var buffer = new byte[8192];
    while (true)
    {
      int count = await ReadNetworkAsync(input, buffer, token).ConfigureAwait(false);
      if (count == 0) break;
      if (output.Length + count > limit) throw new InvalidDataException("Release metadata is too large.");
      output.Write(buffer, 0, count);
    }
    if (response.Content.Headers.ContentLength is long length && output.Length != length)
      throw new HttpRequestException("Incomplete release metadata.");
    return output.ToArray();
  }

  private static long ValidateSize(long? value)
  {
    if (value is null or <= 0 or > MaximumInstaller) throw new InvalidDataException("Invalid installer size.");
    return value.Value;
  }

  private static void RejectDuplicateProperties(JsonElement element)
  {
    if (element.ValueKind == JsonValueKind.Object)
    {
      var names = new HashSet<string>(StringComparer.Ordinal);
      foreach (var property in element.EnumerateObject())
      {
        if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate release metadata property.");
        RejectDuplicateProperties(property.Value);
      }
    }
    else if (element.ValueKind == JsonValueKind.Array)
      foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
  }

  private static long? AssetId(JsonElement asset) =>
    asset.TryGetProperty("id", out var id) && id.TryGetInt64(out var value) && value > 0 ? value : null;

  private async Task<string> ChecksumAsync(Version version, long? assetId, string? manifestHash,
    bool useMirror, CancellationToken token)
  {
    const string name = "SHA256SUMS.txt";
    async Task<byte[]> FetchAsync(Uri? url)
    {
      using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
      budget.CancelAfter(_connectBudget);
      using var response = url is null
        ? await MirrorAsync(version, name, null, budget.Token).ConfigureAwait(false)
        : await SendAsync(HttpMethod.Get, url, budget.Token).ConfigureAwait(false);
      response.EnsureSuccessStatusCode();
      if (response.StatusCode != HttpStatusCode.OK) throw new InvalidDataException("Invalid checksum response.");
      return await ReadBoundedAsync(response, 65536, budget.Token).ConfigureAwait(false);
    }

    // Reuse the connection that just returned the official release instead
    // of requiring github.com as well as api.github.com on every check.
    var sources = new List<Uri?>(3);
    if (useMirror && manifestHash != null) sources.Add(null);
    if (assetId.HasValue) sources.Add(ApiAsset(assetId.Value));
    sources.Add(ReleaseAsset(version, name));
    byte[] bytes;
    for (int i = 0; ; i++)
    {
      try { bytes = await FetchAsync(sources[i]).ConfigureAwait(false); break; }
      catch (Exception e) when (IsTransportError(e, token))
      {
        if (i + 1 < sources.Count) continue;
        if (manifestHash != null) throw new ChecksumUnavailableException(e);
        throw;
      }
    }
    if (manifestHash != null && !CryptographicOperations.FixedTimeEquals(
        SHA256.HashData(bytes), Convert.FromHexString(manifestHash)))
      throw new InvalidDataException("Checksum file digest mismatch.");
    var text = Encoding.UTF8.GetString(bytes);
    var expected = FileName(version);
    string? found = null;
    foreach (var line in text.Split('\n'))
    {
      var match = Regex.Match(line.TrimEnd('\r'), @"^([a-fA-F0-9]{64})  ([^/\\]+)$", RegexOptions.CultureInvariant);
      if (!match.Success || !string.Equals(match.Groups[2].Value, expected, StringComparison.Ordinal)) continue;
      if (found != null) throw new InvalidDataException("Duplicate installer checksum.");
      found = match.Groups[1].Value.ToLowerInvariant();
    }
    return found ?? throw new InvalidDataException("Installer checksum missing.");
  }

  // Fetch display text only when the dialog is open. No URL, checksum or
  // installer selection is ever taken from history, even on a partial page.
  internal async Task<ReleaseHistory> HistoryAsync(Version current, Version target, CancellationToken token)
  {
    var notes = new Dictionary<Version, string>();
    ReleaseHistory Result(bool complete) => new(notes.OrderByDescending(pair => pair.Key)
      .Select(pair => new ReleaseNotice(pair.Key, pair.Value)).ToArray(), complete);
    if (target <= current || (target.Major == current.Major && target.Minor == current.Minor &&
        target.Build - current.Build == 1)) return Result(true);

    using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
    budget.CancelAfter(_connectBudget);
    const int pageSize = 30;
    int remaining = 128 * 1024;
    try
    {
      for (int page = 1; page <= 5; page++)
      {
        var url = new Uri($"https://api.github.com/repos/{Repository}/releases?per_page={pageSize}&page={page}");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token)
          .ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK) return Result(false);
        var bytes = await ReadBoundedAsync(response, 2 * 1024 * 1024, budget.Token).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(bytes);
        var list = doc.RootElement;
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > pageSize) return Result(false);
        RejectDuplicateProperties(list);
        bool reachedCurrent = false;
        foreach (var item in list.EnumerateArray())
        {
          if (item.ValueKind != JsonValueKind.Object ||
              !item.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
              !item.TryGetProperty("prerelease", out var preview) || preview.ValueKind != JsonValueKind.False ||
              !item.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
              tag.GetString() is not string name || !StableTag.IsMatch(name)) continue;
          var version = ParseTag(name);
          if (version == current) reachedCurrent = true;
          if (version <= current || version >= target || notes.ContainsKey(version)) continue;
          string text = item.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String
            ? body.GetString() ?? "" : "";
          if (text.Length > 65536 || text.IndexOf('\0') >= 0) text = "";
          if (text.Length > remaining) return Result(false);
          remaining -= text.Length;
          notes.Add(version, text);
        }
        if (reachedCurrent || list.GetArrayLength() < pageSize) return Result(true);
      }
    }
    catch (Exception e) when (!token.IsCancellationRequested &&
        e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or JsonException)
    {
      // Keep the validated target and any complete pages already received.
    }
    return Result(false);
  }

  private async Task<byte[]> LatestMetadataAsync(CancellationToken token)
  {
    using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
    budget.CancelAfter(_connectBudget);
    using var response = await SendAsync(HttpMethod.Get, LatestApi, budget.Token).ConfigureAwait(false);
    response.EnsureSuccessStatusCode();
    return await ReadBoundedAsync(response, 1024 * 1024, budget.Token).ConfigureAwait(false);
  }

  private async Task<StudioRelease?> CheckWebAsync(Version current, CancellationToken token)
  {
    using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
    budget.CancelAfter(_connectBudget);
    using var latest = await SendAsync(HttpMethod.Head, new Uri($"https://github.com/{Repository}/releases/latest"), budget.Token, false).ConfigureAwait(false);
    if ((int)latest.StatusCode >= 400) latest.EnsureSuccessStatusCode();
    if ((int)latest.StatusCode is not (301 or 302 or 307 or 308) || latest.Headers.Location is not { IsAbsoluteUri: true } location ||
        !Allowed(location) || location.Host != "github.com" || location.Query.Length != 0 ||
        !location.AbsolutePath.StartsWith($"/{Repository}/releases/tag/", StringComparison.Ordinal))
      throw new InvalidDataException("Invalid latest release redirect.");
    var version = ParseTag(location.AbsolutePath[($"/{Repository}/releases/tag/").Length..]);
    if (version <= current) return null;
    using var installer = await SendAsync(HttpMethod.Head, ReleaseAsset(version, FileName(version)), budget.Token).ConfigureAwait(false);
    installer.EnsureSuccessStatusCode();
    var size = ValidateSize(installer.Content.Headers.ContentLength);
    // With no official API digest, only the official checksum is authoritative.
    var hash = await ChecksumAsync(version, null, null, false, token).ConfigureAwait(false);
    return new StudioRelease(version, "", size, hash);
  }

  public async Task<StudioRelease?> CheckAsync(Version current, CancellationToken token, bool useMirror = false)
  {
    byte[] metadata;
    try { metadata = await LatestMetadataAsync(token).ConfigureAwait(false); }
    catch (Exception apiError) when (IsTransportError(apiError, token))
    {
      // Never bypass invalid metadata or a rejected redirect. Retry the API
      // once after a connectivity failure, but not a rate-limit response.
      try { return await CheckWebAsync(current, token).ConfigureAwait(false); }
      catch (Exception error) when (IsTransportError(error, token) &&
        apiError is not HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests })
      {
        metadata = await LatestMetadataAsync(token).ConfigureAwait(false);
      }
    }
    using var doc = JsonDocument.Parse(metadata);
    var root = doc.RootElement;
    RejectDuplicateProperties(root);
    if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
      throw new InvalidDataException("Latest release is not stable.");
    var version = ParseTag(root.GetProperty("tag_name").GetString() ?? "");
    if (version <= current) return null;
    var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? "" : "";
    if (notes.Length > 65536) throw new InvalidDataException("Release notes are too large.");
    var name = FileName(version);
    var assets = root.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == name).ToArray();
    if (assets.Length != 1) throw new InvalidDataException("Installer asset is missing or duplicated.");
    var asset = assets[0];
    var size = ValidateSize(asset.GetProperty("size").GetInt64());
    var digest = asset.GetProperty("digest").GetString() ?? "";
    if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !Digest.IsMatch(digest[7..]))
      throw new InvalidDataException("GitHub installer digest is missing or invalid.");
    var apiHash = digest[7..].ToLowerInvariant();
    var installerId = AssetId(asset);
    long? manifestId = null;
    string? manifestHash = null;
    var manifests = root.GetProperty("assets").EnumerateArray()
      .Where(a => a.GetProperty("name").GetString() == "SHA256SUMS.txt").ToArray();
    if (manifests.Length > 1) throw new InvalidDataException("Duplicate checksum asset.");
    if (manifests.Length == 1)
    {
      var manifest = manifests[0];
      manifestId = AssetId(manifest);
      if (manifest.TryGetProperty("digest", out var value) && value.ValueKind != JsonValueKind.Null)
      {
        var sum = value.GetString() ?? "";
        if (!sum.StartsWith("sha256:", StringComparison.Ordinal) || !Digest.IsMatch(sum[7..]))
          throw new InvalidDataException("Invalid manifest digest.");
        manifestHash = sum[7..];
      }
    }
    var checksum = await ChecksumAsync(version, manifestId, manifestHash, useMirror, token).ConfigureAwait(false);
    if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(apiHash), Convert.FromHexString(checksum)))
      throw new InvalidDataException("GitHub digest and checksum disagree.");
    return new StudioRelease(version, notes, size, checksum) { InstallerAssetId = installerId };
  }
}
