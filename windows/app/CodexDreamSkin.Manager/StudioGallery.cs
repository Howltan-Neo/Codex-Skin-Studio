using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace CodexDreamSkin.Manager;

// The inventory is data. Only the visible rows are measured, painted, or decoded.
// The grid, compact rows and list all share selection, thumbnails and keyboard navigation.
internal sealed partial class StudioGallery : Control
{
  private readonly System.Windows.Forms.Timer _motion = new() { Interval = 12 };
  private readonly System.Windows.Forms.Timer _release = new() { Interval = 1250 };
  private readonly System.Windows.Forms.Timer _locateHighlight = new() { Interval = 1800 };
  private string? _locatedId;
  private readonly ToolTip _tips = new() { InitialDelay = 580, ReshowDelay = 220, AutoPopDelay = 5500 };
  private GalleryLayout _grid;
  private IReadOnlyList<WallpaperEngineGalleryItem> _items = [];
  private readonly Dictionary<string, int> _byId = new(StringComparer.OrdinalIgnoreCase);
  private GalleryMode _mode;
  private int _density, _offset, _destination, _scrollOrigin;
  private long _scrollStart, _hoverStart, _pulseStart;
  private bool _locating;
  private int _selection = -1, _hot = -1, _outgoing = -1, _down = -1, _pulse = -1;
  private bool _pressedHeart, _dragBar, _overBar, _paused, _disposed;
  private int _dragY, _dragOffset, _densityDelta;
  private string? _active, _applying;
  private string _emptyText = "正在读取壁纸…";
  private bool _emptyAction, _emptyHot, _emptyPressed;
  internal bool LoadFailed { get; private set; }
  private string EmptyLabel => LoadFailed ? "重新读取" : "清除筛选";
  private bool HasEmptyAction => _items.Count == 0 && _emptyAction && Height >= Px(96);
  private readonly Dictionary<(ActionGlyph, int, int), Bitmap> _icons = new();
  private StudioTheme? _iconTheme;
  private LocateOverlay? _locate;

