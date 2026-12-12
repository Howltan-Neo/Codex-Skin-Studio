using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A dedicated viewport for the single autosized settings page stack. The slot
// is reserved even when the content fits so rows never jump when pages change.
internal sealed class StudioSettingsViewport : Panel, IStudioScrollViewport
{
  private Control? _content;
  private readonly Panel _host = new() { Margin = Padding.Empty, Padding = Padding.Empty };
  private bool _reparenting;
  private int _offset;
  private int _maximum;
  private int _wheelRemainder;
  private bool _updating;
  private bool _updateQueued;
  private int _measuredWidth = -1, _measuredHeight;
  private bool _dragging;
  private bool _hovered;
  private int _dragStartY;
  private int _dragStartOffset;

  internal StudioSettingsViewport()
  {
    AutoScroll = false;
    TabStop = true;
    AccessibleRole = AccessibleRole.Pane;
    AccessibleDescription = "使用滚轮或方向键滚动设置，按 Home 返回顶部。";
    SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    Controls.Add(_host);
  }

  // Creating all Win32 child handles on the first press made an otherwise
  // small tab change noticeably slower. Prepare a few controls between input
  // events, once, after the workbench is on screen. A tray-only startup never
  // starts this operation. No idle timer remains afterwards.
  private Queue<Control>? _pendingHandles;
  private bool _preparing;
  private CancellationToken _lifetime;

  internal void PrepareOnFirstShow(IEnumerable<Control> pages, CancellationToken lifetime)
  {
    _pendingHandles = new Queue<Control>(pages);
    _lifetime = lifetime;
    VisibleChanged += ContinuePreparing;
    HandleCreated += ContinuePreparing;
  }

  private async void ContinuePreparing(object? sender, EventArgs args)
  {
    if (_preparing || _pendingHandles is not { } queue || !Visible || !IsHandleCreated || IsDisposed ||
        _lifetime.IsCancellationRequested || SynchronizationContext.Current is null) return;
    _preparing = true;
    try
    {
      await Task.Delay(650, _lifetime);
      while (queue.Count != 0 && !IsDisposed && IsHandleCreated && Visible)
      {
        if (FindForm() is not { Visible: true, WindowState: not FormWindowState.Minimized }) return;
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (queue.TryDequeue(out var child))
        {
          if (child.IsDisposed) continue;
          if (ReferenceEquals(child.Parent, _content) && child.Width != ContentWidth) child.Width = ContentWidth;
          if (!child.IsHandleCreated) _ = child.Handle;
          if (child.HasChildren)
            foreach (Control control in child.Controls) queue.Enqueue(control);
          if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 2) break;
        }
        if (queue.Count != 0) await Task.Delay(20, _lifetime);
      }
      if (queue.Count != 0) return;
      _pendingHandles = null;
      VisibleChanged -= ContinuePreparing;
      HandleCreated -= ContinuePreparing;
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    finally { _preparing = false; }
  }

  private int Slot => Math.Max(1, (int)Math.Round(8 * DeviceDpi / 96d));
  private int ContentWidth => Math.Max(0, ClientSize.Width - Slot);

  protected override void OnControlAdded(ControlEventArgs e)
  {
    base.OnControlAdded(e);
    if (e.Control is not { } control) return;
    if (ReferenceEquals(control, _host)) return;
    if (_content is null)
    {
      _content = control;
      // Keep the page docked to a separate fixed-width host while moving the host.
      // A directly undocked AutoSize panel shrinks its width to its preferred size.
      _reparenting = true;
      try { _host.Controls.Add(control); }
      finally { _reparenting = false; }
    }
    Attach(control);
    QueueGeometryUpdate();
  }

  protected override void OnControlRemoved(ControlEventArgs e)
  {
    if (e.Control is { } control)
    {
      if (_reparenting) { base.OnControlRemoved(e); return; }
      Detach(control);
      if (ReferenceEquals(control, _content)) _content = null;
    }
    base.OnControlRemoved(e);
    QueueGeometryUpdate();
  }

