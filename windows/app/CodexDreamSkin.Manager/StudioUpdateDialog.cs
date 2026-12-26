using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal sealed class StudioUpdateDialog : Form
{
  private readonly StudioReleaseClient _client;
  private readonly Func<bool, Task<StudioRelease?>> _check;
  private readonly Func<bool> _canInstall;
  private readonly CancellationToken _lifetime;
  private CancellationTokenSource? _download;
  private StudioRelease? _release;
  private CancellationTokenSource? _historyRequest;
  private StudioRelease? _historyTarget;
  private ReleaseRouteChoice? _route;
  private readonly Panel _routes = new() { AccessibleName = "下载线路", AccessibleRole = AccessibleRole.Grouping, Visible = false };
  private readonly Label _routeTitle = new() { Text = "下载线路", TextAlign = ContentAlignment.MiddleLeft };
  private readonly Label _switchHint = new() { TextAlign = ContentAlignment.MiddleRight };
  private readonly DownloadOption _official = new("GitHub 官方", "默认线路") { Checked = true, TabIndex = 0 };
  private readonly DownloadOption _mirror = new("镜像下载", $"第三方 · {StudioReleaseClient.MirrorHost}") { TabIndex = 1 };
  private bool _checksumBlocked;
  private bool _checking, _cancelRequested;
  private readonly StudioTheme _theme = StudioTheme.Current;
  private readonly Label _title = new(), _detail = new(), _status = new();
  private readonly ReleaseNotesPanel _notes = new();
  private readonly ActionButton _apply = new(ActionGlyph.Download);
  private readonly ActionButton _close = new(ActionGlyph.Close);
  private readonly ActionButton _dismiss = new(ActionGlyph.Close);
  private readonly Bitmap _brand;
  private readonly Font _brandFont = new("Segoe UI Semibold", 10f);
  private int _progress = -1;
  internal Process? Installer { get; private set; }
  private int Px(int n) => (int)Math.Round(n * DeviceDpi / 96d);

  [DllImport("dwmapi.dll")]
  private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

  internal StudioUpdateDialog(StudioReleaseClient client, Func<bool, Task<StudioRelease?>> check,
    StudioRelease? available, Func<bool> canInstall, CancellationToken lifetime)
  {
    _client = client;
    _check = check;
    _release = available;
    _canInstall = canInstall;
    _lifetime = lifetime;
    Text = "Studio 更新";
    AccessibleName = "Codex Skin Studio 更新";
    BackColor = _theme.Surface;
    ForeColor = _theme.Ink;
    Font = StudioTypography.Body;
    StartPosition = FormStartPosition.CenterParent;
    FormBorderStyle = FormBorderStyle.None;
    MaximizeBox = MinimizeBox = ShowInTaskbar = false;
    DoubleBuffered = true;
    AutoScaleMode = AutoScaleMode.None;
    using var stream = GetType().Assembly.GetManifestResourceStream("CodexDreamSkin.Brand.ico")
      ?? throw new InvalidOperationException("缺少 Studio 图标。");
    using var icon = new Icon(stream, 64, 64);
    _brand = icon.ToBitmap();
    _title.Font = StudioTypography.For(16, FontStyle.Bold);
    _detail.Font = _status.Font = StudioTypography.For(9.25f, FontStyle.Regular);
    foreach (var label in new[] { _title, _detail, _status })
    {
      label.TextAlign = ContentAlignment.MiddleLeft;
      label.BackColor = BackColor;
      label.UseMnemonic = false;
      label.ForeColor = label == _title ? _theme.Ink : _theme.Muted;
    }
    _theme.StyleButton(_apply, "检查更新", true);
    _theme.StyleButton(_close, "取消下载");
    _theme.StyleButton(_dismiss, "关闭");
    _dismiss.StudioIconOnly = true;
    _dismiss.FlatAppearance.BorderSize = 0;
    _dismiss.BackColor = BackColor;
    _dismiss.ForeColor = _theme.Muted;
    _dismiss.AccessibleName = "关闭更新窗口";
    _dismiss.Click += (_, _) => Close();
    _close.Click += (_, _) => Close();
    _routeTitle.Font = StudioTypography.For(10f, FontStyle.Bold);
    _switchHint.Font = StudioTypography.For(9f, FontStyle.Regular);
    _switchHint.ForeColor = _theme.Muted;
    _routes.Controls.AddRange([_routeTitle, _switchHint, _official, _mirror]);
    _routes.TabIndex = 0;
    _mirror.CheckedChanged += (_, _) =>
    {
      if (_route == null) return;
      _status.Text = _mirror.Checked ? "正在切换至镜像…" : "正在切换至 GitHub…";
      _route.Select(_mirror.Checked);
    };
    _apply.TabIndex = 1;
    _close.TabIndex = 2;
    _notes.TabIndex = 3;
    _dismiss.TabIndex = 4;
    _apply.Click += async (_, _) =>
    {
      if (_checking || _download != null) return;
      if (_release == null) await CheckAsync();
      else await InstallAsync(_release);
    };
    _notes.ExpandedChanged += (_, _) => Arrange();
    DpiChanged += (_, _) => BeginInvoke(Arrange);
    Controls.AddRange([_title, _detail, _notes, _status, _apply, _close, _dismiss, _routes]);
    CancelButton = _dismiss;
    _dismiss.DialogResult = DialogResult.None;
    _title.Text = "正在检查更新…";
    _detail.Text = VersionLabel;
    _notes.SetContent(ReadCurrentNotes());
    Arrange();
    Shown += async (_, _) =>
    {
      _theme.StyleCaption(Handle);
      _dismiss.Focus();
      if (_release == null) await CheckAsync();
      else RenderRelease();
    };
    FormClosing += (_, e) =>
    {
      if (_download == null || e.CloseReason == CloseReason.WindowsShutDown || _lifetime.IsCancellationRequested) return;
      e.Cancel = true;
      _cancelRequested = true;
      _official.Enabled = _mirror.Enabled = false;
      _download.Cancel();
      _status.Text = "正在取消下载…";
    };
  }

  private static readonly bool LocalWorkspace = typeof(StudioUpdateDialog).Assembly
    .GetManifestResourceNames().Contains("Studio.WorkspaceNotes.md", StringComparer.Ordinal);
  private static string VersionLabel => $"当前版本  v{StudioUpdateInstaller.Current}" +
    (LocalWorkspace ? "   ·   本地体验版" : "");

  private static string ReadCurrentNotes()
  {
    using var stream = typeof(StudioUpdateDialog).Assembly.GetManifestResourceStream(
      "Studio.ReleaseNotes.md");
    if (stream == null) return "";
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
  }

  protected override void OnHandleCreated(EventArgs e)
  {
    base.OnHandleCreated(e);
    if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
    {
      var round = 2;
      _ = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
    }
    Arrange();
  }

  private void Arrange()
  {
    var area = Screen.FromControl(Visible ? this : Owner ?? this).WorkingArea;
    var width = Math.Max(1, Math.Min(Px(492), area.Width - Px(16)));
    bool showRoutes = _checksumBlocked || (_release != null && StudioUpdateInstaller.IsRegisteredInstallation());
    int maxHeight = Math.Max(1, area.Height - Px(16));
    // On short, high-DPI desktops keep both options and the action in view.
    bool compact = showRoutes && maxHeight < Px(376);
    int routeHeight = showRoutes ? Px(compact ? 78 : 96) : 0;
    int height = Math.Min(Px(_notes.Expanded ? 482 : 300) + routeHeight, maxHeight);
    int edge = Px(24), cta = Math.Min(Px(126), Math.Max(Px(60), width / 3));
    int bottom = height - Px(compact ? 52 : 62);
    int notesTop = Px(compact ? 108 : 130);
    SuspendLayout();
    ClientSize = new Size(width, height);
    _title.SetBounds(edge, Px(compact ? 43 : 51), Math.Max(0, width - edge * 2), Px(compact ? 34 : 40));
    _detail.SetBounds(edge, _title.Bottom, Math.Max(0, width - edge * 2), Px(24));
    _dismiss.SetBounds(width - Px(47), Px(9), Px(32), Px(32));
    _notes.SetBounds(edge, notesTop, Math.Max(0, width - edge * 2),
      Math.Max(0, bottom - routeHeight - notesTop - Px(compact ? 8 : 16)));
    _routes.Visible = showRoutes;
    if (showRoutes)
    {
      _routes.SetBounds(edge, bottom - routeHeight, _notes.Width, routeHeight - Px(compact ? 8 : 14));
      _routeTitle.SetBounds(0, 0, Px(84), Px(22));
      _switchHint.Text = _progress >= 100 ? "核对 SHA-256" : _download == null ? "使用 GitHub 官方校验值" : "下载中可切换";
      _switchHint.SetBounds(_routeTitle.Right, 0, Math.Max(0, _routes.Width - _routeTitle.Right), _routeTitle.Height);
      _switchHint.Visible = _switchHint.Width >= Px(150);
      int gap = Px(10), optionWidth = Math.Max(0, (_routes.Width - gap) / 2);
      int optionTop = Px(compact ? 22 : 28);
      _official.SetBounds(0, optionTop, optionWidth, _routes.Height - optionTop);
      _mirror.SetBounds(_routes.Width - optionWidth, _official.Top, optionWidth, _official.Height);
      _official.Enabled = _mirror.Enabled = !_checking && !_cancelRequested && _progress < 100;
    }
    _status.SetBounds(edge, bottom - Px(3), Math.Max(0, width - edge * 2 - cta - Px(12)), Px(46));
    foreach (var item in new[] { _apply, _close })
      item.SetBounds(width - edge - cta, bottom, cta, Px(40));
    _close.Visible = _download != null;
    _apply.Visible = _download == null;
    if (Visible)
      Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
        Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
    {
      using var outline = ActionButton.Round(ClientRectangle, Px(16));
      var previous = Region;
      Region = new Region(outline);
      previous?.Dispose();
    }
    ResumeLayout();
    Invalidate();
  }

  protected override void WndProc(ref Message message)
  {
    base.WndProc(ref message);
    if (message.Msg == 0x84 && message.Result == 1)
    {
      var pos = PointToClient(new Point((short)(long)message.LParam, (short)((long)message.LParam >> 16)));
      if (pos.Y >= 0 && pos.Y < Px(48) && !_dismiss.Bounds.Contains(pos)) message.Result = 2;
    }
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.DrawImage(_brand, new Rectangle(Px(24), Px(15), Px(21), Px(21)));
    TextRenderer.DrawText(g, "Codex Skin Studio", _brandFont, new Rectangle(Px(53), Px(10), Px(194), Px(30)),
      _theme.Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    if (_progress >= 0)
    {
      var bar = new Rectangle(_status.Left, _status.Bottom + Px(1), _status.Width, Px(4));
      using var track = new SolidBrush(_theme.Edge);
      using var progress = new SolidBrush(_theme.Primary);
      using var clip = ActionButton.Round(bar, bar.Height);
      g.FillPath(track, clip);
      var saved = g.Save();
      g.SetClip(clip);
      g.FillRectangle(progress, bar.X, bar.Y, bar.Width * _progress / 100f, bar.Height);
      g.Restore(saved);
    }
    using var border = new Pen(_theme.Edge);
    using var shape = ActionButton.Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(14));
    g.DrawPath(border, shape);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) { _historyRequest?.Cancel(); _brand?.Dispose(); _brandFont.Dispose(); }
    base.Dispose(disposing);
  }

  private void RenderRelease()
  {
    _checksumBlocked = false;
    _progress = -1;
    _apply.Enabled = true;
    _status.ForeColor = _theme.Muted;
    var current = StudioUpdateInstaller.Current;
    if (_release is not { } release)
    {
      _title.Text = LocalWorkspace ? "暂无可用更新" : "已是最新版本";
      _detail.Text = VersionLabel;
      _notes.SetContent(ReadCurrentNotes());
      _status.Text = "每 6 小时自动检查更新。";
      _apply.Text = "重新检查";
      _apply.Glyph = ActionGlyph.Refresh;
    }
    else
    {
      _title.Text = $"发现新版本  v{release.Version}";
      _detail.Text = $"当前 v{current}    ·    {release.Size / 1048576d:0.#} MB";
      if (!ReferenceEquals(_historyTarget, release))
      {
        _historyTarget = release;
        _notes.SetContent(release.Notes);
        _ = ShowHistoryAsync(current, release);
      }
      var installed = StudioUpdateInstaller.IsRegisteredInstallation();
      _apply.Text = installed ? "一键更新" : "前往发布页";
      _apply.Glyph = ActionGlyph.Download;
      _status.Text = installed ? "保留壁纸与设置，更新后自动重开。" : "独立运行版请下载完整安装包。";
    }
    Arrange();
  }

  private async Task ShowHistoryAsync(Version current, StudioRelease target)
  {
    _historyRequest?.Cancel();
    using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
    _historyRequest = request;
    try
    {
      var history = await _client.HistoryAsync(current, target.Version, request.Token);
      if (request.IsCancellationRequested || IsDisposed || !ReferenceEquals(target, _release)) return;
      if (history.Earlier.Count > 0 || !history.Complete)
        _notes.SetContent(target.Notes, target.Version, history);
    }
    catch (OperationCanceledException) when (request.IsCancellationRequested) { }
    finally { if (_historyRequest == request) _historyRequest = null; }
  }

  private async Task CheckAsync()
  {
    _checking = true;
    _official.Enabled = _mirror.Enabled = false;
    _title.Text = "正在检查更新…";
    _detail.Text = VersionLabel;
    _status.Text = "";
    _status.ForeColor = _theme.Muted;
    _apply.Enabled = false;
    _apply.Glyph = ActionGlyph.Refresh;
    try
    {
      var result = await _check(_mirror.Checked);
      if (IsDisposed || !Visible) return;
      _release = result;
      RenderRelease();
    }
    catch (Exception error)
    {
      if (IsDisposed || !Visible) return;
      _checksumBlocked = error is ChecksumUnavailableException;
      _notes.SetContent(ReadCurrentNotes());
      _title.Text = "暂时无法检查更新";
      _status.Text = error switch
      {
        ChecksumUnavailableException => "无法获取校验清单，请切换线路后重试。",
        InvalidDataException => "发布信息校验失败，已停止更新。",
        _ => "无法连接 GitHub，请检查网络或使用官方离线安装包。"
      };
      _status.ForeColor = StudioTheme.Current.Error;
      _apply.Text = "重试";
    }
    finally
    {
      _checking = false;
      if (!IsDisposed) { _apply.Enabled = true; Arrange(); }
    }
  }

  internal static string TransferLabel(ReleaseTransfer value, long size)
  {
    string source = value.Mirror ? "镜像" : "GitHub";
    string amount = $"{value.Received / 1048576d:0.0} / {size / 1048576d:0.0} MB";
    if (value.Retrying) return $"正在重连 {source}…\n{amount}";
    var rate = value.BytesPerSecond;
    var speed = rate <= 0 ? "" : rate < 1048576 ? $"  ·  {rate / 1024:0} KB/s" : $"  ·  {rate / 1048576:0.0} MB/s";
    return $"{source}   {Math.Min(99, value.Received * 100 / size)}%{speed}\n{amount}";
  }

  private async Task InstallAsync(StudioRelease release)
  {
    if (!_canInstall()) { _status.Text = "请先保存画面编辑或等待当前操作完成。"; return; }
    if (!StudioUpdateInstaller.IsRegisteredInstallation())
    {
      try { Process.Start(new ProcessStartInfo(StudioUpdateInstaller.Releases) { UseShellExecute = true })?.Dispose(); }
      catch (Exception) { _status.Text = "无法打开浏览器，请稍后重试。"; }
      return;
    }

    using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
    // Per-request and idle timeouts handle stalls. Let slower connections
    // finish while bytes continue arriving.
    cancel.CancelAfter(TimeSpan.FromHours(2));
    using var choice = new ReleaseRouteChoice(_mirror.Checked);
    _route = choice;
    _download = cancel;
    _apply.Enabled = false;
    _close.Text = "取消下载";
    _progress = 0;
    Arrange();
    _close.Focus();
    _status.ForeColor = StudioTheme.Current.Muted;
    _status.Text = _mirror.Checked ? "正在连接镜像…" : "正在连接 GitHub…";
    // A stalled stream produces no progress callbacks. Stop displaying stale
    // throughput while the transport is waiting or changing connections.
    using var stalled = new System.Windows.Forms.Timer { Interval = 3500 };
    long received = 0;
    stalled.Tick += (_, _) =>
    {
      stalled.Stop();
      if (_download != cancel || cancel.IsCancellationRequested || _progress == 100) return;
      _status.Text = received == 0 ? "连接较慢，可切换下载线路。"
        : $"正在等待数据，可切换线路。\n已下载 {received / 1048576d:0.0} MB";
    };
    stalled.Start();
    string? file = null;
    try
    {
      file = StudioUpdateInstaller.CreateDestination(release);
      var progress = new Progress<int>(percent =>
      {
        if (IsDisposed || _download != cancel || cancel.IsCancellationRequested) return;
        _progress = percent < 0 ? 100 : Math.Clamp(percent, 0, 100);
        Invalidate(new Rectangle(_status.Left, _status.Bottom, _status.Width, Px(9)));
        if (_progress == 100)
        {
          stalled.Stop();
          _official.Enabled = _mirror.Enabled = false;
          _switchHint.Text = "核对 SHA-256";
          _status.Text = "正在校验安装包…";
        }
      });
      var details = new Progress<ReleaseTransfer>(value =>
      {
        if (IsDisposed || _download != cancel || cancel.IsCancellationRequested || _progress == 100) return;
        received = value.Received;
        stalled.Stop();
        stalled.Start();
        _status.Text = TransferLabel(value, release.Size);
      });
      await _client.DownloadAsync(release, file, progress, cancel.Token, transfer: details, choice: choice);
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
        _ when cancel.IsCancellationRequested && _cancelRequested => "下载已取消。当前版本未改变。",
        OperationCanceledException or System.Net.Http.HttpRequestException => "网络连接中断，请切换线路后重试。",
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
      _route = null;
      _download = null;
      _cancelRequested = false;
      if (!IsDisposed && Installer == null) { Arrange(); _apply.Focus(); }
      if (Installer == null && file != null) StudioUpdateInstaller.Discard(file);
    }
    if (Installer != null && !IsDisposed) Close();
  }

  // Keep both routes in one native radio group so keyboard users and screen
  // readers can choose the first request before the installer is downloaded.
  private sealed class DownloadOption : RadioButton
  {
    private readonly string _caption;
    private readonly string _detail;
    private bool _hovered;

    internal DownloadOption(string caption, string detail)
    {
      _caption = AccessibleName = caption;
      _detail = AccessibleDescription = detail;
      Text = caption + Environment.NewLine + detail;
      AutoSize = false;
      Cursor = Cursors.Hand;
      DoubleBuffered = true;
      ResizeRedraw = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hovered = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
      if (SystemInformation.HighContrast) { base.OnPaint(e); return; }
      int Dp(int n) => LogicalToDeviceUnits(n);
      if (Width < Dp(48) || Height < Dp(20)) return;
      var theme = StudioTheme.Current;
      var g = e.Graphics;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      bool selected = Checked && Enabled;
      var ink = selected ? theme.Accent : Enabled ? theme.Ink : theme.Muted;
      var bounds = new Rectangle(1, 1, Width - 3, Height - 3);
      using var shape = ActionButton.Round(bounds, Dp(9));
      using var fill = new SolidBrush(selected ? theme.Selection : Enabled && _hovered ? theme.Hover : theme.Surface);
      using var edge = new Pen(selected || (Enabled && _hovered) ? theme.Accent : theme.Edge, DeviceDpi / 96f);
      g.FillPath(fill, shape);
      g.DrawPath(edge, shape);
      var radio = new Rectangle(Dp(13), (Height - Dp(14)) / 2, Dp(14), Dp(14));
      using var ring = new Pen(selected ? theme.Accent : theme.Muted, 1.4f * DeviceDpi / 96f);
      g.DrawEllipse(ring, radio);
      if (Checked)
      {
        radio.Inflate(-Dp(3), -Dp(3));
        using var dot = new SolidBrush(ink);
        g.FillEllipse(dot, radio);
      }
      const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
        | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
      var line = new Rectangle(Dp(37), Height / 2 - Dp(20), Width - Dp(44), Dp(20));
      TextRenderer.DrawText(g, _caption, StudioTypography.For(9.75f, FontStyle.Bold), line, ink, flags);
      line.Y += line.Height;
      TextRenderer.DrawText(g, _detail, StudioTypography.For(8.75f, FontStyle.Regular), line, theme.Muted, flags);
      if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(bounds, -Dp(4), -Dp(4)), ink, fill.Color);
    }
  }
}
