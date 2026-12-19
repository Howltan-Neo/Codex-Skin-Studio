namespace CodexDreamSkin.Manager;

internal sealed class WallpaperEngineDialog : Form
{
  private static Color Surface => StudioTheme.Current.Surface;
  private static Color TextPrimary => StudioTheme.Current.Ink;
  private static Color TextMuted => StudioTheme.Current.Muted;

  private readonly DreamSkinService _service;
  private readonly WallpaperRotation _rotation;
  private readonly CancellationTokenSource _lifetime;
  private readonly bool _embedded;
  private readonly StudioGallery _view = new();
  private readonly ActionButton _details = new(ActionGlyph.Timer);
  private readonly Label _resultCount = new() { AutoSize = true };
  private readonly System.Windows.Forms.Timer _statusReset = new() { Interval = 4200 };
  private readonly record struct ViewState(string Query, int Filter, string? Rating, string? Selected, int Scroll);
  private ViewState _allState, _favoriteState;
  private bool _showPlayback, _oneClick;
  private string? _hinted;
  internal event Action<bool>? ApplyProgress;
  internal event Action? PreviewRequested;
  internal event Action? ExpandRequested;
  internal event Action? LocateRequested;
  private string? _locateId;
  private bool _locatePending;
  internal Func<WallpaperEngineGalleryItem, WallpaperFraming?>? DraftFor { get; set; }
  internal event Action<WallpaperEngineGalleryItem, WallpaperFraming>? FramingApplied;
  internal string? ApplyingId => _view.ApplyingId;
  internal string? WaitingId => _queuedApply?.Item.Id;
  internal bool HasQueued(WallpaperEngineGalleryItem item) =>
    WaitingId == item.Id && _queuedApply?.Framing == DraftFor?.Invoke(item);
  internal event Action? InventoryLoaded;
  internal event Action<int, bool, GalleryMode>? ViewPreferenceChanged;
  private bool _initialRead;
  private string? _pendingFollow;
  internal Func<bool>? CanFollow { get; set; }

  internal void SetSuspended(bool value)
  {
    _view.SetSuspended(value);
    if (value) SchedulePreload(null);
    else
    {
      ReadWhenVisible();
      ResumeFollow();
    }
  }

