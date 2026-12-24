using System.Diagnostics;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private readonly Lazy<StudioReleaseClient> _releaseClient = new(() => new StudioReleaseClient());
  private long? _releaseCheckedAt;
  private readonly ActionButton _releaseButton = new(ActionGlyph.Refresh);
  private readonly System.Windows.Forms.Timer _releaseTimer = new();
  private Task<StudioRelease?>? _releaseCheck;
  private StudioRelease? _availableRelease;
  private bool _installingRelease;
  private StudioUpdateDialog? _releaseWindow;

  private void ConfigureReleaseButton(TableLayoutPanel toolbar)
  {
    toolbar.ColumnCount = 4;
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 101));
    _releaseButton.Dock = DockStyle.Fill;
    _releaseButton.Margin = new Padding(2);
    _releaseButton.Click += (_, _) => ShowReleaseWindow();
    toolbar.Controls.Add(_releaseButton, 3, 0);
    PaintReleaseButton();
  }

  private void PaintReleaseButton()
  {
    var current = StudioUpdateInstaller.Current;
    var latest = _availableRelease?.Version;
    var caption = _installingRelease ? "正在安装…" : latest != null ? $"更新至 v{latest}" : $"v{current}";
    _releaseButton.Glyph = latest != null ? ActionGlyph.Download : ActionGlyph.Refresh;
    ConfigureButton(_releaseButton, caption, latest != null);
    if (latest is null) { _releaseButton.BackColor = Canvas; _releaseButton.ForeColor = TextMuted; }
    _releaseButton.AccessibleName = latest == null ? $"Studio 当前版本 {current}，检查更新"
      : $"Studio 当前版本 {current}，可更新至 {latest}";
    _releaseButton.AccessibleDescription = _installingRelease ? "正在打开安装程序" : "查看版本信息和更新说明";
    _toolTip.SetToolTip(_releaseButton, _releaseButton.AccessibleName);
    _releaseButton.Enabled = !_installingRelease;
  }

  private void StartReleaseChecks()
  {
    // Let first paint, gallery and managed Codex startup take priority.
    var cleanupPending = true;
    _releaseTimer.Interval = 20_000;
    _releaseTimer.Tick += async (_, _) =>
    {
      _releaseTimer.Stop();
      if (_disposed || _installingRelease) return;
      if (_busy || _draggingWindow || _editingCrop || _releaseWindow is not null)
      {
        _releaseTimer.Interval = 30_000;
        _releaseTimer.Start();
        return;
      }
      if (cleanupPending)
      {
        cleanupPending = false;
        _ = Task.Run(StudioUpdateInstaller.CleanCompleted, _lifetime.Token);
      }
      var retry = false;
      try { await CheckStudioAsync(); }
      catch (Exception) { retry = true; } // A background failure should not interrupt a working session.
      if (_disposed || _installingRelease) return;
      _releaseTimer.Interval = retry ? 30 * 60 * 1000 : 6 * 60 * 60 * 1000;
      _releaseTimer.Start();
    };
    _releaseTimer.Start();
  }

  private Task<StudioRelease?> CheckStudioAsync(bool force = false, bool useMirror = false)
  {
    if (_releaseCheck is { IsCompleted: false }) return _releaseCheck;
    if (!force && _releaseCheckedAt is long last && Environment.TickCount64 - last < 300_000)
      return Task.FromResult(_availableRelease);
    return _releaseCheck = RefreshReleaseAsync(useMirror);
  }

  private async Task<StudioRelease?> RefreshReleaseAsync(bool useMirror)
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    timeout.CancelAfter(TimeSpan.FromSeconds(45));
    var token = timeout.Token;
    var latest = await Task.Run(() => _releaseClient.Value.CheckAsync(StudioUpdateInstaller.Current, token, useMirror), token);
    if (!_disposed)
    {
      _releaseCheckedAt = Environment.TickCount64;
      _availableRelease = latest;
      PaintReleaseButton();
    }
    return latest;
  }

  private void ShowReleaseWindow()
  {
    if (_installingRelease || _disposed) return;
    if (_releaseWindow != null) { _releaseWindow.Activate(); return; }
    var initial = true;
    Task<StudioRelease?> CheckForDialog(bool useMirror)
    {
      var force = !initial;
      initial = false;
      return CheckStudioAsync(force, useMirror);
    }
    using var dialog = new StudioUpdateDialog(_releaseClient.Value, CheckForDialog, _availableRelease,
      () => !_editingCrop && !_busy && !_disposed, _lifetime.Token);
    _releaseWindow = dialog;
    try { dialog.ShowDialog(this); }
    finally { _releaseWindow = null; }
    if (dialog.Installer is not { } installer || _disposed) return;
    _installingRelease = true;
    PaintReleaseButton();
    _ = ObserveSetupAsync(installer);
  }

  private async Task ObserveSetupAsync(Process installer)
  {
    using (installer)
    {
      try { await installer.WaitForExitAsync(_lifetime.Token); }
      catch (OperationCanceledException) { return; }
      catch (InvalidOperationException) { }
      if (_disposed) return;
      // On success Setup closes the old manager by its authenticated maintenance channel.
      _installingRelease = false;
      PaintReleaseButton();
      ShowMessage("更新未完成，当前版本仍可使用。请结束画面编辑后重试。", true);
      _releaseTimer.Start();
    }
  }
}
