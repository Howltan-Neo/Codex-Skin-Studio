using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using CodexDreamSkin.Manager;

internal static class ReleaseClientTests
{
  private const string Name = "CodexSkinStudio-Setup-v2.4.4.exe";
  private static readonly byte[] Content = Encoding.UTF8.GetBytes("installer fixture");
  private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();

  internal static async Task RunAsync()
  {
    var notes = ReleaseNotesParser.ParseContent("""
      # 版本
      **中文** · [English](https://example.test/release-en)
      说明正文。
      ## 修复与改进
      - **修复外观切换。** 标题保持清晰。[查看两种外观](https://example.test/showcase)
      ## 空组
      - ![cover](https://example.test/cover.png)
      <a href="https://example.test">ignored</a>
      ## 升级与使用
      保留壁纸和设置。[Windows 安装指南](https://example.test/install)
      ## 下载
      [安装程序](https://example.test/setup.exe)
      """);
    var rendered = string.Join("\n", notes.Blocks);
    Check(rendered.Contains("修复外观切换。") && rendered.Contains("查看两种外观"), "inline link retains bullet");
    Check(rendered.Contains("升级与使用") && rendered.Contains("保留壁纸和设置。"), "inline link retains paragraph");
    Check(!rendered.Contains("空组") && !rendered.Contains("example.test") && !rendered.Contains("<a") && !rendered.Contains("setup.exe"), "empty groups and unsafe content excluded");
    Check(notes.Headings.Count == 2 && notes.Intro == "说明正文。", "headings and summary");
    var unsafeNotes = ReleaseNotesParser.ParseContent("## 空标题\n- https://example.test\n## 正文\n- 安全内容 ![image](https://example.test/a.png)\n内嵌 <script>bad</script>\n");
    Check(string.Join("\n", unsafeNotes.Blocks) == "正文\n•  安全内容", "raw URLs, images and HTML excluded");
    var englishNotes = ReleaseNotesParser.ParseContent("[中文](https://example.test/zh) · **English**\nNew in Studio.\n## Downloads\n[Setup](https://example.test/setup.exe)");
    Check(englishNotes.Intro == "New in Studio." && englishNotes.Blocks.Count == 1, "ignore language links and download footer");
    var listFirst = ReleaseNotesParser.ParseContent("- **文档底色**。滚动时保持连续。\n## 升级\n点击版本号。");
    Check(listFirst.Intro == null && listFirst.Blocks[0].StartsWith("•  文档底色"), "upgrade paragraph is not the summary");
    var sectionFirst = ReleaseNotesParser.ParseContent("## 修复\n正文。\n## 升级\n安装说明。");
    Check(sectionFirst.Intro == null && sectionFirst.Headings.SetEquals([0, 2]), "section text is not an introduction");
    var handler = new FakeHandler();
    var client = new StudioReleaseClient(handler);
    var release = await client.CheckAsync(new Version(2, 4, 3), default);
    Check(release is { Size: > 0 } && release.Sha256 == Hash, "API release with matching digests");
    Check(await client.CheckAsync(new Version(2, 4, 4), default) == null, "current version");
    handler.RateLimited = true;
    release = await client.CheckAsync(new Version(2, 4, 3), default);
    Check(release?.Version == new Version(2, 4, 4) && release.Notes == "", "web fallback does not invent notes");
    handler.BadRedirect = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "untrusted redirect");
    handler.BadRedirect = false; handler.RateLimited = false; handler.Mismatch = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "checksum mismatch");
    handler.Mismatch = false; handler.Duplicate = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "duplicate installer asset");
    handler.Duplicate = false; handler.Prerelease = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "prerelease");
    handler.Prerelease = false; handler.DuplicateProperty = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "duplicate metadata property");
    handler.DuplicateProperty = false; handler.RedirectLoop = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 3), default), "redirect loop");
    handler.RedirectLoop = false;
    var file = Path.Combine(Path.GetTempPath(), "studio-release-test-" + Guid.NewGuid().ToString("N"));
    try
    {
      var result = await client.CheckAsync(new Version(2, 4, 3), default) ?? throw new Exception("Missing fixture.");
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
            "{\"draft\":false," + (DuplicateProperty ? "\"draft\":false," : "") + "\"prerelease\":" + (Prerelease ? "true" : "false") + ",\"tag_name\":\"v2.4.4\",\"body\":\"Fixes\",\"assets\":[" + asset + (Duplicate ? "," + asset : "") + "]}") };
        }
      }
      else if (url.EndsWith("/latest", StringComparison.Ordinal))
      {
        response = new(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(BadRedirect ? "https://evil.test/x" : "https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.4.4");
      }
      else if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
        response = new(HttpStatusCode.OK) { Content = new StringContent(Hash + "  " + Name + "\n") };
      else
        response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(BadBody ? Encoding.UTF8.GetBytes("bad") : Content) };
      return Task.FromResult(response);
    }
  }
}