  private void ReadWhenVisible()
  {
    if (_disposed || _initialRead || !Visible || !_view.IsAvailable) return;
    _initialRead = true;
    _ = ReloadAsync();
  }
  internal System.Windows.Media.Imaging.BitmapSource? Poster(string id) => _view.Poster(id);
  internal void SetPoster(string id, System.Windows.Media.Imaging.BitmapSource source) => _view.SetPoster(id, source);
  internal void FocusSearch() { _search.Focus(); _search.SelectAll(); }
  internal void RefreshGallery() => _ = ReloadAsync(refresh: true);
  internal void SetActive(string? id)
  {
    if (_view.ActiveId == id) return;
    var previous = _view.ActiveId;
    _view.ActiveId = id;
    if (id is null) { _pendingFollow = null; return; }
    // The external player can advance while our viewport is asleep.
    // Only follow it when the user was already looking at the playing item.
    if (previous is not null && _view.Selected?.Id == previous && _view.ContainsId(id))
    {
      _pendingFollow = id;
      ResumeFollow();
    }
  }
  internal void Locate(WallpaperEngineGalleryItem item)
  {
    _pendingFollow = null;
    if (_editingId is null && (_favoritesOnly ? _rotation.Favorites : _rotation.SelectedPlaylist) is { } list &&
        !list.WallpaperIds.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
    {
      _locatePending = false;
      _locateId = null;
      _status.Text = "当前壁纸不在此列表中，请切换到「全部」后定位。";
      return;
    }
    if (_view.ContainsId(item.Id) && _rotation.SortedInventory(ViewSort) is not null)
    {
      _locatePending = false;
      _view.LocateId(item.Id);
      return;
    }
    ResetFilters();
    _locateId = item.Id;
    _locatePending = true;
    RenderItems();
  }
  internal void InitializeView(int density, bool direct, int mode)
  {
    _oneClick = _view.ClickToApply = direct;
    _view.SetMode(mode is >= 0 and <= 2 ? (GalleryMode)mode : GalleryMode.Grid, density);
    PaintMode();
  }

  private readonly StudioTextField _search = new();
  private readonly StudioChoice _filter = new();
  private readonly StudioMenu _wallpaperMenu = new();
  private readonly StudioMenu _galleryMenu = new();
  private readonly StudioMenu _sortMenu = new();
  private readonly ActionButton _sortButton = new(ActionGlyph.Sort) { AccessibleName = "排序壁纸" };
  private IReadOnlyList<WallpaperEngineGalleryItem>? _sortingSource;
  private GallerySort _sortingMode;
  private GalleryScope ViewScope => _editingId is not null ? GalleryScope.Library :
    _favoritesOnly ? GalleryScope.Favorites : _rotation.SelectedPlaylist is null ? GalleryScope.Library : GalleryScope.Playlist;
  private GallerySort ViewSort => _rotation.SortFor(ViewScope);
  private CancellationTokenSource? _sortCancellation;
  private string? _rating;
  private readonly Label _status = new();
  private readonly ActionButton _refresh = new(ActionGlyph.Refresh);
  private readonly ActionButton _viewMode = new(ActionGlyph.List) { AccessibleName = "切换列表和卡片视图" };
  private readonly StudioChoice _playlists = new() { Width = 185, Height = 30 };
  private readonly StudioToggle _auto = new() { Text = "自动轮播", Height = 34 };
  private readonly ActionButton _next = new(ActionGlyph.Next);
  private readonly ActionButton _manageLists = new(ActionGlyph.Playlist) { AccessibleRole = AccessibleRole.ButtonDropDown };
  private readonly StudioMenu _playlistMenu = new();
  private readonly ToolStripMenuItem _syncLists = new("同步全部 WE 列表");
  private readonly ToolStripMenuItem _edit = new("编辑当前列表");
  private readonly ToolStripMenuItem _remove = new("删除当前列表");
  private readonly FlowLayoutPanel _playlistTools = new() { AutoSize = true, Dock = DockStyle.Fill };
  private readonly FlowLayoutPanel _playbackTools = new() { AutoSize = true, Dock = DockStyle.Fill };
  private readonly StudioToggle _favoriteAuto = new() { Text = "收藏轮播" };
  private readonly ActionButton _favoriteNext = new(ActionGlyph.Next);
  private readonly StudioNumber _playbackMinutes = new() { Minimum = 1, Maximum = 1440, Width = 60 };
  private readonly StudioChoice _playbackOrder = new() { Width = 104, Height = 34 };
  private readonly ToolTip _hints = new();
  private readonly System.Windows.Forms.Timer _preloadTimer = new() { Interval = 350 };
  private string? _preloadId;
  private readonly Label _galleryHeading = new() { AutoSize = true };
  private readonly FlowLayoutPanel _editor = new() { AutoSize = true, Dock = DockStyle.Fill, Visible = false };
  private readonly StudioTextField _listName = new() { Width = 130, MaxLength = 80, Hint = "列表名称" };
  private readonly StudioNumber _minutes = new() { Minimum = 1, Maximum = 1440, Value = 5, Width = 58 };
  private readonly StudioCheckBox _shuffle = new() { Text = "随机顺序", Height = 34 };
  private readonly List<string> _draft = [];
  private string? _editingId;
  private string? _editingVersion;
  private readonly ActionButton _saveList = new(ActionGlyph.Apply);
  private bool _favoritesOnly;
  private string[]? _displayedFavorites;
  private string[]? _displayedPlaylist;
  private readonly Dictionary<string, int> _draftOrder = new(StringComparer.OrdinalIgnoreCase);
  private bool _updatingLists;
  private bool _resettingFilters;
  private WallpaperEngineGalleryItem? _previewedItem;
  private IReadOnlyList<WallpaperEngineGalleryItem> Catalog => _rotation.Inventory;

  private sealed record ApplyRequest(WallpaperEngineGalleryItem Item, WallpaperFraming? Framing);
  private ApplyRequest? _queuedApply;
  private ApplyRequest? _currentApply;
  private bool _busy;
  private bool _disposed;

  public WallpaperEngineDialog(DreamSkinService service, WallpaperRotation rotation, CancellationToken cancellationToken,
    bool embedded = false)
  {
    _service = service;
    _view.ResolveFrame = service.ReadGalleryStillAsync;
    _view.LoadThumbnail = (item, size) => LoadCover(item, size, service);
    _rotation = rotation;
    _embedded = embedded;
    _rotation.StatusChanged += ShowRotationStatus;
    _rotation.WallpaperChanged += FollowWallpaper;
    _rotation.ListsChanged += OnListsChanged;
    _rotation.SortChanged += OnSortChanged;
    _rotation.InventoryChanged += OnInventoryChanged;
    _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    Text = "Wallpaper Engine 壁纸库";
    StartPosition = FormStartPosition.CenterParent;
    MinimumSize = embedded ? Size.Empty : new Size(510, 365);
    ClientSize = new Size(820, 555);
    MinimizeBox = false;
    ShowInTaskbar = false;
    BackColor = Surface;
    ForeColor = TextPrimary;
    Font = StudioTypography.Body;
    AutoScaleDimensions = new SizeF(96, 96);
    AutoScaleMode = AutoScaleMode.Dpi;

    BuildLayout();
    Shown += (_, _) =>
    {
      if (!_embedded) FitWorkingArea();
      ReadWhenVisible();
    };
    VisibleChanged += (_, _) => { ReadWhenVisible(); ResumeFollow(); };
    _view.DensityChanged += density =>
    {
      PaintMode();
      ViewPreferenceChanged?.Invoke(density, _oneClick, _view.Mode);
    };
    _statusReset.Tick += (_, _) => { _statusReset.Stop(); if (_editingId is null && !_busy) _status.Text = ""; };
    _status.TextChanged += (_, _) =>
    {
      _status.Visible = _status.Text.Length != 0;
      _resultCount.Visible = _status.Text.Length == 0;
      _statusReset.Stop();
      if (_editingId is null && !_busy && _status.Visible) _statusReset.Start();
      _hints.SetToolTip(_status, _status.Text);
    };
  }

  private static void StyleToolbarButton(ActionButton button, string label, int width)
  {
    StudioTheme.Current.StyleButton(button, label);
    button.Size = new Size(width, 34);
    button.AutoSizeMode = AutoSizeMode.GrowOnly;
    button.AutoSize = true;
    button.Margin = new Padding(0, 1, 5, 2);
  }

  private void FitWorkingArea()
  {
    var area = Screen.FromControl(Owner ?? this).WorkingArea;
    var breathingRoom = 16 * DeviceDpi / 96;
    var width = Math.Min(Width, area.Width - breathingRoom);
    var height = Math.Min(Height, area.Height - breathingRoom);
    MinimumSize = new Size(Math.Min(MinimumSize.Width, width), Math.Min(MinimumSize.Height, height));
    Bounds = new Rectangle(Math.Clamp(Left, area.Left, area.Right - width),
      Math.Clamp(Top, area.Top, area.Bottom - height), width, height);
  }

  public WallpaperEngineGalleryItem? LastApplied { get; private set; }
  public event Action<WallpaperEngineGalleryItem>? ItemSelected;
  public event Action<WallpaperEngineGalleryItem>? ItemApplied;

  private void BuildLayout()
  {
    var layout = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      Padding = new Padding(_embedded ? 7 : 16),
      BackColor = Surface,
      ColumnCount = 1,
      RowCount = 6
    };
    layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    foreach (var index in Enumerable.Range(0, 6))
      layout.RowStyles.Add(index == 2 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
    _galleryHeading.Text = "壁纸库";
    _galleryHeading.Font = StudioTypography.For(14.5f, FontStyle.Bold);
    _galleryHeading.Anchor = AnchorStyles.Left;
    _galleryHeading.Margin = new Padding(3, 0, 6, 0);
    _resultCount.Anchor = AnchorStyles.Left;
    _resultCount.Font = StudioTypography.For(9f, FontStyle.Regular);
    _resultCount.Margin = new Padding(0, 4, 0, 0);
    _resultCount.ForeColor = TextMuted;
    var heading = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      AutoSize = true,
      AutoSizeMode = AutoSizeMode.GrowAndShrink,
      ColumnCount = 6,
      RowCount = 1,
      Margin = new Padding(0, 0, 0, 6)
    };
    foreach (var i in Enumerable.Range(0, heading.ColumnCount))
      heading.ColumnStyles.Add(i == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
    heading.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    var galleryOptions = new ActionButton(ActionGlyph.MoreSettings) { AccessibleName = "图库选项" };
    StyleToolbarButton(galleryOptions, "图库选项", 34);
    galleryOptions.AccessibleRole = AccessibleRole.ButtonDropDown;
    galleryOptions.Click += (_, _) => _galleryMenu.Show(galleryOptions, new Point(0, galleryOptions.Height));
    var ratings = new ToolStripMenuItem("内容分级");
    foreach (var (value, label) in new (string?, string)[] {
      (null,"全部分级"), ("everyone","全年龄"), ("pg13","PG-13"), ("mature","成人级"), ("unknown","未标注") })
    {
      var option = new ToolStripMenuItem(label) { Tag = value };
      option.Click += (_, _) => { _locateId = null; _rating = value; RenderItems(); };
      ratings.DropDownItems.Add(option);
    }
    var stack = new ToolStripMenuItem("叠放预览");
    stack.Click += (_, _) => SetGalleryView(_view.Mode == GalleryMode.Stack ? GalleryMode.Grid : GalleryMode.Stack);
    var properties = new ToolStripMenuItem("壁纸属性");
    var propertyRows = Enumerable.Range(0, 5).Select(_ => new ToolStripMenuItem()).ToArray();
    properties.DropDownItems.AddRange(propertyRows);
    _galleryMenu.Opening += (_, _) =>
    {
      stack.Checked = _view.Mode == GalleryMode.Stack;
      foreach (ToolStripMenuItem option in ratings.DropDownItems) option.Checked = Equals(option.Tag, _rating);
      var item = _view.Selected;
      properties.Enabled = item is not null;
      if (item is not null)
      {
        propertyRows[0].Text = item.Title.Replace("&", "&&");
        propertyRows[1].Text = $"类型　{item.TypeLabel}";
        propertyRows[2].Text = item.Source == "manager-local" ? "来源　本地壁纸" : "来源　Wallpaper Engine";
        propertyRows[3].Text = $"分级　{ratings.DropDownItems.Cast<ToolStripMenuItem>().FirstOrDefault(o => Equals(o.Tag, item.Rating ?? "unknown"))?.Text ?? "未标注"}";
        propertyRows[4].Text = item.ScenePath is not null ? "播放　实时场景" : item.ApplyMode switch
        {
          "preview" => "播放　静态预览",
          "animated-preview" => "播放　动态预览",
          null => "播放　不可应用",
          _ => $"播放　{item.TypeLabel}",
        };
      }
    };
    _galleryMenu.Items.Add(ratings);
    _galleryMenu.Items.Add(stack);
    _galleryMenu.Items.Add(properties);

    var sizeMenu = new ToolStripMenuItem("缩略图大小");
    var direct = new ToolStripMenuItem("单击直接应用");
    foreach (var (name, value) in new[] { ("紧凑", -1), ("标准", 0), ("大图", 1) })
    {
      var option = new ToolStripMenuItem(name) { Tag = value };
      option.Click += (_, _) => { _view.SetMode(GalleryMode.Grid, value); PaintMode(); };
      sizeMenu.DropDownItems.Add(option);
    }
    direct.Click += (_, _) =>
    {
      _view.ClickToApply = _oneClick = !_oneClick;
      ViewPreferenceChanged?.Invoke(_view.Density, _oneClick, _view.Mode);
    };
    sizeMenu.Tag = ActionGlyph.Grid;
    ratings.Tag = ActionGlyph.Filter;
    properties.Tag = ActionGlyph.Adjust;
    stack.Tag = ActionGlyph.SavedThemes;
    _galleryMenu.Items.Insert(0, sizeMenu);
    _galleryMenu.Items.Insert(2, direct);
    _galleryMenu.Items.Insert(3, new ToolStripSeparator());
    _galleryMenu.Opening += (_, _) =>
    {
      direct.Checked = _oneClick;
      foreach (ToolStripMenuItem row in sizeMenu.DropDownItems) row.Checked = Equals(row.Tag, _view.Density);
    };
    StyleToolbarButton(_refresh, "刷新", 33);
    StyleToolbarButton(_viewMode, "列表", 33);
    StyleToolbarButton(_sortButton, "排序", 33);
    _view.AddLocator(() =>
    {
      if (_embedded) LocateRequested?.Invoke();
      else if (_rotation.ResolveCurrent(_service.GetStatus()) is { } current) Locate(current);
      else _status.Text = "当前壁纸未收录到图库。";
    });
    _sortButton.AccessibleRole = AccessibleRole.ButtonDropDown;
    foreach (var (mode, label) in new[] {
      (GallerySort.AddedNewest, "入库时间 · 最新"),
      (GallerySort.AddedOldest, "入库时间 · 最早"),
      (GallerySort.NameAscending, "名称 · A 到 Z"),
      (GallerySort.NameDescending, "名称 · Z 到 A"),
      (GallerySort.Type, "类型"),
      (GallerySort.Original, "原始顺序"),
    })
    {
      var option = new ToolStripMenuItem(label) { Tag = mode };
      option.Click += (_, _) =>
      {
        try
        {
          _rotation.SetGallerySort(ViewScope, mode);
        }
        catch (Exception error) { _status.Text = error.Message; }
      };
      _sortMenu.Items.Add(option);
    }
    _sortMenu.Opening += (_, _) =>
    {
      foreach (ToolStripMenuItem option in _sortMenu.Items) option.Checked = (GallerySort)option.Tag! == ViewSort;
    };
    _sortButton.Click += (_, _) => _sortMenu.Show(_sortButton, new Point(0, _sortButton.Height));
    _refresh.Click += async (_, _) => await ReloadAsync(refresh: true);
    _viewMode.Click += (_, _) => SetGalleryView(_view.Mode == GalleryMode.List ? GalleryMode.Grid : GalleryMode.List);
    foreach (var b in new[] { _refresh, _viewMode, _sortButton, galleryOptions })
    {
      b.AutoSize = false;
      b.StudioIconOnly = true;
      b.BackColor = Surface;
      b.FlatAppearance.BorderSize = 0;
      b.Margin = new Padding(1, 0, 1, 0);
      b.AccessibleName ??= b.Text;
      _hints.SetToolTip(b, b.Text);
    }
    _hints.SetToolTip(_refresh, "重新扫描壁纸库  F5");
    _hints.SetToolTip(_sortButton, "按时间、名称或类型排序，不改变轮播顺序");
    heading.Controls.Add(_galleryHeading, 0, 0);
    // Use the count's space for transient feedback. Neither a long item
    // name nor a completed operation should move the scroll viewport.
    var summary = new Panel { Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 3, 0, 0) };
    _resultCount.AutoSize = false;
    _resultCount.TextAlign = ContentAlignment.MiddleLeft;
    _resultCount.Dock = DockStyle.Fill;
    _resultCount.AutoEllipsis = true;
    summary.Controls.AddRange([_status, _resultCount]);
    heading.Controls.Add(summary, 1, 0);
    heading.Controls.Add(_refresh, 2, 0);
    heading.Controls.Add(_viewMode, 3, 0);
    heading.Controls.Add(_sortButton, 4, 0);
    heading.Controls.Add(galleryOptions, 5, 0);
    layout.Controls.Add(heading, 0, 0);
    var tools = new TableLayoutPanel
    {
      AccessibleName = "壁纸搜索与筛选",
      Dock = DockStyle.Fill,
      AutoSize = true,
      AutoSizeMode = AutoSizeMode.GrowAndShrink,
      ColumnCount = 2,
      RowCount = 1,
      Margin = new Padding(3, 0, 3, 8)
    };
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    tools.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    var search = new StudioInput(_search, ActionGlyph.Search) { Dock = DockStyle.Fill, Height = 33, Margin = new Padding(0, 0, 7, 0) };
    _search.Hint = "搜索壁纸";
    _search.AccessibleName = "搜索 Wallpaper Engine 壁纸";
    _hints.SetToolTip(_search, "搜索壁纸名称或编号  Ctrl+F");
    _search.TextChanged += (_, _) => { if (!_resettingFilters) { _locateId = null; RenderItems(reset: true); } };
    _search.KeyDown += (_, e) =>
    {
      if (e.KeyCode == Keys.Escape) { if (_search.TextLength > 0) _search.Clear(); else _view.Focus(); }
      else if (e.KeyCode is Keys.Down or Keys.Enter) { _view.Focus(); _view.SelectFirstIfNeeded(); }
      else return;
      e.SuppressKeyPress = true;
    };
    _filter.BackColor = StudioTheme.Current.Raised;
    _filter.ForeColor = TextPrimary;
    _filter.Width = 113; _filter.Height = 33;
    _filter.Options = ["全部类型", "视频", "场景", "图片", "网页", "幻灯片", "应用程序"];
    _filter.SelectedIndex = 0;
    _filter.SelectedIndexChanged += (_, _) => { if (!_resettingFilters) { _locateId = null; RenderItems(reset: true); } };
    _filter.Margin = Padding.Empty;
    _filter.AccessibleName = "按壁纸类型筛选";
    tools.Controls.Add(search, 0, 0); tools.Controls.Add(_filter, 1, 0);
    layout.Controls.Add(tools, 0, 1);
    BuildPlaylistTools(); BuildPlaybackTools();
    StyleToolbarButton(_details, "轮播设置", 120);
    _details.Click += (_, _) => TogglePlayback();
    _details.AccessibleName = "展开或收起轮播设置";
    _hints.SetToolTip(_details, "轮播间隔与顺序");
    _playlistTools.Controls.Add(_details);
    _playlistTools.Controls.Add(_favoriteAuto);
    _playlistTools.Controls.Add(_favoriteNext);
    foreach (var group in new[] { _playlistTools, _playbackTools, _editor })
    {
      group.Margin = new Padding(3, 6, 3, 0);
      group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
    }
    _playbackTools.Visible = false;
    layout.Controls.Add(_playlistTools, 0, 3);
    layout.Controls.Add(_playbackTools, 0, 4);
    layout.Controls.Add(_editor, 0, 5);
    _status.Dock = DockStyle.Fill;
    _status.Height = 23;
    _status.ForeColor = TextMuted;
    _status.AutoEllipsis = true;
    _status.Visible = false;
    _status.TextAlign = ContentAlignment.MiddleLeft;
    _status.Margin = new Padding(4, 0, 0, 0);
    _status.UseMnemonic = false;

    _view.Dock = DockStyle.Fill;
    _view.Margin = Padding.Empty;
    _view.AccessibleName = "Wallpaper Engine 缩略图库";
    _view.IsFavorite = _rotation.IsFavorite;
    _view.SelectionChanged += item => { if (_editingId is null) PublishPreview(item); };
    _view.PreviewRequested += () => PreviewRequested?.Invoke();
    _view.Activated += async item => await RequestActivationAsync(item);
    _view.Hovered += SchedulePreload;
    _view.FavoriteToggled += ToggleFavorite;
    _view.EmptyAction += () =>
    {
      if (_view.LoadFailed) { RefreshGallery(); return; }
      ResetFilters();
      RenderItems(true);
      _search.Focus();
    };
    _view.ItemMenu += (item, point) =>
    {
      while (_wallpaperMenu.Items.Count > 0) _wallpaperMenu.Items[0].Dispose();
      if (ExpandRequested is not null)
      {
        var expand = _wallpaperMenu.Items.Add("放大预览", null, (_, _) => ExpandRequested?.Invoke());
        expand.Tag = ActionGlyph.Expand;
        ((ToolStripMenuItem)expand).ShortcutKeyDisplayString = "F11";
      }
      var apply = _wallpaperMenu.Items.Add("应用到 Codex", null, async (_, _) => await RequestActivationAsync(item));
      apply.Enabled = item.CanApply;
      apply.Tag = ActionGlyph.Window;
      ((ToolStripMenuItem)apply).ShortcutKeyDisplayString = "Enter";
      bool filled = _rotation.IsFavorite(item.Id);
      var heart = _wallpaperMenu.Items.Add(filled ? "取消收藏" : "收藏壁纸", null, (_, _) => ToggleFavorite(item));
      ((ToolStripMenuItem)heart).ShortcutKeyDisplayString = "F";
      heart.Enabled = filled || item.CanApply;
      heart.Tag = filled ? ActionGlyph.HeartFilled : ActionGlyph.Heart;
      _wallpaperMenu.Show(_view, point);
    };
    _preloadTimer.Tick += (_, _) =>
    {
      _preloadTimer.Stop();
      if (!_view.IsAvailable || _busy) _preloadId = null;
      if (_hinted != _preloadId) _rotation.HintWallpaper(_hinted = _preloadId);
    };
    layout.Controls.Add(_view, 0, 2);
    Controls.Add(layout);
    _playlistTools.Controls.SetChildIndex(_favoriteNext, 0);
    _playlistTools.Controls.SetChildIndex(_favoriteAuto, 0);
    _playlistTools.Controls.SetChildIndex(_manageLists, 3);
    (int Width, int Height, int Dpi) previous = default;
    void FitTools()
    {
      int Px(int n) => (int)Math.Round(n * layout.DeviceDpi / 96d);
      int width = layout.ClientSize.Width - layout.Padding.Horizontal;
      if (width < 1) return;
      bool mini = width < Px(365), compact = width < Px(570);
      bool low = layout.ClientSize.Height < Px(400);
      var next = (mini ? 0 : compact ? 1 : width < Px(650) ? 2 : 3, low ? 1 : 0, layout.DeviceDpi);
      if (previous == next) return;
      previous = next;
      layout.SuspendLayout();
      try
      {
        _resultCount.Visible = _status.Text.Length == 0;
        _filter.Width = Px(mini ? 87 : 109);
        heading.Margin = new Padding(0, 0, 0, Px(low ? 2 : 6));
        _playlists.Width = Px(mini ? 80 : compact ? 106 : next.Item1 == 2 ? 135 : 171);
        int h = Px(low ? 29 : 34);
        foreach (var b in new[] { _next, _favoriteNext, _details, _manageLists })
        {
          b.AutoSize = false;
          b.StudioIconOnly = b == _manageLists || compact;
          b.Width = Px(b.StudioIconOnly ? 33 : b == _details ? 134 : 83);
          b.Height = h;
          b.Margin = new Padding(0, 0, Px(mini ? 2 : 5), 0);
          b.AccessibleName ??= b.Text;
          _hints.SetToolTip(b, b == _details ? "轮播间隔与顺序" : b.Text);
        }
        foreach (var b in new[] { _auto, _favoriteAuto })
        {
          b.Height = h;
          b.AutoSize = false;
          b.Width = Px(mini ? 80 : 108);
          b.Margin = new Padding(0, 0, Px(mini ? 4 : 12), 0);
        }
        _auto.Text = mini ? "轮播" : "自动轮播";
        _favoriteAuto.Text = mini ? "轮播" : "收藏轮播";
        _favoriteAuto.AccessibleName = "收藏轮播";
        _auto.AccessibleName = "自动轮播";
        _playlists.Height = _playbackOrder.Height = search.Height = _filter.Height = h;
        _playlists.Margin = new Padding(0, 0, Px(mini ? 3 : 9), 0);
        _playbackMinutes.Width = Px(68);
        _playbackOrder.Width = Px(mini ? 95 : 115);
        if (mini) _playbackTools.SetFlowBreak(_playbackTools.Controls[2], true);
        else _playbackTools.SetFlowBreak(_playbackTools.Controls[2], false);
      }
      finally { layout.ResumeLayout(true); }
    }
    layout.ClientSizeChanged += (_, _) => FitTools();
    layout.DpiChangedAfterParent += (_, _) => { previous = default; FitTools(); };
    FitTools();
  }

