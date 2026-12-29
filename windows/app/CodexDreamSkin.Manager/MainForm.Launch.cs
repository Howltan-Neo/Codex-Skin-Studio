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
      launch.DropDownItems.Add("创建带壁纸启动的桌面快捷方式", null, (_, _) =>
      {
        try
        {
          AutoStartManager.CreateCodexDesktopShortcut(StudioUpdateInstaller.InstallRoot(),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
          ShowMessage("桌面已就绪，可双击「Codex - 带壁纸启动」。", false);
        }
        catch (Exception) { ShowMessage("未能创建快捷方式，请检查桌面权限或同名文件。原文件已保留。", true); }
      }).Tag = ActionGlyph.Link;
    }
    launch.DropDownItems.Add("查看启动说明", null, (_, _) => ShowLaunchGuide(requested: true)).Tag = ActionGlyph.List;
    _managementMenu.Items.Add(launch);
  }

  private void ShowLaunchGuide(bool requested = false)
  {
    if (_disposed || !Visible || WindowState == FormWindowState.Minimized || _busy) return;
    if (!requested && (_settingsStore.LaunchGuideShown || !_previewHeader.Visible || _feedback.HasMessage)) return;
    if (requested && !_previewHeader.Visible) RevealInspector();
    if (!_previewHeader.Visible) return;
    var hint = StudioUpdateInstaller.IsRegisteredInstallation()
      ? "开始菜单 → Codex - 带壁纸启动\n原版图标可能另开普通窗口。\n可在「更多设置」里创建桌面入口。"
      : "在 Studio 里启动带皮肤的 Codex。\n原版图标可能另开普通窗口。";
    ShowMessage(hint, false);
    _messageExpiry.Stop(); // Keep the instructions until dismissed or replaced by real feedback.
    _settingsStore.MarkLaunchGuideShown();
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
