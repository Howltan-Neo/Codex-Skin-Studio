namespace CodexDreamSkin.Manager;

internal sealed class SavedThemesPage : UserControl
{
  internal const string PageTitle = "已保存主题";
  private readonly DreamSkinService _service;
  private readonly CancellationToken _token;
  private readonly StudioGallery _themes = new();
  private readonly StudioTextField _nameBox = new();
  private readonly Label _result = new();
  private readonly ActionButton _saveButton = new(ActionGlyph.SavedThemes);
  private readonly ActionButton _manage = new(ActionGlyph.Tune);
  private readonly ActionButton _reload = new(ActionGlyph.Refresh);
  private readonly ActionButton _layoutButton = new(ActionGlyph.List);
  private readonly ToolTip _tips = new();
  private readonly Dictionary<string, WallpaperFraming> _framing = new(StringComparer.OrdinalIgnoreCase);
  private bool _busy;
  private bool _loaded;
  private bool _refreshPending;
  private bool _waitingForManager;

  internal event Action<WallpaperEngineGalleryItem, bool>? ThemeSelected;
  internal event Action? ThemeActivated;
  internal event Action? ThemesCleared;
  internal event Action<string>? Failed;
  internal void SetSuspended(bool value)
  {
    _themes.SetSuspended(value);
    if (!value && _refreshPending && Visible) _ = RefreshThemesAsync();
  }
  internal System.Windows.Media.Imaging.BitmapSource? Poster(string id) => _themes.Poster(id);
  internal void SetActive(string? id) => _themes.ActiveId = id;
  internal WallpaperFraming Framing(string id) => _framing.GetValueOrDefault(id, WallpaperFraming.Default);