  private void ToggleFavorite(WallpaperEngineGalleryItem item)
  {
    bool filled = _rotation.IsFavorite(item.Id);
    if (filled || item.CanApply) EditSettings(() => _rotation.SetFavorite(item.Id, !filled));
  }

  private void TogglePlayback()
  {
    _playbackTools.Visible = _showPlayback = !_showPlayback;
    _details.StudioSelected = _showPlayback;
  }

  private void SchedulePreload(WallpaperEngineGalleryItem? item)
  {
    _preloadTimer.Stop();
    _preloadId = _editingId is null && item?.CanApply == true ? item.Id : null;
    if (_preloadId == _hinted) return;
    // Crossing from a card to its Apply button should not throw away the
    // command we just prepared. A hidden gallery still drops it immediately.
    if (_preloadId is null && !_view.IsAvailable)
    {
      _rotation.HintWallpaper(_hinted = null);
      return;
    }
    _preloadTimer.Interval = _preloadId is null ? 1800 : 350;
    _preloadTimer.Start();
  }

  private void BuildPlaylistTools()
  {
    StyleToolbarButton(_manageLists, "管理列表", 106);
    StyleToolbarButton(_next, "下一张", 90);
    _playlists.Height = 34;
    _playlists.Margin = new Padding(0, 1, 8, 2);
    _playlists.BackColor = StudioTheme.Current.Raised;
    _auto.Margin = new Padding(0, 9, 8, 0);
    _playlists.AccessibleName = "轮播列表";
    _playlists.SelectedIndexChanged += (_, _) =>
    {
      if (_updatingLists) return;
      var index = _playlists.SelectedIndex - 1;
      EditSettings(() => _rotation.Select(index < 0 ? null : _rotation.Lists[index].Id));
    };
    _auto.CheckedChanged += (_, _) =>
    {
      if (!_updatingLists) EditSettings(() => _rotation.SetEnabled(_auto.Checked));
    };
    _next.MouseEnter += (_, _) => _rotation.HintNext(false);
    _favoriteNext.MouseEnter += (_, _) => _rotation.HintNext(true);
    _next.MouseLeave += (_, _) => _rotation.HintNext(null);
    _favoriteNext.MouseLeave += (_, _) => _rotation.HintNext(null);
    _next.Click += async (_, _) => await PlayNextAsync(favorites: false);
    _playlistMenu.Items.Add("新建列表", null, (_, _) => EditPlaylist(null));
    _playlistMenu.Items[0].Tag = ActionGlyph.Add;
    _edit.Tag = ActionGlyph.Playlist;
    _syncLists.Tag = ActionGlyph.Refresh;
    _remove.Tag = ActionGlyph.Trash;
    _playlistMenu.Items.AddRange([_edit, _syncLists, new ToolStripSeparator(), _remove]);
    _manageLists.Click += (_, _) => ShowPlaylistMenu();
    _edit.Click += (_, _) => EditPlaylist(_rotation.SelectedPlaylist);
    _remove.Click += (_, _) =>
    {
      if (_rotation.SelectedPlaylist is { } list &&
          StudioPrompt.Ask(this, "Codex Skin Studio", $"删除列表「{list.Name}」？",
            "列表中的壁纸和收藏都会保留。", "删除列表", ActionGlyph.Trash))
        EditSettings(() => _rotation.RemovePlaylist(list));
    };
    _syncLists.Click += async (_, _) =>
    {
      if (_busy || _disposed) return;
      SetBusy(true);
      _status.Text = "正在同步 WE 播放列表…";
      try
      {
        var message = await _rotation.SyncPlaylistsAsync(_lifetime.Token);
        if (_disposed) return;
        FillPlaylists();
        RenderItems();
        InventoryLoaded?.Invoke();
        _status.Text = message;
      }
      catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
      catch (Exception error)
      {
        if (!_disposed) _status.Text = error is InvalidOperationException ? error.Message : "同步失败，请检查 WE 配置后重试。";
      }
      finally { if (!_disposed) SetBusy(false); }
    };
    _playlistTools.Controls.AddRange([_playlists, _auto, _next, _manageLists]);
    _auto.ForeColor = TextPrimary;
    _playlists.ForeColor = TextPrimary;

    var save = _saveList;
    var cancel = new ActionButton(ActionGlyph.Close);
    StyleToolbarButton(save, "保存列表", 106);
    StyleToolbarButton(cancel, "取消", 76);
    var name = new StudioInput(_listName) { Width = 144, Height = 34, Margin = new Padding(0, 1, 6, 2) };
    _minutes.BackColor = StudioTheme.Current.Raised;
    _minutes.ForeColor = TextPrimary;
    _minutes.Margin = new Padding(0, 5, 3, 0);
    _shuffle.Margin = new Padding(2, 9, 7, 0);
    _listName.AccessibleName = "播放列表名称";
    _minutes.AccessibleName = "轮播间隔（分钟）";
    _listName.KeyDown += (_, e) =>
    {
      if (e.KeyData == Keys.Enter) save.PerformClick();
      else if (e.KeyData == Keys.Escape) cancel.PerformClick();
      else return;
      e.SuppressKeyPress = true;
    };
    save.Click += (_, _) =>
    {
      if (_listName.Text.Trim().Length == 0 || _draft.Count == 0)
      {
        _status.Text = "请填写列表名称并选择至少一张壁纸。";
        return;
      }
      if (_editingId is null) return;
      if (_editingVersion is not null && _rotation.Lists.FirstOrDefault(item => item.Id == _editingId)?.EditVersion != _editingVersion)
      {
        // Never silently recreate a deleted list or overwrite a newer edit.
        _editingId = "local-" + Guid.NewGuid().ToString("N");
        _editingVersion = null;
        save.Text = "另存列表";
        _status.Text = "原列表已在别处更改或删除。草稿仍在，可另存为新列表。";
        return;
      }
      var entry = new WallpaperPlaylist(_editingId, _listName.Text.Trim(), _draft.ToArray(),
        (int)_minutes.Value, _shuffle.Checked);
      if (EditSettings(() => _rotation.SavePlaylist(entry))) CloseEditor();
    };
    cancel.Click += (_, _) => CloseEditor();
    _editor.Controls.AddRange([name, _minutes, new Label { Text = "分钟", AutoSize = true,
      Padding = new Padding(0, 6, 0, 0) }, _shuffle, save, cancel]);
  }

