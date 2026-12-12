using System.Diagnostics;

namespace CodexDreamSkin.Manager;

internal sealed class StudioUpdateDialog : Form
{
  private readonly StudioReleaseClient _client;
  private readonly Func<Task<StudioRelease?>> _check;
  private readonly Func<bool> _canInstall;
  private readonly CancellationToken _lifetime;
  private CancellationTokenSource? _download;
  private StudioRelease? _release;
  private bool _checking;
  private readonly Label _title = new();
  private readonly Label _detail = new();
  private readonly Label _status = new();
  private readonly TextBox _notes = new();
  private readonly ProgressBar _progress = new();
  private readonly ActionButton _apply = new(ActionGlyph.Download);
  private readonly ActionButton _close = new(ActionGlyph.Close);
  internal Process? Installer { get; private set; }

  internal StudioUpdateDialog(StudioReleaseClient client, Func<Task<StudioRelease?>> check,
    StudioRelease? available, Func<bool> canInstall, CancellationToken lifetime)
  {
    _client = client;
    _check = check;
    _release = available;
    _canInstall = canInstall;
    _lifetime = lifetime;
    var theme = StudioTheme.Current;
    Text = "Studio 更新";
    BackColor = theme.Canvas;
    ForeColor = theme.Ink;
    Font = StudioTypography.Body;
    MaximizeBox = MinimizeBox = ShowInTaskbar = false;
    StartPosition = FormStartPosition.CenterParent;
    FormBorderStyle = FormBorderStyle.Sizable;
    MinimumSize = new Size(420, 350);
    ClientSize = new Size(502, 366);
    var pane = new TableLayoutPanel
    {
      ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill, Padding = new Padding(20, 14, 20, 16),
      BackColor = theme.Canvas
    };
    pane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    foreach (var h in new[] { 38, 32, 0, 13, 49, 42 })
      pane.RowStyles.Add(h == 0 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.Absolute, h));
    void AddLabel(Label label, int row, Color ink, string name)
    {
      label.Dock = DockStyle.Fill;
      label.TextAlign = ContentAlignment.MiddleLeft;
      label.ForeColor = ink;
      label.AccessibleName = name;
      label.Margin = Padding.Empty;
      label.UseMnemonic = false;
      pane.Controls.Add(label, 0, row);
    }
    AddLabel(_title, 0, theme.Ink, "版本状态");
    _title.Font = StudioTypography.For(16, FontStyle.Bold);
    AddLabel(_detail, 1, theme.Muted, "版本信息");
    _notes.Dock = DockStyle.Fill;
    _notes.Margin = new Padding(0, 6, 0, 6);
    _notes.Multiline = _notes.ReadOnly = _notes.WordWrap = true;
    _notes.BorderStyle = BorderStyle.None;
    _notes.BackColor = theme.Canvas;
    _notes.ForeColor = theme.Ink;
    _notes.ScrollBars = ScrollBars.Vertical;
    _notes.AccessibleName = "更新说明";
    _notes.MaxLength = 65536;
    pane.Controls.Add(_notes, 0, 2);
    _progress.Dock = DockStyle.Fill;
    _progress.Visible = false;
    _progress.Margin = new Padding(0, 4, 0, 3);
    _progress.AccessibleName = "更新包下载进度";
    pane.Controls.Add(_progress, 0, 3);
    AddLabel(_status, 4, theme.Muted, "更新状态");
    var buttons = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 3, Margin = Padding.Empty };
    buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 119));
    buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
    buttons.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    theme.StyleButton(_close, "关闭");
    theme.StyleButton(_apply, "检查更新", true);
    _close.Dock = _apply.Dock = DockStyle.Fill;
    _close.Margin = _apply.Margin = new Padding(6, 1, 0, 1);
    _close.Click += (_, _) => Close();
    _apply.Click += async (_, _) =>
    {
      if (_checking || _download != null) return;
      if (_release == null) await CheckAsync();
      else await InstallAsync(_release);
    };
    buttons.Controls.Add(_close, 1, 0);
    buttons.Controls.Add(_apply, 2, 0);
    pane.Controls.Add(buttons, 0, 5);
    Controls.Add(pane);
    AutoScaleMode = AutoScaleMode.Dpi;
    AutoScaleDimensions = new SizeF(96, 96);
    CancelButton = _close;
    _close.DialogResult = DialogResult.None;
    Shown += async (_, _) =>
    {
      theme.StyleCaption(Handle);
      _close.Focus();
      if (_release == null) await CheckAsync();
      else RenderRelease();
    };
    FormClosing += (_, e) =>
    {
      if (_download == null || e.CloseReason == CloseReason.WindowsShutDown || _lifetime.IsCancellationRequested) return;
      e.Cancel = true;
      _cancelRequested = true;
      _download.Cancel();
      _status.Text = "正在取消下载…";
    };
  }

  private static string ReadNotes(string raw)
  {
    var lines = new List<string>();
    foreach (var text in raw.Split('\n'))
    {
      var line = text.Trim();
      if (line.StartsWith("## 下载") || line.StartsWith("## 升级与使用") || line.StartsWith("## Downloads")) break;
      if (line.Length == 0 || line.StartsWith("# ") || line.StartsWith('|') || line.Contains("https://") ||
          line.StartsWith("<!--") || line.StartsWith("<")) continue;
      if (line.StartsWith("## ")) line = "\r\n" + line.TrimStart('#', ' ');
      if (line.StartsWith("- ")) line = "•  " + line[2..];
      lines.Add(line.Replace("**", "").Replace("`", ""));
    }
    return lines.Count == 0 ? "新版本已发布。更新会保留安装位置和你的壁纸设置。" :
      string.Join("\r\n\r\n", lines).Trim();
  }

  private void RenderRelease()
  {
    var current = StudioUpdateInstaller.Current;
    _progress.Visible = false;
    _apply.Enabled = true;
    _close.Text = "关闭";
    _status.ForeColor = StudioTheme.Current.Muted;
    _notes.Text = "";
    _detail.Text = $"当前版本   v{current}";
    if (_release is not { } release)
    {
      _title.Text = "已是最新版本";
      _notes.Text = "Studio 会定期检查新版本。有更新时，顶栏会显示可升级的版本号。";
      _status.Text = "仅检查 Skin Studio。官方 Codex 使用自己的更新入口。";
      _apply.Text = "重新检查";
      _apply.Glyph = ActionGlyph.Refresh;
      return;
    }
    _title.Text = $"可更新至 v{release.Version}";
    _detail.Text += $"      下载大小   {release.Size / 1048576d:0.#} MB";
    _notes.Text = ReadNotes(release.Notes);
    _notes.SelectionStart = 0;
    var installed = StudioUpdateInstaller.IsRegisteredInstallation();
    _apply.Text = installed ? "一键更新" : "前往发布页";
    _apply.Glyph = ActionGlyph.Download;
    _status.Text = installed ? "安装后 Studio 会重新打开，当前 Codex 会话保持运行。" : "独立运行版请从项目发布页下载完整安装包。";
  }

  private async Task CheckAsync()
  {
    _checking = true;
    _title.Text = "正在检查更新…";
    _detail.Text = $"当前版本   v{StudioUpdateInstaller.Current}";
    _status.Text = "";
    _notes.Text = "";
    _apply.Enabled = false;
    _apply.Glyph = ActionGlyph.Refresh;
    try
    {
      var result = await _check();
      if (IsDisposed || !Visible) return;
      _release = result;
      RenderRelease();
    }
    catch (Exception)
    {
      if (IsDisposed || !Visible) return;
      _title.Text = "暂时无法检查更新";
      _status.Text = "请检查网络连接，稍后再试。当前版本可以继续使用。";
      _status.ForeColor = StudioTheme.Current.Error;
      _apply.Text = "重试";
    }
    finally { _checking = false; if (!IsDisposed) _apply.Enabled = true; }
  }

  private async Task InstallAsync(StudioRelease release)
  {
    if (!_canInstall()) { _status.Text = "请先完成当前操作，保存或取消画面编辑后再更新。"; return; }
    if (!StudioUpdateInstaller.IsRegisteredInstallation())
    {
      try { Process.Start(new ProcessStartInfo(StudioUpdateInstaller.Releases) { UseShellExecute = true })?.Dispose(); }
      catch (Exception) { _status.Text = "无法打开浏览器，请稍后重试。"; }
      return;
    }

    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
    cancel.CancelAfter(TimeSpan.FromMinutes(20));
    _download = cancel;
    _apply.Enabled = false;
    _close.Text = "取消下载";
    _progress.Value = 0;
    _progress.Visible = true;
    _status.ForeColor = StudioTheme.Current.Muted;
    _status.Text = "正在连接 GitHub…";
    string? file = null;
    try
    {
      file = StudioUpdateInstaller.CreateDestination(release);
      var progress = new Progress<int>(percent =>
      {
        if (IsDisposed || _download != cancel || cancel.IsCancellationRequested) return;
        _progress.Value = percent < 0 ? 100 : Math.Clamp(percent, 0, 100);
        _status.Text = percent is < 0 or 100 ? "正在校验安装包…" : $"正在下载   {percent}%";
      });
      await _client.DownloadAsync(release, file, progress, cancel.Token);
      cancel.Token.ThrowIfCancellationRequested();
      if (!_canInstall()) throw new InvalidOperationException();
      Installer = await StudioUpdateInstaller.LaunchAsync(file, release, cancel.Token);
    }
    catch (Exception error)
    {
      if (IsDisposed || _lifetime.IsCancellationRequested) return;
      RenderRelease();
      _status.Text = error switch
      {
        OperationCanceledException when cancel.IsCancellationRequested && _cancelRequested => "下载已取消。当前版本未改变。",
        OperationCanceledException => "连接超时，请稍后重试。",
        InvalidDataException or FormatException => "安装包校验失败，已阻止安装。请重新下载。",
        InvalidOperationException => "请先完成当前操作再更新。",
        IOException or UnauthorizedAccessException => "请检查安装目录与磁盘空间，或下载完整安装包。",
        _ => "无法完成更新，请检查网络连接后重试。"
      };
      if (!_cancelRequested) _status.ForeColor = StudioTheme.Current.Error;
      _apply.Text = "重试更新";
    }
    finally
    {
      _download = null;
      _cancelRequested = false;
      if (Installer == null && file != null) StudioUpdateInstaller.Discard(file);
    }
    if (Installer != null && !IsDisposed) Close();
  }

  private bool _cancelRequested;
}
