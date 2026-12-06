namespace CodexDreamSkin.Manager;

internal sealed class WallpaperEngineDialog : Form
{
  [System.Runtime.InteropServices.DllImport("user32.dll")]
  private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

  private static Color Canvas => StudioTheme.Current.Canvas;
  private static Color Surface => StudioTheme.Current.Surface;
  private static Color TextPrimary => StudioTheme.Current.Ink;
  private static Color TextMuted => StudioTheme.Current.Muted;
  private static readonly Color CoverBackdrop = Color.FromArgb(17, 23, 31);

  private readonly DreamSkinService _service;
  private readonly WallpaperRotation _rotation;
  private readonly CancellationTokenSource _lifetime;
  private readonly bool _embedded;
  private readonly BufferedGallery _view = new();
  private readonly Dictionary<ListViewItem, (Point Position, Rectangle Bounds)> _heartTargets = new();
  private readonly Dictionary<(bool Filled, int Dpi), Bitmap> _heartIcons = new();
  private readonly TextBox _search = new();
  private readonly StudioChoice _filter = new();
  private readonly StudioMenu _wallpaperMenu = new();
  private readonly StudioMenu _galleryMenu = new();
  private readonly ImageList _stackSlots = new() { ColorDepth = ColorDepth.Depth32Bit };
  private string? _rating;
  private bool _stacked;
  private readonly Label _status = new();
  private readonly ActionButton _refresh = new(ActionGlyph.Refresh);
  private readonly ActionButton _viewMode = new(ActionGlyph.List) { AccessibleName = "切换列表和卡片视图" };
  private readonly ImageList _images = new() { ColorDepth = ColorDepth.Depth32Bit };
  private const int CoverCacheLimit = 128;
  private const int CoverQueueLimit = 256;
  private readonly Dictionary<string, Bitmap> _coverCache = new(StringComparer.OrdinalIgnoreCase);
  private readonly LinkedList<string> _coverOrder = new();
  private readonly Queue<(WallpaperEngineGalleryItem Item, ListViewItem Row)> _coverQueue = new();
  private readonly HashSet<string> _queuedCoverIds = new(StringComparer.OrdinalIgnoreCase);
  private readonly HashSet<string> _failedCoverIds = new(StringComparer.OrdinalIgnoreCase);
  private readonly Queue<string> _failedCoverOrder = new();
  private string? _loadingCoverId;
  private bool _loadingCovers;
  private int _coverGeneration;
  private Form? _coverHost;
  private readonly StudioChoice _playlists = new() { Width = 185, Height = 30 };
  private readonly StudioCheckBox _auto = new() { Text = "自动轮播", Height = 34 };
  private readonly ActionButton _next = new(ActionGlyph.Next);
  private readonly ActionButton _manageLists = new(ActionGlyph.Playlist) { AccessibleRole = AccessibleRole.ButtonDropDown };
  private readonly StudioMenu _playlistMenu = new();
  private readonly ToolStripMenuItem _import = new("导入 Wallpaper Engine 列表");
  private readonly ToolStripMenuItem _edit = new("编辑当前列表");
  private readonly ToolStripMenuItem _remove = new("删除当前列表");
  private readonly FlowLayoutPanel _playlistTools = new() { AutoSize = true, Dock = DockStyle.Fill };
  private readonly FlowLayoutPanel _playbackTools = new() { AutoSize = true, Dock = DockStyle.Fill };
  private readonly StudioCheckBox _favoriteAuto = new() { Text = "收藏轮播" };
  private readonly ActionButton _favoriteNext = new(ActionGlyph.Next);
  private readonly NumericUpDown _playbackMinutes = new() { Minimum = 1, Maximum = 1440, Width = 60 };
  private readonly StudioChoice _playbackOrder = new() { Width = 104, Height = 34 };
  private readonly ToolTip _hints = new();
  private ListViewItem? _hoveredItem;
  private readonly System.Windows.Forms.Timer _preloadTimer = new() { Interval = 350 };
  private string? _preloadId;
  private readonly Label _galleryHeading = new() { AutoSize = true };
  private readonly FlowLayoutPanel _editor = new() { AutoSize = true, Dock = DockStyle.Fill, Visible = false };
  private readonly TextBox _listName = new() { Width = 130, MaxLength = 80, PlaceholderText = "列表名称" };
  private readonly NumericUpDown _minutes = new() { Minimum = 1, Maximum = 1440, Value = 5, Width = 58 };
  private readonly StudioCheckBox _shuffle = new() { Text = "随机顺序", Height = 34 };
  private readonly List<string> _draft = [];
  private string? _editingId;
  private bool _favoritesOnly;
  private string[]? _displayedFavorites;
  private string[]? _displayedPlaylist;
  private HashSet<string>? _playlistMembers;
  private bool _updatingLists;
  private bool _resettingFilters;
  private bool _syncingSelection;
  private WallpaperEngineGalleryItem? _previewedItem;
  private IReadOnlyList<WallpaperEngineGalleryItem> Catalog => _rotation.Inventory;

  private WallpaperEngineGalleryItem? _queuedApply;
  private bool _busy;
  private bool _disposed;
  private Size _cardSpacing;
  private bool _arrangePending;

  public WallpaperEngineDialog(DreamSkinService service, WallpaperRotation rotation, CancellationToken cancellationToken,
    bool embedded = false)
  {
    _service = service;
    _rotation = rotation;
    _embedded = embedded;
    _rotation.StatusChanged += ShowRotationStatus;
    _rotation.WallpaperChanged += FollowWallpaper;
    _rotation.ListsChanged += OnListsChanged;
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
    VisibleChanged += (_, _) => UpdateCoverVisibility();
    ParentChanged += (_, _) => UpdateCoverVisibility();
    _view.VisibleChanged += (_, _) => UpdateCoverVisibility();
    Shown += async (_, _) =>
    {
      if (!_embedded) FitWorkingArea();
      await ReloadAsync();
    };
    DpiChanged += (_, _) =>
    {
      if (Catalog.Count == 0) return;
      ResizeCoverSlots();
    };
    if (_embedded) DpiChangedAfterParent += (_, _) => { if (Catalog.Count > 0) ResizeCoverSlots(); };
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
    var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(_embedded ? 6 : 18), ColumnCount = 1, RowCount = 7 };
    layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

    layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    _galleryHeading.Text = "WE 壁纸库";
    _galleryHeading.Font = StudioTypography.For(17f, FontStyle.Bold);
    _galleryHeading.Margin = new Padding(0, 0, 0, 3);
    var heading = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
      ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    heading.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    var galleryOptions = new ActionButton(ActionGlyph.Filter) { AccessibleName = "图库选项" };
    StyleToolbarButton(galleryOptions, "图库选项", 105);
    galleryOptions.AccessibleRole = AccessibleRole.ButtonDropDown;
    galleryOptions.Click += (_, _) => _galleryMenu.Show(galleryOptions, new Point(0, galleryOptions.Height));
    var ratings = new ToolStripMenuItem("内容分级");
    foreach (var (value, label) in new (string?, string)[] {
      (null,"全部分级"), ("everyone","全年龄"), ("pg13","PG-13"), ("mature","成人级"), ("unknown","未标注") })
    {
      var option = new ToolStripMenuItem(label) { Tag = value };
      option.Click += (_, _) => { _rating = value; RenderItems(); };
      ratings.DropDownItems.Add(option);
    }
    var stack = new ToolStripMenuItem("叠放预览");
    stack.Click += (_, _) => SetGalleryView(View.LargeIcon, !_stacked);
    var properties = new ToolStripMenuItem("壁纸属性");
    var propertyRows = Enumerable.Range(0, 5).Select(_ => new ToolStripMenuItem()).ToArray();
    properties.DropDownItems.AddRange(propertyRows);
    _galleryMenu.Opening += (_, _) =>
    {
      stack.Checked = _stacked;
      foreach (ToolStripMenuItem option in ratings.DropDownItems) option.Checked = Equals(option.Tag, _rating);
      var item = _view.SelectedItems.Count == 1 ? _view.SelectedItems[0].Tag as WallpaperEngineGalleryItem : null;
      properties.Enabled = item is not null;
      if (item is not null)
      {
        propertyRows[0].Text = item.Title.Replace("&", "&&");
        propertyRows[1].Text = $"类型　{item.TypeLabel}";
        propertyRows[2].Text = item.Source == "manager-local" ? "来源　本地壁纸" : "来源　Wallpaper Engine";
        propertyRows[3].Text = $"分级　{ratings.DropDownItems.Cast<ToolStripMenuItem>().FirstOrDefault(o => Equals(o.Tag, item.Rating ?? "unknown"))?.Text ?? "未标注"}";
        propertyRows[4].Text = item.ScenePath is not null ? "播放　实时场景" : item.ApplyMode switch
        {
          "preview" => "播放　静态预览", "animated-preview" => "播放　动态预览",
          null => "播放　不可应用", _ => $"播放　{item.TypeLabel}",
        };
      }
    };
    _galleryMenu.Items.Add(ratings);
    _galleryMenu.Items.Add(stack);
    _galleryMenu.Items.Add(properties);
    _galleryMenu.Items.Add("Steam 创意工坊", null, (_, _) =>
    {
      try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://steamcommunity.com/app/431960/workshop/") { UseShellExecute = true })?.Dispose(); }
      catch (Exception error) { _status.Text = error.Message; }
    });
    heading.Controls.Add(_galleryHeading, 0, 0);
    heading.Controls.Add(galleryOptions, 1, 0);
    layout.Controls.Add(heading, 0, 0);
    BuildPlaylistTools();
    BuildPlaybackTools();
    foreach (var group in new[] { _playlistTools, _playbackTools, _editor })
    {
      group.Margin = Padding.Empty;
      group.AutoSizeMode = AutoSizeMode.GrowAndShrink;
    }
    layout.Controls.Add(_playlistTools, 0, 3);
    layout.Controls.Add(_playbackTools, 0, 4);
    layout.Controls.Add(_editor, 0, 5);

    var tools = new TableLayoutPanel
    {
      AccessibleName = "壁纸搜索与筛选", AccessibleRole = AccessibleRole.Grouping,
      AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
      ColumnCount = 4, RowCount = 2,
    };
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    tools.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    tools.RowStyles.Add(new RowStyle(SizeType.AutoSize));
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    tools.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    var search = new StudioInput(_search, ActionGlyph.Search) { AccessibleName = "壁纸搜索", AccessibleRole = AccessibleRole.Grouping,
      Dock = DockStyle.Fill, Height = 34, Margin = new Padding(0, 1, 6, 2) };
    _search.PlaceholderText = "搜索壁纸";
    _search.AccessibleName = "搜索 Wallpaper Engine 壁纸";
    _search.TextChanged += (_, _) => { if (!_resettingFilters) RenderItems(); };
    _filter.BackColor = StudioTheme.Current.Raised;
    _filter.ForeColor = TextPrimary;
    _filter.Width = 108;
    _filter.Height = 34;
    _filter.Options = ["全部类型", "视频", "场景", "图片", "网页", "幻灯片", "应用程序"];
    _filter.SelectedIndex = 0;
    _filter.SelectedIndexChanged += (_, _) => { if (!_resettingFilters) RenderItems(); };
    _filter.Margin = new Padding(0, 1, 5, 2);
    _filter.AccessibleName = "按壁纸类型筛选";
    StyleToolbarButton(_refresh, "刷新", 76);
    StyleToolbarButton(_viewMode, "列表", 76);
    _refresh.Click += async (_, _) => await ReloadAsync();
    _viewMode.Click += (_, _) => SetGalleryView(_view.View == View.LargeIcon ? View.Details : View.LargeIcon, false);
    tools.Controls.Add(search, 0, 0);
    tools.Controls.Add(_filter, 1, 0);
    tools.Controls.Add(_refresh, 2, 0);
    tools.Controls.Add(_viewMode, 3, 0);
    tools.Margin = new Padding(0, 2, 0, 5);
    (bool Compact, bool Tiny, bool Wrap, bool Short, int Dpi)? previousLayout = null;
    void LayoutSearchTools()
    {
      int Px(int value) => (int)Math.Round(value * layout.DeviceDpi / 96d);
      var available = layout.ClientSize.Width - layout.Padding.Horizontal;
      if (available <= 0) return;
      var compact = available < Px(430);
      var wrap = available < Px(515);
      var tiny = available < Px(265);
      bool shortGallery = layout.ClientSize.Height < Px(360);
      var metrics = (compact, tiny, wrap, shortGallery, layout.DeviceDpi);
      if (previousLayout == metrics) return;
      previousLayout = metrics;
      layout.SuspendLayout();
      tools.SuspendLayout();
      try
      {
        void Fit(ActionButton button, int width)
        {
          button.AccessibleName ??= button.Text;
          _hints.SetToolTip(button, button.Text);
          button.AutoSize = false;
          button.StudioIconOnly = compact;
          button.Width = Px(compact ? 34 : width);
        }
        Fit(galleryOptions, 106);
        galleryOptions.Height = Px(tiny ? 27 : 34);
        Fit(_refresh, 77);
        Fit(_viewMode, 77);
        Fit(_next, 91);
        Fit(_manageLists, 110);
        Fit(_favoriteNext, 91);
        int toolHeight = Px(shortGallery ? 27 : 34);
        foreach (var tool in new Control[] { search, _filter, _refresh, _viewMode, _next, _manageLists,
          _favoriteNext, _playlists, _playbackOrder })
          tool.Height = toolHeight;
        _favoriteAuto.Text = tiny ? "轮播" : "收藏轮播";
        _favoriteAuto.AccessibleName = "收藏轮播";
        _playbackMinutes.Width = Px(tiny ? 50 : 60);
        _playbackOrder.Width = Px(tiny ? 89 : 104);
        _playbackTools.SetFlowBreak(_favoriteNext, tiny);
        foreach (var unit in _playbackTools.Controls.OfType<Label>())
        {
          if (unit.Text == "间隔") unit.Visible = !tiny;
          unit.Margin = new Padding(0, Px(9), Px(tiny ? 2 : 6), 0);
        }
        _auto.Text = tiny ? "轮播" : "自动轮播";
        _auto.AccessibleName = "自动轮播";
        _playlists.Width = Px(tiny ? 81 : compact ? 112 : 160);
        _playlists.Margin = new Padding(0, Px(1), Px(tiny ? 2 : 6), Px(2));
        _auto.Margin = new Padding(0, Px(7), Px(tiny ? 2 : 6), 0);
        if (tiny)
          foreach (var button in new[] { _next, _manageLists })
          {
            button.Width = Px(29);
            button.Margin = new Padding(0, Px(1), Px(2), Px(2));
          }
        else
          foreach (var button in new[] { _next, _manageLists })
            button.Margin = new Padding(0, Px(1), Px(5), Px(2));
        _filter.Width = Px(compact ? 104 : 107);
        tools.SetColumnSpan(search, wrap ? 4 : 1);
        tools.SetCellPosition(_filter, new TableLayoutPanelCellPosition(wrap ? 0 : 1, wrap ? 1 : 0));
        tools.SetColumnSpan(_filter, wrap ? 2 : 1);
        tools.SetRow(_refresh, wrap ? 1 : 0);
        tools.SetRow(_viewMode, wrap ? 1 : 0);
      }
      finally { tools.ResumeLayout(true); layout.ResumeLayout(true); }
    }
    layout.ClientSizeChanged += (_, _) => LayoutSearchTools();
    layout.DpiChangedAfterParent += (_, _) => { previousLayout = null; LayoutSearchTools(); };
    layout.Controls.Add(tools, 0, 1);