  internal StudioGallery()
  {
    SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.Opaque, true);
    BackColor = StudioTheme.Current.Surface;
    Font = StudioTypography.Body;
    TabStop = true;
    AccessibleRole = AccessibleRole.List;
    AccessibleDescription = "单击预览，双击或按 Enter 应用。方向键浏览，F 收藏，Ctrl 加滚轮调整卡片大小。";
    _motion.Tick += (_, _) => Advance();
    _locateHighlight.Tick += (_, _) => ClearLocation();
    _release.Tick += (_, _) =>
    {
      _release.Stop();
      if (!Visible && !_disposed) SuspendDrawing();
    };
    _grid = GalleryLayout.Create(ClientSize, 0, DeviceDpi, _mode, 0);
  }

  internal Func<WallpaperEngineGalleryItem, Size, Bitmap?> LoadThumbnail { get; set; } = WallpaperEngineDialog.LoadCover;
  internal Func<WallpaperEngineGalleryItem, CancellationToken, Task<System.Windows.Media.Imaging.BitmapSource?>>? ResolveFrame { get; set; }
  internal Func<string, bool>? IsFavorite { get; set; }
  internal IReadOnlyDictionary<string, int>? DraftOrder { get; set; }
  internal bool ClickToApply { get; set; }
  internal event Action<WallpaperEngineGalleryItem>? SelectionChanged;
  internal event Action<WallpaperEngineGalleryItem>? Activated;
  internal event Action? PreviewRequested;
  internal event Action<WallpaperEngineGalleryItem>? FavoriteToggled;
  internal event Action<WallpaperEngineGalleryItem?>? Hovered;
  internal event Action<WallpaperEngineGalleryItem, Point>? ItemMenu;
  internal event Action? EmptyAction;
  internal event Action<int>? DensityChanged;
  internal WallpaperEngineGalleryItem? Selected => Item(_selection);
  internal int ItemCount => _items.Count;
  internal int ScrollOffset => _offset;
  internal GalleryMode Mode => _mode;
  internal int Density => _density;
  internal string? ActiveId { get => _active; set => Mark(ref _active, value); }
  internal string? ApplyingId { get => _applying; set => Mark(ref _applying, value); }
  internal bool IsAvailable => !_disposed && IsHandleCreated && !_paused && Visible && Width > 0 && Height > 0;
  private int Px(int n) => Math.Max(1, (int)Math.Round(n * DeviceDpi / 96d));
  private static bool Animate => !SystemInformation.HighContrast && System.Windows.SystemParameters.ClientAreaAnimation;
  private WallpaperEngineGalleryItem? Item(int index) => (uint)index < (uint)_items.Count ? _items[index] : null;
  private int Index(string? id) => id is not null && _byId.TryGetValue(id, out var i) ? i : -1;
  internal bool ContainsId(string id) => _byId.ContainsKey(id);
  internal Rectangle ItemBounds(int index) => _grid.Bounds(index, _offset);
  internal int ItemAt(Point p) => _grid.Hit(p, _offset);
  private void Mark(ref string? field, string? id)
  {
    if (field == id) return;
    Redraw(Index(field));
    field = id;
    Redraw(Index(id));
  }

  internal void SetEmpty(string text, bool action = false, bool retry = false)
  {
    _emptyText = text;
    _emptyAction = action || retry;
    LoadFailed = retry;
    ClearEmptyHover();
    if (_items.Count == 0) Invalidate();
  }

  internal void SetItems(IReadOnlyList<WallpaperEngineGalleryItem> items, bool resetScroll = false, bool refresh = false)
  {
    string? selection = Selected?.Id;
    int first = _grid.First(_offset);
    string? anchor = Item(first)?.Id;
    int top = _grid.Bounds(first, _offset).Top;
    if (refresh) ClearCovers();
    StopMotion();
    StopGalleryFrame();
    // Equal scroll ranges can contain completely different rows after a sort
    // or a change of source. Only the decoded covers are safe to reuse.
    _completeRange = null;
    _items = items;
    _byId.Clear();
    for (int i = 0; i < items.Count; i++) _byId.TryAdd(items[i].Id, i);
    _selection = Index(selection);
    _grid = GalleryLayout.Create(ClientSize, items.Count, DeviceDpi, _mode, _density, _locate is not null);
    int anchored = Index(anchor);
    int located = Index(_locatedId);
    if (located < 0) ClearLocation();
    Jump(located >= 0 ? _grid.Locate(located) :
      resetScroll ? 0 : anchored < 0 ? _offset : _grid.Bounds(anchored, 0).Top - top);
    if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Reorder, -1);
    Invalidate();
  }

  internal void SetMode(GalleryMode mode, int density)
  {
    int next = Math.Clamp(density, -1, 1);
    if (_mode == mode && _density == next) return;
    _mode = mode;
    _density = next;
    Reflow(anchorSelection: true);
    DensityChanged?.Invoke(next);
  }

  internal void SelectId(string? id, bool reveal = false, bool notify = false)
  {
    int i = Index(id);
    if (i < 0 && id is not null) return;
    SelectIndex(i, reveal, notify);
  }

  private void ClearLocation()
  {
    _locateHighlight.Stop();
    var old = _locatedId;
    _locatedId = null;
    Redraw(Index(old));
  }

  internal bool LocateId(string id)
  {
    int index = Index(id);
    if (index < 0) return false;
    ClearLocation();
    StopMotion();
    _locatedId = id;
    SelectIndex(index, reveal: false, notify: true);
    Focus();
    // Selecting may have re-laid out the inspector. Use the final grid.
    index = Index(id);
    if (index < 0) { ClearLocation(); return false; }
    int target = _grid.Locate(index);
    int delta = target - _offset;
    if (!IsAvailable || !Animate || Math.Abs(delta) < Px(8)) Jump(target);
    else
    {
      // Do not decode the whole library in passing. Ease the last screen
      // into place, with the destination thumbnail at the front of the queue.
      int travel = Math.Min(Math.Abs(delta), Math.Max(_grid.Stride, _grid.UsableHeight));
      _offset = _scrollOrigin = target - Math.Sign(delta) * travel;
      _destination = target;
      _locating = true;
      _scrollStart = Stopwatch.GetTimestamp();
      _motion.Start();
      RequestCovers();
      Invalidate();
    }
    Redraw(index);
    _locateHighlight.Start();
    return true;
  }

  internal void RestoreOffset(int offset) { ClearLocation(); Jump(offset); }

  private void SelectIndex(int i, bool reveal, bool notify)
  {
    if (_selection != i)
    {
      if (_locatedId is not null && Index(_locatedId) != i) ClearLocation();
      Redraw(_selection);
      _selection = i;
      Redraw(i);
      if (IsHandleCreated && i >= 0) AccessibilityNotifyClients(AccessibleEvents.Selection, i);
    }
    if (reveal && i >= 0)
    {
      var y = _grid.Reveal(i, _offset);
      if (y != _offset && _mode == GalleryMode.Grid)
      {
        int rows = Math.Max(1, (_grid.UsableHeight + _grid.Gap - _grid.Padding * 2) / _grid.Stride);
        int first = Math.Max(0, i / _grid.Columns - (y > _offset ? rows - 1 : 0));
        y = Math.Clamp(first * _grid.Stride, 0, _grid.MaxOffset);
      }
      Jump(y);
    }
    if (notify && Item(i) is { } item) SelectionChanged?.Invoke(item);
  }

  internal void AddLocator(Action locate)
  {
    _locate = new LocateOverlay();
    _tips.SetToolTip(_locate, _locate.AccessibleName);
    _locate.Click += (_, _) => locate();
    Controls.Add(_locate);
    Reflow(false);
  }

  protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Reflow(false); }
  protected override void OnDpiChangedAfterParent(EventArgs e)
  {
    base.OnDpiChangedAfterParent(e);
    ReleaseIcons();
    Reflow(true);
  }

  private void Reflow(bool anchorSelection)
  {
    if (_disposed || _items is null || Width < 1 || Height < 1) return;
    int first = _grid.Stride == 0 ? 0 : _grid.First(_offset);
    int within = _grid.Stride > 0 ? _offset - first / _grid.Columns * _grid.Stride : 0;
    bool keep = _grid.Stride > 0 && _selection >= 0 &&
      _grid.Bounds(_selection, _offset).IntersectsWith(new Rectangle(0, 0, _grid.Width, _grid.Height));
    var previous = _grid;
    _grid = GalleryLayout.Create(ClientSize, _items.Count, DeviceDpi, _mode, _density, _locate is not null);
    if (_locate is not null)
    {
      _locate.Visible = !_grid.Locator.IsEmpty;
      _locate.Bounds = _grid.Locator;
    }
    if (previous == _grid) return;
    var y = first / _grid.Columns * _grid.Stride + (int)(within * _grid.Stride / (double)Math.Max(1, previous.Stride));
    int located = Index(_locatedId);
    if (located >= 0) y = _grid.Locate(located);
    else if (keep || anchorSelection && _selection >= 0 && previous.Mode != _mode) y = _grid.Reveal(_selection, y);
    Jump(y);
    ResetHover();
    Invalidate();
  }

  protected override void OnVisibleChanged(EventArgs e)
  {
    base.OnVisibleChanged(e);
    if (_disposed) return;
    _release.Stop();
    if (!Visible)
    {
      StopMotion();
      StopGalleryFrame();
      // Preserve a brief return trip from an expanded preview or another
      // tab. A real minimize/tray event releases the cache immediately.
      if (!_paused && _covers.Count > 0) _release.Start();
    }
    else if (!_paused) { Invalidate(); RequestCovers(); }
  }

  internal void SetSuspended(bool value)
  {
    if (_paused == value || _disposed) return;
    _paused = value;
    _release.Stop();
    if (value) SuspendDrawing();
    else if (Visible) { Invalidate(); RequestCovers(); }
  }

  private void SuspendDrawing()
  {
    if (_disposed) return;
    StopMotion();
    ClearCovers();
    ReleaseIcons();
  }

  internal void RedrawId(string id) => Redraw(Index(id));
  internal void SelectFirstIfNeeded()
  {
    if (_items.Count > 0) SelectIndex(_selection >= 0 ? _selection : 0, true, DraftOrder is null);
  }

  private void Redraw(int index)
  {
    if (index < 0 || index >= _items.Count || !IsHandleCreated) return;
    var rect = Rectangle.Inflate(ItemBounds(index), Px(4), Px(4));
    if (rect.IntersectsWith(ClientRectangle)) Invalidate(rect);
  }

  private void Jump(int y)
  {
    _locating = false;
    _scrollStart = 0;
    _destination = Math.Clamp(y, 0, _grid.MaxOffset);
    if (_offset == _destination) return;
    _offset = _destination;
    ResetHover();
    RequestCovers();
    Invalidate();
  }

  private Rectangle Thumb
  {
    get
    {
      if (_grid.MaxOffset <= 0) return Rectangle.Empty;
      int h = Math.Min(Height, Math.Max(Px(32), (int)(Height * (double)Height / (Height + _grid.MaxOffset))));
      int top = (int)Math.Round(_offset * (Height - h) / (double)_grid.MaxOffset);
      int w = Px(_dragBar || _overBar ? 6 : 3);
      return new Rectangle(Width - w - 1, top, w, h);
    }
  }

  private void ZoomGrid(Point pointer, int delta)
  {
    // Precision wheels can send several small deltas per detent. Anchor the
    // same point in the row under the pointer when the column count changes.
    _densityDelta += delta;
    int steps = _densityDelta / SystemInformation.MouseWheelScrollDelta;
    _densityDelta %= SystemInformation.MouseWheelScrollDelta;
    if (steps == 0) return;
    int index = ItemAt(pointer);
    var before = index < 0 ? Rectangle.Empty : ItemBounds(index);
    SetMode(GalleryMode.Grid, _density + steps);
    if (index < 0 || index >= _items.Count || before.Height <= 0) return;
    var after = _grid.Bounds(index, 0);
    int dy = (int)Math.Round((pointer.Y - before.Y) * (double)after.Height / before.Height);
    Jump(after.Top + dy - pointer.Y);
  }

  protected override void OnMouseWheel(MouseEventArgs e)
  {
    if (_locating) StopMotion();
    ClearLocation();
    if (ModifierKeys.HasFlag(Keys.Control))
    {
      ZoomGrid(e.Location, e.Delta);
      return;
    }
    _densityDelta = 0;
    int lines = SystemInformation.MouseWheelScrollLines;
    if (lines == 0 || _grid.MaxOffset == 0) return;
    double pixels = lines < 0 ? Height * .85 : Px(34) * Math.Min(12, lines);
    int delta = (int)Math.Round(-e.Delta / 120d * pixels);
    if (delta == 0) return;
    if (Math.Abs(e.Delta) < 120 || !Animate) { Jump(_offset + delta); return; }
    if (Math.Sign(_destination - _offset) != Math.Sign(delta)) _destination = _offset;
    _destination = Math.Clamp(_destination + delta, 0, _grid.MaxOffset);
    if (_destination == _offset) { _scrollStart = 0; return; }
    ResetHover();
    // Keep at most a fraction of one screen in motion. Rapid wheel input moves
    // immediately instead of building a tail of queued, obsolete frames.
    int tail = Math.Min(Math.Abs(_destination - _offset) * 2 / 3, Math.Min(Px(122), Height / 3));
    _offset = _scrollOrigin = _destination - Math.Sign(delta) * tail;
    _scrollStart = Stopwatch.GetTimestamp();
    _motion.Start();
    Invalidate();
  }

  private void Advance()
  {
    if (!IsAvailable) { StopMotion(); return; }
    if (_scrollStart != 0)
    {
      double t = Math.Min(1, Stopwatch.GetElapsedTime(_scrollStart).TotalMilliseconds / (_locating ? 225 : 105));
      int y = _destination - (int)Math.Round((_destination - _scrollOrigin) * Math.Pow(1 - t, 3));
      if (y != _offset) { _offset = y; Invalidate(); }
      if (t >= 1 || y == _destination)
      {
        _locating = false;
        _scrollStart = 0;
        RequestCovers();
        if (ClientRectangle.Contains(PointToClient(Cursor.Position))) UpdateHot(PointToClient(Cursor.Position));
      }
    }
    if (_hoverStart != 0)
    {
      Redraw(_outgoing); Redraw(_hot);
      if (Stopwatch.GetElapsedTime(_hoverStart).TotalMilliseconds >= 125) { _hoverStart = 0; _outgoing = -1; }
    }
    if (_pulseStart != 0)
    {
      Redraw(_pulse);
      if (Stopwatch.GetElapsedTime(_pulseStart).TotalMilliseconds >= 195) { _pulseStart = 0; _pulse = -1; }
    }
    if (_scrollStart == 0 && _hoverStart == 0 && _pulseStart == 0) _motion.Stop();
  }

  private void StopMotion()
  {
    _locating = false;
    _motion.Stop();
    _scrollStart = _hoverStart = _pulseStart = 0;
    _destination = _offset;
    _down = _outgoing = _pulse = -1;
    _dragBar = _pressedHeart = false;
    ResetHover();
  }

  private void ClearEmptyHover()
  {
    if (!_emptyHot && !_emptyPressed) return;
    _emptyHot = _emptyPressed = false;
    Cursor = Cursors.Default;
    Invalidate(EmptyButton);
  }

  private void ResetHover()
  {
    ClearEmptyHover();
    if (_hot < 0 && _outgoing < 0) return;
    Redraw(_hot); Redraw(_outgoing);
    _hot = _outgoing = -1;
    _hoverStart = 0;
    Cursor = Cursors.Default;
    _tips.SetToolTip(this, null);
    Hovered?.Invoke(null);
  }

  private void UpdateHot(Point p)
  {
    bool bar = _grid.MaxOffset > 0 && p.X >= Width - _grid.Bar;
    if (bar != _overBar) { _overBar = bar; Invalidate(new Rectangle(Width - _grid.Bar, 0, _grid.Bar, Height)); }
    int i = _scrollStart != 0 ? -1 : ItemAt(p);
    if (_hot == i)
    {
      if (i < 0 && _items.Count == 0)
      {
        bool hot = HasEmptyAction && EmptyButton.Contains(p);
        if (hot == _emptyHot) return;
        _emptyHot = hot;
        Cursor = hot ? Cursors.Hand : Cursors.Default;
        Invalidate(EmptyButton);
      }
      return;
    }
    Redraw(_outgoing);
    _outgoing = _hot;
    _hot = i;
    _hoverStart = Animate ? Stopwatch.GetTimestamp() : 0;
    if (_hoverStart != 0) _motion.Start();
    Redraw(i); Redraw(_outgoing);
    var item = Item(i);
    Cursor = item is not null ? Cursors.Hand : Cursors.Default;
    Hovered?.Invoke(item);
    _tips.SetToolTip(this, item is null ? null : $"{item.Title}\n{item.TypeLabel} · " +
      (!item.CanApply ? "素材不可用" : DraftOrder is not null ? "单击加入或移出列表" : ClickToApply ? "单击应用" : "双击应用 · F 收藏"));
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    if (_dragBar)
    {
      int distance = Math.Max(1, Height - Thumb.Height);
      Jump(_dragOffset + (int)Math.Round((e.Y - _dragY) * (double)_grid.MaxOffset / distance));
    }
    else UpdateHot(e.Location);
  }

  protected override void OnMouseLeave(EventArgs e)
  {
    base.OnMouseLeave(e);
    UpdateHot(new Point(-1, -1));
  }

  private void Favorite(int index)
  {
    if (DraftOrder is not null || Item(index) is not { } item || FavoriteToggled is null) return;
    if (Animate)
    {
      Redraw(_pulse);
      _pulse = index;
      _pulseStart = Stopwatch.GetTimestamp();
      _motion.Start();
    }
    FavoriteToggled.Invoke(item);
    Redraw(index);
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button is not (MouseButtons.Left or MouseButtons.Right)) return;
    ClearLocation();
    _locating = false;
    Focus();
    _scrollStart = 0; _destination = _offset;
    if (_grid.MaxOffset > 0 && e.X >= Width - _grid.Bar)
    {
      if (!Thumb.Contains(e.Location)) Jump(_offset + (e.Y < Thumb.Top ? -1 : 1) * Height * 4 / 5);
      else { _dragBar = true; _dragY = e.Y; _dragOffset = _offset; Capture = true; Invalidate(Thumb); }
      return;
    }
    UpdateHot(e.Location);
    if (_emptyHot && e.Button == MouseButtons.Left && HasEmptyAction)
    {
      _emptyPressed = true;
      Invalidate(EmptyButton);
      return;
    }
    int hit = ItemAt(e.Location);
    if (hit < 0) return;
    _down = hit;
    _pressedHeart = e.Button == MouseButtons.Left && DraftOrder is null && FavoriteToggled is not null &&
      HeartBounds(ItemBounds(hit)).Contains(e.Location);
    if (!_pressedHeart && DraftOrder is null) SelectIndex(hit, false, true);
    Redraw(hit);
  }

  protected override void OnMouseUp(MouseEventArgs e)
  {
    base.OnMouseUp(e);
    if (_dragBar) { _dragBar = false; Capture = false; Invalidate(Thumb); return; }
    var down = _down; _down = -1;
    bool heart = _pressedHeart; _pressedHeart = false;
    Redraw(down);
    if (_emptyPressed)
    {
      _emptyPressed = false;
      Invalidate(EmptyButton);
      if (HasEmptyAction && EmptyButton.Contains(e.Location) && e.Button == MouseButtons.Left)
        EmptyAction?.Invoke();
      return;
    }
    if (down < 0 || down != ItemAt(e.Location) || Item(down) is not { } item) return;
    if (e.Button == MouseButtons.Right) { if (DraftOrder is null) ItemMenu?.Invoke(item, e.Location); return; }
    if (e.Button != MouseButtons.Left) return;
    if (heart) { if (HeartBounds(ItemBounds(down)).Contains(e.Location)) Favorite(down); return; }
    if (DraftOrder is not null || ClickToApply) Activated?.Invoke(item);
    else PreviewRequested?.Invoke();
  }

  protected override void OnMouseDoubleClick(MouseEventArgs e)
  {
    base.OnMouseDoubleClick(e);
    if (e.Button != MouseButtons.Left || _pressedHeart) return;
    if (ClickToApply || DraftOrder is not null)
    {
      // The first up already processed this gesture. A double-click must
      // not immediately remove a newly added item or apply it twice.
      Redraw(_down);
      _down = -1;
      return;
    }
    if (Item(ItemAt(e.Location)) is { } item) Activated?.Invoke(item);
  }

  protected override void OnMouseCaptureChanged(EventArgs e)
  {
    base.OnMouseCaptureChanged(e);
    if (!Capture && _emptyPressed && MouseButtons != MouseButtons.None) ClearEmptyHover();
    if (!Capture && _dragBar) { _dragBar = false; Invalidate(Thumb); }
    if (!Capture && _down >= 0 && MouseButtons != MouseButtons.None)
    {
      Redraw(_down); _down = -1; _pressedHeart = false;
    }
  }

  protected override bool IsInputKey(Keys key) => (key & Keys.KeyCode) is
    Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageDown or Keys.PageUp or Keys.Space or Keys.Enter ||
    base.IsInputKey(key);

  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (_locating) StopMotion();
    ClearLocation();
    if (_items.Count == 0)
    {
      if (_emptyAction && e.KeyData is Keys.Enter or Keys.Space)
      {
        e.Handled = e.SuppressKeyPress = true;
        EmptyAction?.Invoke();
      }
      return;
    }
    if (e.KeyData == Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10))
    {
      if (Selected is { } menuItem) { var r = ItemBounds(_selection); ItemMenu?.Invoke(menuItem, new Point(r.Left, Math.Min(Height, r.Bottom))); }
    }
    else if (e.KeyData == Keys.F) Favorite(_selection);
    else if (e.KeyData is Keys.Enter or Keys.Space)
    {
      if (Selected is { } current)
      {
        if (e.KeyCode == Keys.Enter || DraftOrder is not null) Activated?.Invoke(current);
        else { SelectionChanged?.Invoke(current); PreviewRequested?.Invoke(); }
      }
    }
    else
    {
      int step = Math.Max(1, Height / _grid.Stride) * _grid.Columns;
      int i = e.KeyCode switch
      {
        Keys.Up => _selection - _grid.Columns,
        Keys.Down => _selection + _grid.Columns,
        Keys.Left => _selection - 1,
        Keys.Right => _selection + 1,
        Keys.PageUp => _selection - step,
        Keys.PageDown => _selection + step,
        Keys.Home => 0,
        Keys.End => _items.Count - 1,
        _ => int.MinValue,
      };
      if (i == int.MinValue) return;
      ResetHover();
      SelectIndex(Math.Clamp(_selection < 0 && e.KeyCode != Keys.End ? 0 : i, 0, _items.Count - 1), true, DraftOrder is null);
      Hovered?.Invoke(Selected);
    }
    e.Handled = e.SuppressKeyPress = true;
  }

  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (HasEmptyAction) Invalidate(EmptyButton); else Redraw(_selection); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if (HasEmptyAction) Invalidate(EmptyButton); else Redraw(_selection); if (_hot < 0) Hovered?.Invoke(null); }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _release.Dispose(); _motion.Dispose(); _locateHighlight.Dispose(); _tips.Dispose();
      ClearCovers(); ReleaseIcons();
    }
    base.Dispose(disposing);
  }
}