  private void Attach(Control control)
  {
    control.ControlAdded += DescendantAdded;
    control.ControlRemoved += DescendantRemoved;
    control.VisibleChanged += ContentChanged;
    control.SizeChanged += ContentChanged;
    control.Enter += DescendantEntered;
    foreach (Control child in control.Controls) Attach(child);
  }

  private void Detach(Control control)
  {
    control.ControlAdded -= DescendantAdded;
    control.ControlRemoved -= DescendantRemoved;
    control.VisibleChanged -= ContentChanged;
    control.SizeChanged -= ContentChanged;
    control.Enter -= DescendantEntered;
    foreach (Control child in control.Controls) Detach(child);
  }

  private void DescendantAdded(object? sender, ControlEventArgs e)
  {
    if (e.Control is { } control) Attach(control);
    QueueGeometryUpdate();
  }

  private void DescendantRemoved(object? sender, ControlEventArgs e)
  {
    if (e.Control is { } control) Detach(control);
    QueueGeometryUpdate();
  }

  private void ContentChanged(object? sender, EventArgs e) => QueueGeometryUpdate();

  private void QueueGeometryUpdate()
  {
    if (_updating || IsDisposed) return;
    _measuredWidth = -1;
    if (_updateQueued) return;
    if (!IsHandleCreated) { UpdateGeometry(); return; }
    _updateQueued = true;
    try
    {
      BeginInvoke((Action)(() =>
      {
        _updateQueued = false;
        if (!IsDisposed) UpdateGeometry();
      }));
    }
    catch (InvalidOperationException) { _updateQueued = false; }
  }

  protected override void OnLayout(LayoutEventArgs levent)
  {
    base.OnLayout(levent);
    UpdateGeometry();
  }

  private void UpdateGeometry()
  {
    if (_updating || _content is null || _content.IsDisposed) return;
    _updating = true;
    try
    {
      var width = ContentWidth;
      // A change to the viewport's height only affects the scroll range.
      // Width, page selection and child geometry invalidate this measurement.
      if (_measuredWidth != width)
      {
        if (_host.Width != width) _host.Width = width;
        var preferred = _content.GetPreferredSize(new Size(width, 0));
        _measuredHeight = _content.AutoSize ? preferred.Height : Math.Max(_content.Height, preferred.Height);
        _measuredWidth = width;
      }
      var height = _measuredHeight;
      _maximum = Math.Max(0, height - ClientSize.Height);
      _offset = Math.Clamp(_offset, 0, _maximum);
      var bounds = new Rectangle(0, -_offset, width, height);
      if (_host.Bounds != bounds) _host.Bounds = bounds;
    }
    finally { _updating = false; }
    Invalidate(new Rectangle(ContentWidth, 0, Slot, Height));
  }

  internal int ScrollOffset => _offset;

  internal void ScrollToStart() => RestoreScroll(0);

  internal void RestoreScroll(int position)
  {
    _offset = position;
    _measuredWidth = -1;
    UpdateGeometry();
  }

  private void SetOffset(int value)
  {
    var next = Math.Clamp(value, 0, _maximum);
    if (next == _offset) return;
    _offset = next;
    _host.Top = -_offset;
    Invalidate(new Rectangle(ContentWidth, 0, Slot, Height));
  }

