using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal sealed class StudioUpdateDialog : Form
{
  private readonly StudioReleaseClient _client;
  private readonly Func<Task<StudioRelease?>> _check;
  private readonly Func<bool> _canInstall;
  private readonly CancellationToken _lifetime;
  private CancellationTokenSource? _download;
  private StudioRelease? _release;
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

  internal StudioUpdateDialog(StudioReleaseClient client, Func<Task<StudioRelease?>> check,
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
    _title.Font = StudioTypography.For(17, FontStyle.Bold);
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
    _apply.TabIndex = 0;
    _close.TabIndex = 1;
    _notes.TabIndex = 2;
    _dismiss.TabIndex = 3;
    _apply.Click += async (_, _) =>
    {
      if (_checking || _download != null) return;
      if (_release == null) await CheckAsync();
      else await InstallAsync(_release);
    };
    _notes.ExpandedChanged += (_, _) => Arrange();
    Controls.AddRange([_title, _detail, _notes, _status, _apply, _close, _dismiss]);
    CancelButton = _dismiss;
    _dismiss.DialogResult = DialogResult.None;
    _title.Text = "正在检查更新…";
    _detail.Text = $"当前版本  v{StudioUpdateInstaller.Current}";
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
      _download.Cancel();
      _status.Text = "正在取消下载…";
    };
  }

  private static string ReadCurrentNotes()
  {
    using var stream = typeof(StudioUpdateDialog).Assembly.GetManifestResourceStream("Studio.ReleaseNotes.md");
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
    var area = Screen.FromControl(Owner ?? this).WorkingArea;
    var width = Math.Min(Px(474), area.Width - Px(16));
    var height = Math.Min(Px(_notes.Expanded ? 482 : 300), area.Height - Px(16));
    int edge = Px(24), cta = Px(126), bottom = height - Px(62);
    SuspendLayout();
    ClientSize = new Size(width, height);
    _title.SetBounds(edge, Px(51), width - edge * 2 - Px(118), Px(40));
    _detail.SetBounds(edge, Px(91), width - edge * 2 - Px(118), Px(24));
    _dismiss.SetBounds(width - Px(47), Px(9), Px(32), Px(32));
    _notes.SetBounds(edge, Px(133), width - edge * 2, Math.Max(Px(56), bottom - Px(153)));
    _status.SetBounds(edge, bottom - Px(3), width - edge * 2 - cta - Px(12), Px(46));
    foreach (var item in new[] { _apply, _close })
      item.SetBounds(width - edge - cta, bottom, cta, Px(40));
    _close.Visible = _download != null;
    _apply.Visible = _download == null;
    if (Visible)
      Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
        Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
    {
      using var outline = ActionButton.Round(ClientRectangle, Px(24));
      Region = new Region(outline);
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
    if (!SystemInformation.HighContrast)
    {
      // The two fine ribbons echo the Studio icon. They never run behind text.
      var save = g.Save();
      g.TranslateTransform(Width - Px(144), Px(50));
      g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
      var violet = _theme.IsDark ? Color.FromArgb(196, 160, 255) : Color.FromArgb(116, 89, 220);
      var blue = _theme.IsDark ? Color.FromArgb(111, 215, 247) : Color.FromArgb(32, 153, 205);
      for (var i = 0; i < 21; ++i)
      {
        float t = i / 20f;
        using var pen = new Pen(Color.FromArgb(105 + i * 5, StudioTheme.Mix(violet, blue, t)), .85f);
        g.DrawBezier(pen, 5, 45, 44, 101 - 79*t, 78, -52 + 80*t, 121, 19);
      }
      g.Restore(save);
    }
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
    using var shape = ActionButton.Round(new Rectangle(0, 0, Width - 1, Height - 1), Px(18));
    g.DrawPath(border, shape);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) { _brand?.Dispose(); _brandFont.Dispose(); }
    base.Dispose(disposing);
  }

  private void RenderRelease()
  {
    _progress = -1;
    _apply.Enabled = true;
    _status.ForeColor = _theme.Muted;
    var current = StudioUpdateInstaller.Current;
    if (_release is not { } release)
    {
      _title.Text = "已是最新版本";
      _detail.Text = $"v{current}    ·    刚刚检查";
      _notes.SetContent(ReadCurrentNotes());
      _status.Text = "每 6 小时自动检查更新。";
      _apply.Text = "重新检查";
      _apply.Glyph = ActionGlyph.Refresh;
    }
    else
    {
      _title.Text = $"发现新版本  v{release.Version}";
      _detail.Text = $"当前 v{current}    ·    {release.Size / 1048576d:0.#} MB";
      _notes.SetContent(release.Notes);
      var installed = StudioUpdateInstaller.IsRegisteredInstallation();
      _apply.Text = installed ? "一键更新" : "前往发布页";
      _apply.Glyph = ActionGlyph.Download;
      _status.Text = installed ? "保留壁纸与设置，更新后自动重开。" : "独立运行版请下载完整安装包。";
    }
    Arrange();
  }

  private async Task CheckAsync()
  {
    _checking = true;
    _title.Text = "正在检查更新…";
    _detail.Text = $"当前版本   v{StudioUpdateInstaller.Current}";
    _status.Text = "";
    _status.ForeColor = _theme.Muted;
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
      _status.Text = "请检查网络连接，稍后再试。";
      _status.ForeColor = StudioTheme.Current.Error;
      _apply.Text = "重试";
    }
    finally { _checking = false; if (!IsDisposed) _apply.Enabled = true; }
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
    cancel.CancelAfter(TimeSpan.FromMinutes(20));
    _download = cancel;
    _apply.Enabled = false;
    _close.Text = "取消下载";
    _progress = 0;
    Arrange();
    _close.Focus();
    _status.ForeColor = StudioTheme.Current.Muted;
    _status.Text = "正在连接 GitHub…";
    string? file = null;
    try
    {
      file = StudioUpdateInstaller.CreateDestination(release);
      var progress = new Progress<int>(percent =>
      {
        if (IsDisposed || _download != cancel || cancel.IsCancellationRequested) return;
        _progress = percent < 0 ? 100 : Math.Clamp(percent, 0, 100);
        Invalidate(new Rectangle(_status.Left, _status.Bottom, _status.Width, Px(9)));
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
      if (!IsDisposed && Installer == null) { Arrange(); _apply.Focus(); }
      _cancelRequested = false;
      if (Installer == null && file != null) StudioUpdateInstaller.Discard(file);
    }
    if (Installer != null && !IsDisposed) Close();
  }

}
