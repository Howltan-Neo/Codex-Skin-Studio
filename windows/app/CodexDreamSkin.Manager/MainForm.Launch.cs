namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private void AddCodexLaunchMenu()
  {
    var launch = new ToolStripMenuItem("Codex 启动方式") { Tag = ActionGlyph.Window };
    var prefer = new ToolStripMenuItem("优先唤回已有皮肤窗口")
    {
      Tag = ActionGlyph.Link,
      Checked = _settings.PreferExistingCodex,
      ToolTipText = "从带壁纸快捷方式或 Studio 托盘打开时，直接回到原窗口。关闭后会重新应用皮肤。",
    };
    prefer.Click += (_, _) =>
    {
      var previous = _settings.PreferExistingCodex;
      try
      {
        _settings.PreferExistingCodex = !previous;
        _settingsStore.Save(_settings);
        prefer.Checked = !previous;
        ShowMessage(prefer.Checked ? "下次直接唤回已有皮肤窗口。" : "下次打开时会重新应用皮肤。", false);
      }
      catch (Exception error)
      {
        _settings.PreferExistingCodex = previous;
        ShowError(error);
      }
    };
    launch.DropDownItems.Add(prefer);
    if (StudioUpdateInstaller.IsRegisteredInstallation())
    {
      launch.DropDownItems.Add("创建带壁纸启动的桌面快捷方式", null,
        (_, _) => CreateDesktopShortcut()).Tag = ActionGlyph.Link;
    }
    launch.DropDownItems.Add("查看启动说明", null, (_, _) => ShowLaunchGuide(requested: true)).Tag = ActionGlyph.List;
    _managementMenu.Items.Add(launch);
  }

  // Older updaters run Setup silently. Offer the choice in the new manager,
  // independent of the preview pane, transient status messages and login.
  private readonly Panel _launchGuide = new() { Dock = DockStyle.Top, Visible = false };
  private readonly ActionButton _createShortcut = new(ActionGlyph.Link);
  private readonly ActionButton _dismissGuide = new(ActionGlyph.Close);
  private readonly Label _guideTitle = new(), _guideHint = new();
  private static string DesktopDirectory => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

  private void BuildLaunchGuide()
  {
    _launchGuide.Height = 62;
    _launchGuide.Padding = new Padding(10, 0, 10, 7);
    _launchGuide.AccessibleName = "Codex 启动说明";
    var card = new StudioSurface { Dock = DockStyle.Fill };
    _guideTitle.Font = StudioTypography.For(10f, FontStyle.Bold);
    _guideTitle.ForeColor = TextPrimary;
    _guideHint.Font = StudioTypography.For(9f, FontStyle.Regular);
    _guideHint.ForeColor = TextMuted;
    _guideTitle.TextAlign = _guideHint.TextAlign = ContentAlignment.MiddleLeft;
    ConfigureButton(_createShortcut, "创建桌面图标", true);
    ConfigureButton(_dismissGuide, "暂不创建", false);
    _createShortcut.Click += (_, _) => CreateDesktopShortcut();
    _dismissGuide.Click += (_, _) => _launchGuide.Hide();
    card.Controls.AddRange([_guideTitle, _guideHint, _createShortcut, _dismissGuide]);
    card.Layout += (_, _) =>
    {
      int Px(int value) => card.LogicalToDeviceUnits(value);
      var y = (card.Height - Px(32)) / 2;
      _dismissGuide.SetBounds(card.Width - Px(103), y, Px(93), Px(32));
      _createShortcut.SetBounds(_dismissGuide.Left - Px(135), y, Px(128), Px(32));
      int right = _createShortcut.Visible ? _createShortcut.Left : _dismissGuide.Left;
      int width = Math.Max(1, right - Px(22));
      _guideTitle.SetBounds(Px(13), card.Height / 2 - Px(21), width, Px(22));
      _guideHint.SetBounds(Px(13), card.Height / 2 + Px(1), width, Px(20));
      if (_createShortcut.Visible)
      {
        const string detail = "用它打开带皮肤的 Codex，默认优先唤回已有窗口。原版图标可能另开普通窗口。";
        _guideHint.Text = TextRenderer.MeasureText(detail, _guideHint.Font).Width <= width
          ? detail : "原版图标可能另开普通窗口。";
      }
    };
    _launchGuide.Controls.Add(card);
    Controls.Add(_launchGuide);
  }

  private void SetLaunchNotice(string title, string hint, bool offer = false)
  {
    _guideTitle.Text = title;
    _guideHint.Text = hint;
    _createShortcut.Visible = offer;
    _dismissGuide.Text = offer ? "暂不创建" : "知道了";
    _dismissGuide.Glyph = offer ? ActionGlyph.Close : ActionGlyph.Apply;
    _launchGuide.Show();
    _guideTitle.Parent!.PerformLayout();
    // A development build has no installer-owned launcher to offer.
    _settingsStore.MarkLaunchGuideShown(persist: StudioUpdateInstaller.IsRegisteredInstallation());
  }

  private void ShowLaunchGuide(bool requested = false)
  {
    if (!_shown || _disposed || (!requested && _settingsStore.LaunchGuideShown) ||
        !Visible || WindowState == FormWindowState.Minimized) return;
    const string hint = "原版图标可能另开普通窗口。";
    if (!StudioUpdateInstaller.IsRegisteredInstallation())
    {
      SetLaunchNotice("从 Studio 打开带皮肤的 Codex", hint);
      return;
    }
    const string startMenu = "开始菜单 → Codex - 带壁纸启动";
    try
    {
      var state = AutoStartManager.InspectCodexDesktopShortcut(StudioUpdateInstaller.InstallRoot(), DesktopDirectory);
      if (state == DesktopShortcutState.Owned)
        SetLaunchNotice("桌面已有「Codex - 带壁纸启动」", "用它打开皮肤窗口。" + hint);
      else if (state == DesktopShortcutState.Conflict)
        SetLaunchNotice(startMenu, "桌面已有同名文件，已保留原文件。");
      else
        SetLaunchNotice(startMenu, hint, offer: true);
    }
    catch (Exception)
    {
      SetLaunchNotice(startMenu, "桌面入口暂不可用，请从开始菜单启动。");
    }
  }

  private void CreateDesktopShortcut()
  {
    try
    {
      // Recheck installation and link ownership at click time, even if the
      // desktop changed while the guide was visible.
      AutoStartManager.CreateCodexDesktopShortcut(StudioUpdateInstaller.InstallRoot(), DesktopDirectory);
      SetLaunchNotice("桌面已就绪 · Codex - 带壁纸启动", "双击图标即可打开带皮肤的 Codex。");
    }
    catch (Exception)
    {
      SetLaunchNotice("未能创建桌面图标", "请检查桌面权限或同名文件。原文件已保留。");
    }
  }

  // Called on the UI thread by the shortcut, its pipe message and the tray.
  // A double click during a cold start must not queue another apply.
  internal async void OpenManagedCodex()
  {
    if (_disposed || _openingCodex || _launchProgress is not null) return;
    _openingCodex = true;
    var token = _lifetime.Token;
    try
    {
      var preferExisting = _settings.PreferExistingCodex;
      if (preferExisting)
      {
        var recall = await Task.Run(_service.TryRecallCodex, token);
        if (_disposed || recall == CodexRecallResult.Presented) return;
        if (recall == CodexRecallResult.Background)
        {
          _trayIcon.ShowBalloonTip(3000, DisplayName, "带皮肤的 Codex 已在运行。请从任务栏切回原窗口。", ToolTipIcon.Info);
          return;
        }
      }
      if (_launchProgress is not null) return;
      while (_busy && !_disposed) await Task.Delay(150, token);
      if (!_disposed) await StartFromStudioAsync(allowClose: false, preferExisting: preferExisting);
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception error) { if (!_disposed) { ShowManager(); ShowError(error); } }
    finally { _openingCodex = false; }
  }
}
