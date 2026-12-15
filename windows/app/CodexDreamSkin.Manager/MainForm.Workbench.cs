namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private readonly CurrentWallpaperTile _currentTile = new();
  private readonly ActionButton _toggleInspector = new(ActionGlyph.Window);
  private readonly ActionButton _focusButton = new(ActionGlyph.Expand);
  private readonly Panel _previewHeader = new();
  private readonly Label _previewState = new();
  private readonly System.Windows.Forms.Timer _layoutSave = new() { Interval = 480 };
  private readonly System.Windows.Forms.Timer _messageExpiry = new() { Interval = 3200 };
  private readonly StudioGallery _libraryGrid = new();
  private Dictionary<string, WallpaperItem> _localItems = new(StringComparer.OrdinalIgnoreCase);
  private WallpaperEngineGalleryItem? _activeItem;
  private bool _inspectorHidden, _narrowInspector, _singlePane, _focusPreview;
  private bool _galleryApplying, _applying;
  private bool _shown;

  private void SaveLayoutLater()
  {
    if (_disposed || !_shown) return;
    _layoutSave.Stop();
    _layoutSave.Start();
  }

  private void SaveLayout()
  {
    _layoutSave.Stop();
    try { _settingsStore.Save(_settings); }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
      if (!_disposed) ShowMessage("无法保存布局。下次打开时将使用之前的尺寸。", true);
    }
  }

  private void WireWorkbench()
  {
    _layoutSave.Tick += (_, _) => SaveLayout();
    _messageExpiry.Tick += (_, _) => { _messageExpiry.Stop(); if (!_busy) DismissFeedback(); };
    _focusButton.Click += (_, _) => ToggleLargePreview();
    _toolTip.SetToolTip(_focusButton, "放大预览  F11");
    _rotation.ListsChanged += UpdateFavoriteAction;
    _rotation.ListsChanged += _libraryGrid.Invalidate;
    _rotation.WallpaperChanged += OnApplied;
    _rotation.ConnectionFailed += OnGalleryConnectionFailed;
    _embeddedGallery!.LocateRequested += LocateActive;
    _embeddedGallery.InitializeView(_settings.GalleryDensity, _settings.ApplyOnClick, _settings.GalleryView);
    _embeddedGallery.CanFollow = () => (_wallpaperEngineButton.StudioSelected || _favoritesButton.StudioSelected) &&
      !_editingCrop && !_hasCropDraft && !_focusPreview;
    _embeddedGallery.ViewPreferenceChanged += (density, direct, mode) =>
    {
      _settings.GalleryDensity = density;
      _settings.GalleryView = (int)mode;
      _settings.ApplyOnClick = direct;
      _libraryGrid.ClickToApply = direct;
      SaveLayoutLater();
    };
    _embeddedGallery.ApplyProgress += value =>
    {
      _galleryApplying = value;
      if (value) StopSceneInspection();
      UpdateCropTools();
    };
    _embeddedGallery.PreviewRequested += () => { if (_singlePane) RevealInspector(); };
    _embeddedGallery.DraftFor = item =>
      CanFrameSource && _hasCropDraft && _gallerySelection?.Id == item.Id ? _draftFraming.Normalize() : null;
    _embeddedGallery.FramingApplied += AcceptFraming;
    _embeddedGallery.InventoryLoaded += () => { if (!_disposed) RefreshStatus(); };
  }

  private void OnApplied(WallpaperEngineGalleryItem item)
  {
    if (_disposed) return;
    _activeItem = item;
    if (_windowSuspended) return;
    _embeddedGallery?.SetActive(item.Id);
    _libraryGrid.ActiveId = LocalActiveId(item);
    _currentTile.SetWallpaper(item, item.Title, _service);
    UpdateTransport();
    UpdateFavoriteAction();
    UpdateActionState();
  }

  private async void LocateActive()
  {
    if (_editingCrop) { ShowMessage("请先完成画面调整，再定位当前壁纸。", false); return; }
    if (_activeItem is not { } item) { ShowMessage("当前壁纸未收录到图库。", false); return; }
    // Locate within the current source first. A workshop item can also be
    // imported to the local library, where the key is its media identity.
    if (_localLibraryButton.StudioSelected && LocalActiveId(item) is { } localId &&
        _libraryGrid.LocateId(localId)) return;
    if ((_favoritesButton.StudioSelected && _rotation.IsFavorite(item.Id)) ||
        (_wallpaperEngineButton.StudioSelected && item.Source != "manager-local"))
    {
      ReturnToLibrary();
      _embeddedGallery?.Locate(item);
      return;
    }
    if (item.Source == "manager-local")
    {
      if (!_localLibraryButton.StudioSelected) _localLibraryButton.PerformClick();
      if (_libraryGrid.LocateId(item.Id)) return;
      if (_searchBox.TextLength > 0) _searchBox.Clear();
      _searchTimer.Stop();
      await ReloadLibraryAsync();
      if (_disposed || !_localLibraryButton.StudioSelected || _activeItem?.Id != item.Id || _searchBox.TextLength != 0) return;
      if (!_libraryGrid.LocateId(item.Id)) ShowMessage("当前壁纸未收录到本地壁纸库。", false);
      return;
    }
    ShowWallpaperEngine();
    _embeddedGallery?.Locate(item);
  }

  private void ToggleLargePreview()
  {
    if (_editingCrop) return;
    if (_singlePane && _narrowInspector) { ToggleInspector(); return; }
    _focusPreview = !_focusPreview;
    if (_focusPreview) RefinePreview();
    _preview.SetFraming(_draftFraming, false, ComposeInline);
    _inspectorHidden = false;
    _narrowInspector = false;
    _resizePanes?.Invoke();
    UpdateActionState();
    _preview.TransitionSize(_focusPreview);
  }

  private void ToggleInspector()
  {
    if (_editingCrop) return;
    if (_focusPreview) _focusPreview = false;
    else if (_singlePane) _narrowInspector = !_narrowInspector;
    else _inspectorHidden = !_inspectorHidden;
    _resizePanes?.Invoke();
    UpdateCropTools();
  }

  private void RevealInspector()
  {
    _inspectorHidden = false;
    _narrowInspector = _singlePane;
    _resizePanes?.Invoke();
  }

  private void ReturnToLibrary()
  {
    if (!_narrowInspector && !_focusPreview) return;
    _focusPreview = _narrowInspector = false;
    _resizePanes?.Invoke();
    UpdateCropTools();
  }

  private WallpaperEngineGalleryItem? ImportedGalleryItem(WallpaperItem local) =>
    local.Source != WallpaperSource.WallpaperEngine ? null : _rotation.Inventory.FirstOrDefault(entry =>
      entry.Source == "workshop" && string.Equals(entry.ScenePath ?? entry.ApplyPath, local.Path, StringComparison.OrdinalIgnoreCase));

  private string? LocalActiveId(WallpaperEngineGalleryItem? item)
  {
    if (item?.Source != "workshop" || _localItems.Count == 0) return item?.Id;
    return (item.ScenePath ?? item.ApplyPath) is { } path
      ? WallpaperRotation.MediaIdentity(path).ToLowerInvariant() : null;
  }

  private string? LocalFavoriteId(string id)
  {
    if (!_localItems.TryGetValue(id, out var local)) return null;
    if (local.Source == WallpaperSource.Library) return id;
    return ImportedGalleryItem(local)?.Id;
  }

  private void ToggleLocalFavorite(string localId)
  {
    if (LocalFavoriteId(localId) is not { } id)
    {
      ShowMessage("这张壁纸不在当前资源库中，请刷新后重试。", true);
      return;
    }
    try { _rotation.SetFavorite(id, !_rotation.IsFavorite(id)); }
    catch (Exception error) { ShowError(error); }
  }

  private WallpaperEngineGalleryItem? FavoriteTarget =>
    _gallerySelection?.Source == "saved-theme" ? null : _gallerySelection ?? (_localLibraryButton.StudioSelected && _selectedWallpaper is { } local
      ? _rotation.Inventory.FirstOrDefault(entry =>
          string.Equals(entry.ScenePath ?? entry.ApplyPath, local.Path, StringComparison.OrdinalIgnoreCase)) : null);

  private void UpdateFavoriteAction()
  {
    var target = FavoriteTarget;
    bool favorite = _rotation.IsFavorite(target?.Id);
    _favoriteCurrent.Enabled = !_busy && target is not null && (target.CanApply || favorite) && !_editingCrop;
    _favoriteCurrent.StudioSelected = favorite;
    _favoriteCurrent.Glyph = favorite ? ActionGlyph.HeartFilled : ActionGlyph.Heart;
    string label = favorite ? "取消收藏" : "收藏这张壁纸";
    if (_favoriteCurrent.Text == label) return;
    _favoriteCurrent.Text = label;
    _favoriteCurrent.AccessibleName = label;
    _toolTip.SetToolTip(_favoriteCurrent, label + "  F");
  }

  private bool OpenSelectedWithSkin => !_editingCrop && !_hasCropDraft && !_galleryApplying &&
    IsAppliedSelection && _lastStatus is { SkinActive: false };

  private void UpdateActionState()
  {
    bool open = OpenSelectedWithSkin;
    bool applied = IsAppliedSelection && !_hasCropDraft && _lastStatus?.SkinActive == true;
    bool pending = _galleryApplying || _busy;
    _pickColor.Visible = _previewIdentity is not null && _preview.HasMedia;
    _pickColor.Enabled = !pending && !_comparing;
    if (!_pickColor.Enabled || !_pickColor.Visible) _preview.CancelColorPick();
    bool canQueue = _galleryApplying && !_busy && !_editingCrop && !_localLibraryButton.StudioSelected &&
      _gallerySelection is { CanApply: true, Source: not "saved-theme" } current &&
      _embeddedGallery is { ApplyingId: { } now } && now != current.Id;
    bool waiting = canQueue && _embeddedGallery!.HasQueued(_gallerySelection!);
    RefreshMotionButton();
    _revertDraft.Visible = _hasCropDraft && !_editingCrop;
    _revertDraft.Enabled = !pending && _framingReady;
    _previewHeading.Text = _editingCrop ? "调整画面" : _focusPreview ? "大图预览" : "预览";
    _compareButton.Visible = (_editingCrop || _focusPreview) && _preview.HasMedia;
    _previewState.Text = _comparing ? "原图 · 松开恢复" : _editingCrop ? "拖动平移 · 滚轮缩放 · 双击重置"
      : _hasCropDraft ? "取景未应用" : open ? (_lastStatus!.Paused ? "已暂停" : "待连接") : applied ? "使用中"
      : _gallerySelection is not null || _localLibraryButton.StudioSelected && _selectedWallpaper is not null ? "未应用" : "";
    _previewState.ForeColor = applied ? Accent : TextMuted;
    _applyButton.Glyph = canQueue ? (waiting ? ActionGlyph.Close : ActionGlyph.Next) :
      pending ? ActionGlyph.Refresh : open ? ActionGlyph.Power : applied && !_editingCrop ? ActionGlyph.Apply : ActionGlyph.Window;
    _applyButton.Text = waiting ? "取消等待" : canQueue ? "接着应用这张" : _galleryApplying || _applying ? "正在应用…" :
      _editingCrop || _hasCropDraft ? "应用取景" : open ? _lastStatus!.LaunchLabel : applied ? "已应用到 Codex" : "应用到 Codex";
    if (_launchProgress is not null && !_editingCrop)
    {
      _previewState.Text = "连接中";
      _applyButton.Text = _launchProgress;
    }
    if (waiting) _previewState.Text = "等待应用";
    if (!_editingCrop && !_focusPreview && _previewFooter is not null)
    {
      bool heart = !_themesButton.StudioSelected;
      _favoriteCurrent.Visible = heart;
      var width = heart ? LogicalToDeviceUnits(43) : 0;
      if (_previewFooter.ColumnStyles[0].Width != width) _previewFooter.ColumnStyles[0].Width = width;
      if (!heart && !pending && !applied && !open) _applyButton.Text = "应用主题";
    }
    _applyButton.AccessibleDescription = waiting ? "仅取消等待中的壁纸" : canQueue ? "当前切换结束后应用这一张，替换等待中的选择" :
      open ? _startButton.AccessibleDescription : applied ? "重新应用此壁纸" : "将预览中的壁纸应用到 Codex";
    _applyButton.Enabled = canQueue || !pending && open || !pending && (_localLibraryButton.StudioSelected
      ? _selectedWallpaper is not null && (!_editingCrop || _preview.HasMedia)
      : _gallerySelection?.CanApply == true && (!_editingCrop || _preview.HasMedia));
    UpdateFavoriteAction();
  }
}