  private void BuildPlaybackTools()
  {
    StyleToolbarButton(_favoriteNext, "下一张", 90);
    _favoriteNext.AccessibleName = "播放收藏中的下一张壁纸";
    _favoriteNext.Click += async (_, _) => await PlayNextAsync(favorites: true);
    _favoriteAuto.Visible = _favoriteNext.Visible = _favoritesOnly;
    _favoriteAuto.Margin = new Padding(0, 9, 10, 0);
    _favoriteAuto.CheckedChanged += (_, _) =>
    {
      if (!_updatingLists) EditSettings(() => _rotation.SetFavoriteEnabled(_favoriteAuto.Checked));
    };
    _playbackMinutes.Margin = new Padding(0, 6, 4, 0);
    _playbackMinutes.BackColor = StudioTheme.Current.Raised;
    _playbackMinutes.ForeColor = TextPrimary;
    _playbackMinutes.AccessibleName = "轮播间隔（分钟）";
    _playbackOrder.Margin = new Padding(0, 1, 5, 2);
    _playbackOrder.BackColor = StudioTheme.Current.Raised;
    _playbackOrder.ForeColor = TextPrimary;
    _playbackOrder.Options = ["顺序播放", "随机播放"];
    _playbackOrder.AccessibleName = "轮播顺序";
    void CommitPlayback()
    {
      if (!_updatingLists)
        EditSettings(() =>
        {
          var minutes = (int)_playbackMinutes.Value;
          var shuffle = _playbackOrder.SelectedIndex == 1;
          if (_favoritesOnly) _rotation.SetFavoritePlayback(minutes, shuffle);
          else _rotation.SetStandardPlayback(minutes, shuffle);
        });
    }
    _playbackMinutes.ValueChanged += (_, _) => CommitPlayback();
    _playbackOrder.SelectionCommitted += (_, _) => CommitPlayback();
    _playbackTools.Controls.AddRange([
      new Label { Text = "间隔", AutoSize = true, Margin = new Padding(7, 9, 5, 0) },
      _playbackMinutes, new Label { Text = "分钟", AutoSize = true, Margin = new Padding(0, 9, 9, 0) }, _playbackOrder]);
    FillPlaylists();
  }

