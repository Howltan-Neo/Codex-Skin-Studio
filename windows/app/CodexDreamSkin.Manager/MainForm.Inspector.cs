namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private bool _playbackSuspended;
  private readonly ActionButton _revertDraft = new(ActionGlyph.Reset);
  private string? _draftKey;
  private string? _previewIdentity;
  private long _lookGeneration;
  private string? LookIdentity => _draftKey is null ? _lastStatus?.AppearanceIdentity : _previewIdentity;

  private void ToggleColorPick()
  {
    if (_preview.PickingColor) { _preview.CancelColorPick(); return; }
    if (_previewIdentity is not { } identity || _previewSuspended || _saveSetting is null) return;
    DismissFeedback();
    if (!_preview.BeginColorPick(async color =>
    {
      if (_disposed) return;
      _pickColor.StudioSelected = false;
      _pickColor.AccessibleName = "吸色笔 · 从壁纸取主题色";
      _pickColor.AccessibleDescription = null;
      _toolTip.SetToolTip(_pickColor, "吸色笔 · 从壁纸中选取 Codex 主题色");
      if (color is Color rgb && identity == _previewIdentity && identity == LookIdentity)
        await _saveSetting("accent-color", rgb.ToArgb() & 0xFFFFFF);
    }))
    {
      ShowMessage("暂时无法取色，请等预览画面载入后再试。", true);
      return;
    }
    _pickColor.StudioSelected = true;
    _pickColor.AccessibleName = "取消取色";
    _pickColor.AccessibleDescription = "在预览中点选颜色，方向键微调，回车确认，Esc 取消";
    _toolTip.SetToolTip(_pickColor, "取消取色  Esc");
  }

  private async Task LoadSelectionLookAsync(CancellationToken token)
  {
    if (_previewIdentity is not { } identity) return;
    var generation = _lookGeneration;
    var status = _lastStatus;
    try
    {
      var values = await Task.Run(() => _service.ReadStudioSettings(identity, status, WallpaperFraming.Default), token);
      if (!_disposed && !token.IsCancellationRequested && generation == _lookGeneration && identity == _previewIdentity)
        _receiveStudioSettings?.Invoke(values, false);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
  }
  private readonly List<(string Key, WallpaperFraming Saved, WallpaperFraming Draft)> _recentFraming = [];

  // Drafts belong to the underlying item. Keep only numeric values and a
  // small, bounded set of identities for this session, never a media object.
  private void ParkFraming()
  {
    if (_hasCropDraft && _draftKey is { } key && !_disposed)
    {
      if (_recentFraming.Count >= 48) _recentFraming.RemoveAt(0);
      _recentFraming.Add((key, _savedFraming, _editingCrop ? _beforeCrop : _draftFraming));
    }
    _draftKey = null;
    _previewIdentity = null;
    _lookGeneration++;
    _hasCropDraft = false;
    _framingReady = false;
  }

  private static string FramingKey(WallpaperEngineGalleryItem item) =>
    item.Source == "saved-theme" ? "theme:" + item.Id : item.ScenePath ?? item.ApplyPath ?? "entry:" + item.Id;

  private void AcceptFraming(WallpaperEngineGalleryItem item, WallpaperFraming frame)
  {
    var key = FramingKey(item);
    if (string.Equals(_draftKey, key, StringComparison.OrdinalIgnoreCase))
    {
      _savedFraming = frame;
      _hasCropDraft = _draftFraming != frame;
      if (!_hasCropDraft) _cropResetRequested = false;
      return;
    }
    // The user moved on during preparation. A later edit stays independent.
    int i = _recentFraming.FindLastIndex(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase));
    if (i < 0) return;
    var old = _recentFraming[i];
    if (old.Draft == frame) _recentFraming.RemoveAt(i);
    else _recentFraming[i] = (old.Key, frame, old.Draft);
  }

  private void StartFraming(string key)
  {
    _draftKey = key;
    _previewIdentity = WallpaperAppearance.Identity(key);
    _framingReady = _cropResetRequested = false;
    int i = _recentFraming.FindLastIndex(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase));
    _hasCropDraft = i >= 0;
    if (i < 0) _savedFraming = _draftFraming = WallpaperFraming.Default;
    else
    {
      var entry = _recentFraming[i];
      _recentFraming.RemoveAt(i);
      _savedFraming = entry.Saved;
      _draftFraming = entry.Draft;
    }
  }

  private void CompleteFraming(WallpaperFraming saved)
  {
    _savedFraming = saved;
    if (!_hasCropDraft) _draftFraming = saved;
    _hasCropDraft = _draftFraming != saved;
    _framingReady = true;
    _refreshStudioSettings?.Invoke();
    UpdateCropTools();
  }

  private void RevertDraft()
  {
    if (!_hasCropDraft || _editingCrop || !_framingReady || _busy || _galleryApplying) return;
    _hasCropDraft = _cropResetRequested = false;
    CompleteFraming(_savedFraming);
    ShowMessage("已恢复保存的取景", false);
  }

  private void UpdateTransport()
  {
    var name = _activeItem?.Title ?? _lastStatus?.CurrentWallpaperLabel ?? "未设置";
    if (_transport.StudioDetail == name) return;
    _transport.StudioDetail = name;
    _transport.AccessibleDescription = $"Codex 当前壁纸，{name}";
    _toolTip.SetToolTip(_transport, $"控制 Codex 正在使用的壁纸\n{name}");
  }

  private Func<string, int, Task>? _saveSetting;
  private int _settingsPending;
  private bool IsAppliedSelection => _previewIdentity is { } identity && _lastStatus?.FramingIdentity is { Length: 64 } active
    ? identity == active
    : _gallerySelection is { Source: "saved-theme" } theme
    ? _lastStatus?.ActiveThemeId == theme.Id : _activeItem is not null &&
    (_gallerySelection?.Id == _activeItem.Id ||
     _localLibraryButton.StudioSelected && _selectedWallpaper is { } local &&
     string.Equals(local.Path, _activeItem.ApplyPath, StringComparison.OrdinalIgnoreCase));

  private static WallpaperFraming AdjustFraming(WallpaperFraming original, string key, int value) => key switch
  {
    "set-fit" => (original with { Mode = value == 1 ? "contain" : "cover" }).Normalize(),
    "set-zoom" => original with { Zoom = value / 100d },
    "set-x" => original with { X = value / 100d },
    "set-y" => original with { Y = value / 100d },
    _ => original,
  };

  private readonly ActionButton _outputButton = new(ActionGlyph.Window);
  private bool _showOutput;
  private bool ComposeInline => _showOutput && _pictureSelected && !_focusPreview && !_editingCrop;
  private Size InspectorAspect => ComposeInline && !_previewTarget.IsEmpty ? _previewTarget
    : _preview.HasMedia ? _preview.SourceSize : new Size(16, 9);

  private void SetOutputPreview(bool enabled)
  {
    if (_showOutput == enabled) return;
    _showOutput = enabled;
    _outputButton.StudioSelected = enabled;
    _outputButton.AccessibleDescription = enabled ? "正在显示 Codex 取景，再次单击查看完整原画" : "预览在 Codex 窗口里的实际构图";
    if (enabled) UpdatePreviewTarget();
    else ResizePreview();
    _preview.SetFraming(_draftFraming, false, ComposeInline);
  }

  private void SetFramingValue(string key, int value)
  {
    _draftFraming = AdjustFraming(_draftFraming, key, value);
    if (_pictureSelected && !_editingCrop && !_focusPreview) SetOutputPreview(true);
    _preview.SetFraming(_draftFraming, false, ComposeInline);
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
        Dock = DockStyle.Top,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        ColumnCount = 1,
        GrowStyle = TableLayoutPanelGrowStyle.AddRows,
        Padding = new Padding(0, 0, 0, 6),
        BackColor = Surface,
      };
      page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      return page;
    }
    void AddSection(string title)
    {
      var heading = CreateLabel(title, 10.2f, FontStyle.Bold, TextPrimary);
      heading.AutoSize = true;
      heading.Margin = new Padding(0, 9, 0, 5);
      groups.Controls.Add(heading);
    }

    var readers = new List<Action<IReadOnlyDictionary<string, int>>>();
    var pending = new Dictionary<(string? Identity, string Key), (int Value, long Order)>();
    var appearanceWrites = new SemaphoreSlim(1, 1);
    var commandWrites = new SemaphoreSlim(1, 1);
    var saved = new Dictionary<string, int>(StringComparer.Ordinal);
    var live = new Dictionary<string, int>(StringComparer.Ordinal);
    var cancelEdits = new List<Action>();
    string? savedFor = null;
    bool reading = false;
    long sequence = 0;
    const string framingSlot = "framing";
    static bool IsFraming(string key) => key is "set-fit" or "set-x" or "set-y" or "set-zoom";
    void SwitchLook()
    {
      if (savedFor == LookIdentity) return;
      savedFor = LookIdentity;
      foreach (var cancel in cancelEdits) cancel();
      live.Clear();
      saved = saved.Where(entry => WallpaperAppearance.IsGlobal(entry.Key)).ToDictionary();
    }
    Dictionary<string, int> Values()
    {
      var values = new Dictionary<string, int>(saved, StringComparer.Ordinal);
      foreach (var (slot, change) in pending.OrderBy(item => item.Value.Order))
        if (slot.Identity is null || slot.Identity == LookIdentity) WallpaperAppearance.Apply(values, slot.Key, change.Value);
      foreach (var (key, item) in live) WallpaperAppearance.Apply(values, key, item);
      values["set-fit"] = _draftFraming.Mode == "contain" ? 1 : 0;
      values["set-zoom"] = (int)Math.Round(_draftFraming.Zoom * 100);
      values["set-x"] = (int)Math.Round(_draftFraming.X * 100);
      values["set-y"] = (int)Math.Round(_draftFraming.Y * 100);
      return values;
    }
    void ReadSettings()
    {
      if (reading || _disposed) return;
      reading = true;
      try
      {
        SwitchLook();
        var values = Values();
        if (_previewIdentity is not null)
          _swatches.SetAccent(values.TryGetValue("accent-color", out var rgb) && rgb >= 0 ? $"#{rgb:X6}" : null);
        foreach (var update in readers) update(values);
        _preview.SetEffects(PreviewEffects.Read(values));
      }
      finally { reading = false; }
    }

    _receiveStudioSettings = (values, includeFraming) =>
    {
      SwitchLook();
      saved = values;
      if (includeFraming && _previewIdentity == _lastStatus?.AppearanceIdentity && _framingReady && !_editingCrop && !_hasCropDraft &&
          !pending.ContainsKey((LookIdentity, framingSlot)) && !live.Keys.Any(IsFraming))
      {
        // The canvas saves sub-percent precision. Preserve it until the user
        // actually changes a value at the precision of the quick controls.
        if ((_draftFraming.Mode == "contain") != (values.GetValueOrDefault("set-fit") == 1) ||
            Math.Round(100 * _draftFraming.Zoom) != values.GetValueOrDefault("set-zoom", 100) ||
            Math.Round(100 * _draftFraming.X) != values.GetValueOrDefault("set-x", 50) ||
            Math.Round(100 * _draftFraming.Y) != values.GetValueOrDefault("set-y", 50))
        {
          _savedFraming = _draftFraming = new WallpaperFraming(values.GetValueOrDefault("set-fit") == 1 ? "contain" : "cover",
            values.GetValueOrDefault("set-zoom", 100) / 100d,
            values.GetValueOrDefault("set-x", 50) / 100d, values.GetValueOrDefault("set-y", 50) / 100d).Normalize();
          _preview.SetFraming(_draftFraming, false, ComposeInline);
        }
      }
      ReadSettings();
    };

    async Task SaveAsync(string kind, int value)
    {
      if (_disposed || reading) return;
      live.Remove(kind);
      var target = FavoriteTarget?.Id;
      var wallpaper = _lastStatus;
      var identity = WallpaperAppearance.IsGlobal(kind) ? null : LookIdentity;
      if (identity is null && !WallpaperAppearance.IsGlobal(kind))
      {
        ShowMessage("请先选择一张可用的壁纸。", false);
        ReadSettings();
        return;
      }
      int mode = saved.GetValueOrDefault("palette-mode");
      if (IsFraming(kind))
      {
        if (!CanFrameSource) return;
        SetFramingValue(kind, value);
        if (!IsAppliedSelection || identity != wallpaper?.AppearanceIdentity || _hasCropDraft)
        {
          _hasCropDraft = _draftFraming != _savedFraming;
          UpdateActionState();
          ReadSettings();
          return;
        }
      }
      // Zoom, position and fit describe one picture. Once a write has
      // started, replace any queued edits with the newest complete frame.
      // This also keeps the canvas' sub-percent positions intact.
      bool framing = IsFraming(kind);
      // A slow crop commit must not block a color or glass update. The two
      // queues target different files and retain order within each file.
      var writes = framing || identity is null ? commandWrites : appearanceWrites;
      var frame = _draftFraming;
      var slot = (identity, framing ? framingSlot : kind);
      var order = ++sequence;
      pending[slot] = (value, order);
      _settingsPending = pending.Count;
      ReadSettings();
      try
      {
        await writes.WaitAsync(_lifetime.Token);
        try
        {
          if (!pending.TryGetValue(slot, out var latest) || latest.Order != order) return;
          if (framing)
          {
            bool applied = await _service.SaveWallpaperFramingAsync(frame, wallpaper, _lifetime.Token);
            if (!applied)
            {
              if (!_disposed && identity == LookIdentity)
              {
                _hasCropDraft = _draftFraming != _savedFraming;
                UpdateActionState();
              }
              if (!_disposed) ShowMessage("当前壁纸已切换，本次调整未写入新壁纸。", false);
              return;
            }
          }
          else await _service.SetStudioSettingAsync(kind, value, identity, mode, _lifetime.Token);
          if (framing)
          {
            if (!_disposed && identity == LookIdentity)
            {
              _lookGeneration++;
              _savedFraming = frame;
            }
          }
          else if (identity is null || identity == LookIdentity)
          {
            _lookGeneration++;
            WallpaperAppearance.Apply(saved, kind, value);
            if (!_disposed && kind == "accent-color" && pending.TryGetValue(slot, out var current) && current.Order == order)
              ShowMessage(value < 0 ? "已恢复自动配色" :
                identity == _lastStatus?.AppearanceIdentity ? "主题色已保存" : "已记住 · 应用后生效", false);
          }
        }
        finally { writes.Release(); }
      }
      catch (OperationCanceledException) when (_disposed || _lifetime.IsCancellationRequested) { }
      catch (Exception error)
      {
        if (!_disposed && pending.TryGetValue(slot, out var newest) && newest.Order == order)
        {
          if (framing && target == FavoriteTarget?.Id)
          {
            _hasCropDraft = _draftFraming != _savedFraming;
            UpdateActionState();
          }
          ShowError(error);
        }
      }
      finally
      {
        if (pending.TryGetValue(slot, out var latest) && latest.Order == order) pending.Remove(slot);
        _settingsPending = pending.Count;
        if (!_disposed)
        {
          ReadSettings();
          if (pending.Count == 0 && (framing || identity is null)) RefreshStatus();
        }
      }
    }
    _saveSetting = SaveAsync;
    _swatches.AccentRequested += async hex =>
    {
      _preview.CancelColorPick();
      if (_previewIdentity is null) return;
      await SaveAsync("accent-color", hex is null ? -1 : Convert.ToInt32(hex[1..], 16));
    };
    cancelEdits.Add(() => { _revealSlider.CancelEdit(); _panelSlider.CancelEdit(); _revealLabel.CancelEdit(); _panelLabel.CancelEdit(); });
    readers.Add(values =>
    {
      if (!_revealSlider.Capture && !_revealSlider.Editing)
      {
        _revealSlider.Value = Math.Clamp(values.GetValueOrDefault("set-reveal", 100), 0, 100);
        UpdateRevealLabel();
      }
      if (!_panelSlider.Capture && !_panelSlider.Editing)
      {
        _panelSlider.Value = Math.Clamp(values.GetValueOrDefault("set-transparency", 30), 0, 100);
        UpdatePanelLabel(!values.ContainsKey("set-transparency"));
      }
    });
    bool Available(string key, IReadOnlyDictionary<string, int> values) => key switch
    {
      "set-fit" => CanFrameSource,
      "glass-blur" or "glass-gloss" or "glass-sidebar" or "glass-titlebar" => values.GetValueOrDefault("glass-enabled", 1) == 1,
      "set-zoom" or "set-x" or "set-y" => CanFrameSource && values.GetValueOrDefault("set-fit", 0) == 0,
      _ => true,
    };

    void AddSelect(string label, string key, string[] names, int[] options, int fallback)
    {
      if (names is ["关闭", "开启"] && options is [0, 1])
      {
        var toggle = new StudioToggle
        {
          Text = label,
          AccessibleName = label,
          Dock = DockStyle.Top,
          Height = 33,
          Margin = new Padding(3, 0, 3, 1),
          BackColor = Surface,
          ForeColor = TextPrimary,
        };
        readers.Add(values =>
        {
          toggle.Enabled = Available(key, values);
          toggle.Checked = values.GetValueOrDefault(key, fallback) == 1;
          if (key == "glass-enabled")
            toggle.Detail = LookIdentity is null ? "请先选择壁纸" : LookIdentity == _lastStatus?.AppearanceIdentity
              ? "随这张壁纸保存" : "随壁纸保存 · 应用后生效";
        });
        toggle.Click += async (_, _) => await SaveAsync(key, toggle.Checked ? 1 : 0);
        groups.Controls.Add(toggle);
        return;
      }
      var select = new StudioChoice
      {
        Options = names,
        AccessibleName = label,
        BackColor = SurfaceRaised,
        ForeColor = TextPrimary,
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 1, 0, 4),
      };
      var hint = key switch
      {
        "scene-performance" => "智能模式按设备能力和负载自动调整，画质优先保留原始清晰度。\n均衡为 1080p、30 FPS，节能为 720p、15 FPS。\n手动修改帧率或分辨率后切换为自定义。",
        "scene-fps" => "所有实时场景的帧率上限。实际帧率还取决于设备负载。",
        "scene-resolution" => "所有实时场景的分辨率上限。",
        _ => null,
      };
      if (hint is not null)
      {
        select.SelectedIndexChanged += (_, _) => select.AccessibleDescription = $"{select.Text}。{hint}";
        _toolTip.SetToolTip(select, hint);
      }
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
      var value = new StudioReadout();
      var slider = new StudioSlider
      {
        Minimum = min,
        Maximum = max,
        AccessibleName = label,
        Value = fallback,
        ResetValue = fallback,
      };
      void UpdateValue() => value.Text = $"{slider.Value}{unit}";
      cancelEdits.Add(() => { slider.CancelEdit(); value.CancelEdit(); });
      UpdateValue();
      slider.ValueChanged += (_, _) =>
      {
        UpdateValue();
        if (reading || _disposed || !slider.Enabled) return;
        live[field] = slider.Value;
        if (IsFraming(field)) SetFramingValue(field, slider.Value);
        else _preview.SetEffects(PreviewEffects.Read(Values()));
      };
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
    var framingActions = new Panel
    {
      Dock = DockStyle.Top,
      Height = 34,
      BackColor = Surface,
      Margin = new Padding(0, 4, 0, 6),
    };
    ConfigureButton(_revertDraft, "还原取景", false);
    _revertDraft.StudioIconOnly = true;
    _revertDraft.AccessibleName = "还原为已保存的取景";
    _toolTip.SetToolTip(_revertDraft, "还原为已保存的取景  Ctrl+Z");
    _revertDraft.Click += (_, _) => RevertDraft();
    _revertDraft.Visible = false;
    _designButton.Dock = DockStyle.None;
    ConfigureButton(_outputButton, "取景效果", false);
    _outputButton.AccessibleName = "预览 Codex 取景效果";
    _outputButton.Click += (_, _) => SetOutputPreview(!_showOutput);
    _toolTip.SetToolTip(_outputButton, "按 Codex 窗口比例预览，再次点按查看完整原画");
    framingActions.Controls.AddRange([_designButton, _outputButton, _revertDraft]);
    framingActions.Layout += (_, _) =>
    {
      var side = framingActions.Height;
      int width = framingActions.Width;
      var gap = LogicalToDeviceUnits(6);
      int available = Math.Max(1, width - (_revertDraft.Visible ? side + gap : 0));
      _outputButton.StudioIconOnly = available < LogicalToDeviceUnits(204);
      int output = _outputButton.StudioIconOnly ? side : (available - gap) / 2;
      int main = Math.Max(1, available - output - gap);
      _designButton.SetBounds(0, 0, main, side);
      _outputButton.SetBounds(main + gap, 0, output, side);
      _revertDraft.SetBounds(width - side, 0, side, side);
    };
    groups.Controls.Add(framingActions);
    AddSelect("壁纸适配", "set-fit", ["填满窗口", "完整显示"], [0, 1], 0);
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
      if (field == "effect-blur")
      {
        AddSection("此壁纸的滤镜");
        AddSelect("水平翻转", "effect-flip", ["关闭", "开启"], [0, 1], 0);
      }
      AddSlider(label, field, min, max, fallback, unit);
    }
    groups = appearance;
    AddSelect("液态玻璃", "glass-enabled", ["关闭", "开启"], [0, 1], 1);
    AddSelect("顶部渐变", "glass-top-fade", ["关闭", "开启"], [0, 1], 1);
    var chromeToggle = new StudioToggle
    {
      Text = "顶栏与侧栏", AccessibleName = "顶栏与侧栏玻璃", Dock = DockStyle.Top,
      Height = 33, Margin = new Padding(3, 0, 3, 1), BackColor = Surface, ForeColor = TextPrimary,
    };
    readers.Add(values =>
    {
      int count = WallpaperAppearance.ChromeEnabledCount(values);
      chromeToggle.Enabled = values.GetValueOrDefault("glass-enabled", 1) == 1;
      chromeToggle.Checked = chromeToggle.Enabled && count == 3;
      chromeToggle.Detail = chromeToggle.Enabled && count is > 0 and < 3 ? "部分开启" : null;
      var state = !chromeToggle.Enabled ? "液态玻璃已关闭" : count == 3 ? "全部开启" : count == 0 ? "全部关闭" : "部分开启，点击全部开启";
      chromeToggle.AccessibleDescription = $"顶部菜单、会话标题栏和侧栏。{state}";
      _toolTip.SetToolTip(chromeToggle, $"顶部菜单、会话标题栏和侧栏。{state}。也可在下方分别调整。");
    });
    chromeToggle.Click += async (_, _) => await SaveAsync("glass-chrome", chromeToggle.Checked ? 1 : 0);
    groups.Controls.Add(chromeToggle);
    var chromeHint = CreateLabel("同时切换顶部菜单、会话标题栏和侧栏", 9f, FontStyle.Regular, TextMuted);
    chromeHint.AutoSize = true;
    chromeHint.MaximumSize = new Size(LogicalToDeviceUnits(290), 0);
    chromeHint.Margin = new Padding(3, 0, 3, 4);
    groups.Controls.Add(chromeHint);
    var glassMap = new StudioGlassMap { Dock = DockStyle.Top, Margin = new Padding(0, 2, 0, 4), BackColor = Surface };
    groups.Controls.Add(glassMap);
    _toolTip.SetToolTip(glassMap, "选择区域或按方向键切换。圆点表示该区域有单独设置。");
    readers.Add(glassMap.RefreshOverrides);
    var regionHeader = new TableLayoutPanel
    {
      ColumnCount = 2, RowCount = 1, Height = 33, BackColor = Surface, Dock = DockStyle.Top,
      Margin = new Padding(0, 1, 0, 2),
    };
    regionHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    regionHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 97));
    var regionToggle = new StudioToggle
    {
      Text = glassMap.SelectedLabel + "玻璃", AccessibleName = "启用当前区域的玻璃效果", Dock = DockStyle.Fill,
      Margin = new Padding(3, 0, 10, 0), BackColor = Surface, ForeColor = TextPrimary,
    };
    regionHeader.Controls.Add(regionToggle, 0, 0);
    groups.Controls.Add(regionHeader);
    static string RegionKey(string region, string field) => $"region-{region}-{field}";
    static int RegionFallback(string region, string field, IReadOnlyDictionary<string, int> values) => field switch
    {
      "enabled" => region switch
      {
        "sidebar" => values.GetValueOrDefault("glass-sidebar", 0),
        "menu" or "titlebar" => values.GetValueOrDefault("glass-titlebar", 0),
        "composer" or "assistant" => 1,
        _ => 0,
      },
      "blur" when region == "composer" => 1,
      "blur" => values.GetValueOrDefault("glass-blur", 12),
      "gloss" => values.GetValueOrDefault("glass-gloss", 80),
      _ => region switch { "sidebar" or "menu" or "titlebar" => 40, "composer" or "user" => 30, "assistant" => 14, _ => 0 },
    };
    readers.Add(values =>
    {
      var region = glassMap.SelectedKey;
      var key = RegionKey(region, "enabled");
      regionToggle.Enabled = values.GetValueOrDefault("glass-enabled", 1) == 1;
      regionToggle.Checked = regionToggle.Enabled && values.GetValueOrDefault(key, RegionFallback(region, "enabled", values)) == 1;
      regionToggle.AccessibleDescription = values.ContainsKey(key) ? "当前区域使用单独设置" : "当前区域跟随默认开关";
    });
    regionToggle.Click += async (_, _) => await SaveAsync(RegionKey(glassMap.SelectedKey, "enabled"), regionToggle.Checked ? 1 : 0);

    void AddRegionSlider(string label, string field, int maximum, string unit)
    {
      var row = new TableLayoutPanel
      {
        ColumnCount = 4, RowCount = 1, Dock = DockStyle.Top, Height = 32,
        Margin = new Padding(0, 1, 0, 1), BackColor = Surface,
      };
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 57));
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 62));
      row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
      var caption = CreateLabel(label, 9.1f, FontStyle.Regular, TextPrimary);
      caption.Margin = new Padding(3, 0, 0, 0);
      caption.TextAlign = ContentAlignment.MiddleLeft;
      caption.Dock = DockStyle.Fill;
      var readout = new StudioReadout { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleRight, ForeColor = Accent, Margin = Padding.Empty };
      var slider = new StudioSlider { Minimum = 0, Maximum = maximum, AccessibleName = $"当前区域的{label}",
        Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Surface };
      readout.Attach(slider);
      var reset = new ActionButton(ActionGlyph.Reset);
      ConfigureButton(reset, $"复位{label}", false);
      reset.StudioIconOnly = true;
      reset.Dock = DockStyle.Fill;
      reset.Margin = new Padding(2, 2, 0, 2);
      reset.BackColor = Surface;
      reset.AccessibleName = "复位分区" + label;
      _toolTip.SetToolTip(reset, $"让{label}跟随这张壁纸的默认值");
      reset.Click += async (_, _) => await SaveAsync(RegionKey(glassMap.SelectedKey, field), -1);
      string? dragRegion = null;
      cancelEdits.Add(() => { dragRegion = null; slider.CancelEdit(); readout.CancelEdit(); });
      slider.MouseDown += (_, args) => { if (args.Button == MouseButtons.Left) dragRegion = glassMap.SelectedKey; };
      slider.ValueChanged += (_, _) =>
      {
        readout.Text = $"{slider.Value}{unit}";
        if (!reading && !_disposed && slider.Enabled)
        {
          var region = dragRegion ?? glassMap.SelectedKey;
          live[RegionKey(region, field)] = slider.Value;
          if (field == "gloss" && region == glassMap.SelectedKey) glassMap.PreviewGloss(slider.Value);
        }
      };
      slider.ValueCommitted += async (_, _) =>
      {
        var region = dragRegion ?? glassMap.SelectedKey;
        dragRegion = null;
        await SaveAsync(RegionKey(region, field), slider.Value);
      };
      readers.Add(values =>
      {
        if (slider.Capture) return;
        slider.Enabled = readout.Enabled = regionToggle.Enabled && regionToggle.Checked;
        var region = glassMap.SelectedKey;
        var key = RegionKey(region, field);
        var hasOverride = values.TryGetValue(key, out var current);
        slider.Value = Math.Clamp(hasOverride ? current : RegionFallback(region, field, values), 0, maximum);
        if (field == "gloss") glassMap.PreviewGloss(slider.Enabled ? slider.Value : 0);
        reset.Enabled = slider.Enabled && hasOverride;
        readout.Text = !hasOverride && field == "transparency" ? "自动" : $"{slider.Value}{unit}";
        readout.ForeColor = hasOverride ? Accent : TextMuted;
        caption.ForeColor = slider.Enabled ? TextPrimary : TextMuted;
        var hint = field switch
        {
          "gloss" when region is "composer" or "user" or "assistant" => "调节边缘高光和鼠标追光，设为 0 可关闭。",
          "gloss" => "调节边缘高光，设为 0 可关闭。",
          "transparency" => "数值越大，壁纸越清晰。文字看不清时，点复位恢复自动透明度。",
          _ => "数值越大，玻璃背后的画面越模糊。",
        };
        if (_toolTip.GetToolTip(caption) != hint) _toolTip.SetToolTip(caption, hint);
        slider.AccessibleDescription = (hasOverride ? "当前区域使用单独设置。" : "当前区域跟随默认值。") + hint;
      });
      row.Controls.Add(caption, 0, 0);
      row.Controls.Add(slider, 1, 0);
      row.Controls.Add(readout, 2, 0);
      row.Controls.Add(reset, 3, 0);
      groups.Controls.Add(row);
    }
    AddRegionSlider("雾化", "blur", 24, " px");
    AddRegionSlider("高光", "gloss", 100, "%");
    AddRegionSlider("透明度", "transparency", 100, "%");
    var breathingRow = new TableLayoutPanel
    {
      ColumnCount = 2, RowCount = 1, Dock = DockStyle.Top, Height = 33,
      Margin = new Padding(0, 1, 0, 1), BackColor = Surface,
    };
    breathingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    breathingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
    var breathingToggle = new StudioToggle
    {
      Text = "边框呼吸光", AccessibleName = "输入框边框呼吸光", Dock = DockStyle.Fill,
      Margin = new Padding(3, 0, 10, 0), BackColor = Surface, ForeColor = TextPrimary,
    };
    const string breathingHint = "空闲和输入时沿边框移动，鼠标经过时切为追光。关闭玻璃或将高光设为 0 时不显示。";
    _toolTip.SetToolTip(breathingToggle, breathingHint);
    breathingToggle.AccessibleDescription = breathingHint;
    breathingToggle.Click += async (_, _) => await SaveAsync("region-composer-breathing", breathingToggle.Checked ? 1 : 0);
    var breathingReset = new ActionButton(ActionGlyph.Reset);
    ConfigureButton(breathingReset, "复位边框呼吸光", false);
    breathingReset.StudioIconOnly = true;
    breathingReset.Dock = DockStyle.Fill;
    breathingReset.Margin = new Padding(2, 2, 0, 2);
    breathingReset.BackColor = Surface;
    breathingReset.AccessibleName = "复位边框呼吸光";
    _toolTip.SetToolTip(breathingReset, "让边框呼吸光跟随这张壁纸的默认值");
    breathingReset.Click += async (_, _) => await SaveAsync("region-composer-breathing", -1);
    breathingRow.Controls.Add(breathingToggle, 0, 0);
    breathingRow.Controls.Add(breathingReset, 1, 0);
    groups.Controls.Add(breathingRow);
    readers.Add(values =>
    {
      breathingRow.Visible = glassMap.SelectedKey == "composer";
      var gloss = values.GetValueOrDefault("region-composer-gloss", RegionFallback("composer", "gloss", values));
      breathingToggle.Enabled = regionToggle.Enabled && regionToggle.Checked && gloss > 0;
      breathingToggle.Checked = values.GetValueOrDefault("region-composer-breathing", 1) == 1;
      breathingReset.Enabled = breathingToggle.Enabled && values.ContainsKey("region-composer-breathing");
    });
    var resetRegion = new ActionButton(ActionGlyph.Reset) { Dock = DockStyle.Top, Height = 33, Margin = new Padding(0, 3, 0, 6) };
    ConfigureButton(resetRegion, "复位本区", false);
    resetRegion.AccessibleName = "复位本区玻璃";
    resetRegion.Dock = DockStyle.Fill;
    resetRegion.Margin = new Padding(0, 1, 0, 1);
    _toolTip.SetToolTip(resetRegion, "清除本区的单独设置，重新跟随默认值");
    resetRegion.Click += async (_, _) =>
    {
      var region = glassMap.SelectedKey;
      foreach (var field in new[] { "enabled", "blur", "gloss", "transparency", "breathing" }) live.Remove(RegionKey(region, field));
      await SaveAsync(RegionKey(region, "reset"), 0);
    };
    readers.Add(values =>
    {
      var prefix = $"region-{glassMap.SelectedKey}-";
      resetRegion.Enabled = values.GetValueOrDefault("glass-enabled", 1) == 1 &&
        new[] { "enabled", "blur", "gloss", "transparency", "breathing" }.Any(field => values.ContainsKey(prefix + field));
    });
    regionHeader.Controls.Add(resetRegion, 1, 0);
    glassMap.SelectedChanged += (_, _) =>
    {
      regionToggle.Text = glassMap.SelectedLabel + "玻璃";
      regionToggle.AccessibleName = regionToggle.Text;
      ReadSettings();
    };
    AddSection("此壁纸的玻璃与配色");
    AddSelect("Codex 配色", "palette-mode", ["随壁纸", "跟随 Codex", "浅色", "深色"], [0, 1, 2, 3], 0);
    groups.Controls.Add(revealRow);
    groups.Controls.Add(panelRow);
    AddSlider("雾化", "glass-blur", 0, 24, 12, " px");
    AddSlider("边缘高光", "glass-gloss", 0, 100, 80, "%");
    AddSelect("侧栏默认开关", "glass-sidebar", ["关闭", "开启"], [0, 1], 0);
    AddSelect("顶部默认开关", "glass-titlebar", ["关闭", "开启"], [0, 1], 0);
    AddSection("通用设置");
    AddSelect("外观弹窗缩放", "set-panel-scale", ["85%", "100%", "115%", "130%", "150%"], [85, 100, 115, 130, 150], 100);

    groups = playback;
    groups.Controls.Add(BuildSceneWidgetControls());
    var transport = new TableLayoutPanel
    {
      Height = 56,
      ColumnCount = 2,
      RowCount = 1,
      Dock = DockStyle.Top,
      Margin = new Padding(0, 3, 0, 7),
      BackColor = Surface,
    };
    transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    transport.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 53));
    groups.Controls.Add(transport);
    _transport.Dock = DockStyle.Fill;
    _transport.Margin = new Padding(0, 2, 2, 2);
    _transport.StudioDetailFont = StudioTypography.For(9f, FontStyle.Regular);
    ConfigureButton(_transport, "暂停播放", false);
    _transport.Click += async (_, _) => await ToggleWallpaperPlaybackAsync();
    var next = new ActionButton(ActionGlyph.Next)
    {
      Dock = DockStyle.Fill,
      Margin = new Padding(4, 2, 0, 2),
      StudioIconOnly = true,
    };
    ConfigureButton(next, "下一张", false);
    _toolTip.SetToolTip(next, "切换到轮播中的下一张壁纸");
    next.MouseEnter += (_, _) => _rotation.HintNextActive();
    next.MouseLeave += (_, _) => _rotation.HintNext(null);
    next.Click += async (_, _) => await RunOperationAsync("正在切换壁纸…", async () =>
    {
      if (await _rotation.NextAsync(active: true) is null)
        throw new InvalidOperationException("当前列表没有可切换的壁纸。");
    }, "已切换到下一张壁纸。");
    transport.Controls.Add(_transport, 0, 0);
    transport.Controls.Add(next, 1, 0);

    var focus = new StudioToggle
    {
      Text = "专注模式",
      AccessibleName = "专注模式",
      Dock = DockStyle.Top,
      Height = 34,
      Margin = new Padding(3, 0, 3, 5),
      BackColor = Surface,
      ForeColor = TextPrimary,
    };
    _toolTip.SetToolTip(focus, "暂时隐藏壁纸，减少干扰");
    focus.Click += async (_, _) =>
    {
      bool focused = focus.Checked;
      focus.Enabled = false;
      try
      {
        await RunOperationAsync("正在更新专注模式…",
          () => _service.SetPlaybackAsync(focused ? "focus" : "unfocus", _lifetime.Token),
          focused ? "专注模式已开启。" : "专注模式已关闭。");
      }
      finally { if (!_disposed) { focus.Enabled = true; RefreshStatus(); } }
    };
    groups.Controls.Add(focus);
    AddSelect("性能模式", "scene-performance", ["智能模式", "画质优先", "均衡模式", "节能模式", "自定义"], [0, 1, 2, 3, 4], 0);
    AddSelect("场景帧率上限", "scene-fps", ["15 FPS", "24 FPS", "30 FPS", "45 FPS", "60 FPS"], [15, 24, 30, 45, 60], 60);
    AddSelect("场景分辨率上限", "scene-resolution", ["原始", "360p", "480p", "540p", "720p", "900p", "1080p", "1440p", "2160p"], [0, 360, 480, 540, 720, 900, 1080, 1440, 2160], 0);
    _inspectPlaylist.Dock = DockStyle.Top;
    _inspectPlaylist.Height = 53;
    _inspectPlaylist.Margin = new Padding(0, 10, 0, 6);
    _inspectPlaylist.StudioDetailFont = StudioTypography.For(9f, FontStyle.Regular);
    ConfigureButton(_inspectPlaylist, "管理播放列表", false);
    _inspectPlaylist.Click += (_, _) =>
    {
      var favorites = _favoritesButton.StudioSelected;
      ShowWallpaperEngine(favorites);
      if (favorites) _embeddedGallery?.FocusFavoritePlayback();
      else _embeddedGallery?.ShowPlaylistMenu();
    };
    groups.Controls.Add(_inspectPlaylist);
    var clear = new ActionButton(ActionGlyph.Trash) { Dock = DockStyle.Top, Height = 33, Margin = Padding.Empty };
    ConfigureButton(clear, "清除壁纸", false);
    clear.BackColor = Surface;
    clear.ForeColor = TextMuted;
    clear.Click += async (_, _) => await RunOperationAsync("正在清除当前壁纸…",
      () => _rotation.ClearWallpaperAsync(_lifetime.Token), "已清除当前壁纸。");
    groups.Controls.Add(clear);
    readers.Add(values =>
    {
      bool paused = values.GetValueOrDefault("paused") == 1;
      _transport.Text = paused ? "继续播放壁纸" : "暂停播放壁纸";
      _transport.Glyph = paused ? ActionGlyph.Resume : ActionGlyph.Pause;
      bool suspended = paused || values.GetValueOrDefault("focused") == 1;
      if (_playbackSuspended != suspended)
      {
        _playbackSuspended = suspended;
        UpdatePlaylistStatus();
      }
      if (focus.Enabled) focus.Checked = values.GetValueOrDefault("focused") == 1;
      clear.Text = _rotation.StandardEnabled || _rotation.FavoriteEnabled ? "清除壁纸并停止轮播" : "清除壁纸";
    });
    _refreshStudioSettings = ReadSettings;
    ReadSettings();
    return [playback, picture, appearance];
  }

  private Control MakeSliderRow(string title, StudioSlider slider, Label value)
  {
    var row = new TableLayoutPanel
    {
      Height = 50,
      Dock = DockStyle.Top,
      Margin = new Padding(0, 3, 0, 2),
      Padding = new Padding(0, 6, 0, 0),
      ColumnCount = 2,
      RowCount = 2,
      BackColor = Surface,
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
    if (value is StudioReadout readout)
    {
      readout.Attach(slider);
      _toolTip.SetToolTip(value, $"输入数值 · 范围 {slider.Minimum}–{slider.Maximum}");
    }
    if (slider.ResetValue is int initial)
    {
      caption.DoubleClick += (_, _) => slider.Commit(initial);
      _toolTip.SetToolTip(caption, $"双击恢复默认值 {initial}");
      _toolTip.SetToolTip(slider, $"双击或按 Ctrl + 0 恢复 {initial}");
    }
    slider.Dock = DockStyle.Fill;
    slider.Margin = Padding.Empty;
    slider.BackColor = Surface;
    row.Controls.Add(caption, 0, 0);
    row.Controls.Add(value, 1, 0);
    row.Controls.Add(slider, 0, 1);
    row.SetColumnSpan(slider, 2);
    return row;
  }
}