  internal SavedThemesPage(DreamSkinService service, CancellationToken token)
  {
    _service = service;
    _token = token;
    var theme = StudioTheme.Current;
    AccessibleName = PageTitle;
    BackColor = theme.Surface;
    ForeColor = theme.Ink;
    Font = StudioTypography.Body;
    SuspendLayout();
    var layout = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      ColumnCount = 1,
      RowCount = 3,
      Padding = new Padding(10, 7, 10, 6),
      BackColor = theme.Surface,
    };
    layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
    layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
    var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = Padding.Empty };
    heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, RuntimeProvisioner.IsInstalledBuild ? 76 : 0));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
    heading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
    heading.Controls.Add(new Label
    {
      Text = PageTitle,
      Font = StudioTypography.For(14.5f, FontStyle.Bold),
      AutoSize = true,
      Dock = DockStyle.Fill,
      TextAlign = ContentAlignment.MiddleLeft,
    }, 0, 0);
    _result.Dock = DockStyle.Fill;
    _result.ForeColor = theme.Muted;
    _result.TextAlign = ContentAlignment.MiddleLeft;
    _result.AutoEllipsis = true;
    _result.UseMnemonic = false;
    _result.Text = "读取中…";
    heading.Controls.Add(_result, 1, 0);
    theme.StyleButton(_manage, "管理");
    _manage.Visible = RuntimeProvisioner.IsInstalledBuild;
    _manage.Dock = DockStyle.Fill;
    _manage.Margin = new Padding(1, 5, 3, 5);
    _manage.AccessibleName = "管理已保存主题";
    _tips.SetToolTip(_manage, "调整当前主题透明度，或将已保存主题移到回收站");
    _manage.Click += async (_, _) => await ManageThemesAsync();
    heading.Controls.Add(_manage, 2, 0);
    foreach (var b in new[] { _reload, _layoutButton })
    {
      theme.StyleButton(b, b == _reload ? "刷新主题" : "切换网格和列表");
      b.StudioIconOnly = true;
      b.AccessibleName = b.Text;
      b.BackColor = theme.Surface;
      b.Dock = DockStyle.Fill;
      b.Margin = new Padding(1, 5, 1, 5);
      _tips.SetToolTip(b, b.Text);
      heading.Controls.Add(b, b == _reload ? 3 : 4, 0);
    }
    _reload.Click += async (_, _) => await RefreshThemesAsync();
    _layoutButton.Click += (_, _) => _themes.SetMode(_themes.Mode == GalleryMode.Grid ? GalleryMode.List : GalleryMode.Grid, 1);
    _themes.DensityChanged += _ => _layoutButton.Glyph = _themes.Mode == GalleryMode.Grid ? ActionGlyph.List : ActionGlyph.Grid;
    _themes.EmptyAction += async () => await RefreshThemesAsync();
    _themes.AccessibleName = "已保存主题";
    _themes.AccessibleDescription = "单击预览，双击或按回车应用主题";
    _themes.Dock = DockStyle.Fill;
    _themes.SetMode(GalleryMode.Grid, 1);
    _themes.SelectionChanged += item => ThemeSelected?.Invoke(item, false);
    _themes.PreviewRequested += () =>
    {
      if (_themes.Selected is { } selected) ThemeSelected?.Invoke(selected, true);
    };
    _themes.Activated += _ => ThemeActivated?.Invoke();
    layout.Controls.Add(heading, 0, 0);
    layout.Controls.Add(_themes, 0, 1);

    var savePanel = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      ColumnCount = 2,
      RowCount = 1,
      Margin = new Padding(2, 6, 2, 1),
    };
    savePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    savePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    savePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
    _nameBox.Hint = "为当前主题命名";
    // WinForms counts UTF-16 units. Allow two per scalar and leave room
    // to report an overlong paste rather than saving a clipped name.
    _nameBox.MaxLength = WallpaperTitle.MaxCodePoints * 2 + 1;
    _nameBox.AccessibleName = "当前主题名称";
    _nameBox.TextChanged += (_, _) => UpdateSave();
    _nameBox.KeyDown += (_, e) =>
    {
      if (e.KeyCode != Keys.Enter) return;
      e.SuppressKeyPress = true;
      if (_saveButton.Enabled) _saveButton.PerformClick();
    };
    savePanel.Controls.Add(new StudioInput(_nameBox) { Dock = DockStyle.Fill, Margin = new Padding(0, 1, 6, 1) }, 0, 0);
    theme.StyleButton(_saveButton, "保存当前主题");
    _saveButton.Dock = DockStyle.Fill;
    _saveButton.AccessibleName = _saveButton.Text;
    _saveButton.Click += async (_, _) => await RefreshThemesAsync(save: true);
    savePanel.Controls.Add(_saveButton, 1, 0);
    layout.Controls.Add(savePanel, 0, 2);
    Controls.Add(layout);
    UpdateSave();
    AutoScaleDimensions = new SizeF(96, 96);
    AutoScaleMode = AutoScaleMode.Dpi;
    ResumeLayout();
  }

  private async Task ManageThemesAsync()
  {
    if (_busy || _waitingForManager) return;
    _waitingForManager = true;
    _manage.Enabled = false;
    try
    {
      using var helper = await Task.Run(_service.StartThemeManager, _token);
      if (_token.IsCancellationRequested || IsDisposed) return;
      _waitingForManager = false;
      _manage.Enabled = !_busy;
      await helper.WaitForExitAsync(_token);
      if (_token.IsCancellationRequested || IsDisposed) return;
      _refreshPending = true;
      if (Visible && FindForm()?.WindowState != FormWindowState.Minimized) await RefreshThemesAsync();
    }
    catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
      System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
    {
      if (!IsDisposed) Failed?.Invoke("无法打开主题管理器，请用 Studio 安装包修复。");
    }
    finally
    {
      _waitingForManager = false;
      if (!IsDisposed) _manage.Enabled = !_busy;
    }
  }

  private void UpdateSave() => _saveButton.Enabled = !_busy && !string.IsNullOrWhiteSpace(_nameBox.Text);

  internal async Task RefreshThemesAsync(bool save = false, bool reuse = false)
  {
    if (_busy) return;
    var name = _nameBox.Text.Trim();
    if (save && WallpaperTitle.Limit(name) != name)
    {
      Failed?.Invoke($"主题名称最多 {WallpaperTitle.MaxCodePoints} 个字符，请缩短后再保存。");
      return;
    }
    _refreshPending = false;
    if (reuse && _loaded && _themes.Selected is { } previous)
      ThemeSelected?.Invoke(previous, false);
    _busy = true;
    UpdateSave();
    _manage.Enabled = _reload.Enabled = _nameBox.Enabled = false;
    var id = _themes.Selected?.Id;
    try
    {
      _result.Text = save ? "保存中…" : "读取中…";
      if (!save && _themes.ItemCount == 0) _themes.SetEmpty("正在读取主题…");
      if (save)
      {
        var saved = await _service.SaveCurrentThemeAsync(name, _token);
        if (IsDisposed) return;
        id = saved.Id;
        _nameBox.Clear();
      }
      var list = await _service.ListSavedThemesAsync(_token);
      var data = await Task.Run(() => list.Select(t =>
      {
        _token.ThrowIfCancellationRequested();
        return _service.SavedThemePreview(t);
      }).ToArray(), _token);
      if (IsDisposed || _token.IsCancellationRequested) return;
      _framing.Clear();
      foreach (var entry in data) _framing[entry.Item.Id] = entry.Framing;
      var items = data.Select(v => v.Item).ToArray();
      _themes.SetEmpty("在下方输入名称，保存当前使用的主题。");
      _themes.SetItems(items, refresh: true);
      _result.Text = save ? $"已保存 · {items.Length} 个" : $"{items.Length} 个";
      _loaded = true;
      if (!save) id = _themes.Selected?.Id ?? id;
      if (id is null || !_themes.ContainsId(id)) id = _themes.ActiveId;
      if (id is null || !_themes.ContainsId(id))
        id = items.FirstOrDefault(t => t.PreviewPath is not null &&
          t.Type != "empty")?.Id ?? items.FirstOrDefault()?.Id;
      _themes.SelectId(id, reveal: true);
      if (Visible && _themes.Selected is { } item) ThemeSelected?.Invoke(item, false);
      else if (items.Length == 0) ThemesCleared?.Invoke();
    }
    catch (OperationCanceledException) when (_token.IsCancellationRequested) { }
    catch (Exception error)
    {
      if (IsDisposed) return;
      _result.Text = save ? "保存失败" : "读取失败";
      if (!save) _themes.SetEmpty("暂时无法读取已保存的主题。", retry: true);
      Failed?.Invoke(error is InvalidOperationException ? "主题服务暂不可用，请重试。" : "无法读取主题，请检查文件后刷新。");
    }
    finally
    {
      if (!IsDisposed)
      {
        _busy = false;
        _reload.Enabled = _nameBox.Enabled = true;
        _manage.Enabled = !_waitingForManager;
        UpdateSave();
        if (_refreshPending && !_token.IsCancellationRequested && Visible &&
            FindForm()?.WindowState != FormWindowState.Minimized) _ = RefreshThemesAsync();
      }
    }
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _tips.Dispose();
    base.Dispose(disposing);
  }
}