  private async Task PlayNextAsync(bool favorites)
  {
    SetBusy(true);
    try
    {
      if (await _rotation.NextAsync(favorites: favorites) is { } next)
      {
        if (IsDisposed || _lifetime.IsCancellationRequested) return;
        // WallpaperChanged already passed through the follow/independent
        // selection check. A late completion must not commandeer the preview.
        LastApplied = next;
        ItemApplied?.Invoke(next);
      }
    }
    finally { if (!IsDisposed) SetBusy(false); }
  }

  internal void ShowPlaylistMenu()
  {
    if (_manageLists.Visible && _manageLists.Enabled)
      _playlistMenu.Show(_manageLists, new Point(0, _manageLists.Height));
  }

  internal void FocusFavoritePlayback()
  {
    if (!_showPlayback) TogglePlayback();
    _playbackMinutes.Focus();
  }

  private void ResetFilters(ViewState state = default)
  {
    _resettingFilters = true;
    try
    {
      _search.Text = state.Query ?? "";
      _filter.SelectedIndex = state.Filter;
      _rating = state.Rating;
    }
    finally { _resettingFilters = false; }
  }

  internal void SetFavoritesView(bool enabled)
  {
    if (_favoritesOnly == enabled) return;
    _locatePending = false;
    _locateId = null;
    if (_editingId is not null) CloseEditor();
    var previous = new ViewState(_search.Text, _filter.SelectedIndex, _rating, _view.Selected?.Id, _view.ScrollOffset);
    if (_favoritesOnly) _favoriteState = previous; else _allState = previous;
    _favoritesOnly = enabled;
    _galleryHeading.Text = enabled ? "我的收藏" : "壁纸库";
    _search.Hint = enabled ? "搜索收藏" : "搜索壁纸";
    _search.AccessibleName = enabled ? "搜索收藏壁纸" : "搜索 Wallpaper Engine 壁纸";
    var state = enabled ? _favoriteState : _allState;
    ResetFilters(state);
    FillPlaylists();
    RenderItems();
    _view.SelectId(state.Selected);
    _view.RestoreOffset(state.Scroll);
    if (_view.Selected is { } selected) PublishPreview(selected, true);
  }

