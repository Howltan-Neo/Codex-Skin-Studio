using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm : Form
{
  [DllImport("user32.dll", EntryPoint = "SendMessageW")]
  private static extern IntPtr SendPaneMessage(IntPtr window, uint message, IntPtr value, IntPtr data);
  [DllImport("user32.dll")]
  private static extern bool RedrawWindow(IntPtr window, IntPtr rect, IntPtr region, uint flags);

  private const string DisplayName = "Codex Skin Studio";
  private static Color Canvas => StudioTheme.Current.Canvas;
  private static Color Surface => StudioTheme.Current.Surface;
  private static Color SurfaceRaised => StudioTheme.Current.Raised;
  private static Color SurfaceHover => StudioTheme.Current.Hover;
  private static Color Accent => StudioTheme.Current.Accent;
  private static Color TextPrimary => StudioTheme.Current.Ink;
  private static Color TextMuted => StudioTheme.Current.Muted;
  private static readonly Color Success = Color.FromArgb(103, 211, 155);
  private static readonly Color Warning = Color.FromArgb(245, 190, 83);

  private readonly DreamSkinService _service;
  private readonly SettingsStore _settingsStore;
  private readonly WallpaperCatalog _catalog = new();
  private readonly AppSettings _settings;
  private readonly CancellationTokenSource _lifetime = new();
  private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 4000 };
  private readonly WallpaperRotation _rotation;
  private WallpaperWorkspace? _workspace;
  private readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 350 };
  private readonly System.Windows.Forms.Timer _resizeTimer = new() { Interval = 16 };
  private readonly NotifyIcon _trayIcon;
  private readonly Icon _appIcon;
  private readonly CodexSkinStudio.StudioTrayGlyph _trayGlyph;
  private readonly ToolTip _toolTip = new();
  private readonly StudioThemeSwitch _themeSwitch = new();
  private Action? _refreshStudioSettings;

  private readonly Panel _libraryGrid = new();
  private readonly TextBox _searchBox = new();
  private readonly Label _librarySummary = new();
  private readonly Label _statusLabel = new();
  private readonly Panel _statusDot = new();
  private readonly ActionButton _startButton = new(ActionGlyph.Power);
  private readonly ActionButton _importButton = new(ActionGlyph.Add);
  private readonly ActionButton _pauseButton = new(ActionGlyph.Pause);
  private readonly ActionButton _themesButton = new(ActionGlyph.SavedThemes);
  private readonly ActionButton _wallpaperEngineButton = new(ActionGlyph.Workshop);
  private readonly ActionButton _localLibraryButton = new(ActionGlyph.OpenFolder);
  private readonly ActionButton _favoritesButton = new(ActionGlyph.Heart);
  private readonly ActionButton _favoriteCurrent = new(ActionGlyph.Heart);
  private readonly ActionButton _applyButton = new(ActionGlyph.Apply);
  private readonly StudioMenu _managementMenu = new();
  private readonly ToolStripMenuItem _restoreItem = new("恢复官方外观");
  private readonly StudioSlider _revealSlider = new();
  private readonly Label _revealLabel = new();
  private readonly StudioSlider _panelSlider = new();
  private readonly Label _panelLabel = new();
  private readonly Label _selectionTitle = new();
  private readonly Label _selectionMeta = new();
  private readonly Label _messageLabel = new();
  private readonly Label _playlistStatus = new();
  private readonly ActionButton _inspectPlaylist = new(ActionGlyph.Playlist);
  private readonly Label _libraryPathLabel = new();
  private readonly ToolStripMenuItem _autoStartItem = new("开机启动管理器");
  private readonly WallpaperPreview _preview = new();
  private readonly Panel _previewSlot = new();
  private readonly Label _previewHeading = new();
  private readonly Panel _previewActionsSlot = new();
  private readonly Panel _previewActions = new();
  private readonly ActionButton _designButton = new(ActionGlyph.Adjust);
  private readonly Panel _designTools = new();
  private readonly StudioChoice _cropMode = new();
  private readonly StudioSlider _cropZoom = new();
  private readonly Label _cropHint = new();
  private readonly ActionButton _resetCrop = new(ActionGlyph.Reset);
  private readonly ActionButton _cancelCrop = new(ActionGlyph.Back);
  private Control[] _appearanceControls = [];
  private Size _previewTarget;
  private bool _usesScreenRatio;
  private bool _draggingWindow;
  private bool _previewRelayout;
  private bool _libraryRelayout;
  private bool _layingOutPreview;
  private Action? _resizePanes;

  private WallpaperItem? _selectedWallpaper;
  private WallpaperEngineGalleryItem? _gallerySelection;
  private WallpaperEngineDialog? _embeddedGallery;
  private Control? _selectedCard;
  private CancellationTokenSource? _libraryLoad;
  private bool _libraryDirty = true;
  private bool _thumbnailsRunning;
  private bool _thumbnailsPending;
  private CancellationTokenSource? _selectionLoad;
  private CancellationTokenSource? _scenePreviewLoad;
  private BitmapSource? _sceneCover;
  private string _scenePreviewStatus = string.Empty;
  private WallpaperFraming _savedFraming = WallpaperFraming.Default;
  private WallpaperFraming _draftFraming = WallpaperFraming.Default;
  private bool _framingReady;
  private bool _editingCrop;
  private bool _cropResetRequested;
  private bool _updatingCropTools;
  private bool _busy;
  private bool _allowExit;
  private bool _disposed;
  private bool _pauseRequested;

  public MainForm(DreamSkinService service, SettingsStore settingsStore, bool minimized)
  {
    _service = service;
    _settingsStore = settingsStore;
    _settings = settingsStore.Load();
    StudioTheme.Current = StudioTheme.Resolve(_settings.InterfaceTheme);
    _rotation = new WallpaperRotation(_service, _settingsStore, _settings);

    Text = DisplayName;
    StartPosition = FormStartPosition.Manual;
    BackColor = Canvas;
    ForeColor = TextPrimary;
    Font = StudioTypography.Body;
    DoubleBuffered = true;
    _appIcon = LoadBrandIcon(32);
    Icon = _appIcon;
    StudioTheme.Current.StyleCaption(Handle);

    SuspendLayout();
    BuildLayout();
    ApplyHighDpiScaling();
    var openingArea = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;
    var (minimumSize, initialSize) = ManagerLayout.WindowSizes(openingArea.Size, DeviceDpi);
    MinimumSize = minimumSize;
    CenterInWorkingArea(openingArea, initialSize);
    _trayIcon = BuildTrayIcon();
    _trayGlyph = new CodexSkinStudio.StudioTrayGlyph(_trayIcon);
    _trayIcon.Visible = true;
    _statusTimer.Tick += (_, _) =>
    {
      if (_draggingWindow) return;
      _trayGlyph.Refresh();
      RefreshStatus();
      if (Visible && _editingCrop)
      {
        UpdatePreviewTarget();
      }
    };
    Activated += (_, _) =>
    {
      UpdatePreviewTarget();
      RefreshStatus();
      _embeddedGallery?.SyncActiveWallpaper(reveal: true);
    };
    _searchTimer.Tick += async (_, _) =>
    {
      _searchTimer.Stop();
      await ReloadLibraryAsync();
    };
    _resizeTimer.Tick += (_, _) => FlushResizeLayout();
    ResizeBegin += (_, _) => _draggingWindow = true;
    ResizeEnd += (_, _) =>
    {
      _draggingWindow = false;
      _resizePanes?.Invoke();
      FlushResizeLayout();
    };

    Shown += (_, _) =>
    {
      _workspace ??= new WallpaperWorkspace(_service, _rotation,
        SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(), _lifetime.Token, ShowManager, OpenManagedCodex, CanExitForUninstall, TryExitForUninstall);
      _rotation.ListsChanged += RefreshStatus;
      RefreshStatus();
      _statusTimer.Start();
      StartReleaseChecks();
      _rotation.Restart();
      if (minimized)
      {
        Hide();
      }
    };
    VisibleChanged += (_, _) => UpdatePreviewPlayback();
    Resize += (_, _) => UpdatePreviewPlayback();
    FormClosing += OnFormClosing;
    Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
  }

  private void OnSystemPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
  {
    if (_settings.InterfaceTheme != 0 || !IsHandleCreated || IsDisposed) return;
    try { BeginInvoke((Action)ApplyInterfaceTheme); }
    catch (InvalidOperationException) when (IsDisposed || !IsHandleCreated) { }
  }

  private void ApplyInterfaceTheme()
  {
    var resolved = StudioTheme.Resolve(_settings.InterfaceTheme);
    _themeSwitch.SetAppearance(_settings.InterfaceTheme, resolved.IsDark, Visible);
  }

  private void PaintInterfaceTheme(float darkAmount)
  {
    var previous = StudioTheme.Current;
    var next = StudioTheme.At(darkAmount);
    if (ReferenceEquals(previous, next)) return;
    StudioTheme.Current = next;
    var changeNativeMode = previous.IsDark != next.IsDark;
    next.Restyle(this, previous, changeNativeMode);
    if (_messageLabel.ForeColor == previous.Error) _messageLabel.ForeColor = next.Error;
    next.StyleCaption(Handle, changeNativeMode);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _lifetime.Cancel();
      _releaseTimer.Dispose();
      if (_releaseClient.IsValueCreated) _releaseClient.Value.Dispose();
      Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
      _libraryLoad?.Cancel();
      CancelSelectionPreview();
      _statusTimer.Dispose();
      _workspace?.Dispose();
      _rotation.Dispose();
      _searchTimer.Dispose();
      _resizeTimer.Dispose();
      _toolTip.Dispose();
      _managementMenu.Dispose();
      var trayMenu = _trayIcon.ContextMenuStrip;
      _trayGlyph.Dispose();
      _trayIcon.Dispose();
      trayMenu?.Dispose();
      _appIcon.Dispose();
      _service.Dispose();
      _lifetime.Dispose();
      _libraryLoad?.Dispose();
    }
    base.Dispose(disposing);
  }

  protected override bool ProcessCmdKey(ref Message message, Keys keyData)
  {
    if (keyData == Keys.Escape && _editingCrop && !_busy && !_cropMode.DroppedDown)
    {
      EndCrop();
      return true;
    }
    return base.ProcessCmdKey(ref message, keyData);
  }

  private void BuildLayout()
  {
    var toolbar = new TableLayoutPanel
    {
      Dock = DockStyle.Top, Height = 52, ColumnCount = 4, RowCount = 1,
      Padding = new Padding(10, 4, 10, 5), BackColor = Canvas, AccessibleName = "Studio 工具栏",
    };
    toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 156));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    var status = new TableLayoutPanel
    {
      Dock = DockStyle.Bottom, Height = 24, ColumnCount = 2, RowCount = 1,
      Padding = new Padding(14, 0, 12, 0), BackColor = Canvas,
    };
    status.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 17));
    status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    _statusDot.SizeChanged += (_, _) =>
    {
      if (_statusDot.Width <= 0 || _statusDot.Height <= 0) return;
      using var shape = new System.Drawing.Drawing2D.GraphicsPath();
      shape.AddEllipse(_statusDot.ClientRectangle);
      var old = _statusDot.Region;
      _statusDot.Region = new Region(shape);
      old?.Dispose();
    };
    _statusDot.Size = new Size(8, 8);
    _statusDot.BackColor = Warning;
    _statusDot.Anchor = AnchorStyles.Left;
    status.Controls.Add(_statusDot, 0, 0);

    _statusLabel.AutoSize = false;
    _statusLabel.Dock = DockStyle.Fill;
    _statusLabel.ForeColor = TextMuted;
    _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
    _statusLabel.Margin = new Padding(0);
    _statusLabel.Text = "正在读取状态   ·   当前壁纸：正在读取";
    _statusLabel.AutoEllipsis = true;
    _statusLabel.AccessibleName = "Codex 和动态壁纸运行状态";
    status.Controls.Add(_statusLabel, 1, 0);

    ConfigureButton(_startButton, "启动 / 重新应用", false);
    _startButton.Size = new Size(150, 42);
    _startButton.Anchor = AnchorStyles.None;
    _startButton.AccessibleName = "启动或重新应用 Codex 动态壁纸";
    _startButton.Click += async (_, _) => await RunOperationAsync(
      "正在启动 Codex 动态壁纸…",
      () => _service.StartAsync(_lifetime.Token),
      "Codex 动态壁纸已启动。");
    ConfigureButton(_importButton, "添加壁纸", true);
    _importButton.AccessibleName = "添加图片或视频壁纸";
    _importButton.Click += async (_, _) => await ImportWallpapersAsync();

    ConfigureButton(_pauseButton, "暂停皮肤", false);
    _pauseButton.Click += async (_, _) =>
    {
      var nextPaused = !_pauseRequested;
      await RunOperationAsync(
        nextPaused ? "正在暂停皮肤…" : "正在恢复皮肤…",
        () => _service.SetPausedAsync(nextPaused, _lifetime.Token),
        nextPaused ? "皮肤已暂停。" : "皮肤已恢复。");
    };
    ConfigureButton(_themesButton, SavedThemesPage.PageTitle, false);
    ConfigureButton(_wallpaperEngineButton, "WE 壁纸", false);
    _wallpaperEngineButton.AccessibleName = "浏览并应用 Wallpaper Engine 壁纸";
    _wallpaperEngineButton.Click += (_, _) => ShowWallpaperEngine();
    _wallpaperEngineButton.StudioSelected = true;
    ConfigureButton(_favoritesButton, "收藏", false);
    _favoritesButton.AccessibleName = "查看收藏的壁纸";
    _favoritesButton.Click += (_, _) => ShowWallpaperEngine(favorites: true);

    _autoStartItem.Click += (_, _) =>
    {
      try
      {
        var enabled = !_autoStartItem.Checked;
        AutoStartManager.SetEnabled(enabled);
        _autoStartItem.Checked = enabled;
        _settings.StartWithWindows = enabled;
        _settingsStore.Save(_settings);
        ShowMessage(enabled ? "已开启开机启动。" : "已关闭开机启动。", false);
      }
      catch (Exception exception)
      {
        ShowError(exception);
      }
    };
    var preview = BuildPreviewPanel();
    var library = BuildLibraryPanel();
    var center = new StudioSurface { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(7) };
    _embeddedGallery = new WallpaperEngineDialog(_service, _rotation, _lifetime.Token, embedded: true)
    {
      TopLevel = false, FormBorderStyle = FormBorderStyle.None, Dock = DockStyle.Fill,
    };
    _embeddedGallery.ItemSelected += async item => await PreviewGalleryWallpaperAsync(item);
    _embeddedGallery.ItemApplied += item =>
    {
      RefreshStatus();
      ShowMessage(item.ApplyMode == "preview" ? $"已应用静态预览 · {item.Title}" : $"已应用 · {item.Title}", false);
    };
    var themes = new SavedThemesPage(_service, _lifetime.Token) { Dock = DockStyle.Fill, Visible = false };
    themes.ThemeApplied += theme =>
    {
      RefreshStatus();
      ShowMessage($"已应用：{theme.Name}", false);
    };
    _themesButton.Click += async (_, _) =>
    {
      if (_themesButton.StudioSelected) return;
      CancelSelectionPreview();
      _gallerySelection = null;
      _framingReady = false;
      ClearPreview("选择主题后可应用到 Codex");
      SelectCenterPage(themes, _themesButton);
      UpdatePlaylistStatus();
      await themes.RefreshThemesAsync();
    };
    center.Controls.Add(themes);
    center.Controls.Add(library);
    center.Controls.Add(_embeddedGallery);
    library.Hide();
    _embeddedGallery.Show();
    ConfigureButton(_localLibraryButton, "本地壁纸", false);
    _localLibraryButton.Click += async (_, _) =>
    {
      if (_localLibraryButton.StudioSelected) return;
      _gallerySelection = null;
      CancelSelectionPreview();
      SelectCenterPage(library, _localLibraryButton);
      UpdatePlaylistStatus();
      _framingReady = false;
      if (_selectedWallpaper is { } item && _selectedCard is { IsDisposed: false } card)
        SelectWallpaper(item, card);
      else
        ClearPreview("选择一张本地壁纸");
      if (_libraryDirty) await ReloadLibraryAsync();
    };
    var libraryOptions = new ActionButton(ActionGlyph.MoreSettings);
    ConfigureButton(libraryOptions, "更多设置", false);
    _managementMenu.Items.Add("更换壁纸库", null, async (_, _) => await ChooseLibraryAsync());
    _managementMenu.Items.Add("打开壁纸库文件夹", null, async (_, _) => await OpenLibraryFolderAsync());
    _managementMenu.Opening += (_, _) =>
    {
      _autoStartItem.Enabled = AutoStartManager.TryReadEnabled(out var enabled);
      _autoStartItem.Checked = enabled;
      _autoStartItem.Text = _autoStartItem.Enabled ? "开机启动管理器" : "开机启动管理器不可用";
      _autoStartItem.ToolTipText = _autoStartItem.Enabled ? string.Empty : "Windows 限制了对启动项的读取。可以照常打开并使用 Studio。";
    };
    _managementMenu.Items.Add(_autoStartItem);
    _managementMenu.Items.Add("检查 Studio 更新", null, (_, _) => ShowReleaseWindow());
    _managementMenu.Items.Add(new ToolStripSeparator());
    _managementMenu.Items.Add(_restoreItem);
    _restoreItem.Click += async (_, _) => await RestoreAsync();
    libraryOptions.AccessibleRole = AccessibleRole.ButtonDropDown;
    libraryOptions.Click += (_, _) => _managementMenu.Show(libraryOptions, new Point(0, libraryOptions.Height));
    var commands = new[] { _startButton, _pauseButton, _importButton };
    for (var i = 0; i < commands.Length; i++)
    {
      var item = commands[i];
      item.Dock = DockStyle.Fill;
      item.Margin = new Padding(2);
      toolbar.Controls.Add(item, i, 0);
    }
    ConfigureReleaseButton(toolbar);
    var rail = new TableLayoutPanel
    {
      Dock = DockStyle.Fill, BackColor = Canvas, ColumnCount = 1, RowCount = 8,
      Margin = Padding.Empty, Padding = new Padding(3, 0, 4, 0), AccessibleName = "工作台导航",
    };
    rail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    foreach (var height in new[] { 29, 44, 44, 44, 44 })
      rail.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
    rail.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    rail.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
    rail.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
    Label RailHeading(string text, int row)
    {
      var label = CreateLabel(text, 9f, FontStyle.Bold, TextMuted);
      label.TextAlign = ContentAlignment.MiddleLeft;
      label.Margin = new Padding(8, 0, 0, 0);
      label.Dock = DockStyle.Fill;
      rail.Controls.Add(label, 0, row);
      return label;
    }
    var sources = RailHeading("壁纸来源", 0);
    var navigation = new[] { _wallpaperEngineButton, _favoritesButton, _localLibraryButton, _themesButton, libraryOptions };
    int[] rows = [1, 2, 3, 4, 6];
    for (var i = 0; i < navigation.Length; i++)
    {
      var item = navigation[i];
      item.Dock = DockStyle.Fill;
      item.StudioNavigation = true;
      item.AccessibleName ??= item.Text;
      item.Margin = new Padding(0, 2, 0, 2);
      item.FlatAppearance.BorderSize = 0;
      item.BackColor = Canvas;
      _toolTip.SetToolTip(item, item.Text);
      rail.Controls.Add(item, 0, rows[i]);
    }
    rail.Paint += (_, e) =>
    {
      if (!_editingCrop)
      {
        using var pen = new Pen(StudioTheme.Current.Edge);
        var y = libraryOptions.Top - libraryOptions.Margin.Top;
        e.Graphics.DrawLine(pen, libraryOptions.Left, y, libraryOptions.Right - 1, y);
      }
    };
    _themeSwitch.Dock = DockStyle.Fill;
    _themeSwitch.Margin = new Padding(0, 1, 0, 3);
    _themeSwitch.ToneChanged += PaintInterfaceTheme;
    _themeSwitch.SelectionRequested += SelectInterfaceTheme;
    _themeSwitch.SetAppearance(_settings.InterfaceTheme, StudioTheme.Current.IsDark, animate: false);
    rail.Controls.Add(_themeSwitch, 0, 7);

    var rootPane = new TableLayoutPanel
    {
      Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = Canvas,
      Padding = new Padding(6, 0, 8, 0), AccessibleName = "壁纸工作台",
    };
    var navColumn = new ColumnStyle(SizeType.Absolute, ManagerLayout.ExpandedRailWidth);
    var dividerColumn = new ColumnStyle(SizeType.Absolute, 7);
    var previewColumn = new ColumnStyle(SizeType.Absolute, 352);
    var divider = new StudioPaneDivider { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Canvas };
    _toolTip.SetToolTip(divider, "拖动调整右侧栏宽度，双击恢复默认");
    rootPane.ColumnStyles.Add(navColumn);
    rootPane.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    rootPane.ColumnStyles.Add(dividerColumn);
    rootPane.ColumnStyles.Add(previewColumn);
    rootPane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    rootPane.Controls.Add(rail, 0, 0);
    rootPane.Controls.Add(center, 1, 0);
    rootPane.Controls.Add(divider, 2, 0);
    rootPane.Controls.Add(preview, 3, 0);
    preview.Margin = Padding.Empty;
    EnableDoubleBuffering(rootPane);
    (bool Narrow, bool Compact, bool Short, bool Editing, int Dpi)? lastLayout = null;
    double? requestedInspectorWidth = null;
    int initialInspectorWidth = 0;
    void ChangeInspectorWidth(double desired)
    {
      var dpi = rootPane.DeviceDpi;
      var width = rootPane.ClientSize.Width - rootPane.Padding.Horizontal;
      var pixels = ManagerLayout.ClampInspectorWidth((int)Math.Round(desired * dpi / 96),
        width, (int)navColumn.Width, (int)dividerColumn.Width, dpi);
      requestedInspectorWidth = pixels * 96d / dpi;
      if (pixels == previewColumn.Width) return;
      const uint setRedraw = 0x000B;
      var handle = rootPane.Handle;
      SendPaneMessage(handle, setRedraw, IntPtr.Zero, IntPtr.Zero);
      try { ResizeSidePanes(); }
      finally
      {
        SendPaneMessage(handle, setRedraw, (IntPtr)1, IntPtr.Zero);
        const uint invalidate = 1, erase = 4, allChildren = 128, updateNow = 256, frame = 1024;
        RedrawWindow(handle, IntPtr.Zero, IntPtr.Zero, invalidate | erase | allChildren | updateNow | frame);
      }
    }
    void ResizeSidePanes()
    {
      var dpi = rootPane.DeviceDpi;
      var width = rootPane.ClientSize.Width - rootPane.Padding.Horizontal;
      var height = rootPane.ClientSize.Height;
      if (width < 1 || height < 1) return;
      int Px(int logical) => (int)Math.Round(logical * dpi / 96d);
      var geometry = ManagerLayout.WorkbenchColumns(width, dpi);
      var narrow = geometry.CompactRail || _editingCrop;
      var shortRail = height < Px(narrow ? 385 : 350);
      var compact = geometry.CompactCommands;
      if (_draggingWindow && lastLayout is { } prior && !_editingCrop)
      {
        if (Math.Abs(width - Px(960)) < Px(12)) narrow = prior.Narrow;
        if (Math.Abs(width - Px(675)) < Px(12)) compact = prior.Compact;
      }
      var layout = (narrow, compact, shortRail, _editingCrop, dpi);
      var railWidth = _editingCrop ? Px(49) : geometry.Rail;
      var dividerWidth = _editingCrop ? 0 : Px(7);
      var inspectorWidth = _editingCrop ? width - railWidth
        : requestedInspectorWidth is { } desired
          ? ManagerLayout.ClampInspectorWidth((int)Math.Round(desired * dpi / 96), width, railWidth, dividerWidth, dpi)
          : Math.Max(Px(188), geometry.Inspector - dividerWidth);
      if (lastLayout == layout)
      {
        if (navColumn.Width == railWidth && previewColumn.Width == inspectorWidth) return;
        rootPane.SuspendLayout();
        try { navColumn.Width = railWidth; previewColumn.Width = inspectorWidth; }
        finally { rootPane.ResumeLayout(true); }
        return;
      }
      lastLayout = layout;
      rootPane.SuspendLayout();
      rail.SuspendLayout();
      toolbar.SuspendLayout();
      try
      {
        navColumn.Width = railWidth;
        foreach (var item in navigation)
        {
          item.StudioIconOnly = narrow;
          item.Visible = !_editingCrop;
        }
        sources.Visible = !narrow;
        rail.RowStyles[0].Height = Px(narrow ? 4 : shortRail ? 22 : 29);
        foreach (var row in rows)
          rail.RowStyles[row].Height = _editingCrop ? 0 : Px(shortRail ? 32 : 44);
        _themeSwitch.Vertical = narrow;
        rail.RowStyles[7].Height = Px(narrow ? (shortRail ? 96 : 111) : 42);
        center.Visible = !_editingCrop;
        previewColumn.Width = inspectorWidth;
        dividerColumn.Width = dividerWidth;
        divider.Visible = !_editingCrop;
        foreach (var item in commands) item.StudioIconOnly = compact;
        toolbar.ColumnStyles[0].Width = Px(compact ? 48 : 157);
        toolbar.ColumnStyles[1].Width = Px(compact ? 48 : 112);
        toolbar.ColumnStyles[2].Width = Px(compact ? 48 : 115);
        toolbar.ColumnStyles[4].Width = Px(188);
      }
      finally { toolbar.ResumeLayout(true); rail.ResumeLayout(true); rootPane.ResumeLayout(true); }
    }
    divider.DragStarted += () => initialInspectorWidth = (int)previewColumn.Width;
    divider.DragMoved += dx =>
      ChangeInspectorWidth((initialInspectorWidth - dx) * 96d / rootPane.DeviceDpi);
    divider.StepRequested += amount => ChangeInspectorWidth(previewColumn.Width * 96d / rootPane.DeviceDpi + amount);
    divider.ResetRequested += () =>
    {
      requestedInspectorWidth = null;
      ResizeSidePanes();
    };
    foreach (var command in commands)
      _toolTip.SetToolTip(command, command.AccessibleName ?? command.Text);
    rootPane.ClientSizeChanged += (_, _) => ResizeSidePanes();
    void ResetPaneMetrics()
    {
      lastLayout = null;
      ResizeSidePanes();
    }
    rootPane.DpiChangedAfterParent += (_, _) => BeginInvoke((Action)ResetPaneMetrics);
    HandleCreated += (_, _) => BeginInvoke((Action)ResetPaneMetrics);
    _resizePanes = ResetPaneMetrics;
    BeginInvoke((Action)ResetPaneMetrics);
    Controls.Add(rootPane);
    Controls.Add(status);
    Controls.Add(toolbar);
    InstallStudioCaption();
    ResizeSidePanes();
  }

  private void SelectInterfaceTheme(int preference)
  {
    if (preference == _settings.InterfaceTheme) return;
    var previous = _settings.InterfaceTheme;
    _settings.InterfaceTheme = preference;
    try { _settingsStore.Save(_settings); }
    catch (Exception error)
    {
      _settings.InterfaceTheme = previous;
      ShowError(error);
      return;
    }
    ApplyInterfaceTheme();
  }

  private void ApplyHighDpiScaling()
  {
    // Assign AutoScaleDimensions AFTER every child exists: the assignment arms
    // required-scaling, and the next layout pass scales the whole tree by
    // CurrentAutoScaleDimensions / AutoScaleDimensions (2.0 at 200% DPI).
    // Assigning it while the form is empty would consume the flag and leave
    // every control unscaled.
    AutoScaleMode = AutoScaleMode.Dpi;
    AutoScaleDimensions = new SizeF(96F, 96F);
    ResumeLayout(false);
    PerformLayout();
  }

  private Control BuildLibraryPanel()
  {
    var panel = new Panel
    {
      Dock = DockStyle.Fill,
      Margin = new Padding(0),
      BackColor = Surface,
      Padding = new Padding(20, 18, 12, 12),
    };
    var top = new Panel { Dock = DockStyle.Top, Height = 164, BackColor = Surface };
    var title = CreateLabel("我的壁纸", 17f, FontStyle.Bold, TextPrimary);
    title.Dock = DockStyle.Top;
    title.Height = 34;
    _librarySummary.Dock = DockStyle.Top;
    _librarySummary.Height = 26;
    _librarySummary.ForeColor = TextMuted;
    _librarySummary.AutoEllipsis = true;
    _librarySummary.Text = "正在读取…";
    _libraryPathLabel.Dock = DockStyle.Top;
    _libraryPathLabel.Height = 22;
    _libraryPathLabel.ForeColor = TextMuted;
    UpdateLibraryPathLabel();
    _libraryPathLabel.AutoEllipsis = true;
    _libraryPathLabel.AccessibleName = "当前壁纸库路径";


    var searchField = new StudioInput(_searchBox, ActionGlyph.Search) { Dock = DockStyle.Top, Height = 34 };
    _searchBox.PlaceholderText = "搜索壁纸…";
    _searchBox.AccessibleName = "搜索壁纸";
    _searchBox.TextChanged += (_, _) =>
    {
      _searchTimer.Stop();
      _searchTimer.Start();
    };
    var folders = new ActionButton(ActionGlyph.ChangeLibrary) { Dock = DockStyle.Top, Height = 36 };
    ConfigureButton(folders, "选择壁纸文件夹", false);
    var folderMenu = new StudioMenu();
    folders.Disposed += (_, _) => folderMenu.Dispose();
    folderMenu.Items.Add("选择壁纸库（导入位置）", null, async (_, _) => await ChooseLibraryAsync());
    folderMenu.Items.Add("选择本地来源（直接读取）", null, async (_, _) => await ChooseLibraryAsync(source: true));
    var noSource = new ToolStripMenuItem("不使用本地来源");
    noSource.Click += async (_, _) =>
    {
      if (!string.IsNullOrWhiteSpace(_settings.WallpaperSourcePath))
        await SetFolderAsync("", source: true);
    };
    folderMenu.Items.Add(noSource);
    folders.Click += (_, _) =>
    {
      if (_busy) return;
      noSource.Checked = string.IsNullOrWhiteSpace(_settings.WallpaperSourcePath);
      folderMenu.Show(folders, new Point(0, folders.Height));
    };
    top.Controls.Add(searchField);
    top.Controls.Add(_librarySummary);
    top.Controls.Add(folders);
    top.Controls.Add(_libraryPathLabel);
    top.Controls.Add(title);

    _libraryGrid.Dock = DockStyle.Fill;
    _libraryGrid.AutoScroll = true;
    _libraryGrid.BackColor = Surface;
    _libraryGrid.AccessibleName = "壁纸列表";
    _libraryGrid.Resize += (_, _) => { RequestResizeLayout(preview: false); QueueThumbnails(); };
    _libraryGrid.VisibleChanged += (_, _) => QueueThumbnails();
    _libraryGrid.Scroll += (_, _) => QueueThumbnails();
    _libraryGrid.DpiChangedAfterParent += (_, _) => LayoutLibraryCards();
    EnableDoubleBuffering(_libraryGrid);
    panel.Controls.Add(_libraryGrid);
    panel.Controls.Add(top);
    return panel;
  }

  private Control BuildPreviewPanel()
  {
    var previewPane = new StudioSurface
    {
      Dock = DockStyle.Fill,
      Margin = new Padding(0),
      BackColor = Surface,
      Padding = new Padding(9, 9, 9, 7),
    };
    var panel = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
    var settingsScroll = new Panel
    {
      Dock = DockStyle.Fill, AutoScroll = true, BackColor = Surface, AccessibleName = "工作台参数",
    };
    panel.HandleCreated += (_, _) => StudioTheme.Current.StyleNativeScroll(panel);
    settingsScroll.HandleCreated += (_, _) => StudioTheme.Current.StyleNativeScroll(settingsScroll);
    _previewHeading.Text = "当前壁纸";
    _previewHeading.Font = StudioTypography.For(17f, FontStyle.Bold);
    _previewHeading.ForeColor = TextPrimary;
    _previewHeading.Dock = DockStyle.Top;
    _previewHeading.Height = 38;

    _previewSlot.Dock = DockStyle.Top;
    _preview.BackColor = Surface;
    _previewSlot.Height = 170;
    _previewSlot.Controls.Add(_preview);
    panel.Controls.Add(_previewSlot);
    _previewActionsSlot.Dock = DockStyle.Top;
    _previewActionsSlot.Controls.Add(_previewActions);
    panel.Controls.Add(_previewActionsSlot);
    panel.Controls.SetChildIndex(_previewActionsSlot, 0);
    panel.Resize += (_, _) => RequestResizeLayout(preview: true);
    _previewSlot.Resize += (_, _) => RequestResizeLayout(preview: true);
    _previewActionsSlot.Resize += (_, _) => RequestResizeLayout(preview: true);
    panel.DpiChangedAfterParent += (_, _) =>
    {
      if (_editingCrop) UpdatePreviewTarget();
      else RequestResizeLayout(preview: true);
    };
    _preview.MediaChanged += () =>
    {
      UpdateCropTools();
      RequestResizeLayout(preview: true);
    };
    _preview.FramingDragged += framing =>
    {
      _draftFraming = framing;
      _preview.SetFraming(_draftFraming, _editingCrop);
    };

    _selectionTitle.Dock = DockStyle.Top;
    _selectionTitle.Height = 32;
    _selectionTitle.Padding = new Padding(0, 8, 0, 0);
    _selectionTitle.Font = StudioTypography.For(12f, FontStyle.Bold);
    _selectionTitle.ForeColor = TextPrimary;
    _selectionTitle.Text = "请选择一张壁纸";
    _selectionTitle.AutoEllipsis = true;
    _selectionTitle.TextChanged += (_, _) => _toolTip.SetToolTip(_selectionTitle, _selectionTitle.Text);

    _selectionMeta.Dock = DockStyle.Top;
    _selectionMeta.Height = 24;
    _selectionMeta.ForeColor = TextMuted;
    _selectionMeta.AutoEllipsis = true;
    _selectionMeta.Text = "支持 PNG、JPEG、WebP、MP4、WebM";
    _selectionMeta.TextChanged += (_, _) => _toolTip.SetToolTip(_selectionMeta, _selectionMeta.Text);

    var cropControls = BuildCropTools();

    ConfigureButton(_applyButton, "应用到 Codex", true);
    _applyButton.Dock = DockStyle.Top;
    _applyButton.Height = 38;
    _applyButton.TabIndex = 2;
    _applyButton.Enabled = false;
    _applyButton.Click += async (_, _) => await ApplySelectedAsync();
    ConfigureButton(_favoriteCurrent, "收藏当前壁纸", false);
    _favoriteCurrent.Dock = DockStyle.Top;
    _favoriteCurrent.Height = 34;
    _favoriteCurrent.Enabled = false;
    _favoriteCurrent.Click += (_, _) =>
    {
      if (_rotation.ResolveCurrent(_service.GetStatus()) is not { CanApply: true } current) return;
      var enable = !_rotation.IsFavorite(current.Id);
      try
      {
        _rotation.SetFavorite(current.Id, enable);
        ShowMessage(enable ? $"已收藏 · {current.Title}" : $"已取消收藏 · {current.Title}", false);
      }
      catch (Exception error) { ShowError(error); }
    };
    var footer = new TableLayoutPanel
    {
      Dock = DockStyle.Bottom, Height = 43, ColumnCount = 2, RowCount = 1, BackColor = Surface,
      AccessibleName = "当前壁纸操作",
    };
    footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 43));
    footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    _favoriteCurrent.Dock = _applyButton.Dock = DockStyle.Fill;
    _favoriteCurrent.StudioIconOnly = true;
    _favoriteCurrent.AccessibleName = _favoriteCurrent.Text;
    _toolTip.SetToolTip(_favoriteCurrent, _favoriteCurrent.Text);
    _favoriteCurrent.Margin = new Padding(0, 4, 4, 0);
    _applyButton.Margin = new Padding(0, 4, 0, 0);
    footer.Controls.Add(_favoriteCurrent, 0, 0);
    footer.Controls.Add(_applyButton, 1, 0);
    _previewActions.Controls.AddRange([cropControls, _selectionMeta, _selectionTitle]);

    _revealSlider.Minimum = 0;
    _revealSlider.Maximum = 100;
    _revealSlider.Value = 100;
    _revealSlider.SmallChange = 5;
    _revealSlider.LargeChange = 10;
    _revealSlider.AccessibleName = "壁纸透出程度，零为纯色背景，一百为原始壁纸";
    _revealSlider.ValueChanged += (_, _) => UpdateRevealLabel();
    _revealSlider.ValueCommitted += async (_, _) => await CommitRevealAsync();
    UpdateRevealLabel();
    var revealRow = MakeSliderRow("壁纸透出程度", _revealSlider, _revealLabel);

    _panelSlider.Minimum = 0;
    _panelSlider.Maximum = 100;
    _panelSlider.Value = 30;
    _panelSlider.SmallChange = 5;
    _panelSlider.LargeChange = 10;
    _panelSlider.AccessibleName = "面板透明度，界面磨玻璃浓度：零为面板最实，一百为面板最透";
    _panelSlider.ValueChanged += (_, _) => UpdatePanelLabel();
    _panelSlider.ValueCommitted += async (_, _) => await CommitPanelTransparencyAsync();
    UpdatePanelLabel(usingDefault: true);
    var panelRow = MakeSliderRow("面板透明度", _panelSlider, _panelLabel);
    var pages = BuildStudioSettings(revealRow, panelRow);
    var settings = new Panel
    {
      AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top, BackColor = Surface,
      Padding = new Padding(0, 8, 0, 0),
    };
    var tabs = new TableLayoutPanel
    {
      Dock = DockStyle.Top, Height = 44, ColumnCount = pages.Length, RowCount = 1, BackColor = Surface,
      AccessibleName = "壁纸设置分类",
    };
    string[] pageNames = ["播放", "画面", "外观"];
    ActionGlyph[] tabIcons = [ActionGlyph.Play, ActionGlyph.Picture, ActionGlyph.Appearance];
    for (var index = 0; index < pages.Length; index++)
    {
      var page = pages[index];
      var tab = new StudioTab { Text = pageNames[index], Glyph = tabIcons[index], Dock = DockStyle.Fill };
      tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 1));
      tabs.Controls.Add(tab, index, 0);
      settings.Controls.Add(page);
      tab.CheckedChanged += (_, _) =>
      {
        page.Visible = tab.Checked;
        if (tab.Checked) settingsScroll.AutoScrollPosition = Point.Empty;
      };
      tab.Checked = index == 0;
      page.Visible = tab.Checked;
    }
    panel.Controls.Add(tabs);
    panel.Controls.SetChildIndex(tabs, 0);
    settingsScroll.Controls.Add(settings);
    panel.Controls.Add(settingsScroll);
    panel.Controls.SetChildIndex(settingsScroll, 0);
    _appearanceControls = [settingsScroll, tabs];

    _messageLabel.Dock = DockStyle.Bottom;
    _messageLabel.Height = 34;
    _messageLabel.ForeColor = TextMuted;
    _messageLabel.TextAlign = ContentAlignment.MiddleLeft;
    _messageLabel.AutoEllipsis = true;
    _messageLabel.Visible = false;
    previewPane.Controls.Add(panel);
    previewPane.Controls.Add(_messageLabel);
    previewPane.Controls.Add(footer);
    previewPane.Controls.Add(_previewHeading);
    EnableDoubleBuffering(panel);
    UpdatePreviewTarget();
    UpdateCropTools();
    return previewPane;
  }

  private Control[] BuildStudioSettings(Control revealRow, Control panelRow)
  {
    var picture = NewPage();
    var appearance = NewPage();
    var playback = NewPage();
    var groups = picture;

    static TableLayoutPanel NewPage()
    {
      var page = new TableLayoutPanel
      {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1, GrowStyle = TableLayoutPanelGrowStyle.AddRows, Padding = new Padding(0, 0, 0, 6),
        BackColor = Surface,
      };
      page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      return page;
    }
    void AddSection(string title)
    {
      var heading = CreateLabel(title, 11, FontStyle.Bold, TextPrimary);
      heading.AutoSize = true;
      heading.Margin = new Padding(0, 10, 0, 5);
      groups.Controls.Add(heading);
    }

    var readers = new List<Action<IReadOnlyDictionary<string, int>>>();
    var pending = new Dictionary<string, (int Value, long Order)>();
    var writes = new SemaphoreSlim(1, 1);
    long sequence = 0;
    void ReadSettings()
    {
      var values = _service.ReadStudioSettings();
      foreach (var (key, change) in pending) values[key] = change.Value;
      foreach (var update in readers) update(values);
    }
    async Task SaveAsync(string kind, int value)
    {
      var order = ++sequence;
      pending[kind] = (value, order);
      ReadSettings();
      try
      {
        await writes.WaitAsync(_lifetime.Token);
        try
        {
          if (pending.TryGetValue(kind, out var latest) && latest.Order == order)
            await _service.SetStudioSettingAsync(kind, value, _lifetime.Token);
        }
        finally { writes.Release(); }
      }
      catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
      catch (Exception error) { if (!IsDisposed) ShowError(error); }
      finally
      {
        if (pending.TryGetValue(kind, out var latest) && latest.Order == order) pending.Remove(kind);
        if (!_disposed && !IsDisposed) ReadSettings();
      }
    }
    static bool Available(string key, IReadOnlyDictionary<string, int> values) => key switch
    {
      "glass-blur" or "glass-gloss" or "glass-sidebar" or "glass-titlebar" => values.GetValueOrDefault("glass-enabled", 1) == 1,
      "set-zoom" or "set-x" or "set-y" => values.GetValueOrDefault("set-fit", 0) == 0,
      _ => true,
    };

    void AddSelect(string label, string key, string[] names, int[] options, int fallback)
    {
      var select = new StudioChoice
      {
        Options = names, AccessibleName = label, BackColor = SurfaceRaised, ForeColor = TextPrimary,
        Dock = DockStyle.Fill, Margin = new Padding(0, 1, 0, 4),
      };
      readers.Add(values =>
      {
        if (select.DroppedDown) return;
        var index = Array.IndexOf(options, values.GetValueOrDefault(key, fallback));
        var selected = index >= 0 ? index : Array.IndexOf(options, fallback);
        if (select.SelectedIndex != selected) select.SelectedIndex = selected;
        select.Enabled = Available(key, values);
      });
      select.SelectionCommitted += async (_, _) => await SaveAsync(key, options[select.SelectedIndex]);
      var row = new TableLayoutPanel { Height = 38, Dock = DockStyle.Top, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1 };
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49));
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
      var caption = CreateLabel(label, 9.5f, FontStyle.Regular, TextMuted);
      caption.Dock = DockStyle.Fill;
      caption.TextAlign = ContentAlignment.MiddleLeft;
      row.Controls.Add(caption, 0, 0);
      row.Controls.Add(select, 1, 0);
      groups.Controls.Add(row);
    }

    void AddSlider(string label, string field, int min, int max, int fallback, string unit)
    {
      var value = new Label();
      var slider = new StudioSlider
      {
        Minimum = min, Maximum = max, AccessibleName = label,
        Value = fallback,
      };
      void UpdateValue() => value.Text = $"{slider.Value}{unit}";
      UpdateValue();
      slider.ValueChanged += (_, _) => UpdateValue();
      slider.ValueCommitted += async (_, _) => await SaveAsync(field, slider.Value);
      readers.Add(values =>
      {
        if (slider.Capture) return;
        var enabled = Available(field, values);
        slider.Enabled = enabled;
        slider.Value = !enabled && field == "set-zoom" ? 100 : Math.Clamp(values.GetValueOrDefault(field, fallback), min, max);
      });
      groups.Controls.Add(MakeSliderRow(label, slider, value));
    }
    AddSection("构图与适配");
    groups.Controls.Add(_designButton);
    AddSelect("壁纸适配", "set-fit", ["填满窗口", "完整显示"], [0, 1], 0);
    AddSelect("水平翻转", "effect-flip", ["关闭", "开启"], [0, 1], 0);
    foreach (var (label, field, min, max, fallback, unit) in new (string, string, int, int, int, string)[]
    {
      ("壁纸缩放", "set-zoom", 100, 300, 100, "%"),
      ("水平位置", "set-x", 0, 100, 50, "%"),
      ("垂直位置", "set-y", 0, 100, 50, "%"),
      ("壁纸模糊", "effect-blur", 0, 24, 0, " px"),
      ("亮度", "effect-brightness", 25, 175, 100, "%"),
      ("对比度", "effect-contrast", 50, 150, 100, "%"),
      ("饱和度", "effect-saturation", 0, 200, 100, "%"),
      ("暗化", "effect-dim", 0, 80, 0, "%"),
    })
    {
      if (field == "effect-blur") AddSection("画面滤镜");
      AddSlider(label, field, min, max, fallback, unit);
    }
    groups = appearance;
    AddSection("Codex 外观");
    AddSelect("Codex 配色", "palette-mode", ["随壁纸", "跟随 Codex", "浅色", "深色"], [0, 1, 2, 3], 0);
    AddSelect("外观弹窗缩放", "set-panel-scale", ["85%", "100%", "115%", "130%", "150%"], [85, 100, 115, 130, 150], 100);
    groups.Controls.Add(revealRow);
    groups.Controls.Add(panelRow);
    AddSection("玻璃材质");
    AddSelect("液态玻璃", "glass-enabled", ["关闭", "开启"], [0, 1], 1);
    AddSlider("雾化", "glass-blur", 0, 24, 12, " px");
    AddSlider("边缘高光", "glass-gloss", 0, 100, 80, "%");
    AddSelect("侧栏玻璃", "glass-sidebar", ["关闭", "开启"], [0, 1], 0);
    AddSelect("顶栏玻璃", "glass-titlebar", ["关闭", "开启"], [0, 1], 0);

    groups = playback;
    AddSection("性能");
    AddSelect("实时场景帧率", "scene-fps", ["15 FPS", "30 FPS", "60 FPS"], [15, 30, 60], 60);
    AddSection("当前播放");
    ActionButton PlaybackAction(string label, ActionGlyph glyph, Func<Task> invoke)
    {
      var action = new ActionButton(glyph) { Dock = DockStyle.Top, Height = 34, Margin = new Padding(0, 1, 0, 2) };
      ConfigureButton(action, label, false);
      action.Click += async (_, _) => await invoke();
      groups.Controls.Add(action);
      return action;
    }
    var pausePlayback = PlaybackAction("暂停壁纸", ActionGlyph.Pause, ToggleWallpaperPlaybackAsync);
    var focusPlayback = PlaybackAction("专注模式", ActionGlyph.Focus, async () =>
    {
      bool focused = _service.GetPlaybackPreferences().Focused;
      await RunOperationAsync("正在更新专注模式…", () => _service.SetPlaybackAsync(focused ? "unfocus" : "focus", _lifetime.Token),
        focused ? "专注模式已关闭。" : "专注模式已开启。");
    });
    readers.Add(values =>
    {
      bool paused = values.GetValueOrDefault("paused") == 1;
      bool focused = values.GetValueOrDefault("focused") == 1;
      pausePlayback.Text = WallpaperPlaybackLabel(paused);
      pausePlayback.Glyph = paused ? ActionGlyph.Resume : ActionGlyph.Pause;
      focusPlayback.Text = focused ? "退出专注模式" : "开启专注模式";
      focusPlayback.StudioSelected = focused;
    });
    PlaybackAction("下一张壁纸", ActionGlyph.Next, () => RunOperationAsync("正在切换壁纸…", async () =>
    {
      if (await _rotation.NextAsync(favorites: _rotation.FavoriteEnabled) is null)
        throw new InvalidOperationException("当前列表没有可切换的壁纸。");
    }, "已切换到下一张壁纸。"));
    var clearWallpaper = PlaybackAction("清除壁纸", ActionGlyph.Trash, () => RunOperationAsync("正在清除当前壁纸…", async () =>
    {
      await _service.ClearWallpaperAsync(_lifetime.Token);
      _rotation.ClearCurrent();
      _rotation.StopRotation();
    }, "已清除当前壁纸。"));
    readers.Add(_ => clearWallpaper.Text = _rotation.StandardEnabled || _rotation.FavoriteEnabled
      ? "清除壁纸并停止轮播" : "清除壁纸");
    AddSection("轮播");
    _playlistStatus.ForeColor = TextMuted;
    _playlistStatus.Height = 39;
    _playlistStatus.Dock = DockStyle.Top;
    _playlistStatus.AutoEllipsis = true;
    groups.Controls.Add(_playlistStatus);
    _inspectPlaylist.Dock = DockStyle.Top;
    _inspectPlaylist.Height = 34;
    _inspectPlaylist.Margin = Padding.Empty;
    ConfigureButton(_inspectPlaylist, "管理播放列表", false);
    _inspectPlaylist.Click += (_, _) =>
    {
      var favorites = _favoritesButton.StudioSelected;
      ShowWallpaperEngine(favorites);
      if (favorites) _embeddedGallery?.FocusFavoritePlayback();
      else _embeddedGallery?.ShowPlaylistMenu();
    };
    groups.Controls.Add(_inspectPlaylist);
    _refreshStudioSettings = ReadSettings;
    ReadSettings();
    return [playback, picture, appearance];
  }

  private Control MakeSliderRow(string title, StudioSlider slider, Label value)
  {
    var row = new TableLayoutPanel
    {
      Height = 50, Dock = DockStyle.Top, Margin = new Padding(0, 3, 0, 2),
      Padding = new Padding(0, 6, 0, 0), ColumnCount = 2, RowCount = 2, BackColor = Surface,
    };
    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
    row.RowStyles.Add(new RowStyle(SizeType.Percent, 47));
    row.RowStyles.Add(new RowStyle(SizeType.Percent, 53));
    var caption = CreateLabel(title, 9.5f, FontStyle.Regular, TextPrimary);
    caption.Dock = DockStyle.Fill;
    caption.TextAlign = ContentAlignment.MiddleLeft;
    value.Dock = DockStyle.Fill;
    value.ForeColor = Accent;
    value.TextAlign = ContentAlignment.MiddleRight;
    value.AutoEllipsis = true;
    slider.Dock = DockStyle.Fill;
    slider.Margin = Padding.Empty;
    slider.BackColor = Surface;
    row.Controls.Add(caption, 0, 0);
    row.Controls.Add(value, 1, 0);
    row.Controls.Add(slider, 0, 1);
    row.SetColumnSpan(slider, 2);
    return row;
  }

  private Control BuildCropTools()
  {
    ConfigureButton(_designButton, "在预览中调整取景", false);
    _designButton.AccessibleName = _designButton.Text;
    _designButton.Dock = DockStyle.Top;
    _designButton.Height = 34;
    _designButton.Margin = new Padding(0, 0, 0, 6);
    _designButton.Click += async (_, _) => await BeginCropAsync();

    _designTools.Dock = DockStyle.Top;
    _designTools.Height = 142;
    _designTools.TabIndex = 1;
    _designTools.Visible = false;
    _cropMode.Dock = DockStyle.Top;
    _cropMode.BackColor = SurfaceRaised;
    _cropMode.ForeColor = TextPrimary;
    _cropMode.AccessibleName = "画面显示方式";
    _cropMode.Options = ["填满窗口", "完整显示"];
    _cropMode.Height = 32;
    _cropMode.SelectedIndexChanged += (_, _) =>
    {
      if (!_updatingCropTools)
      {
        _draftFraming = (_draftFraming with { Mode = _cropMode.SelectedIndex == 1 ? "contain" : "cover" }).Normalize();
        UpdateCropTools();
      }
    };

    _cropHint.Dock = DockStyle.Top;
    _cropHint.Height = 40;
    _cropHint.ForeColor = TextMuted;
    _cropHint.TextAlign = ContentAlignment.MiddleLeft;
    _cropZoom.Dock = DockStyle.Top;
    _cropZoom.TabIndex = 1;
    _cropZoom.Height = 32;
    _cropZoom.Minimum = 100;
    _cropZoom.Maximum = 300;
    _cropZoom.SmallChange = 5;
    _cropZoom.LargeChange = 25;
    _cropZoom.AccessibleName = "缩放，100% 到 300%";
    _cropZoom.ValueChanged += (_, _) =>
    {
      if (!_updatingCropTools)
      {
        _draftFraming = _draftFraming with { Zoom = _cropZoom.Value / 100d };
        UpdateCropTools();
      }
    };

    var actions = new TableLayoutPanel { Dock = DockStyle.Top, Height = 40, ColumnCount = 2, RowCount = 1, TabIndex = 2 };
    actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
    actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
    actions.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    ConfigureButton(_resetCrop, "重置画面", false);
    _resetCrop.Dock = DockStyle.Fill;
    _resetCrop.Click += (_, _) =>
    {
      _draftFraming = WallpaperFraming.Default;
      _cropResetRequested = true;
      UpdateCropTools();
    };
    ConfigureButton(_cancelCrop, "取消并返回", false);
    _cancelCrop.Dock = DockStyle.Fill;
    _cancelCrop.TabIndex = 1;
    _cancelCrop.Click += (_, _) => EndCrop();
    actions.Controls.Add(_resetCrop, 0, 0);
    actions.Controls.Add(_cancelCrop, 1, 0);
    _designTools.Controls.AddRange([actions, _cropZoom, _cropHint, _cropMode]);
    return _designTools;
  }

  private void UpdatePreviewTarget()
  {
    var target = CodexClientViewport.Find();
    _usesScreenRatio = target.IsEmpty;
    _previewTarget = _usesScreenRatio ? Screen.FromControl(this).WorkingArea.Size : target;
    ResizePreview();
    if (_editingCrop)
    {
      UpdateCropHint();
    }
  }

  private void RequestResizeLayout(bool preview)
  {
    if (preview && _layingOutPreview) return;
    if (!_draggingWindow)
    {
      if (preview) ResizePreview();
      else LayoutLibraryCards();
      return;
    }
    if (preview) _previewRelayout = true;
    else _libraryRelayout = true;
    if (!_resizeTimer.Enabled) _resizeTimer.Start();
  }

  private void FlushResizeLayout()
  {
    _resizeTimer.Stop();
    var preview = _previewRelayout;
    var library = _libraryRelayout;
    _previewRelayout = _libraryRelayout = false;
    if (preview) ResizePreview();
    if (library) LayoutLibraryCards();
  }

  private void ResizePreview()
  {
    if (_layingOutPreview || _previewSlot.Parent is not Panel panel || panel.ClientSize.Width <= 0)
    {
      return;
    }
    var size = new Size(_previewSlot.ClientSize.Width, panel.ClientSize.Height);
    var target = _editingCrop ? _previewTarget : _preview.HasMedia ? _preview.SourceSize : new Size(16, 9);
    var dpi = panel.DeviceDpi;
    int Px(int value) => (int)Math.Round(value * dpi / 96d);
    var shortWindow = !_editingCrop && (panel.Parent?.ClientSize.Height ?? size.Height) < Px(525);
    _previewHeading.Height = Px(shortWindow ? 27 : 38);
    _selectionTitle.Height = Px(shortWindow ? 22 : 31);
    _selectionTitle.Padding = new Padding(0, Px(shortWindow ? 0 : 4), 0, 0);
    _selectionMeta.Height = Px(shortWindow ? 18 : 23);
    // Keep a usable parameter viewport while reserving the preview's original aspect ratio.
    var reserved = _selectionTitle.Height + _selectionMeta.Height + Px(126);
    int? previewLimit = _editingCrop ? null : Math.Max(Px(40), size.Height - reserved);
    if (shortWindow) previewLimit = Math.Min(previewLimit!.Value, Px(55));
    var bounds = ManagerLayout.PreviewBounds(size, dpi, target, design: _editingCrop, maxHeight: previewLimit);
    var actionsWidth = _previewActionsSlot.ClientSize.Width;
    if (_editingCrop)
    {
      actionsWidth = Math.Min(actionsWidth, ScalePx(560, panel.DeviceDpi / 96f));
    }
    var actionsHeight = _selectionTitle.Height + _selectionMeta.Height +
      (_editingCrop ? _designTools.Height : 0);
    var actions = new Rectangle(
      (_previewActionsSlot.ClientSize.Width - actionsWidth) / 2, 0, actionsWidth, actionsHeight);
    if ((bounds.IsEmpty || _preview.Bounds == bounds && _previewSlot.Height == bounds.Height) &&
        _previewActions.Bounds == actions && _previewActionsSlot.Height == actionsHeight) return;
    _layingOutPreview = true;
    panel.SuspendLayout();
    try
    {
      if (!bounds.IsEmpty)
      {
        _previewSlot.Height = bounds.Height;
        _preview.Bounds = bounds;
      }
      _previewActionsSlot.Height = actionsHeight;
      _previewActions.Bounds = actions;
    }
    finally
    {
      panel.ResumeLayout(true);
      _layingOutPreview = false;
    }
  }

  private async Task ReloadLibraryAsync()
  {
    _libraryLoad?.Cancel();
    _libraryLoad?.Dispose();
    _libraryLoad = null;
    _libraryDirty = true;
    if (!_localLibraryButton.StudioSelected || !Visible || WindowState == FormWindowState.Minimized) return;
    _libraryLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = _libraryLoad.Token;
    _librarySummary.Text = "正在读取壁纸库…";
    try
    {
      var libraryItems = await _catalog.LoadSourcesAsync(_settings, _searchBox.Text, token);
      token.ThrowIfCancellationRequested();
      var importedItems = WallpaperEngineReferenceCatalog.ResolveAndPrune(
        _settings.WallpaperEngineImports,
        _searchBox.Text,
        out var importsChanged);
      if (importsChanged)
      {
        _settingsStore.Save(_settings);
      }
      var items = libraryItems
        .Concat(importedItems)
        .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .OrderByDescending(item => item.LastWriteTime)
        .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
        .Take(500)
        .ToArray();
      _librarySummary.Text = items.Length == 0
        ? "暂无壁纸 · 可从顶部添加"
        : $"共 {items.Length} 个可直接使用的壁纸";

      _libraryGrid.SuspendLayout();
      try
      {
        ClearLibraryCards();
        _libraryGrid.AutoScrollPosition = Point.Empty;
        foreach (var item in items)
        {
          token.ThrowIfCancellationRequested();
          _libraryGrid.Controls.Add(CreateWallpaperCard(item));
        }
        LayoutLibraryCards();
      }
      finally
      {
        _libraryGrid.ResumeLayout(true);
      }

      _libraryDirty = false;
      QueueThumbnails();
    }
    catch (OperationCanceledException)
    {
      // A newer search or folder selection owns the next render.
    }
    catch (Exception exception)
    {
      _librarySummary.Text = "读取壁纸库失败";
      ShowError(exception);
    }
  }

  private void QueueThumbnails()
  {
    if (_disposed || !_libraryGrid.IsHandleCreated || _thumbnailsPending) return;
    _thumbnailsPending = true;
    if (!_thumbnailsRunning) _libraryGrid.BeginInvoke((Action)(async () => await LoadVisibleThumbnailsAsync()));
  }

  private Rectangle ThumbnailViewport()
  {
    if (!_libraryGrid.Visible || WindowState == FormWindowState.Minimized) return Rectangle.Empty;
    var viewport = _libraryGrid.ClientRectangle;
    viewport.Inflate(0, viewport.Height / 2);
    return viewport;
  }

  private async Task LoadVisibleThumbnailsAsync()
  {
    if (_thumbnailsRunning || _disposed) return;
    _thumbnailsRunning = true;
    try
    {
      while (_thumbnailsPending && !_disposed)
      {
        _thumbnailsPending = false;
        var viewport = ThumbnailViewport();
        var cards = _libraryGrid.Controls.OfType<Panel>().ToArray();
        foreach (var card in cards)
        {
          if (!viewport.IsEmpty && viewport.IntersectsWith(card.Bounds)) continue;
          var picture = card.Controls.OfType<PictureBox>().FirstOrDefault();
          if (picture?.Image is not { } image) continue;
          picture.Image = null;
          image.Dispose();
        }
        if (viewport.IsEmpty) continue;
        var scale = _libraryGrid.DeviceDpi / 96f;
        foreach (var card in cards)
        {
          if (_disposed || _thumbnailsPending) break;
          if (card.IsDisposed || !viewport.IntersectsWith(card.Bounds) || card.Tag is not WallpaperItem item) continue;
          var picture = card.Controls.OfType<PictureBox>().FirstOrDefault();
          if (picture is null || picture.Image is not null) continue;
          var thumbnail = await Task.Run(() => ShellThumbnail.GetCardThumbnail(item, ScalePx(280, scale), ScalePx(170, scale)));
          if (thumbnail is null) continue;
          var currentViewport = ThumbnailViewport();
          if (_disposed || card.IsDisposed || picture.IsDisposed || currentViewport.IsEmpty || !currentViewport.IntersectsWith(card.Bounds))
            thumbnail.Dispose();
          else picture.Image = thumbnail;
        }
      }
    }
    finally { _thumbnailsRunning = false; }
  }

  private Panel CreateWallpaperCard(WallpaperItem item)
  {
    // Cards are created at runtime (after the form has scaled), so their pixel
    // constants must be scaled by the live DPI factor explicitly.
    var scale = DeviceDpi / 96f;
    var card = new StudioSurface
    {
      Width = ScalePx(226, scale),
      BackColor = SurfaceRaised,
      Cursor = Cursors.Hand,
      Tag = item,
      AccessibleName = $"{item.Name}，{item.SourceLabel}",
    };
    var image = new PictureBox
    {
      Location = new Point(ScalePx(5, scale), ScalePx(5, scale)),
      Size = new Size(card.Width - ScalePx(10, scale), ScalePx(126, scale)),
      Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
      BackColor = Canvas,
      SizeMode = PictureBoxSizeMode.Zoom,
      Cursor = Cursors.Hand,
    };
    card.Controls.Add(image);
    var title = CreateLabel(item.Name, 9.5f, FontStyle.Bold, TextPrimary);
    title.Location = new Point(ScalePx(10, scale), ScalePx(136, scale));
    title.Size = new Size(ScalePx(204, scale), ScalePx(22, scale));
    title.AutoEllipsis = true;
    title.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
    title.Cursor = Cursors.Hand;
    _toolTip.SetToolTip(title, item.Name);
    card.Controls.Add(title);
    var metaText = $"{item.SourceLabel} · {item.SizeLabel}";
    var meta = CreateLabel(metaText, 8.5f, FontStyle.Regular, TextMuted);
    meta.Location = new Point(ScalePx(10, scale), ScalePx(162, scale));
    meta.Size = new Size(ScalePx(204, scale), ScalePx(20, scale));
    meta.AutoEllipsis = true;
    meta.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
    meta.Cursor = Cursors.Hand;
    _toolTip.SetToolTip(meta, metaText);
    card.Controls.Add(meta);
    EnableDoubleBuffering(card);

    void SelectCard(object? _, EventArgs __) => SelectWallpaper(item, card);
    card.Click += SelectCard;
    image.Click += SelectCard;
    title.Click += SelectCard;
    meta.Click += SelectCard;
    foreach (Control control in new Control[] { card, image, title, meta })
    {
      control.MouseEnter += (_, _) =>
      {
        if (card != _selectedCard)
        {
          card.BackColor = SurfaceHover;
        }
      };
      control.MouseLeave += (_, _) =>
      {
        if (card != _selectedCard)
        {
          card.BackColor = SurfaceRaised;
        }
      };
    }
    return card;
  }

  private void SelectWallpaper(WallpaperItem item, Control card)
  {
    if (_busy || (ReferenceEquals(_selectedCard, card) && _framingReady))
    {
      return;
    }
    if (_selectedCard is not null && !_selectedCard.IsDisposed)
    {
      _selectedCard.BackColor = SurfaceRaised;
    }
    CancelSelectionPreview();
    SetCropEditing(false);
    _framingReady = false;
    _savedFraming = WallpaperFraming.Default;
    _draftFraming = _savedFraming;
    _selectedWallpaper = item;
    _selectedCard = card;
    card.BackColor = StudioTheme.Current.Selection;
    _selectionTitle.Text = item.Name;
    _selectionMeta.Text = $"{item.SourceLabel} · {item.Extension} · {item.SizeLabel}";
    _toolTip.SetToolTip(_selectionTitle, item.Name);
    _toolTip.SetToolTip(_selectionMeta, _selectionMeta.Text);
    UpdatePreviewTarget();
    UpdateCropTools();
    _selectionLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = _selectionLoad.Token;
    _ = ShowPreviewAsync(item, token);
    _ = LoadWallpaperFramingAsync(item, token);
  }

  private async Task LoadWallpaperFramingAsync(WallpaperItem item, CancellationToken token)
  {
    try
    {
      var framing = await _service.GetWallpaperFramingAsync(item.Path, token);
      token.ThrowIfCancellationRequested();
      _savedFraming = framing;
      _draftFraming = framing;
      _framingReady = true;
      UpdateCropTools();
    }
    catch (Exception) when (token.IsCancellationRequested)
    {
      // A new selection or shutdown owns the preview.
    }
    catch (Exception)
    {
      ShowMessage("无法读取已保存的画面设置。", true);
    }
  }

  private async Task ShowPreviewAsync(WallpaperItem item, CancellationToken token)
  {
    try
    {
      switch (item.Kind)
      {
        case WallpaperKind.Video:
          _preview.ShowVideo(item.Path);
          break;
        case WallpaperKind.Scene:
          _ = LoadSceneCoverAsync(item, token);
          await LoadScenePreviewAsync(item);
          break;
        default:
          _preview.ShowStatus("正在加载图片…");
          await RestoreLocalImageAsync(item, token);
          break;
      }
    }
    catch (Exception) when (token.IsCancellationRequested)
    {
      // A new selection or shutdown owns the preview.
    }
    catch (Exception)
    {
      _preview.ShowStatus("无法打开此壁纸的原始画面");
    }
  }

  private async Task RestoreLocalImageAsync(WallpaperItem item, CancellationToken token)
  {
    try
    {
      var image = await Task.Run(() => WallpaperMediaView.DecodeImage(item.Path), token);
      if (!IsDisposed && !token.IsCancellationRequested)
        _preview.ShowImage(image, () => _ = RestoreLocalImageAsync(item, token));
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      if (!IsDisposed && !token.IsCancellationRequested) _preview.ShowStatus("无法打开此壁纸的原始画面");
    }
  }

  private void ReleaseScenePreview(WallpaperItem item)
  {
    if (!ReferenceEquals(_selectedWallpaper, item)) return;
    _scenePreviewLoad?.Cancel();
    _scenePreviewLoad = null;
    _sceneCover = null;
  }

  private void RestoreScenePreview(WallpaperItem item, CancellationToken token)
  {
    if (IsDisposed || token.IsCancellationRequested || !ReferenceEquals(_selectedWallpaper, item)) return;
    _ = LoadSceneCoverAsync(item, token);
    _ = LoadScenePreviewAsync(item);
  }

  private async Task BeginCropAsync()
  {
    if (_selectedWallpaper is not { } item || !_framingReady || _editingCrop || _busy)
    {
      return;
    }
    _draftFraming = _savedFraming;
    _cropResetRequested = false;
    SetCropEditing(true);
    UpdatePreviewTarget();
    UpdateCropTools();
    if (item.Kind == WallpaperKind.Scene && !_preview.HasMedia)
    {
      UpdateScenePlaceholder();
      await LoadScenePreviewAsync(item);
    }
  }

  private async Task LoadScenePreviewAsync(WallpaperItem item)
  {
    if (_scenePreviewLoad is not null || _selectionLoad is null)
    {
      return;
    }
    var selectionToken = _selectionLoad.Token;
    var load = CancellationTokenSource.CreateLinkedTokenSource(selectionToken);
    _scenePreviewLoad = load;
    var token = load.Token;
    _scenePreviewStatus = "正在渲染场景画面…";
    UpdateScenePlaceholder();
    try
    {
      using var frame = await _service.CaptureScenePreviewAsync(item.Path, token);
      var image = await Task.Run(() => WallpaperMediaView.DecodeSceneFrame(frame), token);
      token.ThrowIfCancellationRequested();
      _preview.ShowImage(image, () => RestoreScenePreview(item, selectionToken),
        () => ReleaseScenePreview(item));
    }
    catch (Exception) when (token.IsCancellationRequested)
    {
      // Cancellation or a new selection owns the preview.
    }
    catch (Exception exception)
    {
      _scenePreviewStatus = "场景画面预览不可用";
      UpdateScenePlaceholder();
      if (_editingCrop)
      {
        ShowMessage(exception.Message, true);
      }
    }
    finally
    {
      if (ReferenceEquals(_scenePreviewLoad, load))
      {
        _scenePreviewLoad = null;
      }
      load.Dispose();
    }
  }

  private async Task LoadSceneCoverAsync(WallpaperItem item, CancellationToken token)
  {
    try
    {
      var path = WallpaperEngineReferenceCatalog.GetPreviewPath(item);
      if (string.Equals(path, item.Path, StringComparison.OrdinalIgnoreCase))
      {
        return;
      }
      var cover = await Task.Run(() => WallpaperMediaView.DecodeImage(path), token);
      token.ThrowIfCancellationRequested();
      if (_previewSuspended) return;
      _sceneCover = cover;
      UpdateScenePlaceholder();
    }
    catch (Exception)
    {
      // The cover is optional. The scene preview uses the renderer's frame.
    }
  }

  private void UpdateScenePlaceholder()
  {
    if (_preview.HasMedia && _scenePreviewLoad is null)
    {
      return;
    }
    var cover = _editingCrop ? null : _sceneCover;
    var item = _selectedWallpaper;
    if (item is null || _selectionLoad is null) return;
    var token = _selectionLoad.Token;
    _preview.ShowStatus(cover is null ? _scenePreviewStatus : $"工坊封面\n{_scenePreviewStatus}", cover,
      () => RestoreScenePreview(item, token), () => ReleaseScenePreview(item), preserveSize: _preview.HasMedia);
  }

  private void EndCrop()
  {
    SetCropEditing(false);
    _cropResetRequested = false;
    _draftFraming = _savedFraming;
    if (_selectedWallpaper?.Kind == WallpaperKind.Scene && !_preview.HasMedia)
    {
      UpdateScenePlaceholder();
    }
    UpdateCropTools();
  }

  private void CancelSelectionPreview()
  {
    _scenePreviewLoad?.Cancel();
    _scenePreviewLoad = null;
    _sceneCover = null;
    _scenePreviewStatus = string.Empty;
    _selectionLoad?.Cancel();
    _selectionLoad?.Dispose();
    _selectionLoad = null;
  }

  private void SetCropEditing(bool editing)
  {
    if (_editingCrop != editing)
    {
      _editingCrop = editing;
      if (_previewSlot.Parent is Panel host) host.AutoScroll = editing;
      _previewHeading.Text = editing ? "调整画面" : "当前壁纸";
      _resizePanes?.Invoke();
      ResizePreview();
      if (_previewSlot.Parent is ScrollableControl body)
      {
        body.AutoScrollPosition = Point.Empty;
      }
    }
  }

  private void UpdateCropTools()
  {
    _updatingCropTools = true;
    try
    {
      var contain = _draftFraming.Mode == "contain";
      var canAdjust = _editingCrop && !_busy && _preview.HasMedia;
      _designButton.Visible = !_editingCrop;
      _designButton.Enabled = !_busy && _framingReady &&
        (_preview.HasMedia || _selectedWallpaper?.Kind == WallpaperKind.Scene);
      _designTools.Visible = _editingCrop;
      _cropMode.SelectedIndex = contain ? 1 : 0;
      _cropMode.Enabled = canAdjust;
      _cropZoom.Value = contain ? 100 : (int)Math.Round(_draftFraming.Zoom * 100);
      _cropZoom.Enabled = canAdjust && !contain;
      _resetCrop.Enabled = canAdjust;
      _cancelCrop.Enabled = !_busy;
      _applyButton.Enabled = !_busy && (_localLibraryButton.StudioSelected
        ? _selectedWallpaper is not null && (!_editingCrop || canAdjust)
        : _gallerySelection?.CanApply == true);
      foreach (var control in _appearanceControls)
      {
        control.Visible = !_editingCrop;
      }
      UpdateCropHint();
      _preview.SetFraming(_draftFraming, canAdjust);
    }
    finally
    {
      _updatingCropTools = false;
    }
  }

  private void UpdateCropHint()
  {
    if (_editingCrop)
    {
      var target = _usesScreenRatio ? "屏幕工作区比例" : "Codex 窗口比例";
      _cropHint.Text = _draftFraming.Mode == "contain"
        ? $"{target} · 完整显示"
        : $"{target} · 缩放 {_cropZoom.Value}%\n可拖动画面调整位置";
    }
  }

  private async Task ApplySelectedAsync()
  {
    if (_gallerySelection is { CanApply: true } galleryItem)
    {
      await RunOperationAsync($"正在准备 · {galleryItem.Title}", async () =>
      {
        if (await _rotation.ApplyAsync(galleryItem, _lifetime.Token) is null)
          throw new InvalidOperationException("正在准备另一张壁纸。");
      }, $"已应用 · {galleryItem.Title}");
      return;
    }
    if (_selectedWallpaper is null)
    {
      return;
    }
    var item = _selectedWallpaper;
    var applyFraming = _editingCrop;
    var changedFraming = applyFraming && (_cropResetRequested || _draftFraming != _savedFraming);
    var framing = _draftFraming;
    var applied = false;
    string? previewFallbackMessage = null;
    await RunOperationAsync(
      $"正在应用 {item.Name}…",
      async () =>
      {
        try
        {
          if (item.Source == WallpaperSource.WallpaperEngine)
          {
            if (changedFraming)
            {
              await _service.ApplyWallpaperEngineAsync(item.Path, framing, _lifetime.Token);
            }
            else
            {
              await _service.ApplyWallpaperEngineAsync(item.Path, _lifetime.Token);
            }
          }
          else
          {
            if (changedFraming)
            {
              await _service.ApplyWallpaperAsync(item.Path, framing, _lifetime.Token);
            }
            else
            {
              await _service.ApplyWallpaperAsync(item.Path, _lifetime.Token);
            }
          }
        }
        catch (Exception exception) when (
          !applyFraming && item.Source == WallpaperSource.WallpaperEngine &&
          item.Kind == WallpaperKind.Scene &&
          exception is not OperationCanceledException)
        {
          await _service.ApplyWallpaperEngineSceneFallbackAsync(item.Path, exception, _lifetime.Token);
          previewFallbackMessage = $"已应用静态预览 · {item.Name}。实时场景未能播放，可重新应用重试。";
        }
        applied = true;
        if (item.Source == WallpaperSource.Library) _rotation.RegisterAppliedLocal(item);
      },
      $"已应用：{item.Name}");
    if (previewFallbackMessage is not null)
    {
      ShowMessage(previewFallbackMessage, false);
    }
    if (applied && applyFraming && ReferenceEquals(_selectedWallpaper, item))
    {
      _savedFraming = framing;
      EndCrop();
    }
  }

  private async Task CommitRevealAsync()
  {
    var value = _revealSlider.Value;
    await RunOperationAsync(
      $"正在设置主题透明度 {value}%…",
      () => _service.SetRevealAsync(value, _lifetime.Token),
      value switch
      {
        0 => "主题已完全不透明。",
        100 => "主题已完全透明，正在显示原始壁纸画面。",
        _ => $"主题透明度已设为 {value}%。"
      },
      refreshLibrary: false);
  }

  private async Task CommitPanelTransparencyAsync()
  {
    var value = _panelSlider.Value;
    await RunOperationAsync(
      $"正在设置面板透明度 {value}%…",
      () => _service.SetPanelTransparencyAsync(value, _lifetime.Token),
      value switch
      {
        0 => "面板已调成最实（磨玻璃最浓）。",
        100 => "面板已调成最透（磨玻璃最淡）。",
        _ => $"面板透明度已设为 {value}%。"
      },
      refreshLibrary: false);
  }

  private Task RestoreAsync() => RunOperationAsync(
    "正在恢复 Codex 官方外观…",
    () => _service.RestoreAsync(_lifetime.Token),
    "已恢复 Codex 官方外观。可从管理器重新应用个性化外观。");

  private static string WallpaperPlaybackLabel(bool paused) => paused ? "继续播放壁纸" : "暂停壁纸";

  private Task ToggleWallpaperPlaybackAsync()
  {
    var (paused, _) = _service.GetPlaybackPreferences();
    return RunOperationAsync(
      paused ? "正在继续播放壁纸…" : "正在暂停壁纸…",
      () => _service.SetPlaybackAsync(paused ? "resume" : "pause", _lifetime.Token),
      paused ? "壁纸已继续播放。" : "壁纸已暂停。");
  }

  private void SelectCenterPage(Control target, ActionButton selected)
  {
    if (selected != _localLibraryButton && _localLibraryButton.StudioSelected && _libraryDirty)
      _libraryLoad?.Cancel();
    foreach (Control page in target.Parent!.Controls) page.Visible = ReferenceEquals(page, target);
    _wallpaperEngineButton.StudioSelected = ReferenceEquals(selected, _wallpaperEngineButton);
    _favoritesButton.StudioSelected = ReferenceEquals(selected, _favoritesButton);
    _localLibraryButton.StudioSelected = ReferenceEquals(selected, _localLibraryButton);
    _themesButton.StudioSelected = ReferenceEquals(selected, _themesButton);
  }

  private void ShowWallpaperEngine(bool favorites = false)
  {
    if (_embeddedGallery is { } gallery)
    {
      var switched = favorites ? !_favoritesButton.StudioSelected : !_wallpaperEngineButton.StudioSelected;
      SelectCenterPage(gallery, favorites ? _favoritesButton : _wallpaperEngineButton);
      UpdatePlaylistStatus();
      var previewInCollection = _gallerySelection is { } selection &&
        (favorites ? _rotation.IsFavorite(selection.Id) : selection.Source != "manager-local");
      if (switched && !previewInCollection) ClearPreview("选择一张壁纸");
      gallery.SetFavoritesView(favorites);
      gallery.SyncActiveWallpaper(reveal: true, refreshPreview: switched && !previewInCollection);
      return;
    }
    using var dialog = new WallpaperEngineDialog(_service, _rotation, _lifetime.Token) { Icon = _appIcon };
    dialog.ShowDialog(this);
    if (dialog.LastApplied is { } wallpaper)
    {
      RefreshStatus();
      ShowMessage(wallpaper.ApplyMode == "preview"
        ? $"已应用静态预览：{wallpaper.Title}"
        : $"已应用：{wallpaper.Title}", false);
    }
  }

  private async Task PreviewGalleryWallpaperAsync(WallpaperEngineGalleryItem item)
  {
    CancelSelectionPreview();
    _gallerySelection = item;
    _framingReady = false;
    _draftFraming = _service.GetActiveWallpaperFraming();
    var selection = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = selection.Token;
    _selectionLoad = selection;
    _selectionTitle.Text = item.Title;
    _selectionMeta.Text = item.ApplyMode == "scene-live" ? "场景 · 实时播放中"
      : item.ScenePath is not null ? "场景 · 封面预览" : item.TypeLabel;
    if (!_preview.HasMedia) _preview.ShowStatus("正在读取预览…");
    UpdateCropTools();
    try
    {
      if (item.ApplyMode is "video" or "reference" &&
        WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.ApplyPath,
          item.ApplyMode == "reference" ? WallpaperEngineReferenceCatalog.MaxWorkshopVideoBytes : 128 * 1024 * 1024) is { } video)
      {
        _preview.ShowVideo(video);
        return;
      }
      await RestoreGalleryImageAsync(item, token);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      if (!IsDisposed && !token.IsCancellationRequested) _preview.ShowStatus("当前无法加载预览");
    }
  }

  private async Task RestoreGalleryImageAsync(WallpaperEngineGalleryItem item, CancellationToken token)
  {
    try
    {
      var status = _service.GetStatus();
      var applied = _rotation.ResolveCurrent(status)?.Id == item.Id ? _service.GetActivePreviewImage(status) : null;
      var bitmap = await Task.Run(() => DecodeGalleryPreview(item, applied), token);
      if (IsDisposed || token.IsCancellationRequested) return;
      if (bitmap is null) _preview.ShowStatus("此壁纸没有可读取的封面");
      else _preview.ShowImage(bitmap, () => _ = RestoreGalleryImageAsync(item, token));
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      if (!IsDisposed && !token.IsCancellationRequested) _preview.ShowStatus("当前无法加载预览");
    }
  }

  private static BitmapSource? DecodeGalleryPreview(WallpaperEngineGalleryItem item, string? applied)
  {
    const int maxImageBytes = 10 * 1024 * 1024;
    if (applied is not null && File.Exists(applied))
    {
      try { return WallpaperMediaView.DecodeImage(applied); }
      catch (Exception error) when (error is IOException or NotSupportedException or System.Runtime.InteropServices.COMException)
      {
        // The active frame may have changed while the preview was scheduled.
      }
    }
    var preferred = item.ApplyMode is "image" or "preview" or "animated-preview" ? item.ApplyPath : item.PreviewPath;
    var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, preferred, maxImageBytes);
    if (path is null) return null;
    try { return WallpaperMediaView.DecodeImage(path); }
    catch (Exception error) when (error is NotSupportedException or System.Runtime.InteropServices.COMException)
    {
      using var thumbnail = ShellThumbnail.Get(path, 1024, 768);
      return thumbnail is Bitmap image ? WallpaperMediaView.DecodeSceneFrame(image) : null;
    }
  }

  private async Task ImportWallpapersAsync()
  {
    if (!Directory.Exists(_settings.LibraryPath) && !await ChooseLibraryAsync()) return;
    var destinationFolder = _settings.LibraryPath;
    using var dialog = new OpenFileDialog
    {
      Title = "添加壁纸",
      Filter = "支持的壁纸|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.mp4;*.webm|" +
        "图片壁纸|*.png;*.jpg;*.jpeg;*.webp|动态壁纸|*.gif;*.mp4;*.webm",
      InitialDirectory = _settings.LibraryPath,
      Multiselect = true,
      CheckFileExists = true,
      RestoreDirectory = true,
    };
    if (dialog.ShowDialog(this) != DialogResult.OK)
    {
      return;
    }

    SetBusy(true);
    ShowMessage($"正在添加 {dialog.FileNames.Length} 个壁纸…", false);
    try
    {
      var added = 0;
      foreach (var source in dialog.FileNames)
      {
        _lifetime.Token.ThrowIfCancellationRequested();
        var sourcePath = Path.GetFullPath(source);
        if (!WallpaperCatalog.IsSupported(sourcePath))
        {
          throw new InvalidOperationException(
            $"不支持的壁纸格式：{Path.GetFileName(sourcePath)}");
        }
        if ((File.GetAttributes(sourcePath) & FileAttributes.ReparsePoint) != 0)
        {
          throw new InvalidOperationException(
            $"壁纸不能是符号链接或重解析点：{Path.GetFileName(sourcePath)}");
        }
        if (IsInsideDirectory(sourcePath, destinationFolder))
        {
          continue;
        }

        var destination = GetAvailableDestination(
          destinationFolder,
          Path.GetFileName(sourcePath));
        await using var input = new FileStream(
          sourcePath,
          FileMode.Open,
          FileAccess.Read,
          FileShare.Read,
          1024 * 1024,
          FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(
          destination,
          FileMode.CreateNew,
          FileAccess.Write,
          FileShare.None,
          1024 * 1024,
          FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, _lifetime.Token);
        await output.FlushAsync(_lifetime.Token);
        added++;
      }

      await ReloadLibraryAsync();
      ShowMessage(
        added == 0 ? "所选壁纸已在当前壁纸库中。" : $"已添加 {added} 个壁纸。",
        false);
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
    {
      // App shutdown owns cancellation.
    }
    catch (Exception exception)
    {
      await ReloadLibraryAsync();
      ShowError(exception);
    }
    finally
    {
      SetBusy(false);
    }
  }

  private void UpdateLibraryPathLabel()
  {
    var paths = new List<string>();
    if (!string.IsNullOrWhiteSpace(_settings.LibraryPath)) paths.Add("壁纸库 · " + CompactPath(_settings.LibraryPath));
    if (!string.IsNullOrWhiteSpace(_settings.WallpaperSourcePath)) paths.Add("来源 · " + CompactPath(_settings.WallpaperSourcePath));
    _libraryPathLabel.Text = paths.Count == 0 ? "尚未选择壁纸文件夹" : string.Join("　", paths);
    _toolTip.SetToolTip(_libraryPathLabel, string.Join(Environment.NewLine, paths));
  }

  private async Task<bool> ChooseLibraryAsync(bool source = false)
  {
    using var dialog = new FolderBrowserDialog
    {
      Description = source ? "选择本地壁纸来源（直接读取文件夹及子文件夹）" : "选择壁纸库位置（添加的文件将复制到这里）",
      SelectedPath = source ? _settings.WallpaperSourcePath ?? "" : _settings.LibraryPath,
      ShowNewFolderButton = !source,
      UseDescriptionForTitle = true,
    };
    return dialog.ShowDialog(this) == DialogResult.OK && await SetFolderAsync(dialog.SelectedPath, source);
  }

  private async Task<bool> SetFolderAsync(string path, bool source)
  {
    var previous = source ? _settings.WallpaperSourcePath : _settings.LibraryPath;
    if (source) _settings.WallpaperSourcePath = path;
    else _settings.LibraryPath = path;
    try { _settingsStore.Save(_settings); }
    catch (Exception error)
    {
      if (source) _settings.WallpaperSourcePath = previous;
      else _settings.LibraryPath = previous;
      ShowError(error);
      return false;
    }
    UpdateLibraryPathLabel();
    await ReloadLibraryAsync();
    return true;
  }

  private async Task OpenLibraryFolderAsync()
  {
    if (!Directory.Exists(_settings.LibraryPath) && !await ChooseLibraryAsync()) return;
    Process.Start(new ProcessStartInfo
    {
      FileName = "explorer.exe",
      UseShellExecute = true,
      ArgumentList = { _settings.LibraryPath },
    });
  }

  private async Task RunOperationAsync(
    string progress,
    Func<Task> operation,
    string success,
    bool refreshLibrary = false)
  {
    if (_busy)
    {
      return;
    }
    SetBusy(true);
    ShowMessage(progress, false);
    try
    {
      await operation();
      ShowMessage(success, false);
      RefreshStatus();
      if (refreshLibrary)
      {
        await ReloadLibraryAsync();
      }
    }
    catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
    {
      // App shutdown owns cancellation.
    }
    catch (OperationCanceledException exception)
    {
      ShowMessage(exception.Message, false);
    }
    catch (Exception exception)
    {
      ShowError(exception);
    }
    finally
    {
      SetBusy(false);
    }
  }

  private void UpdatePlaylistStatus()
  {
    var favorites = _favoritesButton.StudioSelected;
    var list = favorites ? _rotation.Favorites : _rotation.SelectedPlaylist;
    var running = favorites ? _rotation.FavoriteEnabled : _rotation.StandardEnabled;
    _playlistStatus.Text = list is null ? $"全部 · {(running ? "轮播中" : "轮播已关闭")}\r\n每 {_rotation.StandardMinutes} 分钟 · {(_rotation.StandardShuffle ? "随机播放" : "顺序播放")}"
      : $"{list.Name} · {(running ? "轮播中" : "轮播已关闭")}\r\n每 {list.IntervalMinutes} 分钟 · {(list.Shuffle ? "随机播放" : "顺序播放")}";
    _inspectPlaylist.Text = favorites ? "打开收藏轮播设置" : "管理播放列表";
  }

  private void RefreshStatus()
  {
    var status = _service.GetStatus();
    _trayIcon.Text = $"{DisplayName} · {status.Summary}";
    _pauseRequested = status.Paused;
    if (!Visible || WindowState == FormWindowState.Minimized) return;
    _refreshStudioSettings?.Invoke();
    _statusLabel.Text = $"{status.Summary}   ·   当前壁纸：{status.CurrentWallpaperLabel}";
    _toolTip.SetToolTip(_statusLabel, $"{status.Summary}；当前壁纸：{status.CurrentWallpaperLabel}");
    _statusDot.BackColor = status.Paused
      ? Warning
      : status.WatcherRunning
        ? Success
        : status.CodexRunning
          ? Accent
          : Warning;
    _pauseButton.Text = status.Paused ? "恢复皮肤" : "暂停皮肤";
    _pauseButton.Glyph = status.Paused ? ActionGlyph.Resume : ActionGlyph.Pause;
    _pauseButton.Enabled = !_busy && (status.WatcherRunning || status.Paused);
    var active = _rotation.ResolveCurrent(status);
    var favorite = _rotation.IsFavorite(active?.Id);
    _favoriteCurrent.Enabled = !_busy && active?.CanApply == true;
    _favoriteCurrent.StudioSelected = favorite;
    _favoriteCurrent.Glyph = favorite ? ActionGlyph.HeartFilled : ActionGlyph.Heart;
    _favoriteCurrent.Text = favorite ? "取消收藏当前壁纸" : "收藏当前壁纸";
    _favoriteCurrent.AccessibleName = _favoriteCurrent.Text;
    _toolTip.SetToolTip(_favoriteCurrent, _favoriteCurrent.Text);
    _toolTip.SetToolTip(_pauseButton, _pauseButton.Text);
    UpdatePlaylistStatus();
    if (!_revealSlider.Focused)
    {
      _revealSlider.Value = Math.Clamp(status.RevealPercent, 0, 100);
      UpdateRevealLabel();
    }
    if (!_panelSlider.Focused)
    {
      // A theme with no stored preference must not have its slider snapped back
      // to the default. status.PanelTransparencyPercent is null both before the
      // user touches the slider and right after a theme switch, so the old
      // "?? 30" reset undid every drag: the value returned to 30, which renders
      // at exactly the same alpha as the unset fallback, so the slider looked
      // dead. Only mirror a real stored value and otherwise leave the knob be.
      if (status.PanelTransparencyPercent is int storedPanelPercent)
      {
        _panelSlider.Value = Math.Clamp(storedPanelPercent, 0, 100);
      }
      UpdatePanelLabel(status.PanelTransparencyPercent is null);
    }
  }

  private void UpdateRevealLabel()
  {
    _revealLabel.Text = $"{_revealSlider.Value}%";
    var detail = _revealSlider.Value switch
    {
      0 => "0% · 纯色背景",
      100 => "100% · 原始壁纸",
      var value => $"{value}% · 壁纸透出"
    };
    _toolTip.SetToolTip(_revealLabel, detail);
  }

  private void UpdatePanelLabel(bool usingDefault = false)
  {
    _panelLabel.Text = usingDefault ? "默认" : $"{_panelSlider.Value}%";
    var detail = usingDefault ? "默认磨玻璃" : _panelSlider.Value switch
    {
      0 => "0% · 实色面板",
      100 => "100% · 最大透出",
      var value => $"{value}% · 面板透出"
    };
    _toolTip.SetToolTip(_panelLabel, detail);
  }

  private void SetBusy(bool busy)
  {
    _busy = busy;
    _startButton.Enabled = !busy;
    _importButton.Enabled = !busy;
    _restoreItem.Enabled = !busy;
    _themesButton.Enabled = !busy;
    _wallpaperEngineButton.Enabled = !busy;
    _localLibraryButton.Enabled = !busy;
    _favoritesButton.Enabled = !busy;
    if (busy) _favoriteCurrent.Enabled = false;
    UpdateCropTools();
    _revealSlider.Enabled = !busy;
    _panelSlider.Enabled = !busy;
    _searchBox.Enabled = !busy;
    UseWaitCursor = busy;
  }

  private void ShowMessage(string message, bool error)
  {
    _messageLabel.Text = message;
    _messageLabel.ForeColor = error ? StudioTheme.Current.Error : TextMuted;
    _toolTip.SetToolTip(_messageLabel, message);
    _messageLabel.Visible = true;
  }

  private void ShowError(Exception exception)
  {
    ShowMessage(exception.Message, true);
    if (!Visible || WindowState == FormWindowState.Minimized)
    {
      _trayIcon.ShowBalloonTip(3500, DisplayName, "操作未完成。打开管理器查看原因并重试。", ToolTipIcon.Warning);
    }
  }

  private NotifyIcon BuildTrayIcon()
  {
    var menu = new StudioMenu();
    var glyphColor = Color.Empty;
    var glyphDpi = 0;
    ToolStripItem AddItem(string label, ActionGlyph glyph, EventHandler onClick)
    {
      var item = menu.Items.Add(label, null, onClick);
      item.Tag = glyph;
      item.Disposed += (_, _) => item.Image?.Dispose();
      return item;
    }

    AddItem("打开壁纸管理器", ActionGlyph.Window, (_, _) => ShowManager());
    AddItem("启动 / 重新应用", ActionGlyph.Power, async (_, _) => await RunOperationAsync(
      "正在启动 Codex 动态壁纸…",
      () => _service.StartAsync(_lifetime.Token),
      "Codex 动态壁纸已启动。"));
    var playback = AddItem("暂停壁纸", ActionGlyph.Pause, async (_, _) => await ToggleWallpaperPlaybackAsync());
    var focus = AddItem("开启专注模式", ActionGlyph.Focus, async (_, _) =>
    {
      var (_, focused) = _service.GetPlaybackPreferences();
      await RunOperationAsync(
        "正在保存专注模式…",
        () => _service.SetPlaybackAsync(focused ? "unfocus" : "focus", _lifetime.Token),
        focused ? "专注模式已关闭。" : "专注模式已开启。", refreshLibrary: false);
    });
    AddItem("恢复官方外观", ActionGlyph.Reset, async (_, _) => await RestoreAsync());
    AddItem("退出受管环境（重启受管 Codex）", ActionGlyph.Close, async (_, _) =>
    {
      if (MessageBox.Show("这会关闭受管 Codex 窗口，再以官方方式打开。请先保存输入并确保任务已结束。是否继续？",
          "退出受管环境", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
          MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
      await RunOperationAsync("正在退出受管环境…", () => _service.ExitManagedSessionAsync(_lifetime.Token),
        "已退出受管环境。", refreshLibrary: false);
    });
    menu.Opening += (_, _) =>
    {
      var ink = SystemInformation.HighContrast ? SystemColors.MenuText : TextPrimary;
      if (glyphColor != ink || glyphDpi != DeviceDpi)
      {
        glyphColor = ink;
        glyphDpi = DeviceDpi;
        foreach (ToolStripItem item in menu.Items)
        {
          if (item.Tag is not ActionGlyph glyph) continue;
          var old = item.Image;
          item.Image = ActionButton.DrawGlyph(glyph, ink, glyphDpi);
          old?.Dispose();
        }
      }
      var (paused, focused) = _service.GetPlaybackPreferences();
      playback.Text = WallpaperPlaybackLabel(paused);
      playback.Enabled = focus.Enabled = !_busy;
      focus.Text = focused ? "退出专注模式" : "开启专注模式";
    };
    menu.Items.Add(new ToolStripSeparator());
    AddItem("退出管理器", ActionGlyph.Close, (_, _) =>
    {
      _allowExit = true;
      Application.Exit();
    });
    var tray = new NotifyIcon
    {
      Text = DisplayName,
      ContextMenuStrip = menu,
    };
    tray.DoubleClick += (_, _) => ShowManager();
    return tray;
  }

  private void CenterInWorkingArea(Rectangle area, Size requested)
  {
    var size = new Size(Math.Min(requested.Width, area.Width), Math.Min(requested.Height, area.Height));
    Bounds = new Rectangle(area.Left + (area.Width - size.Width) / 2,
      area.Top + (area.Height - size.Height) / 2, size.Width, size.Height);
  }

  private void ShowManager()
  {
    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
    if (WindowState == FormWindowState.Normal)
    {
      // Hide keeps the original bounds. Only reposition if the work area changed.
      var area = Screen.FromRectangle(Bounds).WorkingArea;
      if (!area.Contains(Bounds))
      {
        MinimumSize = ManagerLayout.WindowSizes(area.Size, DeviceDpi).Minimum;
        var width = Math.Min(Width, area.Width);
        var height = Math.Min(Height, area.Height);
        Bounds = new Rectangle(Math.Clamp(Left, area.Left, area.Right - width),
          Math.Clamp(Top, area.Top, area.Bottom - height), width, height);
      }
    }
    Show();
    Activate();
    BringToFront();
  }

  internal void OpenManagedCodex()
  {
    ShowManager();
    if (!_busy) _startButton.PerformClick();
  }

  private bool _previewSuspended;

  private void UpdatePreviewPlayback()
  {
    if (_disposed) return;
    var suspend = !Visible || WindowState == FormWindowState.Minimized;
    if (suspend == _previewSuspended) return;
    _previewSuspended = suspend;
    if (suspend)
    {
      _preview.PauseVideo();
      if (_libraryDirty) _libraryLoad?.Cancel();
    }
    else
    {
      _preview.ResumeVideo();
      if (_libraryDirty && _localLibraryButton.StudioSelected) _ = ReloadLibraryAsync();
    }
    QueueThumbnails();
  }

  private bool CanExitForUninstall() => !_busy && !_editingCrop;

  private bool TryExitForUninstall()
  {
    if (_busy || _editingCrop) return false;
    _allowExit = true;
    BeginInvoke((Action)Close);
    return true;
  }

  private void OnFormClosing(object? sender, FormClosingEventArgs args)
  {
    if (_allowExit || args.CloseReason == CloseReason.WindowsShutDown)
    {
      return;
    }
    args.Cancel = true;
    Hide();
    // The tray keeps rotation available after the window closes.
  }

  private void ClearLibraryCards()
  {
    _selectedWallpaper = null;
    _selectedCard = null;
    if (_localLibraryButton.StudioSelected) ClearPreview("选择一张本地壁纸");
    for (var index = _libraryGrid.Controls.Count - 1; index >= 0; index--)
    {
      var control = _libraryGrid.Controls[index];
      foreach (var image in control.Controls.OfType<PictureBox>())
      {
        image.Image?.Dispose();
      }
      control.Dispose();
    }
  }

  private void ClearPreview(string title)
  {
    CancelSelectionPreview();
    _gallerySelection = null;
    SetCropEditing(false);
    _framingReady = false;
    _savedFraming = _draftFraming = WallpaperFraming.Default;
    _selectionTitle.Text = title;
    _selectionMeta.Text = string.Empty;
    _toolTip.SetToolTip(_selectionTitle, null);
    _toolTip.SetToolTip(_selectionMeta, null);
    _preview.ShowStatus("选择壁纸查看预览");
    UpdateCropTools();
  }

  private void LayoutLibraryCards()
  {
    var dpi = _libraryGrid.DeviceDpi;
    var scrollbarWidth = SystemInformation.VerticalScrollBarWidth;
    if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
    {
      scrollbarWidth = Math.Max(scrollbarWidth, GetSystemMetricsForDpi(2, (uint)dpi)); // SM_CXVSCROLL
    }
    var layout = ManagerLayout.ArrangeWallpapers(
      _libraryGrid.Width, _libraryGrid.Height, _libraryGrid.Controls.Count, dpi, scrollbarWidth);
    var scrollOffset = _libraryGrid.AutoScrollPosition;
    _libraryGrid.SuspendLayout();
    try
    {
      for (var index = 0; index < _libraryGrid.Controls.Count; index++)
      {
        var bounds = layout.CardBounds(index);
        bounds.Offset(scrollOffset);
        var card = _libraryGrid.Controls[index];
        if (card.Bounds != bounds) card.Bounds = bounds;
      }
      _libraryGrid.AutoScrollMinSize = new Size(0, layout.ContentHeight);
    }
    finally
    {
      _libraryGrid.ResumeLayout(true);
    }
  }

  private static int ScalePx(int value, float scale) => (int)MathF.Round(value * scale);

  private static void EnableDoubleBuffering(Control control)
  {
    typeof(Control)
      .GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
      ?.SetValue(control, true);
  }

  private static void ConfigureButton(ActionButton button, string text, bool primary) =>
    StudioTheme.Current.StyleButton(button, text, primary);

  private static Label CreateLabel(string text, float size, FontStyle style, Color color) => new()
  {
    Text = text,
    Font = StudioTypography.For(size, style),
    ForeColor = color,
    BackColor = Color.Transparent,
  };

  private static string CompactPath(string path)
  {
    var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    return path.StartsWith(desktop, StringComparison.OrdinalIgnoreCase)
      ? "桌面" + path[desktop.Length..]
      : path;
  }

  private static bool IsInsideDirectory(string path, string directory)
  {
    var relative = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(path));
    return !Path.IsPathRooted(relative) &&
      !relative.Equals("..", StringComparison.Ordinal) &&
      !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
  }

  private static string GetAvailableDestination(string directory, string fileName)
  {
    var destination = Path.Combine(directory, fileName);
    if (!File.Exists(destination))
    {
      return destination;
    }

    var stem = Path.GetFileNameWithoutExtension(fileName);
    var extension = Path.GetExtension(fileName);
    for (var index = 2; index < 10_000; index++)
    {
      destination = Path.Combine(directory, $"{stem} ({index}){extension}");
      if (!File.Exists(destination))
      {
        return destination;
      }
    }
    throw new IOException($"无法为壁纸生成可用文件名：{fileName}");
  }

  private static Icon LoadBrandIcon(int size)
  {
    using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("CodexDreamSkin.Brand.ico")
      ?? throw new InvalidOperationException("缺少 Codex 动态壁纸图标。");
    return new Icon(stream, size, size);
  }

  [DllImport("user32.dll", ExactSpelling = true)]
  private static extern int GetSystemMetricsForDpi(int index, uint dpi);

}
