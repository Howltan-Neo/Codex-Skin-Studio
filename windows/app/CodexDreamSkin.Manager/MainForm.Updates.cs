using System.Diagnostics;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private readonly StudioReleaseClient _releaseClient = new();
  private readonly ActionButton _releaseButton = new(ActionGlyph.Refresh);
  private readonly System.Windows.Forms.Timer _releaseTimer = new();
  private Task<StudioRelease?>? _releaseCheck;
  private StudioRelease? _availableRelease;
  private bool _installingRelease;
  private StudioUpdateDialog? _releaseWindow;

  private void ConfigureReleaseButton(TableLayoutPanel toolbar)
  {
    _releaseButton.Anchor = AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom;
    _releaseButton.Margin = new Padding(2);
    _releaseButton.Width = 196;
    _releaseButton.Click += (_, _) => ShowReleaseWindow();
    toolbar.Controls.Add(_releaseButton, 3, 0);
    PaintReleaseButton();
  }

  private void PaintReleaseButton()
  {
    var current = StudioUpdateInstaller.Current;
    var latest = _availableRelease?.Version;
    var caption = _installingRelease ? "正在安装…" : latest != null ? $"更新至 v{latest}" : $"v{current}  检查更新";
    _releaseButton.Glyph = latest != null ? ActionGlyph.Download : ActionGlyph.Refresh;
    ConfigureButton(_releaseButton, caption, latest != null);
    _releaseButton.AccessibleName = latest == null ? $"Studio 当前版本 {current}，检查更新"
      : $"Studio 当前版本 {current}，可更新至 {latest}";
    _releaseButton.AccessibleDescription = _installingRelease ? "正在打开安装程序" : "查看版本信息和更新说明";
    _toolTip.SetToolTip(_releaseButton, _releaseButton.AccessibleName);
    _releaseButton.Enabled = !_installingRelease;
  }

  private void StartReleaseChecks()
  {
    // Give Setup time to release the downloaded executable after it reopens Studio.
    _ = Task.Delay(TimeSpan.FromSeconds(10), _lifetime.Token)
      .ContinueWith(_ => StudioUpdateInstaller.CleanCompleted(), CancellationToken.None,
        TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    _releaseTimer.Interval = 5000;
    _releaseTimer.Tick += async (_, _) =>
    {
      _releaseTimer.Stop();
      if (_disposed || _installingRelease) return;
      var retry = false;
      try { await CheckStudioAsync(); }
      catch (Exception) { retry = true; } // A background failure should not interrupt a working session.
      if (_disposed || _installingRelease) return;
      _releaseTimer.Interval = retry ? 30 * 60 * 1000 : 6 * 60 * 60 * 1000;
      _releaseTimer.Start();
    };
    _releaseTimer.Start();
  }

  private Task<StudioRelease?> CheckStudioAsync()
  {
    if (_releaseCheck is { IsCompleted: false }) return _releaseCheck;
    return _releaseCheck = RefreshReleaseAsync();
  }

  private async Task<StudioRelease?> RefreshReleaseAsync()
  {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    timeout.CancelAfter(TimeSpan.FromSeconds(45));
    var latest = await _releaseClient.CheckAsync(StudioUpdateInstaller.Current, timeout.Token);
    if (!_disposed)
    {
      _availableRelease = latest;
      PaintReleaseButton();
    }
    return latest;
  }

  private void ShowReleaseWindow()
  {
    if (_installingRelease || _disposed) return;
    if (_releaseWindow != null) { _releaseWindow.Activate(); return; }
    using var dialog = new StudioUpdateDialog(_releaseClient, CheckStudioAsync, _availableRelease,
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