  private void OnInventoryChanged()
  {
    if (!_initialRead || _disposed || _busy) return;
    FillPlaylists();
    RenderItems();
    InventoryLoaded?.Invoke();
  }

  private void OnSortChanged(GalleryScope scope)
  {
    if (!_disposed && scope == ViewScope) RenderItems(reset: true);
  }

  private void OnListsChanged()
  {
    FillPlaylists();
    bool favoritesChanged = !ReferenceEquals(_displayedFavorites, _rotation.Favorites.WallpaperIds);
    if (_favoritesOnly ? favoritesChanged : !ReferenceEquals(_displayedPlaylist, _rotation.SelectedPlaylist?.WallpaperIds))
      RenderItems();
    else if (favoritesChanged)
    {
      var old = _displayedFavorites ?? [];
      _displayedFavorites = _rotation.Favorites.WallpaperIds;
      foreach (var id in old.Except(_displayedFavorites).Concat(_displayedFavorites.Except(old))) _view.RedrawId(id);
    }
  }

  private bool EditSettings(Action action)
  {
    try { action(); return true; }
    catch (Exception error) { _status.Text = error.Message; return false; }
  }

  private void FillPlaylists()
  {
    _updatingLists = true;
    try
    {
      var lists = _rotation.Lists.ToArray();
      _playlists.Visible = _auto.Visible = _next.Visible = _manageLists.Visible = !_favoritesOnly;
      _playlists.Options = ["全部", .. lists.Select(list => list.ToString())];
      var current = _rotation.SelectedPlaylist;
      _playlists.SelectedIndex = Array.FindIndex(lists, list => list.Id == current?.Id) + 1;
      _auto.Checked = _rotation.StandardEnabled;
      _edit.Enabled = _remove.Enabled = current is not null;
      _auto.Enabled = _next.Enabled = _rotation.CanRotateStandard;
      var favorites = _rotation.Favorites;
      _favoriteAuto.Checked = _rotation.FavoriteEnabled;
      _favoriteAuto.Enabled = _favoriteNext.Enabled = favorites.WallpaperIds.Length > 0;
      _favoriteAuto.Visible = _favoriteNext.Visible = _favoritesOnly;
      _playbackMinutes.Value = _favoritesOnly ? favorites.IntervalMinutes : _rotation.StandardMinutes;
      _details.Text = $"{_playbackMinutes.Value:0} 分钟 · {((_favoritesOnly ? favorites.Shuffle : _rotation.StandardShuffle) ? "随机" : "顺序")}";
      _playbackOrder.SelectedIndex = (_favoritesOnly ? favorites.Shuffle : _rotation.StandardShuffle) ? 1 : 0;
    }
    finally { _updatingLists = false; }
  }

  private void EditPlaylist(WallpaperPlaylist? playlist)
  {
    _editingId = playlist is { Id.Length: > 0 } ? playlist.Id : "local-" + Guid.NewGuid().ToString("N");
    _editingVersion = playlist is { Id.Length: > 0 } ? playlist.EditVersion : null;
    _saveList.Text = "保存列表";
    _draft.Clear();
    if (playlist is not null) _draft.AddRange(playlist.WallpaperIds.Distinct(StringComparer.OrdinalIgnoreCase));
    _listName.Text = playlist?.Name ?? "";
    _minutes.Value = playlist?.IntervalMinutes ?? 5;
    _shuffle.Checked = playlist?.Shuffle == true;
    _playbackTools.Visible = _playlistTools.Visible = false;
    _editor.Visible = true;
    _draftOrder.Clear();
    for (int i = 0; i < _draft.Count; i++) _draftOrder.TryAdd(_draft[i], i + 1);
    _view.DraftOrder = _draftOrder;
    _view.AccessibleDescription = "单击可用壁纸加入或移出播放列表。";
    RenderItems();

    _listName.Focus();
  }

  private void CloseEditor()
  {
    _editingId = null;
    _editingVersion = null;
    _editor.Visible = false;
    _playbackTools.Visible = _showPlayback;
    _playlistTools.Visible = true;
    _view.DraftOrder = null;
    _draftOrder.Clear();
    _draft.Clear();
    _view.AccessibleDescription = "单击预览，按 Enter 应用。";
    _status.Text = "";
    RenderItems();
  }

  private void ShowRotationStatus(string message)
  {
    if (_editingId is null && !IsDisposed) _status.Text = message;
  }

