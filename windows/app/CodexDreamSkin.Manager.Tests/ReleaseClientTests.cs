using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using CodexDreamSkin.Manager;

internal static class ReleaseClientTests
{
  private const string Name = "CodexSkinStudio-Setup-v2.4.7.exe";
  private static readonly byte[] Content = Encoding.UTF8.GetBytes("installer fixture");
  private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Content)).ToLowerInvariant();

  internal static async Task RunAsync()
  {
    await HistoryTestsAsync();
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
    var release = await client.CheckAsync(new Version(2, 4, 6), default);
    Check(release is { Size: > 0 } && release.Sha256 == Hash, "API release with matching digests");
    Check(await client.CheckAsync(new Version(2, 4, 7), default) == null, "current version");
    handler.RateLimited = true;
    release = await client.CheckAsync(new Version(2, 4, 6), default);
    Check(release?.Version == new Version(2, 4, 7) && release.Notes == "", "web fallback does not invent notes");
    handler.BadRedirect = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "untrusted redirect");
    handler.BadRedirect = false; handler.RateLimited = false; handler.Mismatch = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "checksum mismatch");
    handler.Mismatch = false; handler.Duplicate = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "duplicate installer asset");
    handler.Duplicate = false; handler.Prerelease = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "prerelease");
    handler.Prerelease = false; handler.DuplicateProperty = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "duplicate metadata property");
    handler.DuplicateProperty = false; handler.RedirectLoop = true;
    await Fails(() => client.CheckAsync(new Version(2, 4, 6), default), "redirect loop");
    handler.RedirectLoop = false;
    var file = Path.Combine(Path.GetTempPath(), "studio-release-test-" + Guid.NewGuid().ToString("N"));
    try
    {
      var result = await client.CheckAsync(new Version(2, 4, 6), default) ?? throw new Exception("Missing fixture.");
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

  private static async Task HistoryTestsAsync()
  {
    var current = new Version(2, 4, 7);
    var target = new Version(2, 5, 0);
    var feed = new HistoryHandler();
    using var client = new StudioReleaseClient(feed);
    var single = await client.HistoryAsync(current, new Version(2, 4, 8), default);
    Check(single.Complete && single.Earlier.Count == 0 && feed.Pages == 0, "adjacent patch needs no history");

    static object Entry(string tag, string body, bool draft = false, bool prerelease = false) =>
      new { tag_name = tag, body, draft, prerelease };
    var items = new[] {
      Entry("v2.4.8", "旧版正文\n## 下载与安装\n不要显示下载表"), Entry("v2.4.10", "## 修复\n- 修复内容"),
      Entry("v2.4.9", ""), Entry("v2.4.8", "重复"), Entry("v2.4.6", "更旧"),
      Entry("v2.5.0", "不能替换目标"), Entry("v2.5.1", "越界"), Entry("v2.4.11", "草稿", draft: true),
      Entry("v2.4.12", "预览", prerelease: true), Entry("v2.4.13-beta", "测试"), Entry("v2.4.7", "已安装")
    };
    feed.Add(System.Text.Json.JsonSerializer.Serialize(items));
    var history = await client.HistoryAsync(current, target, default);
    Check(history.Complete && history.Earlier.Select(x => x.Version.ToString()).SequenceEqual(
      new[] { "2.4.10", "2.4.9", "2.4.8" }), "numeric descending, stable, unique, in range");
    var view = ReleaseNotesParser.ForDisplay("最新摘要\n## 下载\n忽略", target, history);
    Check(view.Summary == "最新摘要" && view.Blocks.SequenceEqual(new[] {
      "v2.5.0", "最新摘要", "v2.4.10", "修复", "•  修复内容", "v2.4.9", ReleaseNotesParser.Missing,
      "v2.4.8", "旧版正文" }) && view.Headings.SetEquals(new[] { 0, 2, 3, 5, 7 }), "independent footers and headings");
    Check(ReleaseNotesParser.ForDisplay("", target, history).Summary == ReleaseNotesParser.Missing,
      "no older summary substituted for missing target");

    feed.Add(System.Text.Json.JsonSerializer.Serialize(
      Enumerable.Range(10, 30).Select(i => Entry($"v2.4.{i}", "one"))));
    feed.Add(System.Text.Json.JsonSerializer.Serialize(new[] { Entry("v2.4.9", "two") }), page: 2);
    var pages = await client.HistoryAsync(current, target, default);
    Check(pages.Complete && pages.Earlier.Count == 31 && pages.Earlier.Last().Body == "two", "continued history");
    foreach (string broken in new[] { "{}", "not json", "[{\"a\":1,\"a\":2}]", new string('x', 2 * 1024 * 1024 + 1) })
    {
      feed.Add(broken);
      Check(!(await client.HistoryAsync(current, target, default)).Complete, "untrusted or oversized history");
    }
    var offline = await client.HistoryAsync(current, target, default);
    Check(!offline.Complete && ReleaseNotesParser.ForDisplay("目标", target, offline).Summary == "目标",
      "history unavailable does not block the target");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try { await client.HistoryAsync(current, target, cancelled.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { }
  }

  private sealed class HistoryHandler : HttpMessageHandler
  {
    private readonly Queue<(int Page, string Body)> _pages = new();
    internal void Add(string body, int page = 1) => _pages.Enqueue((page, body));
    internal int Pages;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
      token.ThrowIfCancellationRequested();
      Pages++;
      if (!_pages.TryDequeue(out var item)) throw new HttpRequestException();
      Check(request.RequestUri?.AbsoluteUri ==
        $"https://api.github.com/repos/Howltan-Neo/Codex-Skin-Studio/releases?per_page=30&page={item.Page}",
        "only fixed public history endpoints");
      return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(item.Body) });
    }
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
            "{\"draft\":false," + (DuplicateProperty ? "\"draft\":false," : "") + "\"prerelease\":" + (Prerelease ? "true" : "false") + ",\"tag_name\":\"v2.4.7\",\"body\":\"Fixes\",\"assets\":[" + asset + (Duplicate ? "," + asset : "") + "]}") };
        }
      }
      else if (url.EndsWith("/latest", StringComparison.Ordinal))
      {
        response = new(HttpStatusCode.Redirect);
        response.Headers.Location = new Uri(BadRedirect ? "https://evil.test/x" : "https://github.com/Howltan-Neo/Codex-Skin-Studio/releases/tag/v2.4.7");
      }
      else if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
        response = new(HttpStatusCode.OK) { Content = new StringContent(Hash + "  " + Name + "\n") };
      else
        response = new(HttpStatusCode.OK) { Content = new ByteArrayContent(BadBody ? Encoding.UTF8.GetBytes("bad") : Content) };
      return Task.FromResult(response);
    }
  }
}
