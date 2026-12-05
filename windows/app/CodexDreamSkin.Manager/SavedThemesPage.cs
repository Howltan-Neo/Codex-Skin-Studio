namespace CodexDreamSkin.Manager;

internal sealed class SavedThemesPage : UserControl
{
  internal const string PageTitle = "DreamSkin主题";
  private static Color Surface => StudioTheme.Current.Surface;
  private static Color TextPrimary => StudioTheme.Current.Ink;
  private static Color TextMuted => StudioTheme.Current.Muted;

  private readonly DreamSkinService _service;
  private readonly CancellationToken _cancellationToken;
  private readonly ListBox _themes = new();
  private readonly TextBox _nameBox = new();
  private readonly Label _statusLabel = new();
  private readonly ActionButton _applyButton = new(ActionGlyph.Apply);
  private readonly ActionButton _saveButton = new(ActionGlyph.SavedThemes);
  private bool _busy;

  public SavedThemesPage(DreamSkinService service, CancellationToken cancellationToken)
  {
    _service = service;
    _cancellationToken = cancellationToken;

    AccessibleName = PageTitle;
    BackColor = Surface;
    ForeColor = TextPrimary;
    Font = StudioTypography.Body;
    SuspendLayout();
    BuildLayout();
    AutoScaleDimensions = new SizeF(96F, 96F);
    AutoScaleMode = AutoScaleMode.Dpi;
    ResumeLayout();
  }

  internal event Action<SavedTheme>? ThemeApplied;

  internal Task RefreshThemesAsync() => _busy
    ? Task.CompletedTask
    : ReloadThemesAsync((_themes.SelectedItem as SavedTheme)?.Id);