  private async Task ReloadAsync(bool refresh = false)
  {
    if (_busy) return;
    SetBusy(true);
    _status.Text = "正在读取本机 Wallpaper Engine 壁纸…";
    if (_view.ItemCount == 0) _view.SetEmpty("正在读取壁纸…");
    try
    {
      await _rotation.LoadLibraryAsync(_lifetime.Token, refresh);
      if (IsDisposed || _lifetime.IsCancellationRequested) return;
      FillPlaylists();
      RenderItems(refresh: true);
      _status.Text = "";
      SyncActiveWallpaper(reveal: _view.Selected is null);
      InventoryLoaded?.Invoke();
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    catch (Exception) when (!_lifetime.IsCancellationRequested)
    {
      if (IsDisposed) return;
      _status.Text = _view.ItemCount == 0 ? "读取失败" : "刷新失败，已保留上次的结果。";
      _view.SetEmpty("无法读取壁纸库，请检查本地资源目录。", retry: true);
    }
    catch (Exception) when (_lifetime.IsCancellationRequested) { }
    finally
    {
      if (!IsDisposed) SetBusy(false);
    }
  }

  internal void SyncActiveWallpaper(bool reveal, bool refreshPreview = false)
  {
    if (_editingId is not null || !Visible || Catalog.Count == 0) return;
    var active = _embedded
      ? (_view.ActiveId is { } id ? Catalog.FirstOrDefault(item => item.Id == id) : null)
      : _rotation.ResolveCurrent(_service.GetStatus());
    _view.ActiveId = active?.Id;
    if (_view.Selected is { } selected)
    {
      if (refreshPreview) PublishPreview(selected, true);
      return;
    }
    if (active is null) return;
    if (_view.ContainsId(active.Id) && _search.TextLength == 0 && _filter.SelectedIndex == 0)
    {
      _view.SelectId(active.Id, reveal);
      PublishPreview(active, refreshPreview);
    }
    else if (_embedded && !_favoritesOnly && _rotation.SelectedPlaylist is { } list &&
             !list.WallpaperIds.Contains(active.Id, StringComparer.OrdinalIgnoreCase))
    {
      // Now playing belongs in the inspector even when its card does not
      // belong in the selected playlist. Never fabricate a grid selection.
      PublishPreview(active, refreshPreview);
    }
  }

  private void FollowWallpaper(WallpaperEngineGalleryItem item)
  {
    var selected = _view.Selected?.Id;
    bool follow = selected is null || selected == _view.ActiveId || selected == item.Id || _pendingFollow is not null;
    _view.ActiveId = item.Id;
    _pendingFollow = follow && _view.ContainsId(item.Id) ? item.Id : null;
    ResumeFollow();
  }

  private void ResumeFollow()
  {
    if (_disposed || _pendingFollow is not { } id || !_view.IsAvailable) return;
    _pendingFollow = null;
    if (_editingId is not null || _view.ActiveId != id || !_view.ContainsId(id) || CanFollow?.Invoke() == false) return;
    _view.SelectId(id, reveal: _view.ApplyingId is null);
    if (_view.Selected is { } item) PublishPreview(item);
  }

  private void PublishPreview(WallpaperEngineGalleryItem item, bool refresh = false)
  {
    if (!refresh && Equals(_previewedItem, item)) return;
    _previewedItem = item;
    ItemSelected?.Invoke(item);
  }

  private void QueueSort(IReadOnlyList<WallpaperEngineGalleryItem> source, GallerySort mode)
  {
    if (ReferenceEquals(_sortingSource, source) && _sortingMode == mode) return;
    _sortCancellation?.Cancel();
    _sortCancellation?.Dispose();
    _sortCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    _sortingSource = source;
    _sortingMode = mode;
    _ = CompleteSortAsync(source, mode, _sortCancellation.Token);
  }

  private async Task CompleteSortAsync(IReadOnlyList<WallpaperEngineGalleryItem> source, GallerySort mode, CancellationToken token)
  {
    try
    {
      await _rotation.GetSortedInventoryAsync(mode, token);
      if (_disposed || token.IsCancellationRequested || !ReferenceEquals(source, Catalog) ||
          ViewSort != mode) return;
      RenderItems(reset: true);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception) { if (!_disposed) _status.Text = "排序暂时不可用，请重试。"; }
    finally
    {
      if (_sortCancellation?.Token == token) _sortingSource = null;
    }
  }

  private void RenderItems(bool reset = false, bool refresh = false)
  {
    if (_view.LoadFailed && Catalog.Count == 0) return;
    var query = _search.Text.Trim();
    var filter = _filter.SelectedIndex;
    var rows = new List<WallpaperEngineGalleryItem>(Catalog.Count);
    _displayedFavorites = _rotation.Favorites.WallpaperIds;
    _displayedPlaylist = _rotation.SelectedPlaylist?.WallpaperIds;
    Dictionary<string, int>? order = null;
    if (_editingId is null && (_favoritesOnly ? _displayedFavorites : _displayedPlaylist) is { } members)
    {
      order = new(StringComparer.OrdinalIgnoreCase);
      for (int i = 0; i < members.Length; i++) order.TryAdd(members[i], i);
    }
    _sortButton.Enabled = !_busy;
    var source = Catalog;
    var mode = ViewSort;
    var display = _rotation.SortedInventory(mode);
    if (display is null)
    {
      // Keep the last complete view until the new projection is ready. A
      // cached async result can finish synchronously, so never fall through
      // and overwrite its rows with the physical inventory order.
      QueueSort(source, mode);
      return;
    }
    if (_sortingSource is not null && _sortingMode != mode) _sortCancellation?.Cancel();
    foreach (var item in display)
    {
      if (order is not null && !order.ContainsKey(item.Id)) continue;
      if (_rating is not null && !StringComparer.OrdinalIgnoreCase.Equals(_rating,
          string.IsNullOrWhiteSpace(item.Rating) ? "unknown" : item.Rating)) continue;
      if (filter > 0 && item.TypeLabel != _filter.Options[filter]) continue;
      if (query.Length != 0 && !item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
          !item.Id.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
      rows.Add(item);
    }
    // Original restores the saved membership order without rewriting the list.
    if (order is not null && mode == GallerySort.Original) rows.Sort((left, right) => order.GetValueOrDefault(left.Id, int.MaxValue).CompareTo(order.GetValueOrDefault(right.Id, int.MaxValue)));
    _resultCount.Text = $"{rows.Count} 张";
    _hints.SetToolTip(_resultCount, $"{rows.Count(x => x.CanApply)} 张可应用");
    bool filtered = query.Length > 0 || filter > 0 || _rating is not null;
    _view.SetEmpty(filtered ? "没有匹配的壁纸" : _favoritesOnly ? "点按壁纸上的心形图标，收藏会显示在这里。" :
      order is not null ? "此列表没有可用的壁纸" : "请先在 Wallpaper Engine 下载壁纸，或添加本地文件。", filtered);
    _view.SetItems(rows, reset, refresh);
    if (_locatePending)
    {
      _locatePending = false;
      if (_locateId is not { } id || !_view.LocateId(id)) _status.Text = "当前壁纸未收录到图库。";
    }
    if (_view.Selected is null && _previewedItem is { } previous && _view.ContainsId(previous.Id))
      _view.SelectId(previous.Id);
    if (_editingId is not null) _status.Text = $"已选 {_draft.Count} 张 · 单击卡片加入或移出";
  }

  private void PaintMode()
  {
    bool list = _view.Mode == GalleryMode.List;
    _viewMode.Text = list ? "卡片" : "列表";
    _viewMode.Glyph = list ? ActionGlyph.Grid : ActionGlyph.List;
    _hints.SetToolTip(_viewMode, list ? "切换到网格视图" : "切换到列表视图");
  }

  private void SetGalleryView(GalleryMode mode)
  {
    _view.SetMode(mode, _view.Density);
    PaintMode();
  }

  internal static Bitmap? LoadCover(WallpaperEngineGalleryItem wallpaper, Size size) => LoadCover(wallpaper, size, null);

  internal static Bitmap? LoadCover(WallpaperEngineGalleryItem wallpaper, Size size, DreamSkinService? service)
  {
    if (wallpaper.ScenePath is not null && (SceneArtwork.TryThumbnail(wallpaper, Math.Max(size.Width, size.Height))
        ?? service?.ReadCachedPoster(wallpaper)) is { } scene)
      return StudioGallery.ThumbnailFromSource(scene, size);
    if (wallpaper.PosterPath is not null && ReadLargePoster(wallpaper, size) is { } extra)
      return extra;
    if (wallpaper.ApplyMode is "video" or "reference" && wallpaper.ApplyPath is { } clip &&
        WallpaperCatalog.GetKind(clip) == WallpaperKind.Video &&
        WallpaperEngineReferenceCatalog.GetGalleryFile(wallpaper, clip, wallpaper.ApplyMode == "reference"
          ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes : 128 * 1024 * 1024) is { } video &&
        LoadCover(video, size, preserveAspect: true) is { } poster)
      return poster;
    if (wallpaper.ApplyMode == "image" && wallpaper.ApplyPath is { } original &&
        WallpaperCatalog.GetKind(original) == WallpaperKind.Image &&
        WallpaperEngineReferenceCatalog.GetGalleryFile(wallpaper, original, 10 * 1024 * 1024) is { } image &&
        LoadCover(image, size, preserveAspect: true) is { } cover)
      return cover;
    var maxBytes = wallpaper.PreviewPath is { } path && WallpaperCatalog.GetKind(path) == WallpaperKind.Video
      ? 128 * 1024 * 1024 : 10 * 1024 * 1024;
    var file = WallpaperEngineReferenceCatalog.GetGalleryFile(wallpaper, wallpaper.PreviewPath, maxBytes);
    var fallback = file is null ? null : LoadCover(file, size, preserveAspect: true);
    if (fallback is not null && wallpaper.ScenePath is not null)
      fallback.Tag = GalleryImageKind.Pending;
    else if (fallback is not null && wallpaper.Type is "scene" or "video")
      fallback.Tag = GalleryImageKind.Cover;
    return fallback;
  }

  // Read-only media information for items above playback limits. Never pass
  // these paths to the live scene host, video player or "apply" command.
  internal static Bitmap? ReadLargePoster(WallpaperEngineGalleryItem item, Size size)
  {
    var candidate = item.PosterPath;
    if (candidate is null || item.Source is not ("workshop" or "local") || item.ScenePath is not null ||
        item.ApplyMode is "video" or "reference") return null;
    if (item.Type == "video" && WallpaperCatalog.GetKind(candidate) == WallpaperKind.Video &&
        WallpaperEngineReferenceCatalog.GetGalleryFile(item, candidate, 512 * 1024 * 1024) is { } video)
      return LoadCover(video, size, preserveAspect: true);
    if (item.Type != "scene" || !Path.GetExtension(candidate).Equals(".pkg", StringComparison.OrdinalIgnoreCase) ||
        WallpaperEngineReferenceCatalog.GetGalleryFile(item, candidate, 192 * 1024 * 1024) is not { } path) return null;
    try
    {
      using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.RandomAccess);
      var source = SceneArtwork.TryReadLayers(stream, Math.Min(Math.Max(size.Width, size.Height), 512));
      return source is null ? null : StudioGallery.ThumbnailFromSource(source, size);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
    { return null; }
  }

  internal static Bitmap? LoadCover(string file, Size size, bool preserveAspect)
  {
    using var source = ShellThumbnail.Get(file, size.Width, size.Height);
    if (source is null) return null;
    return StudioGallery.FitCover(source, size);
  }

  private Task RequestActivationAsync(WallpaperEngineGalleryItem item)
  {
    _preloadTimer.Stop();
    // ApplyAsync takes ownership of a matching warm host before clearing it.
    _preloadId = _hinted = null;
    return ActivateItemAsync(item);
  }

  internal Task ActivateItemAsync(WallpaperEngineGalleryItem item)
  {
    if (_editingId is not null)
    {
      if (_draftOrder.Remove(item.Id, out int ordinal))
      {
        _draft.RemoveAt(ordinal - 1);
        for (int i = ordinal - 1; i < _draft.Count; i++) _draftOrder[_draft[i]] = i + 1;
        _view.Invalidate();
      }
      else
      {
        if (!item.CanApply) { _status.Text = "这张壁纸没有可用素材。"; return Task.CompletedTask; }
        if (_draft.Count >= 1000) { _status.Text = "已选满 1000 张，请先移除一些壁纸。"; return Task.CompletedTask; }
        _draft.Add(item.Id);
        _draftOrder.Add(item.Id, _draft.Count);
        _view.RedrawId(item.Id);
      }
      _status.Text = $"已选 {_draft.Count} 张 · 单击卡片加入或移出";
      return Task.CompletedTask;
    }
    if (!item.CanApply)
    {
      _status.Text = "这张壁纸当前没有可应用的媒体。";
      return Task.CompletedTask;
    }
    var request = new ApplyRequest(item, DraftFor?.Invoke(item));
    if (!_busy) return ApplyWallpaperAsync(request);
    if (_currentApply is { } applying)
    {
      _queuedApply = applying.Item.Id == item.Id && applying.Framing == request.Framing ? null : request;
      _status.Text = _queuedApply is null ? $"正在应用 {applying.Item.Title}…" : $"接着应用 · {item.Title}";
      ApplyProgress?.Invoke(true);
    }
    return Task.CompletedTask;
  }

  internal void CancelWaiting()
  {
    if (_queuedApply is null || _currentApply is null) return;
    _queuedApply = null;
    _status.Text = $"正在应用 {_currentApply.Item.Title}…";
    ApplyProgress?.Invoke(true);
  }

  // A transcode or scene launch can take seconds. Keep just the latest
  // explicit request and the framing chosen when it was made. Previewing
  // another item must neither enqueue it nor change the pending crop.
  private async Task ApplyWallpaperAsync(ApplyRequest first)
  {
    _preloadTimer.Stop();
    _preloadId = _hinted = null;
    SetBusy(true, allowBrowse: true);
    _currentApply = first;
    try
    {
      while (_currentApply is { } request && !_disposed && !_lifetime.IsCancellationRequested)
      {
        var item = request.Item;
        _view.ApplyingId = item.Id;
        ApplyProgress?.Invoke(true);
        _status.Text = $"正在应用 {item.Title}…";
        try
        {
          var applied = await _rotation.ApplyAsync(item, _lifetime.Token, request.Framing);
          if (_disposed || _lifetime.IsCancellationRequested) return;
          if (applied is null) _status.Text = "轮播正在切换壁纸，请稍后重试。";
          else
          {
            LastApplied = applied;
            if (request.Framing is { } frame) FramingApplied?.Invoke(applied, frame);
            ItemApplied?.Invoke(applied);
            _status.Text = applied.ApplyMode switch
            {
              "scene-live" => $"实时渲染 · {applied.Title}",
              "preview" => $"静态预览 · {applied.Title}",
              "animated-preview" => $"动态预览 · {applied.Title}",
              _ => $"已应用 · {applied.Title}",
            };
          }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
        catch (SkinConnectionException error)
        {
          if (!_disposed) _status.Text = _embedded ? "皮肤未连接" : error.Message;
          // All queued items share the disconnected client. The manager
          // shows the complete recovery instructions in the inspector.
          break;
        }
        catch (Exception error) { if (!_disposed) _status.Text = error.Message; }
        _currentApply = _queuedApply;
        _queuedApply = null;
      }
    }
    finally
    {
      _currentApply = _queuedApply = null;
      if (!_disposed)
      {
        _view.ApplyingId = null;
        SetBusy(false);
        ApplyProgress?.Invoke(false);
      }
    }
  }

  private void SetBusy(bool value, bool allowBrowse = false)
  {
    _busy = value;
    _view.Enabled = !value || allowBrowse;
    _search.Enabled = !value || allowBrowse;
    _filter.Enabled = !value || allowBrowse;
    _sortButton.Enabled = !value || allowBrowse;
    _refresh.Enabled = !value;
    _playlistTools.Enabled = !value;
    _playbackTools.Enabled = !value;
    _refresh.Glyph = value && !allowBrowse ? ActionGlyph.Grid : ActionGlyph.Refresh;
    if (!value && _editingId is null && _status.Visible) { _statusReset.Stop(); _statusReset.Start(); }
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _preloadTimer.Dispose(); _statusReset.Dispose();
      if (_hinted is not null) _rotation.HintWallpaper(null);
      _lifetime.Cancel();
      _sortCancellation?.Cancel(); _sortCancellation?.Dispose(); _sortCancellation = null;
      _rotation.StatusChanged -= ShowRotationStatus;
      _rotation.WallpaperChanged -= FollowWallpaper;
      _rotation.ListsChanged -= OnListsChanged;
      _rotation.SortChanged -= OnSortChanged;
      _rotation.InventoryChanged -= OnInventoryChanged;
      _wallpaperMenu.Dispose(); _galleryMenu.Dispose(); _sortMenu.Dispose(); _playlistMenu.Dispose(); _hints.Dispose(); _lifetime.Dispose();
    }
    base.Dispose(disposing);
  }
}