    _view.Dock = DockStyle.Fill;
    _view.Margin = Padding.Empty;
    _view.BackColor = Surface;
    _view.BorderStyle = BorderStyle.None;
    _view.ForeColor = TextPrimary;
    _view.View = View.LargeIcon;
    _view.LargeImageList = _images;
    _view.OwnerDraw = true;
    _view.FullRowSelect = true;
    _view.Columns.Add("壁纸", 340);
    _view.Columns.Add("类型", 92);
    _view.DrawColumnHeader += (_, args) =>
    {
      if (SystemInformation.HighContrast) { args.DrawDefault = true; return; }
      using var face = new SolidBrush(StudioTheme.Current.Raised);
      args.Graphics.FillRectangle(face, args.Bounds);
      TextRenderer.DrawText(args.Graphics, args.Header?.Text, Font, Rectangle.Inflate(args.Bounds, -6, 0),
        TextMuted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    };
    _view.DrawSubItem += (_, args) =>
    {
      if (SystemInformation.HighContrast) { args.DrawDefault = true; return; }
      var selected = args.Item?.Selected == true;
      using var face = new SolidBrush(selected ? StudioTheme.Current.Selection : args.Item == _hoveredItem ? StudioTheme.Current.Hover : Surface);
      args.Graphics.FillRectangle(face, args.Bounds);
      TextRenderer.DrawText(args.Graphics, args.SubItem?.Text, Font, Rectangle.Inflate(args.Bounds, -6, 0),
        selected || args.ColumnIndex == 0 ? TextPrimary : TextMuted,
        TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    };
    _view.DrawItem += DrawGalleryCard;
    _view.HeartAt = point =>
    {
      if (_view.View != View.LargeIcon || _editingId is not null) return null;
      WallpaperEngineGalleryItem? Hit(ListViewItem? row)
      {
        if (row?.Tag is not WallpaperEngineGalleryItem item ||
            !_heartTargets.TryGetValue(row, out var target)) return null;
        var bounds = target.Bounds;
        var position = row.Position;
        bounds.Offset(position.X - target.Position.X, position.Y - target.Position.Y);
        return bounds.Contains(point) ? item : null;
      }

      if (Hit(_view.GetItemAt(point.X, point.Y)) is { } hit) return hit;
      foreach (ListViewItem row in _view.Items)
        if (Hit(row) is { } nearby) return nearby;
      return null;
    };
    _view.ToggleHeart = item =>
    {
      bool filled = _rotation.IsFavorite(item.Id);
      if (filled || item.CanApply) EditSettings(() => _rotation.SetFavorite(item.Id, !filled));
    };
    void Hover(ListViewItem? item)
    {
      if (ReferenceEquals(item, _hoveredItem)) return;
      var previous = _hoveredItem;
      _hoveredItem = item;
      SchedulePreload(item?.Tag as WallpaperEngineGalleryItem);
      if (previous?.ListView == _view) _view.Invalidate(previous.Bounds);
      if (item != null) _view.Invalidate(item.Bounds);
    }
    _view.MouseMove += (_, e) => Hover(_view.GetItemAt(e.X, e.Y));
    _view.MouseLeave += (_, _) => Hover(null);
    WallpaperEngineGalleryItem? menuTarget = null;
    bool addFavorite = false;
    var favoriteAction = _wallpaperMenu.Items.Add("收藏");
    favoriteAction.Click += (_, _) =>
    {
      if (menuTarget is { } item)
        EditSettings(() => _rotation.SetFavorite(item.Id, addFavorite));
    };
    void ShowWallpaperMenu(ListViewItem? row, Point location)
    {
      if (row?.Tag is not WallpaperEngineGalleryItem item) return;
      menuTarget = item;
      addFavorite = !_rotation.IsFavorite(item.Id);
      favoriteAction.Text = addFavorite ? "收藏" : "取消收藏";
      favoriteAction.Enabled = !addFavorite || item.CanApply;
      _wallpaperMenu.Show(_view, location);
    }
    _view.MouseUp += (_, e) =>
    {
      if (e.Button == MouseButtons.Right)
        ShowWallpaperMenu(_view.GetItemAt(e.X, e.Y), e.Location);
    };
    _view.KeyDown += (_, e) =>
    {
      if (e.KeyCode != Keys.Apps && e.KeyData != (Keys.Shift | Keys.F10)) return;
      if (_view.FocusedItem is { } row)
        ShowWallpaperMenu(row, new Point(row.Bounds.Left, Math.Min(row.Bounds.Bottom, _view.ClientSize.Height)));
      e.SuppressKeyPress = true;
    };
    _view.HandleCreated += (_, _) =>
    {
      StudioTheme.Current.StyleNativeScroll(_view);
      _cardSpacing = Size.Empty;
      SetCardSpacing();
    };
    _view.Resize += (_, _) => LayoutDetailsColumns();
    _view.MultiSelect = false;
    _view.ShowItemToolTips = true;
    _view.Activation = ItemActivation.OneClick;
    _view.HideSelection = false;
    _view.ItemSelectionChanged += (_, args) =>
    {
      if (!_syncingSelection && _editingId is null && args.IsSelected && args.Item?.Tag is WallpaperEngineGalleryItem item)
      {
        PublishPreview(item);
        if (_view.Focused && _hoveredItem is null) SchedulePreload(item);
      }
    };
    _preloadTimer.Tick += (_, _) =>
    {
      _preloadTimer.Stop();
      _rotation.HintWallpaper(_preloadId);
    };
    _view.Leave += (_, _) => { if (_hoveredItem is null) SchedulePreload(null); };
    _view.AccessibleName = "Wallpaper Engine 缩略图库";
    _view.AccessibleDescription = "选择可用壁纸后按 Enter 或单击缩略图应用。";
    _view.ItemActivate += async (_, _) => { _preloadTimer.Stop(); await ApplySelectedAsync(); };
    layout.Controls.Add(_view, 0, 2);

    var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 2, 0, 0) };
    footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    _status.Dock = DockStyle.Fill;
    _status.ForeColor = TextMuted;
    _status.AutoEllipsis = true;
    _status.TextAlign = ContentAlignment.MiddleLeft;
    footer.Controls.Add(_status, 0, 0);
    if (!_embedded)
    {
      var close = new ActionButton(ActionGlyph.Close) { DialogResult = DialogResult.Cancel };
      StyleToolbarButton(close, "关闭", 76);
      footer.Controls.Add(close, 1, 0);
      CancelButton = close;
    }
    layout.Controls.Add(footer, 0, 6);
    Controls.Add(layout);
  }

  private void SchedulePreload(WallpaperEngineGalleryItem? item)
  {
    _preloadTimer.Stop();
    _preloadId = _editingId is null && item?.CanApply == true ? item.Id : null;
    if (_preloadId is null) _rotation.HintWallpaper(null);
    else _preloadTimer.Start();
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
    _next.Click += async (_, _) => await PlayNextAsync(favorites: false);
    _playlistMenu.Items.Add("新建列表", null, (_, _) => EditPlaylist(null));
    _playlistMenu.Items.AddRange([_edit, _import, new ToolStripSeparator(), _remove]);
    _manageLists.Click += (_, _) => ShowPlaylistMenu();
    _edit.Click += (_, _) => EditPlaylist(_rotation.SelectedPlaylist);
    _remove.Click += (_, _) =>
    {
      if (_rotation.SelectedPlaylist is { } list &&
          MessageBox.Show(this, $"删除轮播列表「{list.Name}」？", "删除列表", MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
        EditSettings(() => _rotation.RemovePlaylist(list));
    };
    _import.DropDown = new StudioMenu();
    _import.Enabled = false;
    _playlistTools.Controls.AddRange([_playlists, _auto, _next, _manageLists]);
    _auto.ForeColor = TextPrimary;
    _playlists.ForeColor = TextPrimary;

    var save = new ActionButton(ActionGlyph.Apply);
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
    save.Click += (_, _) =>
    {
      if (_listName.Text.Trim().Length == 0 || _draft.Count == 0)
      {
        _status.Text = "请填写名称并单击缩略图选择壁纸。";
        return;
      }
      var entry = new WallpaperPlaylist(_editingId!, _listName.Text.Trim(), _draft.ToArray(),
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
    _playbackTools.Controls.AddRange([_favoriteAuto, _favoriteNext,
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
        LastApplied = next;
        ItemSelected?.Invoke(next);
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

  internal void FocusFavoritePlayback() => _playbackMinutes.Focus();

  internal void SetFavoritesView(bool enabled)
  {
    if (_favoritesOnly == enabled) return;
    _favoritesOnly = enabled;
    _galleryHeading.Text = enabled ? "收藏壁纸" : "WE 壁纸库";
    _search.PlaceholderText = enabled ? "搜索收藏壁纸" : "搜索壁纸";
    _search.AccessibleName = enabled ? "搜索收藏壁纸" : "搜索 Wallpaper Engine 壁纸";
    _playlistTools.Visible = !enabled;
    FillPlaylists();
    if (_editingId is not null) CloseEditor();
    _resettingFilters = true;
    try { _search.Clear(); _filter.SelectedIndex = 0; _rating = null; }
    finally { _resettingFilters = false; }
    RenderItems();
    LoadNewCovers();
  }

  private void OnListsChanged()
  {
    FillPlaylists();
    if (!_favoritesOnly && !ReferenceEquals(_displayedFavorites, _rotation.Favorites.WallpaperIds))
    {
      _displayedFavorites = _rotation.Favorites.WallpaperIds;
      _view.Invalidate();
    }
    if (_favoritesOnly ? !ReferenceEquals(_displayedFavorites, _rotation.Favorites.WallpaperIds)
        : !ReferenceEquals(_displayedPlaylist, _rotation.SelectedPlaylist?.WallpaperIds))
    {
      RenderItems();
      LoadNewCovers();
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
      _playbackOrder.SelectedIndex = (_favoritesOnly ? favorites.Shuffle : _rotation.StandardShuffle) ? 1 : 0;
    }
    finally { _updatingLists = false; }
  }

  private void EditPlaylist(WallpaperPlaylist? playlist)
  {
    _editingId = playlist is { Id.Length: > 0 } ? playlist.Id : Guid.NewGuid().ToString("N");
    _draft.Clear();
    _draft.AddRange(playlist?.WallpaperIds ?? []);
    _listName.Text = playlist?.Name ?? "";
    _minutes.Value = playlist?.IntervalMinutes ?? 5;
    _shuffle.Checked = playlist?.Shuffle == true;
    _playbackTools.Visible = _playlistTools.Visible = false;
    _editor.Visible = true;
    _view.AccessibleDescription = "单击可用壁纸加入或移出播放列表。";
    RenderItems();
    LoadNewCovers();
    _listName.Focus();
  }

  private void CloseEditor()
  {
    _editingId = null;
    _editor.Visible = false;
    _playbackTools.Visible = true;
    _playlistTools.Visible = !_favoritesOnly;
    _view.AccessibleDescription = "选择可用壁纸后按 Enter 或单击缩略图应用。";
    RenderItems();
  }

  private void ShowRotationStatus(string message)
  {
    if (_editingId is null && !IsDisposed) _status.Text = message;
  }

  private async Task ReloadAsync()
  {
    if (_busy) return;
    SetBusy(true);
    _status.Text = "正在读取本机 Wallpaper Engine 壁纸…";
    try
    {
      var library = await _rotation.LoadLibraryAsync(_lifetime.Token);
      if (IsDisposed || _lifetime.IsCancellationRequested) return;
      foreach (ToolStripItem entry in _import.DropDownItems.Cast<ToolStripItem>().ToArray()) entry.Dispose();
      foreach (var playlist in library.Playlists)
        _import.DropDownItems.Add(playlist.ToString(), null, (_, _) => EditPlaylist(playlist with { Id = "" }));
      _import.Enabled = library.Playlists.Length > 0;
      FillPlaylists();
      ReloadCovers();
      SyncActiveWallpaper(reveal: true);
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    catch (Exception error) { if (!IsDisposed) _status.Text = error.Message; }
    finally
    {
      if (!IsDisposed) SetBusy(false);
    }
  }

  internal void SyncActiveWallpaper(bool reveal, bool refreshPreview = false)
  {
    if (_editingId is not null || !Visible || Catalog.Count == 0) return;
    if (_rotation.ResolveCurrent(_service.GetStatus()) is not { } active)
    {
      if (refreshPreview && _view.SelectedItems.Count == 1 &&
          _view.SelectedItems[0].Tag is WallpaperEngineGalleryItem selected)
        PublishPreview(selected, refresh: true);
      return;
    }
    if (reveal && _view.Items[active.Id] is null && MatchesCollection(active))
    {
      _search.Clear();
      _filter.SelectedIndex = 0;
    }
    SelectActive(active, reveal, refreshPreview);
  }

  private void FollowWallpaper(WallpaperEngineGalleryItem item)
  {
    if (Visible && _editingId is null) SelectActive(item, reveal: true);
  }

  private void SelectActive(WallpaperEngineGalleryItem active, bool reveal, bool refreshPreview = false)
  {
    if (!MatchesCollection(active)) return;
    if (_view.Items[active.Id] is { } row)
    {
      _syncingSelection = true;
      try
      {
        row.Tag = active;
        row.Selected = true;
        row.Focused = true;
        if (reveal) row.EnsureVisible();
      }
      finally { _syncingSelection = false; }
    }
    PublishPreview(active, refreshPreview);
  }

  private void PublishPreview(WallpaperEngineGalleryItem item, bool refresh = false)
  {
    if (!refresh && Equals(_previewedItem, item)) return;
    _previewedItem = item;
    ItemSelected?.Invoke(item);
  }

  private void ReloadCovers()
  {
    ResetCoverRequests();
    ClearCovers();
    _failedCoverIds.Clear();
    _failedCoverOrder.Clear();
    ResizeCoverSlots();
    RenderItems();
    LoadNewCovers();
  }

  private void ResizeCoverSlots()
  {
    var width = Math.Min(256, (int)Math.Round(140 * DeviceDpi / 96.0));
    if (_images.ImageSize.Width == width && _images.Images.Count != 0) return;
    _images.Images.Clear();
    _images.ImageSize = new Size(width, width * 2 / 3);
    using var placeholder = new Bitmap(_images.ImageSize.Width, _images.ImageSize.Height);
    using (var graphics = Graphics.FromImage(placeholder)) graphics.Clear(Canvas);
    _images.Images.Add("placeholder", placeholder);
    _ = _images.Handle; // Ensure the native image list has copied the placeholder.
    SetCardSpacing();
  }

  private void LoadNewCovers()
  {
    if (CanLoadCovers()) _view.Invalidate();
  }

  private bool MatchesCollection(WallpaperEngineGalleryItem item) => _editingId switch
  {
    not null => true,
    _ => _favoritesOnly ? _rotation.IsFavorite(item.Id) : _playlistMembers?.Contains(item.Id) ?? true,
  };

  private void RenderItems()
  {
    _hoveredItem = null;
    ResetCoverRequests();
    var value = _search.Text.Trim();
    var filter = _filter.SelectedIndex;
    var rows = new List<ListViewItem>();
    _displayedFavorites = _rotation.Favorites.WallpaperIds;
    _displayedPlaylist = _rotation.SelectedPlaylist?.WallpaperIds;
    _playlistMembers = _displayedPlaylist?.ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var wallpaper in Catalog)
    {
      if (!MatchesCollection(wallpaper)) continue;
      if (_rating is not null && !StringComparer.OrdinalIgnoreCase.Equals(_rating,
        string.IsNullOrWhiteSpace(wallpaper.Rating) ? "unknown" : wallpaper.Rating)) continue;
      if (filter > 0 && wallpaper.TypeLabel != _filter.Options[filter]) continue;
      if (!wallpaper.Title.Contains(value, StringComparison.CurrentCultureIgnoreCase)) continue;
      var label = wallpaper.CanApply ? wallpaper.Title : $"不可应用 · {wallpaper.Title}";
      if (_editingId is not null && _draft.Contains(wallpaper.Id)) label = $"✓ {label}";
      var detail = wallpaper.ScenePath is not null ? "优先实时渲染，失败时使用可播放的预览"
        : !wallpaper.CanApply ? "当前不可应用" : wallpaper.ApplyMode == "preview" ? "以静态预览图应用" : "单击即可应用";
      var entry = new ListViewItem(label, "placeholder")
      {
        Name = wallpaper.Id,
        Tag = wallpaper,
        ToolTipText = $"{wallpaper.Title}\n{wallpaper.TypeLabel} · {detail}",
      };
      entry.SubItems.Add(wallpaper.TypeLabel);
      rows.Add(entry);
    }
    _view.BeginUpdate();
    try
    {
      if (_view is BufferedGallery buffered) buffered.CancelSmoothScroll();
      _heartTargets.Clear();
      _view.Items.Clear();
      _view.Items.AddRange(rows.ToArray());
    }
    finally
    {
      _view.EndUpdate();
    }
    if (_view.IsHandleCreated)
    {
      if (_view.View == View.LargeIcon) _view.ArrangeIcons(ListViewAlignment.Default);
      const int verticalScroll = 0x0115, scrollToTop = 6;
      _ = SendMessage(_view.Handle, verticalScroll, scrollToTop, 0);
    }
    _view.Invalidate();
    var available = rows.Count(row => row.Tag is WallpaperEngineGalleryItem { CanApply: true });
    _status.Text = _editingId is not null ? $"已选 {_draft.Count} 张 · 单击可用壁纸加入或移出"
      : _favoritesOnly && _displayedFavorites?.Length == 0 ? "暂无收藏。应用壁纸后可在预览区收藏。"
      : Catalog.Count == 0 ? "未找到本地壁纸。可以在 Wallpaper Engine 中完成下载后刷新。"
      : _view.Items.Count == 0 ? "没有匹配的壁纸。"
      : $"{rows.Count} 项 · {available} 项可应用";
  }

  private void SetGalleryView(View view, bool stacked)
  {
    _stacked = stacked;
    _view.LargeImageList = stacked ? _stackSlots : _images;
    _view.View = view;
    ResetCoverRequests();
    if (view != View.LargeIcon) ClearCovers();
    _viewMode.Text = view == View.Details ? "卡片" : "列表";
    _viewMode.Glyph = view == View.Details ? ActionGlyph.Grid : ActionGlyph.List;
    _cardSpacing = Size.Empty;
    SetCardSpacing();
    LayoutDetailsColumns();
    _view.Invalidate();
    if (_view.SelectedItems.Count == 1) _view.SelectedItems[0].EnsureVisible();
  }

  private void SetCardSpacing()
  {
    if (!_view.IsHandleCreated || _view.View != View.LargeIcon || _images.ImageSize.Width <= 16) return;
    const int setIconSpacing = 0x1035;
    var spacing = ManagerLayout.WorkshopCardSpacing(_images.ImageSize, DeviceDpi);
    if (_stacked)
    {
      var slot = new Size(_images.ImageSize.Width, Math.Max(1, 25 * DeviceDpi / 96));
      if (_stackSlots.ImageSize != slot || _stackSlots.Images.Count == 0)
      {
        _stackSlots.Images.Clear();
        _stackSlots.ImageSize = slot;
        using var empty = new Bitmap(slot.Width, slot.Height);
        _stackSlots.Images.Add("placeholder", empty);
        _ = _stackSlots.Handle;
      }
      spacing.Height = 43 * DeviceDpi / 96;
    }
    if (spacing == _cardSpacing) return;
    var visibleSelection = _view.SelectedItems.Count == 1 &&
      _view.ClientRectangle.IntersectsWith(_view.SelectedItems[0].Bounds) ? _view.SelectedItems[0] : null;
    _cardSpacing = spacing;
    _ = SendMessage(_view.Handle, setIconSpacing, 0, (spacing.Height << 16) | spacing.Width);
    QueueArrangeCards();
    visibleSelection?.EnsureVisible();
  }

  private void QueueArrangeCards()
  {
    if (_arrangePending || !_view.IsHandleCreated || _view.View != View.LargeIcon) return;
    _arrangePending = true;
    _view.BeginInvoke(() =>
    {
      _arrangePending = false;
      if (_view.IsDisposed || !_view.IsHandleCreated || _view.View != View.LargeIcon) return;
      var selected = _view.SelectedItems.Count == 1 &&
        _view.ClientRectangle.IntersectsWith(_view.SelectedItems[0].Bounds) ? _view.SelectedItems[0] : null;
      _view.ArrangeIcons(ListViewAlignment.Default);
      selected?.EnsureVisible();
      _view.Invalidate();
    });
  }

  private void LayoutDetailsColumns()
  {
    if (_view.View != View.Details || _view.Columns.Count != 2) return;
    var width = Math.Max(2, _view.ClientSize.Width - 1);
    var typeWidth = Math.Min(width / 3, 118 * DeviceDpi / 96);
    _view.Columns[0].Width = width - typeWidth;
    _view.Columns[1].Width = typeWidth;
  }

  private Rectangle CardBounds(Rectangle bounds)
  {
    var gutter = 10 * DeviceDpi / 96;
    var spacingWidth = _cardSpacing.Width > 0 ? _cardSpacing.Width : _images.ImageSize.Width + gutter;
    var width = Math.Min(spacingWidth - gutter, bounds.Width - 4);
    var height = Math.Min(_stacked ? 38 * DeviceDpi / 96 : _images.ImageSize.Height + 12, bounds.Height - 3);
    if (width <= 10 || height <= 12) return Rectangle.Empty;
    return new Rectangle(bounds.X + (bounds.Width - width) / 2, bounds.Y + 2, width, height);
  }

  private Rectangle HeartBounds(Rectangle card)
  {
    var size = 26 * DeviceDpi / 96;
    var inset = 4 * DeviceDpi / 96;
    return card.Width >= size + inset * 2 && card.Height >= size + inset * 2
      ? new Rectangle(card.Right - size - inset, card.Top + inset, size, size) : Rectangle.Empty;
  }

  private void DrawGalleryCard(object? sender, DrawListViewItemEventArgs args)
  {
    if (_view.View == View.Details)
    {
      args.DrawDefault = SystemInformation.HighContrast;
      return;
    }
    if (args.Item.Tag is not WallpaperEngineGalleryItem item)
    {
      args.DrawDefault = true;
      return;
    }
    _coverCache.TryGetValue(item.Id, out var image);
    if (image is null) QueueVisibleCover(item, args.Item);
    else { _coverOrder.Remove(item.Id); _coverOrder.AddLast(item.Id); }
    var rect = CardBounds(args.Bounds);
    if (rect.IsEmpty) return;
    var width = rect.Width;
    var height = rect.Height;
    using var rounded = ActionButton.Round(rect, Math.Min(Math.Min(width, height), 21 * DeviceDpi / 96));
    var graphics = args.Graphics;
    var previous = graphics.Save();
    graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
    if (image is not null)
    {
      var cover = ManagerLayout.PreviewMediaBounds(rect.Size, image.Size, contain: false, zoom: 1, x: .5, y: .5);
      cover.Offset(rect.Location);
      using var texture = new TextureBrush(image, System.Drawing.Drawing2D.WrapMode.Clamp);
      texture.TranslateTransform(cover.X, cover.Y);
      texture.ScaleTransform(cover.Width / (float)image.Width, cover.Height / (float)image.Height);
      graphics.FillPath(texture, rounded);
      using var fade = new System.Drawing.Drawing2D.LinearGradientBrush(rect,
        Color.FromArgb(0, 11, 13, 18), Color.FromArgb(225, 11, 13, 18), 90f);
      fade.SetBlendTriangularShape(1, 1);
      graphics.FillPath(fade, rounded);
    }
    else
    {
      using var placeholder = new SolidBrush(CoverBackdrop);
      graphics.FillPath(placeholder, rounded);
    }
    var tag = !item.CanApply ? "不可应用" : item.ScenePath is not null ? item.TypeLabel : item.ApplyMode switch
      { "preview" => "静态预览", "animated-preview" => "动态预览", _ => item.TypeLabel };
    if (!_stacked)
    {
      var badgeWidth = Math.Min(width - 12, TextRenderer.MeasureText(tag, Font).Width + 8);
      var badgeHeight = Font.Height + 3;
      var badge = new Rectangle(rect.Left + 6, rect.Top + 6, badgeWidth, badgeHeight);
      using (var chip = new SolidBrush(Color.FromArgb(205, 18, 22, 30)))
      using (var pill = ActionButton.Round(badge, Math.Min(Math.Min(badgeWidth, badgeHeight), 16 * DeviceDpi / 96)))
        graphics.FillPath(chip, pill);
      TextRenderer.DrawText(graphics, tag, Font, badge, Color.White,
        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
    var heart = _editingId is null ? HeartBounds(rect) : Rectangle.Empty;
    if (!heart.IsEmpty)
    {
      _heartTargets[args.Item] = (args.Item.Position, heart);
      var filled = _rotation.IsFavorite(item.Id);
      using var chip = new SolidBrush(Color.FromArgb(108, 24, 28, 36));
      graphics.FillEllipse(chip, heart);
      if (!_heartIcons.TryGetValue((filled, DeviceDpi), out var icon))
        _heartIcons[(filled, DeviceDpi)] = icon = ActionButton.DrawGlyph(filled ? ActionGlyph.HeartFilled : ActionGlyph.Heart,
          filled ? Color.FromArgb(255, 88, 116) : Color.White, DeviceDpi);
      graphics.DrawImageUnscaled(icon, heart.X + (heart.Width - icon.Width) / 2, heart.Y + (heart.Height - icon.Height) / 2);
    }
    var title = !item.CanApply && !_stacked ? item.Title : args.Item.Text;
    TextRenderer.DrawText(graphics, title, Font,
      new Rectangle(rect.Left + 7, rect.Bottom - Font.Height - 5, width - 14 - (_stacked ? heart.Width : 0), Font.Height + 1),
      Color.White, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    var hot = args.Item == _hoveredItem;
    using var border = new Pen(args.Item.Selected || hot ? StudioTheme.Current.Accent : StudioTheme.Current.Edge,
      (args.Item.Selected ? 2.3f : hot ? 1.6f : 1f) * DeviceDpi / 96f);
    graphics.DrawPath(border, rounded);
    graphics.Restore(previous);
    if (args.Item.Focused && _view.Focused)
      ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(rect, -3, -3), Color.White, CoverBackdrop);
  }

  private bool CanLoadCovers() => !_disposed && !IsDisposed && Visible && _view.Visible &&
    _view.View == View.LargeIcon && (TopLevelControl is not Form host || host.WindowState != FormWindowState.Minimized);

  private void UpdateCoverVisibility()
  {
    var host = TopLevelControl as Form;
    if (_coverHost != host)
    {
      if (_coverHost is not null) _coverHost.Resize -= CoverHostResize;
      _coverHost = host;
      if (_coverHost is not null) _coverHost.Resize += CoverHostResize;
    }
    if (!CanLoadCovers())
    {
      ResetCoverRequests();
      ClearCovers();
    }
    else _view.Invalidate();
  }

  private void CoverHostResize(object? sender, EventArgs args) => UpdateCoverVisibility();

  private void ResetCoverRequests()
  {
    _coverGeneration++;
    _coverQueue.Clear();
    _queuedCoverIds.Clear();
  }

  private void QueueVisibleCover(WallpaperEngineGalleryItem item, ListViewItem row)
  {
    if (!CanLoadCovers() || !_view.ClientRectangle.IntersectsWith(row.Bounds) || item.PreviewPath is null ||
        _failedCoverIds.Contains(item.Id) || _queuedCoverIds.Contains(item.Id) ||
        string.Equals(_loadingCoverId, item.Id, StringComparison.OrdinalIgnoreCase) || _coverQueue.Count >= CoverQueueLimit) return;
    _coverQueue.Enqueue((item, row));
    _queuedCoverIds.Add(item.Id);
    if (!_loadingCovers) _ = LoadVisibleCoversAsync();
  }

  private bool CoverIsVisible(ListViewItem row) => CanLoadCovers() &&
    row.ListView == _view && _view.ClientRectangle.IntersectsWith(row.Bounds);

  private async Task LoadVisibleCoversAsync()
  {
    _loadingCovers = true;
    try
    {
      while (!_disposed && _coverQueue.TryDequeue(out var request))
      {
        var (wallpaper, row) = request;
        _queuedCoverIds.Remove(wallpaper.Id);
        if (!CoverIsVisible(row) || _coverCache.ContainsKey(wallpaper.Id)) continue;
        _loadingCoverId = wallpaper.Id;
        var generation = _coverGeneration;
        Bitmap? image = null;
        try { image = await Task.Run(() => LoadCover(wallpaper, new Size(256, 170))); }
        catch (Exception) { /* A missing or unreadable preview keeps its placeholder. */ }
        _loadingCoverId = null;
        if (_disposed || generation != _coverGeneration || !CoverIsVisible(row))
        {
          image?.Dispose();
          if (!_disposed && CanLoadCovers()) _view.Invalidate();
          continue;
        }
        if (image is null)
        {
          if (_failedCoverIds.Add(wallpaper.Id)) _failedCoverOrder.Enqueue(wallpaper.Id);
          while (_failedCoverOrder.Count > CoverQueueLimit) _failedCoverIds.Remove(_failedCoverOrder.Dequeue());
          continue;
        }
        while (_coverCache.Count >= CoverCacheLimit && _coverOrder.First is { } oldest)
        {
          _coverOrder.RemoveFirst();
          if (_coverCache.Remove(oldest.Value, out var oldImage)) oldImage.Dispose();
        }
        _coverCache.Add(wallpaper.Id, image);
        _coverOrder.AddLast(wallpaper.Id);
        var region = Rectangle.Intersect(row.Bounds, _view.ClientRectangle);
        if (!region.IsEmpty) _view.Invalidate(region);
      }
    }
    finally { _loadingCoverId = null; _loadingCovers = false; }
  }
  private void ClearCovers()
  {
    foreach (var image in _coverCache.Values) image.Dispose();
    _coverCache.Clear();
    _coverOrder.Clear();
  }
  internal static Bitmap? LoadCover(WallpaperEngineGalleryItem wallpaper, Size size)
  {
    var maxBytes = wallpaper.PreviewPath is { } path && WallpaperCatalog.GetKind(path) == WallpaperKind.Video
      ? 128 * 1024 * 1024 : 10 * 1024 * 1024;
    var file = WallpaperEngineReferenceCatalog.GetGalleryFile(wallpaper, wallpaper.PreviewPath, maxBytes);
    return file is null ? null : LoadCover(file, size, preserveAspect: false);
  }

  internal static Bitmap? LoadCover(string file, Size size, bool preserveAspect)
  {
    using var source = ShellThumbnail.Get(file, size.Width, size.Height);
    if (source is null) return null;
    var scaleX = size.Width / (float)source.Width;
    var scaleY = size.Height / (float)source.Height;
    var scale = preserveAspect ? Math.Min(scaleX, scaleY) : Math.Max(scaleX, scaleY);
    var output = preserveAspect
      ? new Size(Math.Max(1, (int)MathF.Round(source.Width * scale)), Math.Max(1, (int)MathF.Round(source.Height * scale)))
      : size;
    var card = new Bitmap(output.Width, output.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
    using var graphics = Graphics.FromImage(card);
    graphics.Clear(CoverBackdrop);
    var width = source.Width * scale;
    var height = source.Height * scale;
    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
    graphics.DrawImage(source, (output.Width - width) / 2, (output.Height - height) / 2, width, height);
    return card;
  }

  private Task ApplySelectedAsync()
  {
    if (_view.SelectedItems.Count != 1 || _view.SelectedItems[0].Tag is not WallpaperEngineGalleryItem item)
      return Task.CompletedTask;
    if (_editingId is not null && item.CanApply)
    {
      var selected = _draft.Remove(item.Id);
      if (!selected && _draft.Count < 1000) _draft.Add(item.Id);
      _view.SelectedItems[0].Text = _draft.Contains(item.Id) ? $"✓ {item.Title}" : item.Title;
      _status.Text = $"已选 {_draft.Count} 张 · 单击可用壁纸加入或移出";
      return Task.CompletedTask;
    }
    if (_busy)
    {
      _queuedApply = item.CanApply ? item : _queuedApply;
      if (item.CanApply) _status.Text = $"等待应用 · {item.Title}";
      return Task.CompletedTask;
    }
    return ApplyWallpaperAsync(item);
  }

  private async Task ApplyWallpaperAsync(WallpaperEngineGalleryItem item)
  {
    if (!item.CanApply)
    {
      _status.Text = "这张壁纸当前没有可应用的媒体。";
      return;
    }
    SetBusy(true, allowBrowse: true);
    _status.Text = $"正在应用 {item.Title}…";
    try
    {
      if (await _rotation.ApplyAsync(item, _lifetime.Token) is not { } applied) return;
      if (IsDisposed || _lifetime.IsCancellationRequested) return;
      LastApplied = applied;
      ItemApplied?.Invoke(applied);
      _status.Text = applied.ApplyMode switch
      {
        "scene-live" => $"实时渲染 · {applied.Title}",
        "preview" => $"静态预览 · {applied.Title}",
        "animated-preview" => $"动态预览 · {applied.Title}",
        _ => $"已应用 · {applied.Title}",
      };
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
    catch (Exception error) { if (!IsDisposed) _status.Text = error.Message; }
    finally
    {
      if (!IsDisposed)
      {
        SetBusy(false);
        var next = _queuedApply;
        _queuedApply = null;
        if (next is not null && next.Id != LastApplied?.Id) await ApplyWallpaperAsync(next);
      }
    }
  }

  private void SetBusy(bool value, bool allowBrowse = false)
  {
    _busy = value;
    _view.Enabled = !value || allowBrowse;
    _search.Enabled = !value || allowBrowse;
    _filter.Enabled = !value || allowBrowse;
    _refresh.Enabled = !value;
    _playlistTools.Enabled = !value;
    _playbackTools.Enabled = !value;
    UseWaitCursor = value && !allowBrowse;
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _preloadTimer.Stop();
      _preloadTimer.Dispose();
      _rotation.HintWallpaper(null);
      _lifetime.Cancel();
      _rotation.StatusChanged -= ShowRotationStatus;
      _rotation.WallpaperChanged -= FollowWallpaper;
      _rotation.ListsChanged -= OnListsChanged;
      _wallpaperMenu.Dispose();
      _galleryMenu.Dispose();
      foreach (var icon in _heartIcons.Values) icon.Dispose();
      _stackSlots.Dispose();
      _playlistMenu.Dispose();
      _hints.Dispose();
      if (_coverHost is not null) _coverHost.Resize -= CoverHostResize;
      ResetCoverRequests();
      _lifetime.Dispose();
      ClearCovers();
      _images.Dispose();
    }
    base.Dispose(disposing);
  }

  private sealed class BufferedGallery : ListView
  {
    internal Func<Point, WallpaperEngineGalleryItem?>? HeartAt;
    internal Action<WallpaperEngineGalleryItem>? ToggleHeart;
    private bool _pressedHeart;
    private const int ScrollContent = 0x1014;
    private readonly System.Windows.Forms.Timer _scrollTimer = new() { Interval = 15 };
    private int _scrollRemaining;

    internal void CancelSmoothScroll()
    {
      _scrollTimer.Stop();
      _scrollRemaining = 0;
    }

    public BufferedGallery()
    {
      DoubleBuffered = true;
      _scrollTimer.Tick += (_, _) => ScrollStep();
    }

    private void ScrollStep()
    {
      if (View != View.LargeIcon || !Visible || !IsHandleCreated || _scrollRemaining == 0)
      {
        _scrollRemaining = 0;
        _scrollTimer.Stop();
        return;
      }
      var step = Math.Sign(_scrollRemaining) * Math.Min(Math.Abs(_scrollRemaining),
        Math.Max(4, (Math.Abs(_scrollRemaining) + 3) / 4));
      _scrollRemaining -= step;
      if (SendMessage(Handle, ScrollContent, 0, step) == 0) _scrollRemaining = 0;
      else Invalidate();
      if (_scrollRemaining == 0) _scrollTimer.Stop();
    }

    protected override void WndProc(ref Message message)
    {
      if (message.Msg is 0x201 or 0x203 or 0x202) // left down, double click, up
      {
        var point = new Point((short)(long)message.LParam, (short)((long)message.LParam >> 16));
        if (message.Msg != 0x202 && HeartAt?.Invoke(point) is { } target)
        {
          _pressedHeart = true;
          if (message.Msg == 0x201) ToggleHeart?.Invoke(target);
          return;
        }
        if (message.Msg == 0x202 && _pressedHeart)
        {
          _pressedHeart = false;
          return;
        }
      }
      if (message.Msg is 0x215 or 0x2A3) _pressedHeart = false; // capture changed or mouse left
      const int horizontalScroll = 0x114, verticalScroll = 0x115, mouseWheel = 0x20A;
      if (message.Msg == mouseWheel && View == View.LargeIcon &&
          SystemInformation.MouseWheelScrollLines is > 0 and var lines &&
          SystemInformation.IsMenuAnimationEnabled && System.Windows.SystemParameters.ClientAreaAnimation &&
          !SystemInformation.HighContrast)
      {
        var delta = (short)((long)message.WParam >> 16);
        var pixels = (int)Math.Round(-delta * Math.Min(lines, 12) * 36d * DeviceDpi / (120 * 96));
        var limit = Math.Max(120, ClientSize.Height);
        if (pixels == 0) { base.WndProc(ref message); return; }
        var reversing = _scrollRemaining != 0 && Math.Sign(_scrollRemaining) != Math.Sign(pixels);
        if (reversing) _scrollRemaining = 0;
        _scrollRemaining = Math.Clamp(_scrollRemaining + pixels, -limit, limit);
        if (!_scrollTimer.Enabled || reversing) ScrollStep();
        if (_scrollRemaining != 0) _scrollTimer.Start();
        message.Result = 0;
        return;
      }
      base.WndProc(ref message);
      // A native scroll may move the old owner-drawn pixels before asking for
      // the exposed rows. Redraw from the cache in the next buffered paint.
      if (View == View.LargeIcon && message.Msg is horizontalScroll or verticalScroll or mouseWheel)
      {
        CancelSmoothScroll();
        Invalidate();
      }
    }

    protected override void Dispose(bool disposing)
    {
      if (disposing) _scrollTimer.Dispose();
      base.Dispose(disposing);
    }
  }
}
