namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private bool _playbackSuspended;
  private readonly ActionButton _revertDraft = new(ActionGlyph.Reset);
  private string? _draftKey;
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
  private bool IsAppliedSelection => _gallerySelection is { Source: "saved-theme" } theme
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
    var pending = new Dictionary<string, (int Value, long Order)>();
    var writes = new SemaphoreSlim(1, 1);
    var saved = new Dictionary<string, int>(StringComparer.Ordinal);
    var live = new Dictionary<string, int>(StringComparer.Ordinal);
    bool reading = false;
    long sequence = 0;
    const string framingSlot = "framing";
    static bool IsFraming(string key) => key is "set-fit" or "set-x" or "set-y" or "set-zoom";
    Dictionary<string, int> Values()
    {
      var values = new Dictionary<string, int>(saved, StringComparer.Ordinal);
      foreach (var (key, change) in pending) values[key] = change.Value;
      foreach (var (key, item) in live) values[key] = item;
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
        var values = Values();
        foreach (var update in readers) update(values);
        _preview.SetEffects(PreviewEffects.Read(values));
      }
      finally { reading = false; }
    }

    _receiveStudioSettings = values =>
    {
      saved = values;
      if (IsAppliedSelection && _framingReady && !_editingCrop && !_hasCropDraft &&
          !pending.ContainsKey(framingSlot) && !live.Keys.Any(IsFraming))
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
      if (IsFraming(kind))
      {
        if (!CanFrameSource) return;
        SetFramingValue(kind, value);
        if (!IsAppliedSelection || _hasCropDraft || _gallerySelection?.Source == "saved-theme")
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
      var frame = _draftFraming;
      string slot = framing ? framingSlot : kind;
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
          if (framing || kind is "set-reveal" or "set-transparency")
          {
            bool applied = framing
              ? target == _activeItem?.Id && await _service.SaveWallpaperFramingAsync(frame, wallpaper, _lifetime.Token)
              : await _service.SetWallpaperSettingAsync(kind, value, wallpaper, _lifetime.Token);
            if (!applied)
            {
              if (!_disposed && framing && target == FavoriteTarget?.Id)
              {
                _hasCropDraft = _draftFraming != _savedFraming;
                UpdateActionState();
              }
              if (!_disposed) ShowMessage("当前壁纸已切换，本次调整未写入新壁纸。", false);
              return;
            }
          }
          else await _service.SetStudioSettingAsync(kind, value, _lifetime.Token);
          if (framing)
          {
            if (!_disposed && target == FavoriteTarget?.Id) _savedFraming = frame;
          }
          else saved[kind] = value;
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
          if (pending.Count == 0) RefreshStatus();
        }
      }
    }
    _saveSetting = SaveAsync;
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
        AddSection("全局滤镜");
        AddSelect("水平翻转", "effect-flip", ["关闭", "开启"], [0, 1], 0);
      }
      AddSlider(label, field, min, max, fallback, unit);
    }
    groups = appearance;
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
    next.MouseEnter += (_, _) => _rotation.HintNext(_rotation.FavoriteEnabled);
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
    AddSelect("场景帧率", "scene-fps", ["15 FPS", "30 FPS", "60 FPS"], [15, 30, 60], 60);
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
