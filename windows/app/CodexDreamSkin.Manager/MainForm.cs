using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm : Form
{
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
  private readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 68 };
  private readonly System.Windows.Forms.Timer _resizeTimer = new() { Interval = 16 };
  private readonly NotifyIcon _trayIcon;
  private readonly Icon _appIcon;
  private readonly CodexSkinStudio.StudioTrayGlyph _trayGlyph;
  private readonly ToolTip _toolTip = new();
  private readonly StudioThemeSwitch _themeSwitch = new();
  private Action? _refreshStudioSettings;
  private Action<Dictionary<string, int>, bool>? _receiveStudioSettings;
  private bool _statusRequested, _readingStatus, _windowSuspended = true;
  private DreamSkinStatus? _lastStatus;
  private bool _pictureSelected;
  private bool _hasCropDraft;
  private readonly StudioSwatches _swatches = new();
  private readonly ActionButton _pickColor = new(ActionGlyph.Eyedropper);

  private readonly StudioTextField _searchBox = new();
  private readonly Label _librarySummary = new();
  private readonly Label _statusLabel = new();
  private readonly Panel _statusDot = new();
  private readonly ActionButton _startButton = new(ActionGlyph.Power);
  private readonly System.Windows.Forms.Timer _launchPulse = new() { Interval = 33 };
  private string? _launchProgress;
  private bool _launchConfirmed;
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
  private readonly StudioReadout _revealLabel = new();
  private readonly StudioSlider _panelSlider = new();
  private readonly StudioReadout _panelLabel = new();
  private readonly Label _selectionTitle = new();
  private readonly Label _selectionMeta = new();
  private readonly StudioPreviewFeedback _feedback = new();
  private bool _connectionIssue;
  private readonly ActionButton _transport = new(ActionGlyph.Pause);
  private readonly ActionButton _inspectPlaylist = new(ActionGlyph.Playlist);
  private readonly Label _libraryPathLabel = new();
  private readonly ToolStripMenuItem _autoStartItem = new("开机启动管理器");
  private readonly ToolStripMenuItem _loginCodexItem = new("开机打开带皮肤的 Codex");
  private readonly bool _windowsLogin;
  private readonly bool _openCodexOnStart;
  private bool _openingCodex;
  private bool _loginHandled;
  private readonly WallpaperPreview _preview = new();
  private readonly StudioStage _previewSlot = new();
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
  private bool _layingOutPreview;
  private Action? _resizePanes;

  private WallpaperItem? _selectedWallpaper;
  private WallpaperEngineGalleryItem? _gallerySelection;
  private WallpaperEngineDialog? _embeddedGallery;
  private SavedThemesPage? _themesPage;
  private CancellationTokenSource? _libraryLoad;
  private bool _libraryDirty = true;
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
  private bool _allowExit, _startHidden;
  private bool _disposed;
  private bool _pauseRequested;

  public MainForm(DreamSkinService service, SettingsStore settingsStore, bool minimized, bool windowsLogin = false,
    bool openCodex = false)
  {
    _windowsLogin = windowsLogin;
    _openCodexOnStart = openCodex;
    _service = service;
    _settingsStore = settingsStore;
    _settings = settingsStore.Load();
    StudioTheme.Current = StudioTheme.Resolve(_settings.InterfaceTheme);
    _rotation = new WallpaperRotation(_service, _settingsStore, _settings, _catalog);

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
    _rotation.SwitchActivityChanged += OnWallpaperSwitchActivity;
    WireWorkbench();
    ApplyHighDpiScaling();
    var openingArea = (Screen.PrimaryScreen ?? Screen.FromControl(this)).WorkingArea;
    var (minimumSize, initialSize) = ManagerLayout.WindowSizes(openingArea.Size, DeviceDpi);
    MinimumSize = minimumSize;
    if (_settings.WindowWidth is >= 500 and <= 7680 && _settings.WindowHeight is >= 420 and <= 4320)
      initialSize = new Size(Math.Min(openingArea.Width, LogicalToDeviceUnits(_settings.WindowWidth)),
        Math.Min(openingArea.Height, LogicalToDeviceUnits(_settings.WindowHeight)));
    CenterInWorkingArea(openingArea, initialSize);
    DpiChanged += (_, e) =>
    {
      var area = Screen.FromRectangle(e.SuggestedRectangle).WorkingArea;
      // WinForms applies its own scale pass after raising DpiChanged. Assigning
      // a physical minimum inside that pass would scale the same value twice.
      var dpi = e.DeviceDpiNew;
      if (IsHandleCreated) BeginInvoke((Action)(() =>
      {
        if (_disposed || DeviceDpi != dpi) return;
        MinimumSize = ManagerLayout.WindowSizes(area.Size, dpi).Minimum;
        _resizePanes?.Invoke();
        if (_editingCrop || ComposeInline) UpdatePreviewTarget();
        else ResizePreview();
        if (_editingCrop || _focusPreview) RefinePreview();
      }));
    };
    _trayIcon = BuildTrayIcon();
    _trayGlyph = new CodexSkinStudio.StudioTrayGlyph(_trayIcon);
    _trayIcon.Visible = true;
    _statusTimer.Tick += (_, _) =>
    {
      if (_draggingWindow || !Visible || WindowState == FormWindowState.Minimized) return;
      RefreshStatus();
      if (Visible && _editingCrop)
      {
        UpdatePreviewTarget();
      }
    };
    Activated += (_, _) =>
    {
      if (_editingCrop || ComposeInline) UpdatePreviewTarget();
      if (_shown) RefreshStatus();
      _statusTimer.Interval = 6500;
      _usageTimer.Interval = 3200;
      _deactivatePreview.Stop();
      _inactivePreview = false;
      _preview.HoldVideo(_videoHeld);
    };
    _deactivatePreview.Tick += (_, _) =>
    {
      _deactivatePreview.Stop();
      if (_disposed || ContainsFocus || Form.ActiveForm == this) return;
      _inactivePreview = true;
      _preview.HoldVideo(true);
      StopSceneInspection();
    };
    Deactivate += (_, _) =>
    {
      if (_disposed) return;
      _preview.CancelColorPick();
      CompareOriginal(false);
      _statusTimer.Interval = 18000;
      _usageTimer.Interval = 12000;
      if (!_previewSuspended) _deactivatePreview.Start();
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
      if (_shown && WindowState == FormWindowState.Normal)
      {
        _settings.WindowWidth = (int)Math.Round(Width * 96d / DeviceDpi);
        _settings.WindowHeight = (int)Math.Round(Height * 96d / DeviceDpi);
        SaveLayoutLater();
      }
      _resizePanes?.Invoke();
      FlushResizeLayout();
    };

    _startHidden = minimized || openCodex;
    Shown += (_, _) => StartSession();
    VisibleChanged += (_, _) => UpdatePreviewPlayback();
    Resize += (_, _) => UpdatePreviewPlayback();
    FormClosing += OnFormClosing;
    Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
    Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnSystemPreferenceChanged;
  }

  protected override void SetVisibleCore(bool value)
  {
    if (value && _startHidden)
    {
      // Sign-in and direct Codex launches only need the tray and workspace
      // endpoints. The hidden form never raises Shown until Studio is opened.
      _startHidden = false;
      base.SetVisibleCore(false);
      BeginInvoke((Action)StartSession);
      return;
    }
    base.SetVisibleCore(value);
  }

  private void StartSession()
  {
    if (_disposed || _shown) return;
    _shown = true;
    _workspace ??= new WallpaperWorkspace(_service, _rotation,
      SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(), _lifetime.Token, ShowManager,
      OpenManagedCodex, HandleWindowsLogin, CanExitForUninstall, TryExitForUninstall);
    _rotation.ListsChanged += RefreshStatus;
    UpdatePreviewPlayback();
    RefreshStatus();
    if (Visible && WindowState != FormWindowState.Minimized) _statusTimer.Start();
    SyncUsage();
    StartReleaseChecks();
    _rotation.Restart();
    if (_windowsLogin) BeginInvoke((Action)HandleWindowsLogin);
    else if (_openCodexOnStart) BeginInvoke((Action)OpenManagedCodex);
    if (Visible) ShowLaunchGuide();
  }

  private async void HandleWindowsLogin()
  {
    if (_disposed || _loginHandled || !_settings.OpenCodexAtLogin) return;
    _loginHandled = true;
    var token = _lifetime.Token;
    try
    {
      // Login can race an existing tray instance or a manual launch.
      // Never open Studio's window, request a restart or override a live session.
      while (_busy && !_disposed) await Task.Delay(250, token);
      if (_disposed || !_settings.OpenCodexAtLogin) return;
      var status = await Task.Run(() => _service.GetStatus(), token);
      if (_disposed || _busy || _openingCodex || !_settings.OpenCodexAtLogin || status.SkinActive) return;
      await StartFromStudioAsync(allowClose: false);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception error) { if (!_disposed) ShowError(error); }
  }

  private void OnSystemPreferenceChanged(object? sender, EventArgs args)
  {
    if (_disposed || !IsHandleCreated || IsDisposed) return;
    try
    {
      BeginInvoke((Action)(() =>
      {
        if (_disposed) return;
        _trayGlyph.Refresh(systemChanged: true);
        if (_settings.InterfaceTheme == 0) ApplyInterfaceTheme();
      }));
    }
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
    PaintLaunchAction();
    if (_feedback.HasMessage) _feedback.ApplyTheme();
    next.StyleCaption(Handle, changeNativeMode);
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing && !_disposed)
    {
      _disposed = true;
      _lifetime.Cancel();
      if (_layoutSave.Enabled) SaveLayout();
      _layoutSave.Dispose();
      _launchPulse.Dispose();
      _messageExpiry.Dispose();
      _catalog.Dispose();
      _rotation.ListsChanged -= UpdateFavoriteAction;
      _rotation.ListsChanged -= _libraryGrid.Invalidate;
      _rotation.ListsChanged -= RefreshStatus;
      _rotation.WallpaperChanged -= OnApplied;
      _rotation.SwitchActivityChanged -= OnWallpaperSwitchActivity;
      _rotation.ConnectionFailed -= OnGalleryConnectionFailed;
      _releaseTimer.Dispose();
      if (_releaseClient.IsValueCreated) _releaseClient.Value.Dispose();
      Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
      Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnSystemPreferenceChanged;
      _libraryLoad?.Cancel();
      CancelSelectionPreview();
      _deactivatePreview.Dispose();
      _statusTimer.Dispose();
      _usageTimer.Dispose();
      _sampler = null;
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
    if (_preview.PickingColor)
    {
      if (_preview.HandlePickKey(keyData)) return true;
      if (keyData is not (Keys.ShiftKey | Keys.Shift)) _preview.CancelColorPick();
    }
    if (Control.FromHandle(message.HWnd) is TextBox { Parent: StudioReadout })
      return base.ProcessCmdKey(ref message, keyData);
    if (keyData == Keys.Escape && _editingCrop && !_busy && !_cropMode.DroppedDown)
    {
      EndCrop();
      return true;
    }
    if (_editingCrop)
    {
      if (!_busy && keyData == (Keys.Control | Keys.D0)) { _resetCrop.PerformClick(); return true; }
      if (!_busy && keyData == (Keys.Control | Keys.Enter)) { _applyButton.PerformClick(); return true; }
      if (_cropZoom.Enabled && keyData is Keys.Oemplus or Keys.Add or Keys.OemMinus or Keys.Subtract)
      {
        _cropZoom.Value = Math.Clamp(_cropZoom.Value + (keyData is Keys.Oemplus or Keys.Add ? 5 : -5), 100, 300);
        return true;
      }
      return base.ProcessCmdKey(ref message, keyData);
    }
    if (keyData == (Keys.Control | Keys.Z) && _hasCropDraft && !_busy && !_galleryApplying &&
        Control.FromHandle(message.HWnd) is not TextBoxBase)
    {
      RevertDraft();
      return true;
    }
    if (keyData == Keys.Escape && (_focusPreview || _singlePane && _narrowInspector)) { ReturnToLibrary(); return true; }
    if (keyData == Keys.F11) { ToggleLargePreview(); return true; }
    if (keyData == (Keys.Control | Keys.I)) { ToggleInspector(); return true; }
    if (keyData == (Keys.Control | Keys.O)) { _importButton.PerformClick(); return true; }
    if (keyData == (Keys.Control | Keys.F))
    {
      ReturnToLibrary();
      if (_localLibraryButton.StudioSelected) { _searchBox.Focus(); _searchBox.SelectAll(); }
      else { if (_themesButton.StudioSelected) ShowWallpaperEngine(); _embeddedGallery?.FocusSearch(); }
      return true;
    }
    if (keyData == Keys.F5 && !_busy)
    {
      if (_localLibraryButton.StudioSelected) _ = ReloadLibraryAsync(refresh: true);
      else if (_themesButton.StudioSelected) _ = _themesPage?.RefreshThemesAsync();
      else _embeddedGallery?.RefreshGallery();
      return true;
    }
    return base.ProcessCmdKey(ref message, keyData);
  }

  private void BuildLayout()
  {
    var toolbar = new TableLayoutPanel
    {
      ColumnCount = 3,
      RowCount = 1,
      Padding = Padding.Empty,
      BackColor = Canvas,
      AccessibleName = "Studio 工具栏",
    };
    toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 109));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
    toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 41));
    var status = new TableLayoutPanel
    {
      ColumnCount = 2,
      RowCount = 1,
      Padding = new Padding(14, 0, 12, 0),
      BackColor = Canvas,
    };
    // An implicit row keeps its scaled preferred height and can extend below
    // the caption. Match the fixed space and type metrics of the usage meter.
    status.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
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
    _statusLabel.Text = "正在读取状态";
    _statusLabel.Font = _usage.Font;
    _statusLabel.AutoEllipsis = true;
    _statusLabel.AccessibleName = "Codex 和动态壁纸运行状态";
    status.Controls.Add(_statusLabel, 1, 0);

    ConfigureButton(_startButton, "启动 Codex", true);
    _startButton.Font = StudioTypography.For(9.5f, FontStyle.Bold);
    _startButton.Size = new Size(150, 42);
    _startButton.Anchor = AnchorStyles.None;
    _startButton.AccessibleName = "启动或重新应用 Codex 动态壁纸";
    _startButton.Click += async (_, _) => await StartFromStudioAsync();
    _launchPulse.Tick += (_, _) =>
    {
      if (_launchProgress is not null) _startButton.StudioProgressAngle = (int)(Environment.TickCount64 % 900 * 360 / 900);
    };
    ConfigureButton(_importButton, "添加壁纸", false);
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
    ConfigureButton(_themesButton, "DreamSkin主题", false);
    ConfigureButton(_wallpaperEngineButton, "WE 壁纸", false);
    _wallpaperEngineButton.AccessibleName = "浏览并应用 Wallpaper Engine 壁纸";
    _wallpaperEngineButton.Click += (_, _) => ShowWallpaperEngine();
    _wallpaperEngineButton.StudioSelected = true;
    ConfigureButton(_favoritesButton, "我的收藏", false);
    _favoritesButton.AccessibleName = "查看收藏的壁纸";
    _favoritesButton.Click += (_, _) => ShowWallpaperEngine(favorites: true);

    void ToggleLogin(bool codex)
    {
      try
      {
        if (!AutoStartManager.TryReadEnabled(out var enabled))
          throw new InvalidOperationException("无法读取 Windows 启动项。请稍后重试。");
        var current = LoginOptions.Read(_settings, enabled);
        var next = codex ? current with { Codex = !current.Codex } : current with { Tray = !current.Tray };
        LoginOptions.Apply(_settings, enabled, next, AutoStartManager.SetEnabled, _settingsStore.Save);
        _autoStartItem.Checked = next.Tray;
        _loginCodexItem.Checked = next.Codex;
        ShowMessage(next.Codex ? "登录 Windows 后将自动打开带皮肤的 Codex。" :
          next.Tray ? "登录后仅在托盘启动管理器。" : "已关闭开机启动。", false);
      }
      catch (Exception exception)
      {
        ShowError(exception);
      }
    }
    _autoStartItem.Click += (_, _) => ToggleLogin(false);
    _loginCodexItem.Click += (_, _) => ToggleLogin(true);
    var preview = BuildPreviewPanel();
    var library = BuildLibraryPanel();
    var center = new StudioSurface { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(7) };
    _embeddedGallery = new WallpaperEngineDialog(_service, _rotation, _lifetime.Token, embedded: true)
    {
      TopLevel = false,
      FormBorderStyle = FormBorderStyle.None,
      Dock = DockStyle.Fill,
    };
    _embeddedGallery.ExpandRequested += ToggleLargePreview;
    _embeddedGallery.ItemSelected += async item =>
    {
      if ((_wallpaperEngineButton.StudioSelected || _favoritesButton.StudioSelected) && !_disposed)
        await PreviewGalleryWallpaperAsync(item);
    };
    _embeddedGallery.ItemApplied += item =>
    {
      RefreshStatus();
      // The gallery already shows the full title. Keep confirmations on
      // the same line so long filenames don't move the selected artwork.
      ShowMessage(item.ApplyMode == "preview" ? "已应用静态预览" : "已应用", false);
    };
    var themes = _themesPage = new SavedThemesPage(_service, _lifetime.Token) { Dock = DockStyle.Fill, Visible = false };
    themes.ThemeSelected += async (item, reveal) =>
    {
      if (!_themesButton.StudioSelected || _editingCrop || _disposed) return;
      if (reveal && _singlePane) RevealInspector();
      if (_gallerySelection != item || !_framingReady && _selectionLoad is null)
        await PreviewGalleryWallpaperAsync(item);
    };
    themes.ThemeActivated += async () => await ApplySelectedAsync();
    themes.ThemesCleared += () =>
    {
      if (!_disposed && _themesButton.StudioSelected && !_editingCrop) ClearPreview("还没有已保存的主题");
    };
    themes.Failed += message => ShowMessage(message, true);
    _themesButton.Click += async (_, _) =>
    {
      ReturnToLibrary();
      if (_themesButton.StudioSelected) return;
      CancelSelectionPreview();
      _gallerySelection = null;
      _refreshSceneWidgets?.Invoke();
      _framingReady = false;
      ClearPreview("选择主题后可应用到 Codex");
      SelectCenterPage(themes, _themesButton);
      UpdatePlaylistStatus();
      await themes.RefreshThemesAsync(reuse: true);
    };
    center.Controls.Add(themes);
    center.Controls.Add(library);
    center.Controls.Add(_embeddedGallery);
    library.Hide();
    _embeddedGallery.SetSuspended(true);
    _embeddedGallery.Show();
    ConfigureButton(_localLibraryButton, "本地壁纸", false);
    _localLibraryButton.Click += async (_, _) =>
    {
      ReturnToLibrary();
      if (_localLibraryButton.StudioSelected) return;
      _gallerySelection = null;
      _refreshSceneWidgets?.Invoke();
      CancelSelectionPreview();
      SelectCenterPage(library, _localLibraryButton);
      UpdatePlaylistStatus();
      _framingReady = false;
      if (_selectedWallpaper is { } item)
        SelectWallpaper(item);
      else
        ClearPreview("选择一张本地壁纸");
      if (_libraryDirty) await ReloadLibraryAsync();
    };
    var libraryOptions = new ActionButton(ActionGlyph.MoreSettings);
    ConfigureButton(libraryOptions, "更多设置", false);
    _managementMenu.Items.Add("更换壁纸库", null, async (_, _) => await ChooseLibraryAsync()).Tag = ActionGlyph.ChangeLibrary;
    _managementMenu.Items.Add("打开壁纸库文件夹", null, async (_, _) => await OpenLibraryFolderAsync()).Tag = ActionGlyph.OpenFolder;
    _managementMenu.Opening += (_, _) =>
    {
      _autoStartItem.Enabled = AutoStartManager.TryReadEnabled(out var enabled);
      var options = LoginOptions.Read(_settings, enabled);
      _autoStartItem.Checked = options.Tray;
      _loginCodexItem.Enabled = _autoStartItem.Enabled;
      _loginCodexItem.Checked = options.Codex;
      _loginCodexItem.ToolTipText = "登录 Windows 后自动打开 Codex 并应用当前壁纸，Studio 留在托盘。";
      _autoStartItem.Text = _autoStartItem.Enabled ? "开机启动管理器" : "开机启动管理器不可用";
      _autoStartItem.ToolTipText = _autoStartItem.Enabled ? string.Empty : "Windows 限制了对启动项的读取。可以照常打开并使用 Studio。";
    };
    _managementMenu.Items.Add(_autoStartItem);
    _managementMenu.Items.Add(_loginCodexItem);
    AddCodexLaunchMenu();
    _managementMenu.Items.Add("检查 Studio 更新", null, (_, _) => ShowReleaseWindow()).Tag = ActionGlyph.Refresh;
    _managementMenu.Items.Add(new ToolStripSeparator());
    _managementMenu.Items.Add(_restoreItem);
    _autoStartItem.Tag = ActionGlyph.Window;
    _loginCodexItem.Tag = ActionGlyph.Power;
    _restoreItem.Tag = ActionGlyph.Reset;
    _restoreItem.Click += async (_, _) => await RestoreAsync();
    libraryOptions.AccessibleRole = AccessibleRole.ButtonDropDown;
    libraryOptions.Click += (_, _) => _managementMenu.Show(libraryOptions, new Point(0, libraryOptions.Height));
    var commands = new[] { _startButton, _pauseButton, _toggleInspector };
    ConfigureButton(_toggleInspector, "预览", false);
    _toggleInspector.StudioIconOnly = true;
    _toggleInspector.AccessibleName = "切换预览面板";
    _toggleInspector.Click += (_, _) => { if (_editingCrop && !_busy) EndCrop(); else ToggleInspector(); };
    for (var i = 0; i < commands.Length; i++)
    {
      var item = commands[i];
      item.Dock = DockStyle.Fill;
      item.Margin = i == 0 ? new Padding(1, 0, 6, 0) : new Padding(1, 0, 1, 0);
      if (i != 0)
      {
        item.BackColor = Canvas;
        item.ForeColor = TextMuted;
      }
      toolbar.Controls.Add(item, i, 0);
    }
    foreach (var button in commands) _toolTip.SetToolTip(button, button.AccessibleName ?? button.Text);
    ConfigureReleaseButton(toolbar);
    var rail = new Panel { BackColor = Canvas, Margin = Padding.Empty, AccessibleName = "工作台导航" };
    EnableDoubleBuffering(rail);
    var sources = CreateLabel("壁纸来源", 9.1f, FontStyle.Bold, TextMuted);
    sources.TextAlign = ContentAlignment.MiddleLeft;
    var collapse = new ActionButton(ActionGlyph.Sidebar);
    ConfigureButton(collapse, "收起侧栏", false);
    collapse.StudioIconOnly = true; collapse.BackColor = Canvas; collapse.ForeColor = TextMuted;
    collapse.Click += (_, _) =>
    {
      _settings.CompactNavigation = !_settings.CompactNavigation;
      _resizePanes?.Invoke();
      SaveLayoutLater();
    };
    rail.Controls.AddRange([sources, collapse, _currentTile]);
    _currentTile.Click += (_, _) => LocateActive();
    _toolTip.SetToolTip(_currentTile, "在图库中定位当前壁纸");
    var navigation = new[] { _wallpaperEngineButton, _favoritesButton, _localLibraryButton, _themesButton, libraryOptions };
    foreach (var item in navigation)
    {
      item.StudioNavigation = true;
      item.AccessibleName ??= item.Text;
      item.FlatAppearance.BorderSize = 0;
      item.BackColor = Canvas;
      _toolTip.SetToolTip(item, item.Text);
      rail.Controls.Add(item);
    }
    _importButton.ForeColor = Accent;
    _importButton.BackColor = Surface;
    _importButton.FlatAppearance.MouseOverBackColor = StudioTheme.Current.Selection;
    _importButton.FlatAppearance.BorderSize = 1;
    _toolTip.SetToolTip(_importButton, "添加图片或视频  Ctrl+O");
    rail.Controls.Add(_importButton);
    _themeSwitch.ToneChanged += PaintInterfaceTheme;
    _themeSwitch.SelectionRequested += SelectInterfaceTheme;
    _themeSwitch.SetAppearance(_settings.InterfaceTheme, StudioTheme.Current.IsDark, animate: false);
    rail.Controls.Add(_themeSwitch);

    var rootPane = new Panel
    {
      Dock = DockStyle.Fill,
      BackColor = Canvas,
      AccessibleName = "壁纸工作台",
      Margin = Padding.Empty,
    };
    var divider = new StudioPaneDivider { BackColor = Canvas };
    _toolTip.SetToolTip(divider, "拖动调整预览宽度，双击恢复默认");
    center.Dock = preview.Dock = DockStyle.None;
    rootPane.Controls.AddRange([rail, center, divider, preview]);
    EnableDoubleBuffering(rootPane);
    int initialInspectorWidth = 0;
    (int Dpi, int Width, int Height, int Requested, bool Collapsed, bool Hidden, bool Expanded, bool Editing, bool SinglePreview)? last = null;
    void ResizeSidePanes()
    {
      int dpi = rootPane.DeviceDpi;
      int Px(int value) => (int)Math.Round(value * dpi / 96d);
      int width = rootPane.ClientSize.Width;
      int height = rootPane.ClientSize.Height;
      if (width < Px(240) || height < Px(140)) return;
      var metrics = (dpi, width, height, _settings.PreviewWidth, _settings.CompactNavigation, _inspectorHidden, _focusPreview, _editingCrop, _narrowInspector);
      if (last == metrics) return;
      last = metrics;
      bool tight = height < Px(490);
      bool design = _editingCrop || _focusPreview;
      var bounds = ManagerLayout.ArrangeWorkspace(rootPane.ClientSize, dpi, _settings.PreviewWidth,
        _settings.CompactNavigation, _inspectorHidden, design, _narrowInspector);
      _singlePane = bounds.SinglePane;
      bool hideCenter = bounds.Gallery.IsEmpty;
      bool showPreview = !bounds.Preview.IsEmpty;
      bool narrow = bounds.CompactNavigation;
      int railWidth = bounds.Navigation.Width;
      int bodyHeight = bounds.Navigation.Height;
      _toggleInspector.Glyph = hideCenter ? ActionGlyph.Back : ActionGlyph.Window;
      _toggleInspector.StudioSelected = showPreview && !hideCenter;
      _toggleInspector.Enabled = !_editingCrop || !_busy;
      string tip = hideCenter ? "返回图库" : showPreview ? "收起预览面板" : "显示预览面板";
      if (_toggleInspector.Text != tip) { _toggleInspector.Text = tip; _toolTip.SetToolTip(_toggleInspector, tip + "  Ctrl+I"); }
      using var repaint = StudioRepaint.Begin(rootPane, _expandedLayout != design);
      rootPane.SuspendLayout();
      rail.SuspendLayout();
      try
      {
        rail.Visible = !design;
        if (!design)
        {
          rail.Bounds = bounds.Navigation;
          sources.Visible = !narrow;
          sources.SetBounds(Px(10), 0, Math.Max(1, railWidth - Px(46)), Px(32));
          bool canToggle = width >= Px(990);
          collapse.Visible = canToggle;
          collapse.SetBounds(narrow ? 0 : railWidth - Px(33), 0, narrow ? railWidth : Px(32), Px(31));
          var collapseLabel = narrow ? "展开侧栏" : "收起侧栏";
          if (collapse.AccessibleName != collapseLabel)
          {
            collapse.AccessibleName = collapseLabel;
            _toolTip.SetToolTip(collapse, collapseLabel);
          }
          int y = Px(narrow && !canToggle ? 1 : 37);
          int step = Px(tight ? 35 : 41);
          for (int i = 0; i < navigation.Length; i++)
          {
            var item = navigation[i];
            item.StudioIconOnly = narrow;
            if (item != libraryOptions) { item.SetBounds(0, y, railWidth, step - Px(3)); y += step; }
          }
          _importButton.StudioIconOnly = narrow;
          _importButton.SetBounds(0, y + Px(tight ? 3 : 12), railWidth, step - Px(2));
          _themeSwitch.Vertical = narrow;
          int themeHeight = Px(narrow ? (tight ? 87 : 110) : 36);
          int bottom = bodyHeight - themeHeight;
          _themeSwitch.SetBounds(0, bottom, railWidth, themeHeight);
          libraryOptions.SetBounds(0, bottom - step - Px(5), railWidth, step - Px(2));
          int cardHeight = Px(narrow ? 40 : 96);
          int top = libraryOptions.Top - cardHeight - Px(10);
          _currentTile.Visible = top >= _importButton.Bottom + Px(12);
          _currentTile.SetBounds(0, top, railWidth, cardHeight);
        }
        center.Visible = !hideCenter;
        if (!hideCenter) center.Bounds = bounds.Gallery;
        divider.Visible = !bounds.Divider.IsEmpty;
        if (!bounds.Divider.IsEmpty) divider.Bounds = bounds.Divider;
        // Commit each pane at its final size. Let a hidden inspector keep its
        // last width, so re-opening it never reflows all settings twice.
        if (showPreview)
        {
          bool unchanged = preview.Bounds == bounds.Preview;
          preview.Bounds = bounds.Preview;
          if (unchanged) ResizePreview();
        }
        preview.Visible = showPreview;
        _focusButton.Glyph = _focusPreview ? ActionGlyph.Contract : hideCenter ? ActionGlyph.Back : ActionGlyph.Expand;
        string focusTip = _focusPreview ? "缩小预览" : hideCenter ? "返回图库" : "放大预览";
        if (_focusButton.AccessibleName != focusTip)
        {
          _focusButton.AccessibleName = _focusButton.Text = focusTip;
          _toolTip.SetToolTip(_focusButton, focusTip + "  F11");
        }
        _focusButton.Visible = !_editingCrop;
        UpdatePreviewPlayback();
      }
      finally { rail.ResumeLayout(true); rootPane.ResumeLayout(true); }
    }
    void ChangeInspectorWidth(double pixels)
    {
      int dpi = rootPane.DeviceDpi;
      int limit = ManagerLayout.ArrangeWorkspace(rootPane.ClientSize, dpi, _settings.PreviewWidth,
        _settings.CompactNavigation, false, false, false).MaxInspector;
      int max = (int)Math.Round(limit * 96d / dpi);
      _settings.PreviewWidth = Math.Clamp((int)Math.Round(pixels * 96d / dpi), 262, Math.Max(262, max));
      ResizeSidePanes();
      SaveLayoutLater();
    }
    divider.DragStarted += () => initialInspectorWidth = preview.Width;
    divider.DragMoved += dx => ChangeInspectorWidth(initialInspectorWidth - dx);
    divider.StepRequested += delta => ChangeInspectorWidth(preview.Width + delta * rootPane.DeviceDpi / 96d);
    divider.ResetRequested += () => { _settings.PreviewWidth = 0; ResizeSidePanes(); SaveLayoutLater(); };
    _resizePanes = () => { last = null; ResizeSidePanes(); };
    rootPane.ClientSizeChanged += (_, _) => ResizeSidePanes();
    rootPane.DpiChangedAfterParent += (_, _) => BeginInvoke(_resizePanes);
    Controls.Add(rootPane);
    InstallStudioCaption(toolbar, status);
    BeginInvoke(_resizePanes);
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
    var panel = new Panel { Dock = DockStyle.Fill, BackColor = Surface, Padding = new Padding(10, 7, 10, 5) };
    var top = new Panel { Dock = DockStyle.Top, Height = 110, BackColor = Surface };
    var title = CreateLabel("本地壁纸", 14.5f, FontStyle.Bold, TextPrimary);
    title.TextAlign = ContentAlignment.MiddleLeft;
    _librarySummary.ForeColor = TextMuted;
    _librarySummary.TextAlign = ContentAlignment.MiddleLeft;
    _librarySummary.AutoEllipsis = true;
    _librarySummary.Text = "正在读取…";
    _libraryPathLabel.ForeColor = TextMuted;
    UpdateLibraryPathLabel();
    _libraryPathLabel.AutoEllipsis = true;
    _libraryPathLabel.AccessibleName = "当前壁纸库路径";
    var searchField = new StudioInput(_searchBox, ActionGlyph.Search);
    _searchBox.Hint = "搜索本地文件";
    _searchBox.AccessibleName = "搜索本地壁纸";
    _searchBox.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
    _searchBox.KeyDown += (_, e) =>
    {
      if (e.KeyCode is Keys.Down or Keys.Enter) { _libraryGrid.Focus(); _libraryGrid.SelectFirstIfNeeded(); }
      else if (e.KeyCode == Keys.Escape) _searchBox.Clear();
      else return;
      e.SuppressKeyPress = true;
    };
    var folders = new ActionButton(ActionGlyph.ChangeLibrary);
    ConfigureButton(folders, "选择文件夹", false);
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

    var view = new ActionButton(ActionGlyph.List) { StudioIconOnly = true };
    ConfigureButton(view, "切换视图", false);
    _toolTip.SetToolTip(view, "切换网格与列表");
    view.Click += (_, _) =>
    {
      _libraryGrid.SetMode(_libraryGrid.Mode == GalleryMode.Grid ? GalleryMode.List : GalleryMode.Grid, _libraryGrid.Density);
      view.Glyph = _libraryGrid.Mode == GalleryMode.List ? ActionGlyph.Grid : ActionGlyph.List;
    };
    _libraryGrid.AddLocator(LocateActive);
    var refresh = new ActionButton(ActionGlyph.Refresh) { StudioIconOnly = true };
    ConfigureButton(refresh, "刷新", false);
    refresh.Click += async (_, _) => await ReloadLibraryAsync(refresh: true);
    _toolTip.SetToolTip(refresh, "重新扫描本地文件  F5");
    top.Controls.AddRange([searchField, _librarySummary, folders, _libraryPathLabel, title, refresh, view]);
    top.Layout += (_, _) =>
    {
      int Px(int n) => (int)Math.Round(n * top.DeviceDpi / 96d);
      int w = top.ClientSize.Width;
      if (w <= 0) return;
      title.SetBounds(0, 0, Px(96), Px(35));
      _librarySummary.SetBounds(Px(97), Px(2), Math.Max(0, w - Px(220)), Px(34));
      refresh.SetBounds(w - Px(75), 0, Px(34), Px(34));
      view.SetBounds(w - Px(36), 0, Px(34), Px(34));
      int folderWidth = Px(w < Px(378) ? 36 : 116);
      folders.StudioIconOnly = folderWidth < Px(70);
      folders.SetBounds(w - folderWidth, Px(40), folderWidth, Px(35));
      searchField.SetBounds(0, Px(40), Math.Max(1, w - folderWidth - Px(7)), Px(35));
      _libraryPathLabel.SetBounds(Px(2), Px(79), w - Px(6), Px(25));
    };
    _libraryGrid.Dock = DockStyle.Fill;
    _libraryGrid.AccessibleName = "本地壁纸列表";
    _libraryGrid.ResolveFrame = _service.ReadGalleryStillAsync;
    _libraryGrid.SetMode(GalleryMode.Grid, _settings.GalleryDensity);
    _libraryGrid.ClickToApply = _settings.ApplyOnClick;
    _libraryGrid.DensityChanged += _ =>
      view.Glyph = _libraryGrid.Mode == GalleryMode.List ? ActionGlyph.Grid : ActionGlyph.List;
    _libraryGrid.IsFavorite = id => _rotation.IsFavorite(LocalFavoriteId(id));
    _libraryGrid.FavoriteToggled += entry => ToggleLocalFavorite(entry.Id);
    var menu = new StudioMenu();
    _libraryGrid.Disposed += (_, _) => menu.Dispose();
    _libraryGrid.ItemMenu += (entry, point) =>
    {
      while (menu.Items.Count > 0) menu.Items[0].Dispose();
      var id = LocalFavoriteId(entry.Id);
      var favorite = _rotation.IsFavorite(id);
      var expand = menu.Items.Add("放大预览", null, (_, _) => ToggleLargePreview());
      expand.Tag = ActionGlyph.Expand;
      ((ToolStripMenuItem)expand).ShortcutKeyDisplayString = "F11";
      var apply = menu.Items.Add("应用到 Codex", null, async (_, _) => await ApplySelectedAsync());
      apply.Tag = ActionGlyph.Window;
      apply.Enabled = !_busy;
      var heart = menu.Items.Add(favorite ? "取消收藏" : "收藏壁纸", null, (_, _) => ToggleLocalFavorite(entry.Id));
      heart.Tag = favorite ? ActionGlyph.HeartFilled : ActionGlyph.Heart;
      heart.Enabled = id is not null;
      menu.Show(_libraryGrid, point);
    };
    _libraryGrid.SelectionChanged += entry =>
    {
      if (_localItems.TryGetValue(entry.Id, out var item)) SelectWallpaper(item);
    };
    _libraryGrid.PreviewRequested += () => { if (_singlePane) RevealInspector(); };
    _libraryGrid.Activated += async entry =>
    {
      if (!_busy && _localItems.TryGetValue(entry.Id, out var item))
      {
        if (!ReferenceEquals(item, _selectedWallpaper)) SelectWallpaper(item);
        await ApplySelectedAsync();
      }
    };
    _libraryGrid.EmptyAction += () =>
    {
      if (_libraryGrid.LoadFailed) { _ = ReloadLibraryAsync(refresh: true); return; }
      _searchBox.Clear();
      _searchBox.Focus();
    };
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
      Padding = new Padding(14, 13, 14, 12),
    };
    var panel = new Panel { BackColor = Surface };
    EnableDoubleBuffering(_previewHeader);
    EnableDoubleBuffering(_previewActions);
    var settingsScroll = new StudioSettingsViewport
    {
      BackColor = Surface,
      AccessibleName = "工作台参数",
    };
    panel.HandleCreated += (_, _) => StudioTheme.Current.StyleNativeScroll(panel);
    _previewHeader.Height = 42;
    _previewHeading.Text = "预览";
    _previewHeading.Font = StudioTypography.For(13f, FontStyle.Bold);
    _previewHeading.ForeColor = TextPrimary;
    _previewHeading.TextAlign = ContentAlignment.MiddleLeft;
    _previewState.ForeColor = TextMuted;
    _previewState.Font = StudioTypography.For(8.9f, FontStyle.Regular);
    _previewState.TextAlign = ContentAlignment.MiddleLeft;
    _previewState.AutoEllipsis = true;
    ConfigureButton(_focusButton, "放大预览", false);
    _focusButton.StudioIconOnly = true;
    _focusButton.BackColor = Surface;
    _focusButton.ForeColor = TextMuted;
    ConfigureButton(_motionButton, "试播", false);
    _motionButton.ForeColor = Accent;
    _motionButton.BackColor = SurfaceRaised;
    _motionButton.Visible = false;
    _motionButton.Click += async (_, _) => await ToggleMotionAsync();
    CreateComparison();
    _previewHeader.Controls.AddRange([_previewHeading, _previewState, _motionButton, _compareButton, _focusButton]);
    _previewHeading.TextChanged += (_, _) => ResizePreview();
    _compareButton.VisibleChanged += (_, _) => ResizePreview();
    _motionButton.VisibleChanged += (_, _) => ResizePreview();
    _focusButton.VisibleChanged += (_, _) => ResizePreview();
    _previewHeader.VisibleChanged += (_, _) =>
    {
      ResizePreview();
      if (_shown && _previewHeader.Visible && !_settingsStore.LaunchGuideShown)
        BeginInvoke((Action)(() => ShowLaunchGuide()));
    };

    _preview.BackColor = Surface;
    _previewSlot.Height = 170;
    _previewSlot.Controls.Add(_preview);
    _swatches.TintChanged += color => _previewSlot.Tint = color;
    panel.Controls.Add(_previewSlot);
    _previewActionsSlot.Controls.Add(_previewActions);
    panel.Controls.Add(_previewActionsSlot);
    panel.Controls.SetChildIndex(_previewActionsSlot, 0);
    previewPane.Resize += (_, _) => RequestResizeLayout(preview: true);
    panel.DpiChangedAfterParent += (_, _) =>
    {
      if (_editingCrop) UpdatePreviewTarget();
      else RequestResizeLayout(preview: true);
    };
    _preview.MediaChanged += () =>
    {
      if (_editingCrop) RefreshNavigator(sourceChanged: true);
      UpdateCropTools();
      RequestResizeLayout(preview: true);
    };
    _preview.FramingDragged += framing =>
    {
      if (!_editingCrop || _busy) return;
      _draftFraming = framing.Normalize();
      _updatingCropTools = true;
      _cropZoom.Value = (int)Math.Round(_draftFraming.Zoom * 100);
      _updatingCropTools = false;
      _preview.SetFraming(_draftFraming, true);
      UpdateCropHint();
    };

    _selectionTitle.Dock = DockStyle.Top;
    _selectionTitle.Height = 32;
    _selectionTitle.Padding = new Padding(0, 8, 0, 0);
    _selectionTitle.Font = StudioTypography.For(12f, FontStyle.Bold);
    _selectionTitle.ForeColor = TextPrimary;
    _selectionTitle.UseMnemonic = false;
    _selectionMeta.UseMnemonic = false;
    _selectionTitle.Text = "请选择一张壁纸";
    _selectionTitle.AutoEllipsis = true;
    _selectionTitle.TextChanged += (_, _) => _toolTip.SetToolTip(_selectionTitle, _selectionTitle.Text);

    var metadata = new Panel { Dock = DockStyle.Top, BackColor = Surface, Height = 24 };
    ConfigureButton(_pickColor, "从壁纸取色", false);
    _pickColor.AccessibleName = "吸色笔 · 从壁纸取主题色";
    _pickColor.StudioIconOnly = true;
    _pickColor.BackColor = SurfaceRaised;
    _pickColor.ForeColor = Accent;
    _pickColor.Width = 29;
    _pickColor.Dock = DockStyle.Right;
    _pickColor.Visible = false;
    _toolTip.SetToolTip(_pickColor, "吸色笔 · 从壁纸中选取 Codex 主题色");
    _pickColor.Click += (_, _) => ToggleColorPick();
    _pickColor.Leave += (_, _) =>
    {
      if (_preview.PickingColor && !_disposed) BeginInvoke((Action)(() =>
      {
        if (!_disposed && !_preview.ContainsFocus && !_pickColor.Focused) _preview.CancelColorPick();
      }));
    };
    _swatches.Dock = DockStyle.Right;
    _swatches.Width = 105;
    _selectionMeta.Dock = DockStyle.Fill;
    metadata.Controls.AddRange([_selectionMeta, _pickColor, _swatches]);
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
    _applyButton.Click += async (_, _) =>
    {
      if (_galleryApplying && _gallerySelection is { } candidate && _embeddedGallery?.HasQueued(candidate) == true)
        _embeddedGallery.CancelWaiting();
      else if (OpenSelectedWithSkin) await StartFromStudioAsync();
      else await ApplySelectedAsync();
    };
    ConfigureButton(_favoriteCurrent, "收藏当前壁纸", false);
    _favoriteCurrent.Dock = DockStyle.Top;
    _favoriteCurrent.Height = 34;
    _favoriteCurrent.Enabled = false;
    _favoriteCurrent.Click += (_, _) =>
    {
      if (FavoriteTarget is not { CanApply: true } current) return;
      var enable = !_rotation.IsFavorite(current.Id);
      try
      {
        _rotation.SetFavorite(current.Id, enable);
        UpdateFavoriteAction();
      }
      catch (Exception error) { ShowError(error); }
    };
    var footer = _previewFooter = new TableLayoutPanel
    {
      Height = 43,
      ColumnCount = 2,
      RowCount = 1,
      BackColor = Surface,
      AccessibleName = "当前壁纸操作",
    };
    // Pin the row to its viewport. An implicit AutoSize row can retain a
    // button's previously scaled height after a DPI or canvas transition.
    footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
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
    _previewActions.Controls.AddRange([cropControls, metadata, _selectionTitle]);

    _revealSlider.Minimum = 0;
    _revealSlider.Maximum = 100;
    _revealSlider.Value = 100;
    _revealSlider.ResetValue = 100;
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
    _panelSlider.ResetValue = 30;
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
      AutoSize = true,
      AutoSizeMode = AutoSizeMode.GrowAndShrink,
      Dock = DockStyle.Top,
      BackColor = Surface,
      Padding = new Padding(0, 8, 0, 0),
    };
    var tabs = new TableLayoutPanel
    {
      Height = 44,
      ColumnCount = pages.Length,
      RowCount = 1,
      BackColor = Surface,
      AccessibleName = "壁纸设置分类",
    };
    EnableDoubleBuffering(tabs);
    EnableDoubleBuffering(settings);
    foreach (var child in pages) EnableDoubleBuffering(child);
    var offsets = new Dictionary<Control, int>();
    Control? activePage = null;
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
        // The outgoing radio button unchecks first. Keep its content in
        // place until the replacement is ready and commit the switch once.
        if (!tab.Checked || activePage == page) return;
        using var repaint = StudioRepaint.Begin(settingsScroll);
        settings.SuspendLayout();
        try
        {
          if (activePage is not null)
          {
            offsets[activePage] = settingsScroll.ScrollOffset;
            activePage.Visible = false;
          }
          activePage = page;
          page.Visible = true;
          _pictureSelected = ReferenceEquals(page, pages[1]);
        }
        finally { settings.ResumeLayout(true); }
        settingsScroll.RestoreScroll(offsets.GetValueOrDefault(page));
        // Changing tools must not remeasure or crop the source. Only a
        // framing gesture or an explicit request opens the output preview.
        if (!_pictureSelected && _showOutput) SetOutputPreview(false);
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
    settingsScroll.PrepareOnFirstShow(pages.Skip(1), _lifetime.Token);

    _feedback.Dismissed += DismissFeedback;
    previewPane.Controls.Add(panel);
    _previewHeader.Controls.Add(_feedback);
    _feedback.BringToFront();
    panel.Controls.Add(footer);
    previewPane.Controls.Add(_previewHeader);
    EnableDoubleBuffering(panel);
    UpdatePreviewTarget();
    UpdateCropTools();
    return previewPane;
  }

  private Control BuildCropTools()
  {
    ConfigureButton(_designButton, "放大取景", false);
    _designButton.AccessibleName = _designButton.Text;
    _designButton.Dock = DockStyle.Top;
    _designButton.Height = 34;
    _designButton.Margin = new Padding(0, 0, 0, 6);
    _designButton.Click += async (_, _) => await BeginCropAsync();

    _designTools.Dock = DockStyle.Top;
    _designTools.Height = 122;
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
    _cropHint.Height = 26;
    _cropHint.ForeColor = TextMuted;
    _cropHint.TextAlign = ContentAlignment.MiddleLeft;
    _cropZoom.Dock = DockStyle.Top;
    _cropZoom.TabIndex = 1;
    _cropZoom.Height = 25;
    _cropZoom.Minimum = 100;
    _cropZoom.ResetValue = 100;
    _toolTip.SetToolTip(_cropZoom, "双击恢复 100% · 按住 Shift 加方向键微调");
    _cropZoom.Maximum = 300;
    _cropZoom.SmallChange = 5;
    _cropZoom.LargeChange = 25;
    _cropZoom.AccessibleName = "缩放，100% 到 300%";
    _cropZoom.ValueChanged += (_, _) =>
    {
      if (!_updatingCropTools)
      {
        _draftFraming = _draftFraming with { Zoom = _cropZoom.Value / 100d };
        _preview.SetFraming(_draftFraming, _editingCrop);
        UpdateCropHint();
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
    CreatePrecisionTools();
    _cropActions = actions;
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
    if (_layingOutPreview || !preview) return;
    if (!_draggingWindow) { ResizePreview(); return; }
    _previewRelayout = true;
    if (!_resizeTimer.Enabled) _resizeTimer.Start();
  }

  private void FlushResizeLayout()
  {
    _resizeTimer.Stop();
    if (!_previewRelayout) return;
    _previewRelayout = false;
    ResizePreview();
  }

  private void ResizePreview()
  {
    if (_layingOutPreview || _previewFooter is null || _cropActions is null ||
        _previewSlot.Parent is not Panel { Parent: { } shell } panel || shell.ClientSize.Width <= 0)
    {
      return;
    }
    if (_appearanceControls.Length < 2) return;
    // All modes share one set of manual bounds. Switching between dock and
    // absolute positioning would resize each HWND at several stale sizes.
    _layingOutPreview = true;
    panel.SuspendLayout();
    try { ArrangePreview(panel, shell); }
    finally
    {
      panel.ResumeLayout(true);
      _layingOutPreview = false;
    }
  }

  private int ArrangePreviewHeader(int width, int dpi, bool compact)
  {
    var row = ManagerLayout.PreviewHeader(width, dpi, _editingCrop || _focusPreview,
      _focusButton.Visible, _compareButton.Visible, _motionButton.Visible);
    _previewHeading.Bounds = row.Title;
    if (_focusButton.Visible) _focusButton.Bounds = row.Focus;
    if (_compareButton.Visible)
    {
      _compareButton.StudioIconOnly = row.CompactCompare;
      _compareButton.Bounds = row.Compare;
    }
    if (_motionButton.Visible)
    {
      _motionButton.StudioIconOnly = row.CompactMotion;
      _motionButton.Bounds = row.Motion;
    }
    _previewState.Bounds = row.Status;
    var extra = _feedback.Arrange(row.Status, width, dpi, compact);
    _previewState.Visible = !_feedback.IsInline;
    return extra;
  }

  private void ArrangePreview(Panel panel, Control shell)
  {
    var dpi = shell.DeviceDpi;
    int Px(int value) => (int)Math.Round(value * dpi / 96d);
    bool shortWindow = shell.ClientSize.Height < Px(525);
    var headerHeight = Px(shortWindow ? 33 : 41);
    var insets = shell.Padding;
    int width = Math.Max(1, shell.ClientSize.Width - insets.Horizontal);
    headerHeight += ArrangePreviewHeader(width, dpi, shortWindow);
    int height = Math.Max(1, shell.ClientSize.Height - insets.Vertical - headerHeight);
    bool full = _editingCrop || _focusPreview;
    if (full && !_expandedLayout)
      foreach (var area in _appearanceControls) area.Visible = false;
    _previewHeader.SetBounds(insets.Left, insets.Top, width, headerHeight);
    panel.SetBounds(insets.Left, insets.Top + headerHeight, width, height);
    bool split = _singlePane && _narrowInspector && !_editingCrop && !_focusPreview &&
      width >= Px(465) && shell.Height < Px(645);
    if (_splitInspector && !split) LayoutSplitInspector(panel, false);
    if (_editingCrop || _focusPreview || _expandedLayout)
    {
      LayoutCanvas(panel);
      if (_editingCrop || _focusPreview) return;
    }
    if (split)
    {
      LayoutSplitInspector(panel, true);
      foreach (var area in _appearanceControls) area.Visible = true;
      return;
    }
    int footerHeight = Px(43);
    var size = new Size(width, Math.Max(1, height - footerHeight));
    var target = InspectorAspect;
    _selectionTitle.Height = Px(shortWindow ? 22 : 31);
    _selectionTitle.Padding = new Padding(0, Px(shortWindow ? 0 : 4), 0, 0);
    _selectionMeta.Parent!.Height = Px(shortWindow ? 19 : 24);
    // Keep a usable parameter viewport while reserving the preview's original aspect ratio.
    var reserved = _selectionTitle.Height + _selectionMeta.Height + Px(126);
    int previewLimit = Math.Max(Px(40), size.Height - reserved);
    if (shortWindow) previewLimit = Math.Min(previewLimit, Px(99));
    // Keep the same reserved stage for posters, decoded frames and all
    // three tool pages. Fit the actual canvas (including portrait/ultrawide)
    // inside that stage, without changing the dimensions of the tab strip.
    var slot = ManagerLayout.PreviewBounds(size, dpi, new Size(16, 9), maxHeight: previewLimit);
    var bounds = ManagerLayout.PreviewBounds(size, dpi, target, maxHeight: slot.Height);
    bounds.Y = Math.Max(0, (slot.Height - bounds.Height) / 2);
    var actionsHeight = _selectionTitle.Height + _selectionMeta.Parent.Height;
    int stage = Math.Max(1, slot.Height);
    int tab = Px(44), top = stage + actionsHeight;
    _previewSlot.SetBounds(0, 0, width, stage);
    if (!bounds.IsEmpty) _preview.Bounds = bounds;
    _previewActionsSlot.SetBounds(0, stage, width, actionsHeight);
    _previewActions.SetBounds(0, 0, width, actionsHeight);
    _previewFooter.SetBounds(0, size.Height, width, footerHeight);
    _appearanceControls[1].SetBounds(0, top, width, tab);
    _appearanceControls[0].SetBounds(0, top + tab, width, Math.Max(1, size.Height - top - tab));
    foreach (var area in _appearanceControls) area.Visible = true;
  }

  private async Task ReloadLibraryAsync(bool refresh = false)
  {
    _libraryLoad?.Cancel();
    _libraryLoad?.Dispose();
    _libraryLoad = null;
    _libraryDirty = true;
    if (!_localLibraryButton.StudioSelected || !Visible || WindowState == FormWindowState.Minimized)
    {
      if (refresh)
      {
        try { await _rotation.ReadLocalRowsAsync(_lifetime.Token, refresh: true); }
        catch (OperationCanceledException) when (_disposed) { }
        catch (Exception error) { if (!_disposed) ShowError(error); }
      }
      return;
    }
    _libraryLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = _libraryLoad.Token;
    _librarySummary.Text = "正在读取壁纸库…";
    if (_libraryGrid.ItemCount == 0) _libraryGrid.SetEmpty("正在读取壁纸…");
    try
    {
      var query = _searchBox.Text.Trim();
      var local = await _rotation.ReadLocalRowsAsync(token, refresh);
      token.ThrowIfCancellationRequested();
      var imports = _settings.WallpaperEngineImports.ToList();
      var results = await Task.Run(() =>
      {
        var imported = WallpaperEngineReferenceCatalog.ResolveAndPrune(imports, query, out var changed);
        IEnumerable<WallpaperRotation.LocalRow> selection = local;
        if (query.Length > 0)
          selection = selection.Where(row => WallpaperTitle.Matches(row.File.Name, query) ||
            row.File.Path.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        if (imported.Count > 0)
          selection = selection.Concat(imported.Select(file => new WallpaperRotation.LocalRow(file,
            WallpaperRotation.LocalGalleryItem(file) with
            {
              ScenePath = file.Kind == WallpaperKind.Scene ? file.Path : null,
              PreviewPath = WallpaperEngineReferenceCatalog.GetPreviewPath(file),
              Type = file.Kind switch
              { WallpaperKind.Scene => "scene", WallpaperKind.Video => "video", _ => "picture" }
            })))
            .OrderByDescending(row => row.File.LastWriteTime).ThenBy(row => row.File.Name, StringComparer.CurrentCultureIgnoreCase);
        var byId = new Dictionary<string, WallpaperItem>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<WallpaperEngineGalleryItem>();
        foreach (var row in selection)
        {
          token.ThrowIfCancellationRequested();
          if (byId.TryAdd(row.Entry.Id, row.File)) ordered.Add(row.Entry);
        }
        return (byId, ordered, changed);
      }, token);
      token.ThrowIfCancellationRequested();
      if (results.changed)
      {
        _settings.WallpaperEngineImports = imports;
        _settingsStore.Save(_settings);
      }
      var (map, rows, _) = results;
      _librarySummary.Text = rows.Count == 0 ? "暂无壁纸" : $"{rows.Count} 张";
      _localItems = map;
      _libraryGrid.ActiveId = LocalActiveId(_activeItem);
      _libraryGrid.LoadThumbnail = (entry, size) => entry.ScenePath is not null
        ? WallpaperEngineDialog.LoadCover(entry, size, _service)
        : map.TryGetValue(entry.Id, out var item) ? StudioGallery.LocalThumbnail(item, size) : null;
      _libraryGrid.SetEmpty(_searchBox.TextLength > 0 ? "没有匹配的本地壁纸" : "从左侧添加图片或视频，或选择已有文件夹。", _searchBox.TextLength > 0);
      _libraryGrid.SetItems(rows, resetScroll: _searchBox.TextLength > 0, refresh: refresh);
      if (_selectedWallpaper is { } previous && _localItems.TryGetValue(WallpaperRotation.MediaIdentity(previous.Path), out var selected))
      {
        _libraryGrid.SelectId(WallpaperRotation.MediaIdentity(selected.Path));
        if (selected != previous) SelectWallpaper(selected);
      }
      else if (_searchBox.TextLength == 0)
      {
        _selectedWallpaper = null;
        if (_localLibraryButton.StudioSelected) ClearPreview("选择一张本地壁纸");
      }
      _libraryDirty = false;
    }
    catch (OperationCanceledException)
    {
      // A newer search or folder selection owns the next render.
    }
    catch (Exception)
    {
      if (token.IsCancellationRequested || _disposed) return;
      _librarySummary.Text = _libraryGrid.ItemCount == 0 ? "读取失败" : "刷新失败，已保留上次的结果。";
      _libraryGrid.SetEmpty("无法读取本地壁纸，请检查文件夹是否可用。", retry: true);
    }
  }

  private void SelectWallpaper(WallpaperItem item)
  {
    if (_busy || (ReferenceEquals(_selectedWallpaper, item) && _framingReady && _localLibraryButton.StudioSelected)) return;
    // Imported shortcuts refer to a particular Workshop file. When that same
    // verified media is in the catalog, share its scene host, proxy and draft.
    if (ImportedGalleryItem(item) is { CanApply: true } imported)
    {
      _selectedWallpaper = item;
      UpdatePreviewTarget();
      _ = PreviewGalleryWallpaperAsync(imported);
      return;
    }
    CancelSelectionPreview();
    _gallerySelection = null;
    _refreshSceneWidgets?.Invoke();
    _swatches.Clear();
    SetCropEditing(false);
    StartFraming(item.Path);
    _selectedWallpaper = item;
    _selectionTitle.Text = item.Name;
    _selectionMeta.Text = $"{item.SourceLabel} · {item.Extension} · {item.SizeLabel}";
    _toolTip.SetToolTip(_selectionTitle, item.Name);
    _toolTip.SetToolTip(_selectionMeta, _selectionMeta.Text);
    UpdatePreviewTarget();
    UpdateCropTools();
    _selectionLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = _selectionLoad.Token;
    _ = LoadSelectionLookAsync(token);
    if (!_previewSuspended) _preview.BeginLoad(_libraryGrid.Poster(WallpaperRotation.MediaIdentity(item.Path)));
    _ = ShowPreviewAsync(item, token);
    _ = LoadWallpaperFramingAsync(item, token);
  }

  private async Task LoadWallpaperFramingAsync(WallpaperItem item, CancellationToken token)
  {
    try
    {
      var framing = await _service.GetWallpaperFramingAsync(item.Path, token);
      token.ThrowIfCancellationRequested();
      CompleteFraming(framing);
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
          var localPoster = _libraryGrid.Poster(WallpaperRotation.MediaIdentity(item.Path));
          if (localPoster is not null) _swatches.Sample(localPoster, token);
          else _ = SampleVideoPosterAsync(item.Path, token);
          break;
        case WallpaperKind.Scene:
          if (!_preview.DeferImage(() => RestoreScenePreview(item, token)))
          {
            _ = LoadSceneCoverAsync(item, token);
            await LoadScenePreviewAsync(item);
          }
          break;
        default:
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
    if (_disposed || token.IsCancellationRequested || _gallerySelection is not null || _selectedWallpaper != item) return;
    try
    {
      var generation = ++_previewGeneration;
      if (_preview.DeferImage(() => _ = RestoreLocalImageAsync(item, token))) return;
      var pixels = PreviewPixels;
      await _previewDecode.WaitAsync(token);
      BitmapSource image;
      try { image = await Task.Run(() => WallpaperMediaView.DecodeImage(item.Path, pixels), token); }
      finally { _previewDecode.Release(); }
      if (!IsDisposed && !token.IsCancellationRequested && generation == _previewGeneration)
      {
        _previewDetail = pixels;
        _preview.ShowImage(image, () => _ = RestoreLocalImageAsync(item, token));
        _swatches.Sample(image, token);
      }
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
    _previewDetail = 0;
    _previewGeneration++;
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
    if (!CanFrameSource || _editingCrop || _busy || _galleryApplying ||
        (_gallerySelection is null && _selectedWallpaper is null)) return;
    _beforeCrop = _draftFraming;
    _cropResetRequested = false;
    SetCropEditing(true);
    UpdatePreviewTarget();
    RefinePreview();
    UpdateCropTools();
    if (_gallerySelection is null && _selectedWallpaper is { Kind: WallpaperKind.Scene } item && !_preview.HasMedia)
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
    _preview.ShowStatus(cover is null ? _scenePreviewStatus : $"本地封面\n{_scenePreviewStatus}", cover,
      () => RestoreScenePreview(item, token), () => ReleaseScenePreview(item), preserveSize: _preview.HasMedia);
  }

  private WallpaperFraming _beforeCrop;

  private void EndCrop(bool applied = false)
  {
    if (!_editingCrop) return;
    SetCropEditing(false);
    _cropResetRequested = false;
    if (applied) _hasCropDraft = false;
    _draftFraming = applied ? _savedFraming : _beforeCrop;
    _refreshStudioSettings?.Invoke();
    if (_gallerySelection is null && _selectedWallpaper?.Kind == WallpaperKind.Scene && !_preview.HasMedia)
    {
      UpdateScenePlaceholder();
    }
    UpdateCropTools();
  }

  private void CancelSelectionPreview()
  {
    _preview.CancelColorPick();
    ParkFraming();
    _showOutput = false;
    CompareOriginal(false);
    ResetMotion();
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
      if (!editing) RefreshNavigator();
      DismissFeedback();
      _previewHeading.Text = editing ? "调整画面" : "当前壁纸";
      _resizePanes?.Invoke();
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
      _outputButton.StudioSelected = _showOutput;
      _outputButton.Enabled = CanFrameSource && _preview.HasMedia && !_busy;
      _designButton.Enabled = !_busy && !_galleryApplying && CanFrameSource &&
        (_preview.HasMedia || _gallerySelection is null && _selectedWallpaper?.Kind == WallpaperKind.Scene);
      _designTools.Visible = _editingCrop;
      _cropMode.SelectedIndex = contain ? 1 : 0;
      _cropMode.Enabled = canAdjust;
      _cropZoom.Value = contain ? 100 : (int)Math.Round(_draftFraming.Zoom * 100);
      _cropZoom.Enabled = canAdjust && !contain;
      _cropX.Enabled = _cropY.Enabled = _cropZoom.Enabled;
      _thirds.Enabled = canAdjust;
      _preview.SetGuides(_editingCrop && _thirds.Checked);
      _resetCrop.Enabled = canAdjust;
      _cancelCrop.Enabled = !_busy;
      _applyButton.Enabled = !_busy && (_localLibraryButton.StudioSelected
        ? _selectedWallpaper is not null && (!_editingCrop || canAdjust)
        : _gallerySelection?.CanApply == true);
      UpdateActionState();
      UpdateCropHint();
      _preview.SetFraming(_draftFraming, canAdjust, ComposeInline);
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
      var target = _usesScreenRatio ? "工作区" : "Codex";
      _cropHint.Text = _wideCanvas
        ? $"{target}    {_previewTarget.Width} × {_previewTarget.Height}"
        : _draftFraming.Mode == "contain" ? $"{target} · 完整显示"
        : $"{target}    {_cropZoom.Value}%     X  {_draftFraming.X:P0}     Y  {_draftFraming.Y:P0}";
      _updatingPosition = true;
      try
      {
        _cropX.Value = (int)Math.Round(_draftFraming.X * 100);
        _cropY.Value = (int)Math.Round(_draftFraming.Y * 100);
        _zoomReadout.Text = $"{_cropZoom.Value}%";
        _navigator.SetPosition(_previewTarget, _draftFraming, _preview.Mirrored);
      }
      finally { _updatingPosition = false; }
    }
  }

  private async Task ApplySelectedAsync()
  {
    if (_gallerySelection is { Source: "saved-theme" } theme)
    {
      var crop = _draftFraming.Normalize();
      var custom = (_editingCrop || _hasCropDraft) && (_cropResetRequested || crop != _savedFraming);
      SavedTheme? result = null;
      await RunOperationAsync("正在应用主题…", async () =>
      {
        result = custom ? await _service.ApplySavedThemeAsync(theme.Id, crop, _lifetime.Token)
          : await _service.ApplySavedThemeAsync(theme.Id, _lifetime.Token);
      }, "已应用主题", applying: true);
      if (result is not null && _gallerySelection == theme)
      {
        _savedFraming = _draftFraming = crop;
        _hasCropDraft = false;
        EndCrop(applied: true);
        UpdateActionState();
      }
      return;
    }
    if (_gallerySelection is { CanApply: true } galleryItem)
    {
      if (!_editingCrop && !_localLibraryButton.StudioSelected)
      {
        if (_embeddedGallery is not null) await _embeddedGallery.ActivateItemAsync(galleryItem);
        return;
      }
      var requested = _draftFraming.Normalize();
      var changed = (_editingCrop || _hasCropDraft) && (_cropResetRequested || requested != _savedFraming);
      WallpaperEngineGalleryItem? result = null;
      await RunOperationAsync(changed ? "正在应用取景…" : "正在应用壁纸…", async () =>
      {
        result = await _rotation.ApplyAsync(galleryItem, _lifetime.Token, changed ? requested : null);
        if (result is null) throw new InvalidOperationException("上一张壁纸还在切换，请稍后重试。");
      }, "已应用到 Codex", applying: true);
      if (result is not null && _gallerySelection?.Id == galleryItem.Id)
      {
        _savedFraming = _draftFraming = requested;
        _hasCropDraft = false;
        EndCrop(applied: true);
        UpdateActionState();
        if (result.ApplyMode == "preview" && galleryItem.ScenePath is not null)
          ShowMessage("实时场景未能启动，已应用静态封面。", false);
      }
      return;
    }
    if (!_localLibraryButton.StudioSelected || _selectedWallpaper is null) return;
    var item = _selectedWallpaper;
    var applyFraming = _editingCrop || _hasCropDraft;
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
      $"已应用：{item.Name}", applying: true);
    if (previewFallbackMessage is not null)
    {
      ShowMessage(previewFallbackMessage, false);
    }
    if (applied && applyFraming && ReferenceEquals(_selectedWallpaper, item))
    {
      _savedFraming = framing;
      _hasCropDraft = false;
      EndCrop(applied: true);
      UpdateActionState();
    }
  }

  private Task CommitRevealAsync() => _saveSetting!("set-reveal", _revealSlider.Value);
  private Task CommitPanelTransparencyAsync() => _saveSetting!("set-transparency", _panelSlider.Value);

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
      ReturnToLibrary();
      var switched = favorites ? !_favoritesButton.StudioSelected : !_wallpaperEngineButton.StudioSelected;
      var fromLocal = _localLibraryButton.StudioSelected;
      SelectCenterPage(gallery, favorites ? _favoritesButton : _wallpaperEngineButton);
      UpdatePlaylistStatus();
      var previewInCollection = !fromLocal && _gallerySelection is { Source: not "saved-theme" } selection &&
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

  private readonly SemaphoreSlim _previewDecode = new(2, 2);
  private int _previewGeneration;
  private int _previewDetail;
  private int PreviewPixels => Math.Clamp(_editingCrop || _focusPreview
    ? Math.Max(1920, Math.Max(ClientSize.Width, ClientSize.Height) * 2)
    : Math.Max(960, Math.Max(_preview.Width, _preview.Height) * 2), 960, 4096);

  private async Task PreviewGalleryWallpaperAsync(WallpaperEngineGalleryItem item)
  {
    if (_editingCrop) return;
    CancelSelectionPreview();
    _gallerySelection = item;
    _refreshSceneWidgets?.Invoke();
    _swatches.Clear();
    StartFraming(FramingKey(item));
    _previewDetail = 0;
    var selection = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
    var token = selection.Token;
    _selectionLoad = selection;
    _ = LoadSelectionLookAsync(token);
    _selectionTitle.Text = item.Title;
    _selectionMeta.Text = item.Source == "saved-theme" ? $"已保存主题 · {item.TypeLabel}" : !item.CanApply ? "素材不可用" :
      item.ScenePath is not null ? "实时场景 · 正在读取原画…" :
      item.PosterPath is not null ? $"{item.TypeLabel} · 文件较大，应用时仅使用封面" :
      item.ApplyMode == "preview" ? $"{item.TypeLabel} · 静态封面" : item.TypeLabel;
    var poster = _previewSuspended ? null : item.Source == "saved-theme"
      ? _themesPage?.Poster(item.Id) : _localLibraryButton.StudioSelected && _selectedWallpaper is { } local
        ? _libraryGrid.Poster(WallpaperRotation.MediaIdentity(local.Path)) : _embeddedGallery?.Poster(item.Id);
    _preview.BeginLoad(poster);
    UpdateCropTools();
    _refreshStudioSettings?.Invoke();
    try
    {
      if (item.ScenePath is null && item.ApplyMode is "video" or "reference")
      {
        // Rapid keyboard traversal must not open a decoder for each skipped row.
        await Task.Delay(75, token);
        var (video, proxy) = await Task.Run(() => _service.GetVideoPreview(item), token);
        token.ThrowIfCancellationRequested();
        if (video is null) { _preview.ShowStatus("视频文件不可用，请刷新壁纸库"); return; }
        _preview.ShowVideo(video, _focusPreview || _editingCrop ? null : proxy);
        if (poster is not null && !string.Equals(Path.GetExtension(item.PreviewPath), ".gif", StringComparison.OrdinalIgnoreCase))
          _swatches.Sample(poster, token);
        else _ = SampleGalleryPosterAsync(item, video, token);
      }
      else if (item.ScenePath is not null)
      {
        // The source and its settings are independent. Never block focus,
        // saving or video controls while a scene renderer is starting.
        _ = RestoreGalleryImageAsync(item, token);
      }
      else await RestoreGalleryImageAsync(item, token);
      token.ThrowIfCancellationRequested();
      var read = item.Source == "saved-theme"
        ? await _service.ReadSavedFramingAsync(item.Id, _themesPage?.Framing(item.Id) ?? WallpaperFraming.Default, token)
        : await _service.GetGalleryFramingAsync(item, token);
      if (read is { } crop && !token.IsCancellationRequested)
      {
        CompleteFraming(crop);
      }
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception) when (token.IsCancellationRequested || IsDisposed) { }
    catch (Exception)
    {
      if (!_preview.HasMedia) _preview.ShowStatus("当前无法加载预览");
      else _selectionMeta.Text = $"{item.TypeLabel} · 取景设置不可用";
    }
  }

  private async Task SampleGalleryPosterAsync(WallpaperEngineGalleryItem item, string video, CancellationToken token)
  {
    try
    {
      var poster = await Task.Run(() =>
      {
        if (string.Equals(Path.GetExtension(item.PreviewPath), ".gif", StringComparison.OrdinalIgnoreCase) &&
            WallpaperEngineReferenceCatalog.GetGalleryFile(item, item.PreviewPath, 10 * 1024 * 1024) is { } gif)
        {
          using var stream = File.OpenRead(gif);
          return StudioSwatches.GifSample(stream, token);
        }
        return DecodeGalleryPreview(item, null, 128);
      }, token);
      if (poster is not null && !token.IsCancellationRequested && !IsDisposed) _swatches.Sample(poster, token);
      else if (!token.IsCancellationRequested) await SampleVideoPosterAsync(video, token);
    }
    catch (Exception) when (!token.IsCancellationRequested) { await SampleVideoPosterAsync(video, token); }
    catch (Exception) when (token.IsCancellationRequested) { }
  }

  private async Task SampleVideoPosterAsync(string path, CancellationToken token)
  {
    try
    {
      var poster = await Task.Run(() =>
      {
        using var image = ShellThumbnail.Get(path, 512, 512);
        return image is Bitmap bitmap ? WallpaperMediaView.DecodeSceneFrame(bitmap) : null;
      }, token);
      if (poster is not null && !token.IsCancellationRequested && !IsDisposed) _swatches.Sample(poster, token);
    }
    catch (Exception) { /* Video thumbnails are optional and may not be available. */ }
  }

  private async Task RestoreGalleryImageAsync(WallpaperEngineGalleryItem item, CancellationToken token)
  {
    if (_disposed || token.IsCancellationRequested || _gallerySelection?.Id != item.Id) return;
    var generation = ++_previewGeneration;
    if (item is { Source: "saved-theme", Type: "empty" })
    {
      _preview.ShowStatus("这个主题不显示壁纸");
      return;
    }
    if (_preview.DeferImage(() => _ = RestoreGalleryImageAsync(item, token))) return;
    if (item.ScenePath is not null)
    {
      await RestoreSceneStillAsync(item, generation, token);
      return;
    }
    int pixels = PreviewPixels;
    try
    {
      // The last status snapshot is already validated by the manager. Library
      // traversal should never enumerate TCP listeners or open a process.
      var active = _activeItem?.Id == item.Id && _lastStatus?.ActiveTheme == item.Title ? _lastStatus : null;
      await _previewDecode.WaitAsync(token);
      BitmapSource? bitmap;
      try
      {
        bitmap = await Task.Run(() => DecodeGalleryPreview(item,
          active is null ? null : _service.GetActivePreviewImage(active), pixels), token);
      }
      finally { _previewDecode.Release(); }
      if (IsDisposed || token.IsCancellationRequested || _previewGeneration != generation) return;
      if (bitmap is null) _preview.ShowStatus("此壁纸没有可读取的封面");
      else
      {
        _previewDetail = pixels;
        _preview.ShowImage(bitmap, () => _ = RestoreGalleryImageAsync(item, token));
        _swatches.Sample(bitmap, token);
      }
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception)
    {
      if (!IsDisposed && !token.IsCancellationRequested && _previewGeneration == generation)
        _preview.ShowStatus("当前无法加载预览");
    }
  }

  private void RefinePreview()
  {
    if (IsVideoSelection) { _preview.UseOriginalVideo(); return; }
    if (_inspecting is not null || _hasSceneFrame || _stillLoad is not null || _selectionLoad is not { } selection ||
        _previewDetail == 0 || _previewDetail >= PreviewPixels ||
        !_preview.HasMedia) return;
    if (_gallerySelection is { } gallery)
      _ = RestoreGalleryImageAsync(gallery, selection.Token);
    else if (_gallerySelection is null && _selectedWallpaper is { Kind: WallpaperKind.Image } local)
      _ = RestoreLocalImageAsync(local, selection.Token);
  }

  private static BitmapSource? DecodeGalleryPreview(WallpaperEngineGalleryItem item, string? applied, int pixels)
  {
    const int maxImageBytes = 10 * 1024 * 1024;
    if (item.PosterPath is not null)
    {
      int target = Math.Min(1280, pixels);
      using var source = WallpaperEngineDialog.ReadLargePoster(item, new Size(target, target));
      if (source is not null) return WallpaperMediaView.DecodeSceneFrame(source);
    }
    if (applied is not null && File.Exists(applied))
    {
      try { return WallpaperMediaView.DecodeImage(applied, pixels); }
      catch (Exception error) when (error is IOException or NotSupportedException or System.Runtime.InteropServices.COMException)
      {
        // The active frame may have changed while the preview was scheduled.
      }
    }
    var preferred = item.ApplyMode is "image" or "preview" or "animated-preview" ? item.ApplyPath : item.PreviewPath;
    var path = WallpaperEngineReferenceCatalog.GetGalleryFile(item, preferred, maxImageBytes);
    if (path is null) return null;
    try { return WallpaperMediaView.DecodeImage(path, pixels); }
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

      await ReloadLibraryAsync(refresh: true);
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
      await ReloadLibraryAsync(refresh: true);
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
    await ReloadLibraryAsync(refresh: true);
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

  private void PaintLaunchAction()
  {
    if (_disposed) return;
    var status = _lastStatus;
    var theme = StudioTheme.Current;
    bool connected = status?.SkinActive == true && _launchProgress is null && !_connectionIssue;
    var label = _launchProgress ?? (_launchConfirmed ? "皮肤已就绪" : status?.LaunchLabel ?? "启动 Codex");
    bool resume = status?.ResumeWithSkin == true && _launchProgress is null && !_launchConfirmed;
    var hint = _launchProgress ?? (_launchConfirmed ? "皮肤已就绪，点击可重新应用" :
      resume ? "恢复当前窗口的皮肤并重新应用壁纸" :
      status?.ReconnectTarget is not null ? "保留当前窗口和会话，重新连接皮肤" :
      status?.RestartTarget is not null ? "先打开带皮肤的窗口并尝试恢复会话，验证成功后关闭原窗口。请先保存草稿" :
      connected ? "在当前窗口重新应用皮肤，保留会话" :
      status?.CodexRunning == true ? "打开带皮肤的 Codex，保留其他窗口" : "启动 Codex 并应用皮肤");
    var glyph = _launchConfirmed ? ActionGlyph.Apply : resume ? ActionGlyph.Resume : status?.ReconnectTarget is not null ? ActionGlyph.Link :
      status?.RestartTarget is not null ? ActionGlyph.Reset : connected ? ActionGlyph.Refresh : ActionGlyph.Power;
    bool ready = connected || _launchConfirmed;
    var fill = SystemInformation.HighContrast ? SystemColors.Highlight :
      ready ? (theme.IsDark ? Color.FromArgb(119, 222, 199) : Color.FromArgb(10, 112, 100)) :
      resume ? (theme.IsDark ? Color.FromArgb(255, 207, 133) : Color.FromArgb(144, 82, 10)) : theme.Primary;
    var ink = SystemInformation.HighContrast ? SystemColors.HighlightText :
      ready || resume ? (theme.IsDark ? Color.FromArgb(13, 40, 40) : Color.White) : theme.OnPrimary;
    _startButton.Glyph = glyph;
    if (_startButton.Text != label) _startButton.Text = label;
    if (_startButton.BackColor != fill) _startButton.BackColor = fill;
    if (_startButton.ForeColor != ink) _startButton.ForeColor = ink;
    _startButton.StudioFocusColor = ink;
    _startButton.FlatAppearance.MouseOverBackColor = SystemInformation.HighContrast ? fill : ready || resume
      ? StudioTheme.Mix(fill, theme.IsDark ? Color.White : Color.Black, theme.IsDark ? .17f : .11f) : theme.PrimaryHover;
    if (_startButton.AccessibleName != label || _startButton.AccessibleDescription != hint)
    {
      _startButton.AccessibleName = label;
      _startButton.AccessibleDescription = hint;
      _toolTip.SetToolTip(_startButton, hint);
    }
    _startButton.StudioProgressAngle = _launchProgress is null ? null : _startButton.StudioProgressAngle ?? -90;
    _launchPulse.Enabled = _launchProgress is not null && !_windowSuspended && Visible &&
      WindowState != FormWindowState.Minimized && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast;
  }

  private Task RunLaunchAsync(string label, string progress, Func<Task> operation, Func<string> outcome) =>
    RunOperationAsync(progress, operation, "皮肤已就绪。", outcome: outcome, launchLabel: label);

  private async Task StartFromStudioAsync(bool options = false, bool allowClose = true, bool preferExisting = false)
  {
    if (_busy || _disposed) return;
    // Only a click on a visible restart action authorizes a normal close.
    // Shortcuts, activation messages and wallpaper changes can never request one.
    var selected = _lastStatus;
    if (!allowClose || _launchConfirmed || selected?.RestartTarget is not { } target)
    {
      var reconnect = _openingCodex ? null : selected?.ReconnectTarget;
      var progress = reconnect is not null ? "正在连接…" : selected?.ResumeWithSkin == true ? "正在恢复…" :
        selected?.SkinActive == true ? "正在应用…" : "正在打开…";
      await RunLaunchAsync(progress,
        reconnect is not null ? "正在重新连接…" : "正在打开带皮肤的 Codex…",
        () => _service.StartAsync(_lifetime.Token, reconnect, openWindow: true, preferExisting: preferExisting),
        () => reconnect is not null ? "皮肤已恢复" : "带皮肤的 Codex 已就绪。");
      return;
    }
    Guid? link = null;
    var resume = true;
    if (options)
    {
      ShowManager();
      using var prompt = new StudioRestartPrompt();
      if (prompt.ShowDialog(this) != DialogResult.Yes || _disposed) return;
      link = prompt.ThreadId;
      resume = prompt.Resume;
    }
    (bool Restored, bool Retained, bool Reconnected) result = default;
    await RunLaunchAsync("正在重开…", "正在打开新窗口并验证皮肤…",
      async () => result = await _service.RestartWithSkinAsync(target, resume, link, _lifetime.Token),
      () => result.Reconnected ? "已在原窗口恢复皮肤，会话已保留。"
        : result.Retained ? "普通客户端仍在运行。请在原窗口选择「文件 → 退出 ChatGPT」，再回到皮肤窗口点「重试」。"
        : result.Restored ? "已恢复会话并应用皮肤。"
        : link.HasValue ? "已应用皮肤，已请求打开指定会话。"
        : resume ? "已应用皮肤，未确认回到原会话。" : "已重启并应用皮肤。");
  }

  private async Task RunOperationAsync(
    string progress,
    Func<Task> operation,
    string success,
    bool refreshLibrary = false,
    bool applying = false,
    Func<string>? outcome = null,
    string? launchLabel = null)
  {
    if (_busy || _disposed) return;
    var completed = false;
    if (launchLabel is not null)
    {
      _launchConfirmed = false;
      _launchProgress = launchLabel;
      PaintLaunchAction();
    }
    _applying = applying;
    if (applying) SetLocalWallpaperActivity(true);
    SetBusy(true);
    ShowMessage(progress, false);
    try
    {
      await operation();
      completed = true;
      ShowMessage(outcome?.Invoke() ?? success, false);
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
      if (launchLabel is not null && _openingCodex && !_disposed) ShowManager();
      ShowError(exception);
    }
    finally
    {
      _applying = false;
      if (applying) SetLocalWallpaperActivity(false);
      if (launchLabel is not null)
      {
        _launchProgress = null;
        _launchConfirmed = completed;
        // The verified launch completes before the asynchronous status refresh.
        // Do not pair a success check with the previous disconnected caption.
        if (completed && !_disposed && _lastStatus?.SkinActive != true)
        {
          _statusLabel.Text = "Codex 已连接 · 皮肤已就绪";
          _statusDot.BackColor = Success;
          _toolTip.SetToolTip(_statusLabel, _statusLabel.Text);
        }
        PaintLaunchAction();
      }
      if (!_disposed) SetBusy(false);
    }
  }

  private void UpdatePlaylistStatus()
  {
    var favorites = _favoritesButton.StudioSelected;
    var list = favorites ? _rotation.Favorites : _rotation.SelectedPlaylist;
    var running = favorites ? _rotation.FavoriteEnabled : _rotation.StandardEnabled;
    var title = list?.Name ?? "全部壁纸";
    var minutes = list?.IntervalMinutes ?? _rotation.StandardMinutes;
    var shuffle = list?.Shuffle ?? _rotation.StandardShuffle;
    var state = !running ? "轮播已关闭" : _playbackSuspended ? "轮播已暂停" : "正在轮播";
    _inspectPlaylist.Text = $"{title} · {state}";
    _inspectPlaylist.StudioDetail = $"每 {minutes} 分钟 · {(shuffle ? "随机播放" : "顺序播放")}";
    var hint = favorites ? "打开收藏轮播设置" : "管理播放列表";
    _inspectPlaylist.AccessibleName = hint;
    _inspectPlaylist.AccessibleDescription = $"{_inspectPlaylist.Text}，{_inspectPlaylist.StudioDetail}";
    _toolTip.SetToolTip(_inspectPlaylist, $"{hint}\n{_inspectPlaylist.AccessibleDescription}");
    UpdateTransport();
  }

  // Merge activation, gallery, tray and periodic requests. A newer switch
  // invalidates a snapshot taken while it was still in flight.
  private async void RefreshStatus()
  {
    if (_disposed || !_shown) return;
    _statusRequested = true;
    if (_readingStatus) return;
    _readingStatus = true;
    try
    {
      while (_statusRequested && !_disposed)
      {
        _statusRequested = false;
        var visible = Visible && WindowState != FormWindowState.Minimized;
        var identity = _previewIdentity;
        var generation = _lookGeneration;
        var (status, settings) = await Task.Run(() => _service.ReadManagerStatus(visible, identity), _lifetime.Token);
        if (_disposed || _statusRequested) continue;
        _lastStatus = status;
        _trayIcon.Text = $"{DisplayName} · {status.Summary}";
        _pauseRequested = status.Paused;
        if (!Visible || WindowState == FormWindowState.Minimized)
        {
          _rotation.RecoverTrayScene(status);
          continue;
        }
        ApplyStatus(status, settings);
        if (settings is not null && identity == _previewIdentity && generation == _lookGeneration)
          _receiveStudioSettings?.Invoke(settings, true);
      }
    }
    catch (OperationCanceledException) when (_disposed || _lifetime.IsCancellationRequested) { }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
      if (!_disposed) _statusLabel.Text = "状态暂不可用";
    }
    finally { _readingStatus = false; }
  }

  private void ApplyStatus(DreamSkinStatus status, Dictionary<string, int>? settings)
  {
    if (!status.SkinActive) _launchConfirmed = false;
    if (_connectionIssue && status.SkinActive) DismissFeedback();
    var summary = status.Summary;
    if (!status.Paused && status.WatcherRunning && status.CodexRunning && settings is not null)
    {
      if (settings.GetValueOrDefault("focused") == 1) summary = "Codex 已连接 · 专注模式";
      else if (settings.GetValueOrDefault("paused") == 1) summary = "Codex 已连接 · 播放已暂停";
    }
    if (settings is not null)
      _rotation.ObservePlayback(status.WatcherRunning && !status.Paused &&
        settings.GetValueOrDefault("paused") == 0 && settings.GetValueOrDefault("focused") == 0);
    _statusLabel.Text = summary;
    PaintLaunchAction();
    _toolTip.SetToolTip(_statusLabel, $"{summary}；当前壁纸：{status.CurrentWallpaperLabel}");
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
    _activeItem = _rotation.ResolveCurrent(status);
    if (settings?.GetValueOrDefault("paused") == 0 && settings.GetValueOrDefault("focused") == 0)
      _rotation.RecoverSceneIfNeeded(status, _activeItem);
    _embeddedGallery?.SetActive(_activeItem?.Id);
    _themesPage?.SetActive(status.ActiveThemeId);
    if (_gallerySelection is null && !_editingCrop && (_wallpaperEngineButton.StudioSelected || _favoritesButton.StudioSelected))
      _embeddedGallery?.SyncActiveWallpaper(reveal: true);
    _libraryGrid.ActiveId = LocalActiveId(_activeItem);
    _currentTile.SetWallpaper(_activeItem, status.CurrentWallpaperLabel, _service, status);
    UpdateActionState();
    _toolTip.SetToolTip(_pauseButton, _pauseButton.Text);
    UpdatePlaylistStatus();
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
    if (_busy) StopSceneInspection();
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
    _pauseButton.Enabled = !busy;
    UpdateActionState();
  }

  private void DismissFeedback()
  {
    if (!_feedback.HasMessage) return;
    _messageExpiry.Stop();
    _connectionIssue = false;
    _launchConfirmed = false;
    PaintLaunchAction();
    _feedback.SetMessage("", false);
    ResizePreview();
    // A shortcut may have finished just before the first visible Studio session.
    // Let real launch feedback finish before showing the one-time guide.
    if (_shown && !_settingsStore.LaunchGuideShown) ShowLaunchGuide();
  }

  private void ShowMessage(string message, bool error)
  {
    _connectionIssue = false;
    if (_launchConfirmed) { _launchConfirmed = false; PaintLaunchAction(); }
    _messageExpiry.Stop();
    _feedback.SetMessage(message, error);
    ResizePreview();
    if (!error) _messageExpiry.Start();
  }

  private void OnGalleryConnectionFailed(SkinConnectionException error)
  {
    // RunOperationAsync already owns errors from the framing editor.
    if (!_disposed && !_busy) ShowError(error);
  }

  private void ShowError(Exception exception)
  {
    if (exception is SkinConnectionException && Visible && WindowState != FormWindowState.Minimized &&
        !_previewHeader.Visible) RevealInspector();
    ShowMessage(exception.Message, true);
    _connectionIssue = exception is SkinConnectionException;
    if (_connectionIssue) RefreshStatus();
    if (!Visible || WindowState == FormWindowState.Minimized)
    {
      _trayIcon.ShowBalloonTip(5000, DisplayName, exception is SkinConnectionException
        ? exception.Message : "操作未完成。打开管理器查看原因并重试。", ToolTipIcon.Warning);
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
    var openSkinned = AddItem("打开带皮肤的 Codex", ActionGlyph.Power, (_, _) => OpenManagedCodex());
    var launch = AddItem("启动 / 重新应用", ActionGlyph.Power, async (_, _) => await StartFromStudioAsync());
    var restartOptions = AddItem("重启选项…", ActionGlyph.Window, async (_, _) => await StartFromStudioAsync(options: true));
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
      if (!StudioPrompt.Ask(this, DisplayName, "退出受管环境并重启 Codex？",
          "请先保存输入并确认任务已结束。Studio 将关闭受管的 Codex 窗口，再以官方方式重新打开。",
          "退出并重启", ActionGlyph.Power)) return;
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
      launch.Text = _lastStatus?.LaunchLabel ?? "启动 / 重新应用";
      restartOptions.Visible = _lastStatus?.RestartTarget is not null;
      restartOptions.Enabled = !_busy;
      openSkinned.Enabled = !_busy;
      launch.Visible = _lastStatus?.RestartTarget is not null || _lastStatus?.SkinActive == true;
      launch.Enabled = !_busy;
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
    tray.BalloonTipClicked += (_, _) => ShowManager();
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

  private bool _previewSuspended;

  private void UpdatePreviewPlayback()
  {
    if (_disposed) return;
    var background = !Visible || WindowState == FormWindowState.Minimized;
    if (background != _windowSuspended)
    {
      _windowSuspended = background;
      PaintLaunchAction();
      if (_shown) _statusTimer.Enabled = !background;
      SyncUsage();
      _libraryGrid.SetSuspended(background);
      _embeddedGallery?.SetSuspended(background);
      _themesPage?.SetSuspended(background);
      if (background)
      {
        _rotation.ClearHints();
        if (_libraryDirty) _libraryLoad?.Cancel();
      }
      else if (_shown)
      {
        if (_libraryDirty && _localLibraryButton.StudioSelected) _ = ReloadLibraryAsync();
        RefreshStatus();
      }
    }
    bool suspend = background || (!_editingCrop && !_focusPreview &&
      (_singlePane ? !_narrowInspector : _inspectorHidden));
    if (suspend == _previewSuspended) return;
    _previewSuspended = suspend;
    if (suspend)
    {
      CompareOriginal(false);
      _deactivatePreview.Stop();
      StopSceneInspection();
      _preview.PauseVideo();
      if (_stillLoad is not null && _gallerySelection is { } pending && _selectionLoad is { } read)
      {
        CancelStill();
        var owner = read.Token;
        _preview.DeferImage(() => _ = RestoreGalleryImageAsync(pending, owner));
      }
      if (_scenePreviewLoad is not null && _gallerySelection is null &&
          _selectedWallpaper is { Kind: WallpaperKind.Scene } scene && _selectionLoad is { } selection)
      {
        var token = selection.Token;
        ReleaseScenePreview(scene);
        _preview.DeferImage(() => RestoreScenePreview(scene, token));
      }
    }
    else _preview.ResumeVideo(_editingCrop || _focusPreview);
    if (_editingCrop) RefreshNavigator();
  }

  private bool CanExitForUninstall() => !_busy && !_editingCrop && !_galleryApplying && _settingsPending == 0;

  private bool TryExitForUninstall()
  {
    if (!CanExitForUninstall()) return false;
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

  private void ClearPreview(string title)
  {
    CancelSelectionPreview();
    _gallerySelection = null;
    _refreshSceneWidgets?.Invoke();
    _hasCropDraft = false;
    _swatches.Clear();
    SetCropEditing(false);
    _framingReady = false;
    _savedFraming = _draftFraming = WallpaperFraming.Default;
    _selectionTitle.Text = title;
    _selectionMeta.Text = string.Empty;
    _refreshStudioSettings?.Invoke();
    _toolTip.SetToolTip(_selectionTitle, null);
    _toolTip.SetToolTip(_selectionMeta, null);
    _preview.ShowStatus("选择壁纸查看预览");
    UpdateCropTools();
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


}