  private Rectangle ThumbBounds()
  {
    if (_maximum <= 0 || Height <= 0) return Rectangle.Empty;
    var margin = Math.Max(1, (int)Math.Round(2 * DeviceDpi / 96d));
    var trackHeight = Math.Max(1, Height - margin * 2);
    var total = _maximum + ClientSize.Height;
    var minHeight = Math.Min(trackHeight, Math.Max(12, (int)Math.Round(24 * DeviceDpi / 96d)));
    var height = Math.Clamp((int)Math.Round(trackHeight * ClientSize.Height / (double)Math.Max(1, total)), minHeight, trackHeight);
    var y = margin + (int)Math.Round((trackHeight - height) * _offset / (double)_maximum);
    return new Rectangle(ContentWidth + margin, y, Math.Max(1, Slot - margin * 2), height);
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var thumb = ThumbBounds();
    if (thumb.Width < 2 || thumb.Height < 2) return;
    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
    using var shape = ActionButton.Round(thumb, Math.Min(thumb.Width, thumb.Height));
    using var brush = new SolidBrush(SystemInformation.HighContrast ? SystemColors.WindowText :
      _dragging || _hovered ? StudioTheme.Current.Muted : StudioTheme.Current.Edge);
    e.Graphics.FillPath(brush, shape);
  }

  protected override void OnMouseWheel(MouseEventArgs e)
  {
    base.OnMouseWheel(e);
    var lines = SystemInformation.MouseWheelScrollLines;
    if (lines == 0) return;
    var distance = lines < 0 ? ClientSize.Height : lines * Math.Max(12, Font.Height);
    // Preserve partial wheel deltas from precision touchpads.
    _wheelRemainder += e.Delta * distance;
    var pixels = _wheelRemainder / 120;
    _wheelRemainder %= 120;
    if (pixels != 0) SetOffset(_offset - pixels);
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left || e.X < ContentWidth || _maximum == 0) return;
    Focus();
    var thumb = ThumbBounds();
    if (e.Y < thumb.Top) { SetOffset(_offset - ClientSize.Height); return; }
    if (e.Y > thumb.Bottom) { SetOffset(_offset + ClientSize.Height); return; }
    _dragging = true;
    _dragStartY = e.Y;
    _dragStartOffset = _offset;
    Capture = true;
    Invalidate();
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    var hover = e.X >= ContentWidth && _maximum > 0;
    if (_hovered != hover) { _hovered = hover; Invalidate(); }
    if (!_dragging) return;
    var thumb = ThumbBounds();
    var track = Math.Max(1, Height - 2 * Math.Max(1, (int)Math.Round(2 * DeviceDpi / 96d)) - thumb.Height);
    SetOffset(_dragStartOffset + (int)Math.Round((e.Y - _dragStartY) * _maximum / (double)track));
  }

  protected override void OnMouseUp(MouseEventArgs e)
  {
    base.OnMouseUp(e);
    if (e.Button == MouseButtons.Left && _dragging) Capture = false;
  }

  protected override void OnMouseCaptureChanged(EventArgs e)
  {
    base.OnMouseCaptureChanged(e);
    if (!Capture && _dragging) { _dragging = false; Invalidate(); }
  }

  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; Invalidate(); }

  protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is
    Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(keyData);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    switch (e.KeyCode)
    {
      case Keys.Up: SetOffset(_offset - Font.Height); break;
      case Keys.Down: SetOffset(_offset + Font.Height); break;
      case Keys.PageUp: SetOffset(_offset - ClientSize.Height); break;
      case Keys.PageDown: SetOffset(_offset + ClientSize.Height); break;
      case Keys.Home: SetOffset(0); break;
      case Keys.End: SetOffset(_maximum); break;
      default: return;
    }
    e.Handled = e.SuppressKeyPress = true;
  }

  private void DescendantEntered(object? sender, EventArgs e)
  {
    if (sender is not Control control || !control.Visible || !control.IsHandleCreated || !IsHandleCreated) return;
    // Enter bubbles through every ancestor, including the entire scrollable
    // page. Revealing those containers first moves already visible sliders.
    if (!control.CanSelect || control.Height > ClientSize.Height) return;
    var rectangle = RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
    if (rectangle.Top < 0) SetOffset(_offset + rectangle.Top);
    else if (rectangle.Bottom > ClientSize.Height) SetOffset(_offset + rectangle.Bottom - ClientSize.Height);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && _content is not null) Detach(_content);
    base.Dispose(disposing);
  }
}
