namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private Action? _refreshSceneWidgets;

  private Control BuildSceneWidgetControls()
  {
    var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
      AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1,
      GrowStyle = TableLayoutPanelGrowStyle.AddRows, BackColor = Surface, Visible = false };
    panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    var toggles = new Dictionary<string, StudioToggle>(StringComparer.Ordinal);
    var edits = new SceneWidgetEdits();
    SceneWidgetOption[] displayed = [];
    string? shownId = null;
    long generation = 0;
    bool writing = false;
    bool refreshAfterWrite = false;

    void Render(WallpaperEngineGalleryItem item, SceneWidgetOption[] options)
    {
      if (_disposed || _gallerySelection?.Id != item.Id) return;
      displayed = options;
      var keys = options.Select(option => option.Key).ToArray();
      bool rebuild = shownId != item.Id || !toggles.Keys.SequenceEqual(keys);
      if (rebuild)
      {
        panel.SuspendLayout();
        foreach (Control control in panel.Controls.Cast<Control>().ToArray()) control.Dispose();
        panel.Controls.Clear();
        toggles.Clear();
        shownId = item.Id;
        if (options.Length > 0)
        {
          var heading = CreateLabel("此场景的小组件", 10.2f, FontStyle.Bold, TextPrimary);
          heading.AutoSize = true;
          heading.Margin = new Padding(0, 9, 0, 5);
          panel.Controls.Add(heading);
          foreach (var option in options)
          {
            var toggle = new StudioToggle { Text = option.Label, AccessibleName = option.Label,
              Dock = DockStyle.Top, Height = 34, Margin = new Padding(3, 0, 3, 5),
              BackColor = Surface, ForeColor = TextPrimary, Checked = option.Enabled };
            string key = option.Key;
            toggle.Click += async (_, _) => await WriteAsync(key, toggle.Checked);
            if (key == "audio") _toolTip.SetToolTip(toggle, "显示系统音频输出活动，不使用麦克风");
            if (key == "media") _toolTip.SetToolTip(toggle, "仅在系统播放器提供信息时显示曲名和歌手");
            toggles.Add(key, toggle);
            panel.Controls.Add(toggle);
          }
          var reset = new ActionButton(ActionGlyph.Reset) { Dock = DockStyle.Top, Height = 33, Margin = new Padding(0, 0, 0, 5) };
          ConfigureButton(reset, "恢复此场景默认组件", false);
          reset.Click += async (_, _) => await WriteAsync("reset", null);
          panel.Controls.Add(reset);
        }
        panel.ResumeLayout(true);
      }
      foreach (var option in options)
      {
        if (!toggles.TryGetValue(option.Key, out var toggle)) continue;
        toggle.Checked = option.Enabled;
        toggle.Enabled = option.Requires is null || options.Any(w => w.Key == option.Requires && w.Enabled);
        toggle.Margin = new Padding(option.Requires is null ? 3 : 18, 0, 3, 5);
      }
      panel.Visible = options.Length > 0;
    }

    async Task RefreshAsync()
    {
      if (_gallerySelection?.Id != shownId) panel.Visible = false;
      if (writing) { refreshAfterWrite = true; return; }
      var item = _gallerySelection;
      long request = ++generation;
      if (item is null) { panel.Visible = false; shownId = null; return; }
      try
      {
        // Let quick gallery navigation settle before opening the selected package.
        if (shownId != item.Id) await Task.Delay(125, _lifetime.Token);
        if (request != generation || _disposed) return;
        var options = await _service.GetSceneWidgetsAsync(item, _lifetime.Token);
        if (request == generation) Render(item, options);
      }
      catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
      catch (Exception) { if (request == generation && !_disposed) { panel.Visible = false; ShowMessage("无法读取场景组件设置。", true); } }
    }

    async Task WriteAsync(string key, bool? enabled)
    {
      var item = _gallerySelection;
      if (_disposed || item is null || item.Id != shownId) return;
      ++generation;
      // Disabling the panel moves WinForms focus to the next section, and
      // the viewport then scrolls the switch out from under the pointer.
      // Keep focus and apply dependencies immediately, including on reset.
      edits.Enqueue(key, enabled);
      Render(item, displayed.Select(option => option with
      {
        Enabled = key == "reset" ? option.DefaultEnabled :
          key == option.Key && enabled.HasValue ? enabled.Value : option.Enabled
      }).ToArray());
      if (writing) return;
      writing = true;
      try
      {
        while (!_disposed && edits.Count > 0)
        {
          var edit = edits.Take();
          try
          {
            var options = await _service.SetSceneWidgetAsync(item, edit.Key, edit.Enabled, _lifetime.Token);
            if (edits.Count == 0) Render(item, options);
          }
          catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { return; }
          catch (Exception)
          {
            if (!_disposed) ShowMessage("无法保存场景组件设置，请重试。", true);
            refreshAfterWrite = true;
          }
        }
      }
      finally
      {
        writing = false;
        if (!_disposed && refreshAfterWrite) { refreshAfterWrite = false; _ = RefreshAsync(); }
      }
    }

    _refreshSceneWidgets = () => _ = RefreshAsync();
    void OnChanged(string id)
    {
      if (_disposed || !IsHandleCreated) return;
      try
      {
        BeginInvoke((Action)(() =>
        {
          if (_disposed || _gallerySelection is not { ScenePath: not null } item || item.Id != id) return;
          _ = RefreshAsync();
          if (_previewSuspended || !Visible || _inspecting is not null || _selectionLoad is not { } selection) return;
          var token = selection.Token;
          if (_preview.DeferImage(() => _ = RestoreGalleryImageAsync(item, token))) return;
          _ = RestoreSceneStillAsync(item, ++_previewGeneration, token, widgetRefresh: true);
        }));
      }
      catch (InvalidOperationException) { }
    }
    _service.SceneWidgetsChanged += OnChanged;
    panel.Disposed += (_, _) => _service.SceneWidgetsChanged -= OnChanged;
    return panel;
  }
}
