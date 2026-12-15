using System.Diagnostics;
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
      if (!line.StartsWith('•') && intro == null) intro = line;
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

internal sealed record StudioRelease(Version Version, string Notes, long Size, string Sha256);

internal sealed class StudioReleaseClient : IDisposable
{
  private const string Repository = "Howltan-Neo/Codex-Skin-Studio";
  private const long MaximumInstaller = 512L * 1024 * 1024;
  private static readonly Regex StableTag = new(@"^v(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})$", RegexOptions.CultureInvariant);
  private static readonly Regex Digest = new(@"^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant);
  private readonly HttpClient client;

  public StudioReleaseClient() : this(new SocketsHttpHandler
  {
    AllowAutoRedirect = false, UseCookies = false, Credentials = null,
    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20), MaxConnectionsPerServer = 2
  }) { }

  public void Dispose() => client.Dispose();

  internal StudioReleaseClient(HttpMessageHandler handler)
  {
    client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(45) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CodexSkinStudio");
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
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
        uri.AbsolutePath == $"/repos/{Repository}/releases/latest" && uri.Query.Length == 0) ||
       uri.IdnHost.Equals("release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
       uri.IdnHost.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
       uri.IdnHost.Equals("github-releases.githubusercontent.com", StringComparison.OrdinalIgnoreCase));
  }

  private async Task<HttpResponseMessage> SendAsync(HttpMethod method, Uri uri, CancellationToken token, bool follow = true)
  {
    for (var redirects = 0; redirects <= 5; redirects++)
    {
      if (!Allowed(uri)) throw new InvalidDataException("Untrusted release URL.");
      using var request = new HttpRequestMessage(method, uri);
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

  private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken token)
  {
    if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Release metadata is too large.");
    await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
    using var output = new MemoryStream();
    var buffer = new byte[8192];
    int count;
    while ((count = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), token).ConfigureAwait(false)) != 0)
    {
      if (output.Length + count > limit) throw new InvalidDataException("Release metadata is too large.");
      output.Write(buffer, 0, count);
    }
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

  private async Task<string> ChecksumAsync(Version version, CancellationToken token)
  {
    using var response = await SendAsync(HttpMethod.Get, ReleaseAsset(version, "SHA256SUMS.txt"), token).ConfigureAwait(false);
    response.EnsureSuccessStatusCode();
    var text = Encoding.UTF8.GetString(await ReadBoundedAsync(response, 65536, token).ConfigureAwait(false));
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

  public async Task<StudioRelease?> CheckAsync(Version current, CancellationToken token)
  {
    using var response = await SendAsync(HttpMethod.Get,
      new Uri($"https://api.github.com/repos/{Repository}/releases/latest"), token).ConfigureAwait(false);
    Version version;
    string notes = "";
    long size;
    string? apiHash = null;
    if (response.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)429)
    {
      using var latest = await SendAsync(HttpMethod.Head, new Uri($"https://github.com/{Repository}/releases/latest"), token, false).ConfigureAwait(false);
      if ((int)latest.StatusCode is not (301 or 302 or 307 or 308) || latest.Headers.Location is not { IsAbsoluteUri: true } location ||
          !Allowed(location) || location.Host != "github.com" || location.Query.Length != 0 ||
          !location.AbsolutePath.StartsWith($"/{Repository}/releases/tag/", StringComparison.Ordinal))
        throw new InvalidDataException("Invalid latest release redirect.");
      version = ParseTag(location.AbsolutePath[($"/{Repository}/releases/tag/").Length..]);
      if (version <= current) return null;
      using var installer = await SendAsync(HttpMethod.Head, ReleaseAsset(version, FileName(version)), token).ConfigureAwait(false);
      installer.EnsureSuccessStatusCode();
      size = ValidateSize(installer.Content.Headers.ContentLength);
    }
    else
    {
      response.EnsureSuccessStatusCode();
      using var doc = JsonDocument.Parse(await ReadBoundedAsync(response, 1024 * 1024, token).ConfigureAwait(false));
      var root = doc.RootElement;
      RejectDuplicateProperties(root);
      if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
        throw new InvalidDataException("Latest release is not stable.");
      version = ParseTag(root.GetProperty("tag_name").GetString() ?? "");
      if (version <= current) return null;
      notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? "" : "";
      if (notes.Length > 65536) throw new InvalidDataException("Release notes are too large.");
      var name = FileName(version);
      var assets = root.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == name).ToArray();
      if (assets.Length != 1) throw new InvalidDataException("Installer asset is missing or duplicated.");
      var asset = assets[0];
      size = ValidateSize(asset.GetProperty("size").GetInt64());
      var digest = asset.GetProperty("digest").GetString() ?? "";
      if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || !Digest.IsMatch(digest[7..]))
        throw new InvalidDataException("GitHub installer digest is missing or invalid.");
      apiHash = digest[7..].ToLowerInvariant();
    }
    var checksum = await ChecksumAsync(version, token).ConfigureAwait(false);
    if (apiHash != null && !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(apiHash), Convert.FromHexString(checksum)))
      throw new InvalidDataException("GitHub digest and checksum disagree.");
    return new StudioRelease(version, notes, size, checksum);
  }

  public async Task DownloadAsync(StudioRelease release, string destination, IProgress<int> progress, CancellationToken token)
  {
    ValidateSize(release.Size);
    if (!Digest.IsMatch(release.Sha256)) throw new InvalidDataException("Invalid installer checksum.");
    var stopwatch = Stopwatch.StartNew();
    var created = false;
    try
    {
      await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
      created = true;
      using var response = await SendAsync(HttpMethod.Get, ReleaseAsset(release.Version, FileName(release.Version)), token).ConfigureAwait(false);
      response.EnsureSuccessStatusCode();
      if (response.Content.Headers.ContentLength is long length && length != release.Size)
        throw new InvalidDataException("Installer size does not match.");
      await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
      using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
      var buffer = new byte[65536];
      long total = 0;
      int count;
      while ((count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) != 0)
      {
        total += count;
        if (total > release.Size) throw new InvalidDataException("Installer exceeds expected size.");
        hash.AppendData(buffer, 0, count);
        await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
        if (stopwatch.ElapsedMilliseconds >= 150) { progress?.Report((int)(total * 99 / release.Size)); stopwatch.Restart(); }
      }
      progress?.Report(-1);
      if (total != release.Size || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(release.Sha256)))
        throw new InvalidDataException("Installer checksum or size mismatch.");
      await output.FlushAsync(token).ConfigureAwait(false);
      progress?.Report(100);
    }
    catch { if (created) File.Delete(destination); throw; }
  }
}