  private void BuildLayout()
  {
    var layout = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      ColumnCount = 1,
      RowCount = 5,
      Padding = new Padding(16, 10, 16, 12),
      BackColor = Surface,
    };
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
    layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
    layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));

    var heading = new Label
    {
      Dock = DockStyle.Fill,
      Text = PageTitle,
      Font = StudioTypography.For(18f, FontStyle.Bold),
      ForeColor = TextPrimary,
      TextAlign = ContentAlignment.MiddleLeft,
    };
    layout.Controls.Add(heading, 0, 0);

    _themes.Dock = DockStyle.Fill;
    _themes.BorderStyle = BorderStyle.None;
    _themes.BackColor = StudioTheme.Current.Raised;
    _themes.ForeColor = TextPrimary;
    _themes.IntegralHeight = false;
    _themes.HorizontalScrollbar = true;
    _themes.AccessibleName = "DreamSkin主题列表";
    _themes.AccessibleDescription = "选择静态或动态主题后可应用到 Codex。";
    _themes.SelectedIndexChanged += (_, _) => UpdateActionState();
    layout.Controls.Add(_themes, 0, 1);

    _statusLabel.Dock = DockStyle.Fill;
    _statusLabel.ForeColor = TextMuted;
    _statusLabel.AccessibleDescription = null;
    _statusLabel.Text = "正在读取主题…";
    _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
    _statusLabel.AutoEllipsis = true;
    layout.Controls.Add(_statusLabel, 0, 2);

    var savePanel = new TableLayoutPanel
    {
      Dock = DockStyle.Fill,
      ColumnCount = 2,
      RowCount = 1,
      Margin = new Padding(0, 4, 0, 4),
    };
    savePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    savePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
    savePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136));
    var name = new StudioInput(_nameBox) { Dock = DockStyle.Fill, Margin = new Padding(0, 3, 6, 3) };
    _nameBox.PlaceholderText = "输入主题名称";
    _nameBox.MaxLength = 80;
    _nameBox.AccessibleName = "当前主题名称";
    _nameBox.TextChanged += (_, _) => UpdateActionState();
    savePanel.Controls.Add(name, 0, 0);
    StudioTheme.Current.StyleButton(_saveButton, "保存当前主题");
    _saveButton.Dock = DockStyle.Fill;
    _saveButton.AccessibleName = "保存当前主题";
    _saveButton.Click += async (_, _) => await SaveCurrentThemeAsync();
    savePanel.Controls.Add(_saveButton, 1, 0);
    layout.Controls.Add(savePanel, 0, 3);

    var actions = new FlowLayoutPanel
    {
      Dock = DockStyle.Fill,
      FlowDirection = FlowDirection.RightToLeft,
      WrapContents = false,
      BackColor = Surface,
      Padding = new Padding(0, 4, 0, 0),
    };
    StudioTheme.Current.StyleButton(_applyButton, "应用主题", primary: true);
    _applyButton.Width = 112;
    _applyButton.Height = 34;
    _applyButton.AccessibleName = "应用选中的主题";
    _applyButton.Click += async (_, _) => await ApplySelectedThemeAsync();
    actions.Controls.Add(_applyButton);
    layout.Controls.Add(actions, 0, 4);

    Controls.Add(layout);
    UpdateActionState();
  }

  private async Task ReloadThemesAsync(string? selectedId = null)
  {
    SetBusy(true);
    _statusLabel.ForeColor = TextMuted;
    _statusLabel.AccessibleDescription = null;
    _statusLabel.Text = "正在读取主题…";
    try
    {
      var themes = await _service.ListSavedThemesAsync(_cancellationToken);
      if (IsDisposed)
      {
        return;
      }
      _themes.BeginUpdate();
      try
      {
        _themes.Items.Clear();
        foreach (var theme in themes)
        {
          _themes.Items.Add(theme);
        }
        var selectedIndex = string.IsNullOrWhiteSpace(selectedId)
          ? -1
          : themes.ToList().FindIndex(theme => theme.Id.Equals(selectedId, StringComparison.Ordinal));
        if (selectedIndex >= 0)
        {
          _themes.SelectedIndex = selectedIndex;
        }
      }
      finally
      {
        _themes.EndUpdate();
      }
      _statusLabel.Text = themes.Count == 0
        ? "暂无主题。"
        : $"共 {themes.Count} 个主题，支持静态和动态壁纸。";
    }
    catch (OperationCanceledException)
    {
      _statusLabel.Text = "读取已取消。";
    }
    catch (Exception exception)
    {
      ShowError(exception);
    }
    finally
    {
      if (!IsDisposed)
      {
        SetBusy(false);
      }
    }
  }

  private async Task SaveCurrentThemeAsync()
  {
    if (_busy) return;
    var name = _nameBox.Text.Trim();
    if (name.Length == 0)
    {
      _nameBox.Focus();
      return;
    }
    SetBusy(true);
    _statusLabel.ForeColor = TextMuted;
    _statusLabel.AccessibleDescription = null;
    _statusLabel.Text = "正在保存当前主题…";
    try
    {
      var saved = await _service.SaveCurrentThemeAsync(name, _cancellationToken);
      if (IsDisposed) return;
      _nameBox.Clear();
      await ReloadThemesAsync(saved.Id);
      if (!IsDisposed)
      {
        _statusLabel.Text = $"已保存：{saved.Name}";
      }
    }
    catch (OperationCanceledException)
    {
      _statusLabel.Text = "保存已取消。";
    }
    catch (Exception exception)
    {
      ShowError(exception);
    }
    finally
    {
      if (!IsDisposed)
      {
        SetBusy(false);
      }
    }
  }

  private async Task ApplySelectedThemeAsync()
  {
    if (_busy || _themes.SelectedItem is not SavedTheme selectedTheme)
    {
      return;
    }
    SetBusy(true);
    _statusLabel.ForeColor = TextMuted;
    _statusLabel.AccessibleDescription = null;
    _statusLabel.Text = $"正在应用：{selectedTheme.Name}…";
    try
    {
      var applied = await _service.ApplySavedThemeAsync(selectedTheme.Id, _cancellationToken);
      if (IsDisposed) return;
      _statusLabel.Text = $"已应用：{applied.Name}";
      ThemeApplied?.Invoke(applied);
    }
    catch (OperationCanceledException)
    {
      _statusLabel.Text = "应用已取消。";
    }
    catch (Exception exception)
    {
      ShowError(exception);
    }
    finally
    {
      if (!IsDisposed)
      {
        SetBusy(false);
      }
    }
  }

  private void SetBusy(bool busy)
  {
    _busy = busy;
    _themes.Enabled = !busy;
    _nameBox.Enabled = !busy;
    UpdateActionState();
    UseWaitCursor = busy;
  }

  private void UpdateActionState()
  {
    _applyButton.Enabled = !_busy && _themes.SelectedItem is SavedTheme;
    _saveButton.Enabled = !_busy && !string.IsNullOrWhiteSpace(_nameBox.Text);
  }

  private void ShowError(Exception exception)
  {
    if (IsDisposed) return;
    _statusLabel.Text = exception.Message;
    _statusLabel.ForeColor = StudioTheme.Current.Error;
    _statusLabel.AccessibleDescription = exception.Message;
  }

}
