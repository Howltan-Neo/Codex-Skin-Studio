using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private StudioCaption? _caption;
  private bool _localWallpaperActivity;
  private string? _rotationWallpaperActivity;
  private void SetLocalWallpaperActivity(bool active) { _localWallpaperActivity = active; UpdateWallpaperActivity(); }
  private void OnWallpaperSwitchActivity(string? activity)
  {
    if (IsDisposed || _disposed) return;
    if (InvokeRequired)
    {
      try { BeginInvoke(() => OnWallpaperSwitchActivity(activity)); }
      catch (InvalidOperationException) { } // The window can close while a switch finishes.
      return;
    }
    _rotationWallpaperActivity = activity;
    UpdateWallpaperActivity();
  }
  private void UpdateWallpaperActivity() => _caption?.SetActivity(
    _rotationWallpaperActivity ?? (_localWallpaperActivity ? "正在应用壁纸" : null));

  private bool _pressedMaximize;
  private bool _trackingCaptionLeave;

  [StructLayout(LayoutKind.Sequential)]
  private struct MouseTracking
  {
    public uint Size, Flags;
    public nint Window;
    public uint HoverTime;
  }

  [DllImport("user32.dll")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool TrackMouseEvent(ref MouseTracking tracking);

  protected override CreateParams CreateParams
  {
    get
    {
      var parameters = base.CreateParams;
      // Keep the sizing frame and system commands. The client owns the title strip.
      parameters.Style &= ~0x00C00000; // WS_CAPTION
      return parameters;
    }
  }

  private void InstallStudioCaption(TableLayoutPanel commands, Control status)
  {
    _usage.BackColor = Canvas;
    ConnectUsage();
    _caption = new StudioCaption(this, commands, status, _usage) { Dock = DockStyle.Top, Height = 51 };
    Controls.Add(_caption);
  }

  protected override void WndProc(ref Message m)
  {
    const int hitTest = 0x84, nonClientMove = 0xA0, nonClientLeave = 0x2A2;
    const int nonClientDown = 0xA1, nonClientUp = 0xA2, clientUp = 0x202, maxButton = 9;
    if (_caption is { IsHandleCreated: true } caption)
    {
      if (m.Msg == nonClientDown && m.WParam == maxButton)
      {
        _pressedMaximize = true;
        Capture = true;
        caption.SetMaxPressed(true);
        return;
      }
      if (_pressedMaximize && m.Msg is clientUp or nonClientUp)
      {
        _pressedMaximize = false;
        caption.SetMaxPressed(false);
        Capture = false;
        var point = MessagePoint(m.LParam);
        if (m.Msg == clientUp) point = PointToScreen(point);
        if (caption.HitTest(caption.PointToClient(point)) == maxButton) caption.ToggleMaximize();
        return;
      }
      if (_pressedMaximize && m.Msg is 0x200 or nonClientMove)
      {
        var point = MessagePoint(m.LParam);
        if (m.Msg == 0x200) point = PointToScreen(point);
        caption.SetMaxPressed(caption.IsOverMaximize(point));
      }
      if (m.Msg is 0x215 or 0x1F or 0x0008) // Capture changed, cancel mode, or lost focus.
      {
        _pressedMaximize = false;
        caption.SetMaxPressed(false);
        caption.SetMaxHover(false);
      }
    }
    base.WndProc(ref m);
    if (_caption is null || IsDisposed || !_caption.IsHandleCreated) return;
    if (m.Msg == hitTest && m.Result == 1) // HTCLIENT
    {
      var screen = MessagePoint(m.LParam);
      var point = _caption.PointToClient(screen);
      if (_caption.ClientRectangle.Contains(point)) m.Result = _caption.HitTest(point);
    }
    else if (m.Msg == nonClientMove)
    {
      var overMaximize = m.WParam == maxButton;
      _caption.SetMaxHover(overMaximize);
      if (overMaximize && !_trackingCaptionLeave)
      {
        var tracking = new MouseTracking { Size = (uint)Marshal.SizeOf<MouseTracking>(), Flags = 0x12, Window = Handle };
        _trackingCaptionLeave = TrackMouseEvent(ref tracking); // TME_LEAVE | TME_NONCLIENT
      }
    }
    else if (m.Msg == nonClientLeave)
    {
      _trackingCaptionLeave = false;
      _caption.SetMaxHover(false);
    }
  }

  private static Point MessagePoint(nint value) => new((short)(long)value, (short)((long)value >> 16));

  private sealed class StudioCaption : Panel
  {
    private readonly Form _form;
    private readonly Bitmap _logo;
    private Bitmap? _scaledLogo;
    private readonly CaptionButton _minimize;
    private readonly CaptionButton _maximize;
    private readonly CaptionButton _close;
    private readonly Font _wordmark = new("Segoe UI Semibold", 11.5f, FontStyle.Regular);
    private readonly TableLayoutPanel _commands;
    private readonly Control _status, _usageIndicator;
    private bool _maximized;
    private readonly System.Windows.Forms.Timer _activityDelay = new() { Interval = 160 };
    private readonly System.Windows.Forms.Timer _activityAnimation = new() { Interval = 16 };
    private long _activityShownAt;
    private readonly WallpaperActivity _activity = new();
    private string? _activityText;
    private bool _activityVisible;

    internal StudioCaption(Form form, TableLayoutPanel commands, Control status, Control usageIndicator)
    {
      _form = form;
      _commands = commands;
      _status = status;
      _usageIndicator = usageIndicator;
      _commands.Dock = _status.Dock = DockStyle.None;
      Controls.AddRange([_status, _commands, _usageIndicator, _activity]);
      _activity.Visible = false;
      _activityDelay.Tick += (_, _) =>
      {
        _activityDelay.Stop();
        _activityVisible = _activityText is not null;
        if (_activityVisible) _activityShownAt = Environment.TickCount64;
        _activity.Visible = _activityVisible && _form.WindowState != FormWindowState.Minimized;
        UpdateActivityAnimation();
        PerformLayout();
        Invalidate();
      };
      _activityAnimation.Tick += (_, _) =>
        _activity.Invalidate(new Rectangle(0, 0, LogicalToDeviceUnits(30), _activity.Height));
      using var master = LoadBrandIcon(256);
      _logo = master.ToBitmap();
      AccessibleName = form.Text;
      AccessibleRole = AccessibleRole.TitleBar;
      DoubleBuffered = true;
      _minimize = Button("最小化", 0, () => form.WindowState = FormWindowState.Minimized);
      _maximize = Button("最大化", 1, ToggleMaximize);
      _close = Button("关闭", 2, form.Close);
      Controls.AddRange([_minimize, _maximize, _close]);
      form.SizeChanged += OnWindowSizeChanged;
    }

    private CaptionButton Button(string label, int action, Action invoke)
    {
      var button = new CaptionButton(action) { AccessibleName = label, TabStop = false };
      button.Click += (_, _) => invoke();
      if (action != 1) button.MouseEnter += (_, _) => SetMaxHover(false);
      return button;
    }

    private void OnWindowSizeChanged(object? sender, EventArgs e)
    {
      _activity.Visible = _activityVisible && _form.WindowState != FormWindowState.Minimized;
      UpdateActivityAnimation();
      bool maximized = _form.WindowState == FormWindowState.Maximized;
      if (_maximized == maximized) return;
      _maximized = maximized;
      _maximize.Restore = maximized;
      _maximize.AccessibleName = maximized ? "还原" : "最大化";
      _maximize.Invalidate();
    }

    internal void SetActivity(string? text)
    {
      if (IsDisposed || Disposing || _activityText == text) return;
      _activityText = text;
      if (text is not null)
      {
        _activity.Text = text;
        _activity.AccessibleName = text;
        if (!_activityVisible) { _activityDelay.Stop(); _activityDelay.Interval = 160; _activityDelay.Start(); }
        else { _activityDelay.Stop(); _activity.Invalidate(); }
      }
      else if (_activityVisible)
      {
        _activityDelay.Stop();
        _activityDelay.Interval = (int)Math.Max(1, _activityShownAt + 300 - Environment.TickCount64);
        _activityDelay.Start();
      }
      else _activityDelay.Stop();
    }
    private void UpdateActivityAnimation()
    {
      if (_activity.Visible && _form.Visible && _form.WindowState != FormWindowState.Minimized &&
          !SystemInformation.HighContrast && System.Windows.SystemParameters.ClientAreaAnimation)
        _activityAnimation.Start();
      else _activityAnimation.Stop();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
      base.OnVisibleChanged(e);
      if (_activityAnimation is not null) UpdateActivityAnimation();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
      base.OnLayout(e);
      if (_close is null) return;
      int w = LogicalToDeviceUnits(46);
      _close.SetBounds(Width - w, 0, w, Height);
      _maximize.SetBounds(Width - 2 * w, 0, w, Height);
      _minimize.SetBounds(Width - 3 * w, 0, w, Height);
      int Px(int n) => LogicalToDeviceUnits(n);
      int limit = _minimize.Left - Px(12);
      bool compact = Width < Px(805);
      // Round the columns separately at fractional DPI. The start action
      // always retains its label; secondary controls compact first.
      int start = Px(compact ? 116 : 128), pause = Px(compact ? 36 : 102);
      int inspector = Px(compact ? 36 : 41), updates = Px(compact ? 36 : 103);
      int controlsWidth = start + pause + inspector + updates;
      if (_commands.ColumnStyles[0].Width != start || _commands.ColumnStyles[1].Width != pause ||
          _commands.ColumnStyles[2].Width != inspector || _commands.ColumnStyles[3].Width != updates)
      {
        _commands.SuspendLayout();
        _commands.ColumnStyles[0].Width = start;
        _commands.ColumnStyles[1].Width = pause;
        _commands.ColumnStyles[2].Width = inspector;
        _commands.ColumnStyles[3].Width = updates;
        if (_commands.GetControlFromPosition(1, 0) is ActionButton playback) playback.StudioIconOnly = compact;
        if (_commands.GetControlFromPosition(3, 0) is ActionButton release) release.StudioIconOnly = compact;
        _commands.ResumeLayout(true);
      }
      _commands.SetBounds(limit - controlsWidth, (Height - Px(36)) / 2, controlsWidth, Px(36));
      int space = Math.Max(0, _commands.Left - Px(205));
      _status.Visible = space >= Px(201) && !_activityVisible;
      int statusWidth = Math.Min(space, Px(201));
      int meterWidth = Math.Clamp(space - statusWidth, 0, Px(206));
      _usageIndicator.Visible = meterWidth >= Px(156);
      int y = (Height - Px(30)) / 2;
      _status.SetBounds(Px(191), y, _usageIndicator.Visible ? statusWidth : Math.Min(space, Px(302)), Px(30));
      _usageIndicator.SetBounds(_status.Right, y, meterWidth, Px(30));
      int activityWidth = Px(124);
      int activityLeft = space >= activityWidth ? Px(191) : Px(48);
      _activity.SetBounds(activityLeft, y, Math.Max(0, Math.Min(activityWidth, _commands.Left - activityLeft - Px(4))), Px(30));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
      base.OnPaint(e);
      var g = e.Graphics;
      int size = LogicalToDeviceUnits(24), left = LogicalToDeviceUnits(15);
      if (_scaledLogo?.Width != size)
      {
        _scaledLogo?.Dispose();
        _scaledLogo = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var raster = Graphics.FromImage(_scaledLogo);
        raster.InterpolationMode = InterpolationMode.HighQualityBicubic;
        raster.PixelOffsetMode = PixelOffsetMode.Half;
        raster.DrawImage(_logo, new Rectangle(0, 0, size, size), 0, 0, _logo.Width, _logo.Height, GraphicsUnit.Pixel);
      }
      g.DrawImageUnscaled(_scaledLogo, left, (Height - size) / 2);
      int textLeft = left + size + LogicalToDeviceUnits(9);
      int room = _commands.Left - textLeft;
      var title = room >= LogicalToDeviceUnits(153) ? _form.Text :
        room >= LogicalToDeviceUnits(94) ? "Skin Studio" : "Studio";
      if (_activityVisible && _activity.Left < LogicalToDeviceUnits(191)) return;
      TextRenderer.DrawText(g, title, _wordmark,
        new Rectangle(textLeft, 0, Math.Max(1, Math.Min(_commands.Left, _status.Visible ? _status.Left : _commands.Left) - textLeft - 4), Height), ForeColor,
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }

    internal int HitTest(Point p)
    {
      if (_commands.Bounds.Contains(p)) return 1;
      if (_maximize.Bounds.Contains(p)) return 9; // HTMAXBUTTON, also exposes Windows 11 Snap layouts
      if (_close.Bounds.Contains(p) || _minimize.Bounds.Contains(p)) return 1;
      return p.X < LogicalToDeviceUnits(42) ? 3 : 2; // HTSYSMENU, HTCAPTION
    }

    internal void SetMaxHover(bool value) => _maximize.SetHot(value);
    internal void SetMaxPressed(bool value) => _maximize.SetPressed(value);
    internal bool IsOverMaximize(Point screen) => _maximize.Bounds.Contains(PointToClient(screen));
    internal void ToggleMaximize() => _form.WindowState = _maximized ? FormWindowState.Normal : FormWindowState.Maximized;

    protected override void WndProc(ref Message m)
    {
      if (m.Msg == 0x84) { m.Result = -1; return; } // let the sizing window handle caption dragging
      base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
      if (disposing) { _activityDelay.Dispose(); _activityAnimation.Dispose(); _form.SizeChanged -= OnWindowSizeChanged; _wordmark.Dispose(); _scaledLogo?.Dispose(); _logo.Dispose(); }
      base.Dispose(disposing);
    }
  }

  private sealed class WallpaperActivity : Control
  {
    internal WallpaperActivity() { DoubleBuffered = true; AccessibleRole = AccessibleRole.StaticText; TabStop = false; }
    protected override void WndProc(ref Message m)
    {
      if (m.Msg == 0x84) { m.Result = -1; return; } // Preserve caption dragging.
      base.WndProc(ref m);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
      base.OnPaint(e);
      var g = e.Graphics;
      var theme = StudioTheme.Current;
      bool contrast = SystemInformation.HighContrast;
      var ink = contrast ? SystemColors.WindowText : theme.Ink;
      var accent = contrast ? SystemColors.WindowText : theme.Accent;
      var fill = contrast ? SystemColors.Window : StudioTheme.Mix(theme.Canvas, theme.Accent, .10f);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using var brush = new SolidBrush(fill);
      using var shape = ActionButton.Round(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), LogicalToDeviceUnits(11));
      g.FillPath(brush, shape);
      float scale = DeviceDpi / 96f, size = 16 * scale;
      var ring = new RectangleF(10 * scale, (Height - size) / 2, size, size);
      using var track = new Pen(contrast ? SystemColors.GrayText : StudioTheme.Mix(fill, accent, .25f), 2 * scale);
      using var arc = new Pen(accent, 2 * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
      g.DrawEllipse(track, ring);
      float angle = System.Windows.SystemParameters.ClientAreaAnimation && !contrast ? (float)(Environment.TickCount64 % 900) * .4f : -90f;
      g.DrawArc(arc, ring, angle, 105);
      var left = LogicalToDeviceUnits(34);
      if (e.ClipRectangle.Right <= left) return;
      TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Math.Max(0, Width - left - LogicalToDeviceUnits(5)), Height), ink,
        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
    }
  }

  private sealed class CaptionButton : Button
  {
    private readonly int _command;
    private bool _hot;
    private bool _pressed;
    internal bool Restore { get; set; }
    internal CaptionButton(int command)
    {
      _command = command;
      DoubleBuffered = true;
      AccessibleRole = AccessibleRole.PushButton;
      FlatStyle = FlatStyle.Flat;
      FlatAppearance.BorderSize = 0;
    }
    internal void SetHot(bool value)
    {
      if (value == _hot) return;
      _hot = value;
      Invalidate();
    }
    internal void SetPressed(bool value)
    {
      if (value == _pressed) return;
      _pressed = value;
      Invalidate();
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
      base.OnMouseDown(e);
      if (e.Button == MouseButtons.Left) SetPressed(true);
    }
    protected override void OnMouseUp(MouseEventArgs e) { SetPressed(false); base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); SetPressed(false); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHot(true); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(false); }
    protected override void WndProc(ref Message m)
    {
      if (m.Msg == 0x84 && _command == 1) { m.Result = -1; return; }
      base.WndProc(ref m);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
      var g = e.Graphics;
      var theme = StudioTheme.Current;
      g.Clear(Parent?.BackColor ?? theme.Canvas);
      var ink = ForeColor;
      if (_hot || (_command == 1 && _pressed))
      {
        bool close = _command == 2;
        var fill = close ? (theme.IsDark ? Color.FromArgb(76, 44, 54) : Color.FromArgb(251, 222, 226)) : theme.Hover;
        ink = close ? (theme.IsDark ? Color.FromArgb(255, 169, 181) : Color.FromArgb(154, 37, 58)) : theme.Ink;
        if (SystemInformation.HighContrast) { fill = SystemColors.Highlight; ink = SystemColors.HighlightText; }
        else if (_pressed && (_hot || _command == 1)) fill = StudioTheme.Mix(fill, ink, .16f);
        var inset = LogicalToDeviceUnits(5);
        var area = Rectangle.Inflate(ClientRectangle, -inset, -inset);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var face = new SolidBrush(fill);
        using var path = ActionButton.Round(area, LogicalToDeviceUnits(12));
        g.FillPath(face, path);
      }
      float s = DeviceDpi / 96f;
      g.TranslateTransform(Width / 2f, Height / 2f);
      g.ScaleTransform(s, s);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using var pen = new Pen(ink, 1.1f);
      if (_command == 0) g.DrawLine(pen, -5, 0, 5, 0);
      else if (_command == 2) { g.DrawLine(pen, -4.5f, -4.5f, 4.5f, 4.5f); g.DrawLine(pen, -4.5f, 4.5f, 4.5f, -4.5f); }
      else if (Restore) { g.DrawLines(pen, [new PointF(-2, -3), new(-2, -5), new(5, -5), new(5, 2), new(3, 2)]); g.DrawRectangle(pen, -5, -2, 7.5f, 7.5f); }
      else g.DrawRectangle(pen, -4.5f, -4.5f, 9, 9);
    }
  }
}
