using CodexDreamSkin.Manager;
using Microsoft.Win32;
using System.Globalization;

namespace DreamSkin.ThemeManager;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new SingleInstance();
        if (!instance.IsPrimary) return;
        ApplicationConfiguration.Initialize();
        StudioTheme.Current = StudioTheme.Resolve(0);
        using var form = new ManagerForm();
        RegisteredWaitHandle? notification = null;
        form.Shown += (_, _) => notification ??= instance.Listen(() => form.Post(form.BringBack));
        try { Application.Run(form); }
        finally { notification?.Unregister(null); }
    }
}

internal sealed partial class ManagerForm : Form
{
    internal static bool UsesChinese(string? language, CultureInfo culture) => language?.Trim().ToLowerInvariant() switch
    {
        "zh" or "zh-cn" => true,
        "en" or "en-us" => false,
        _ => culture.TwoLetterISOLanguageName == "zh"
    };

    private readonly bool chinese = UsesChinese(Environment.GetEnvironmentVariable("DREAMSKIN_LANG"), CultureInfo.CurrentUICulture);
    private string Copy(string en, string zh) => chinese ? zh : en;
    private readonly ThemeStore store;
    private readonly System.Windows.Forms.Timer refreshTimer = new() { Interval = 180 };
    private readonly System.Windows.Forms.Timer saveTimer = new() { Interval = 180 };
    private readonly List<FileSystemWatcher> watchers = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private SavedTheme? active;
    private (string Id, int? Value)? pending;
    private int revision, retries;
    private bool rendering, reading, saving, dialogOpen, dirty = true, watchDirty = true, closing, storeReady;
    private bool CanRead => !IsDisposed && !Disposing && Visible && WindowState != FormWindowState.Minimized &&
        !dialogOpen && !closing && !slider.Capture && !valueLabel.HasChildren && pending == null && !saving;
    private sealed record Snapshot(SavedTheme? Active, IReadOnlyList<SavedTheme> Rows, double? Override, int Theme);

    public ManagerForm() : this(new ThemeStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexSkinStudio"))) { }

    internal ManagerForm(ThemeStore themeStore)
    {
        store = themeStore;
        BuildWindow();
        slider.ValueChanged += (_, _) =>
        {
            if (rendering || active == null) return;
            valueLabel.Text = $"{slider.Value}%";
            pending = (active.Id, slider.Value);
            saveTimer.Stop();
            revision++;
            UpdateDelete();
            SetStatus(Copy("Release to save", "调整完成后自动保存"));
        };
        slider.ValueCommitted += (_, _) =>
        {
            if (pending != null) { saveTimer.Stop(); saveTimer.Start(); }
            else if (dirty) Schedule();
        };
        slider.MouseCaptureChanged += (_, _) => { if (!slider.Capture && dirty) Schedule(); };
        valueLabel.ControlRemoved += (_, _) => { if (dirty) Schedule(); };
        follow.Click += async (_, _) =>
        {
            if (active == null) return;
            pending = (active.Id, null);
            await SavePendingAsync();
        };
        saveTimer.Tick += async (_, _) => await SavePendingAsync();
        themes.SelectedIndexChanged += (_, _) =>
        {
            UpdateDelete();
            if (!rendering && storeReady && !saving && pending == null) ShowSelectionHint();
        };
        delete.Click += (_, _) => DeleteSelected();
        refreshTimer.Tick += async (_, _) => { refreshTimer.Stop(); await RefreshStoreAsync(); };
        Shown += async (_, _) =>
        {
            SystemEvents.UserPreferenceChanged += SystemThemeChanged;
            await RefreshStoreAsync();
        };
        Activated += (_, _) => { if (!reading) Schedule(); };
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized) { refreshTimer.Stop(); dirty = true; }
            else if (dirty) Schedule();
        };
        FormClosing += ClosingWindow;
    }

    internal void Post(Action work)
    {
        if (!IsHandleCreated || IsDisposed || Disposing) return;
        try { BeginInvoke(() => { if (!IsDisposed && !Disposing) work(); }); }
        catch (InvalidOperationException) { /* Window closed during the notification. */ }
    }

    internal void BringBack()
    {
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        Activate();
        Schedule();
    }

    private void SystemThemeChanged(object sender, UserPreferenceChangedEventArgs args) => Post(Schedule);

    private void Schedule()
    {
        dirty = true;
        if (!CanRead || reading) return;
        refreshTimer.Stop();
        refreshTimer.Interval = retries == 0 ? 180 : 650;
        refreshTimer.Start();
    }

    // Watch just the three small settings locations. Do not subscribe to
    // scene profiles, video caches or the installed runtime tree.
    private void BindChanges()
    {
        foreach (var watcher in watchers) watcher.Dispose();
        watchers.Clear();
        watchDirty = false;
        void Watch(string path, bool nested, params string[] filters)
        {
            SafeFiles.CheckPath(path);
            if (!Directory.Exists(path)) { if (path == store.Root) watchDirty = true; return; }
            var watcher = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = nested,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.DirectoryName
            };
            watchers.Add(watcher);
            foreach (string filter in filters) watcher.Filters.Add(filter);
            void Changed(object sender, FileSystemEventArgs e)
            {
                bool directory = path == store.Root && e.Name is ("active-theme" or "themes");
                Post(() => { watchDirty |= directory; Schedule(); });
            }
            watcher.Changed += Changed;
            watcher.Renamed += Changed;
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Error += (_, _) => Post(() => { watchDirty = true; Schedule(); });
            watcher.EnableRaisingEvents = true;
        }
        try
        {
            Watch(store.Root, false, "active-theme", "themes", "theme-preferences.json", "manager-settings.json");
            Watch(Path.Combine(store.Root, "active-theme"), false, "theme.json");
            Watch(store.SavedRoot, false);
            Watch(store.SavedRoot, true, "theme.json");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or StoreException or ArgumentException)
        {
            // Activation still reloads removable, missing or inaccessible paths.
            watchDirty = true;
        }
    }

    private Snapshot ReadSnapshot()
    {
        using var lease = new OperationLease();
        var selected = store.Active();
        var saved = store.List();
        var transparency = selected == null ? null : store.Override(selected.Id);
        int preference = 0;
        try
        {
            var path = Path.Combine(store.Root, "manager-settings.json");
            if (File.Exists(path)) preference = SafeFiles.ReadObject(path)["InterfaceTheme"]?.GetValue<int>() ?? 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Text.Json.JsonException or StoreException or FormatException) { /* Use the system palette. */ }
        return new Snapshot(selected, saved, transparency, preference);
    }

    private async Task RefreshStoreAsync()
    {
        if (reading || !CanRead) { dirty = true; return; }
        refreshTimer.Stop();
        reading = true;
        dirty = false;
        int version = revision;
        if (watchDirty) BindChanges();
        try
        {
            await gate.WaitAsync();
            Snapshot data;
            try { data = await Task.Run(ReadSnapshot); }
            finally { gate.Release(); }
            if (version != revision || !CanRead) { dirty = true; return; }
            retries = 0;
            Present(data);
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing || version != revision) return;
            if (ex.Message == "busy" && retries++ < 4) { dirty = true; return; }
            retries = 0;
            storeReady = slider.Enabled = follow.Enabled = delete.Enabled = false;
            SetStatus(ErrorText(ex), true);
        }
        finally
        {
            reading = false;
            if (dirty && !IsDisposed) Schedule();
        }
    }

    private async Task SavePendingAsync()
    {
        saveTimer.Stop();
        if (saving || pending == null || IsDisposed) return;
        saving = true;
        delete.Enabled = false;
        try
        {
            while (pending is { } request)
            {
                pending = null;
                revision++;
                await gate.WaitAsync();
                try
                {
                    await Task.Run(() =>
                    {
                        using var lease = new OperationLease();
                        store.SetTransparency(request.Id, request.Value);
                    });
                }
                finally { gate.Release(); }
                if (IsDisposed || slider.Capture) return;
            }
            SetStatus(Copy("Changes saved", "已保存"));
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            closing = false;
            Enabled = true;
            SetStatus(ErrorText(ex), true);
        }
        finally
        {
            saving = false;
            if (!IsDisposed)
            {
                if (closing && pending == null) Close();
                else if (pending != null && !slider.Capture) saveTimer.Start();
                else Schedule();
            }
        }
    }

    private void ClosingWindow(object? sender, FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.WindowsShutDown || pending == null && !saving) return;
        e.Cancel = true;
        closing = true;
        Enabled = false;
        if (!saving) _ = SavePendingAsync();
    }

    private void UpdateDelete() => delete.Enabled = !saving && pending == null && storeReady &&
        themes.SelectedItem is SavedTheme row && (active == null || !ThemeStore.SameThemeId(row.Id, active.Id));

    private void DeleteSelected()
    {
        if (themes.SelectedItem is not SavedTheme row || !delete.Enabled) return;
        dialogOpen = true;
        revision++;
        try
        {
            var title = new StringInfo(row.Name.ReplaceLineEndings(" "));
            var name = title.LengthInTextElements > 44 ? title.SubstringByTextElements(0, 43) + "…" : title.String;
            if (!StudioPrompt.Ask(this, Text,
                Copy("Move this theme to the Recycle Bin?", "将这个主题移到回收站？"),
                $"“{name}”\n" + Copy("The original ZIP is kept. You can restore the theme from the Recycle Bin.",
                    "原始 ZIP 文件会保留。需要时可从回收站恢复主题。"),
                Copy("Move to bin", "移到回收站"), ActionGlyph.Trash, Copy("Cancel", "取消"))) return;
            using var lease = new OperationLease();
            store.ValidateDeletion(row);
            RecycleBin.MoveDirectory(row.Directory, Handle);
            SetStatus(Copy("Moved to the Recycle Bin", "已移到回收站"));
        }
        catch (Exception ex) { SetStatus(ErrorText(ex), true); }
        finally { dialogOpen = false; Schedule(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            SystemEvents.UserPreferenceChanged -= SystemThemeChanged;
            foreach (var watcher in watchers) watcher.Dispose();
            watchers.Clear();
            saveTimer.Dispose();
            refreshTimer.Dispose();
            tips.Dispose();
            ClearGlyphs();
            Icon?.Dispose();
        }
        base.Dispose(disposing);
    }

    private string ErrorText(Exception ex) => ex.Message switch
    {
        "busy" => Copy("Another DreamSkin operation is running. Try again when it finishes.", "DreamSkin 正在执行其他操作，请完成后重试。"),
        "activeChanged" or "themeChanged" => Copy("The theme changed. Select it again and retry.", "主题已发生变化，请重新选择后重试。"),
        "activeTheme" => Copy("Switch to another theme before deleting this one.", "请先切换到其他主题再删除。"),
        "unsafePath" => Copy("The theme location contains a link or is outside the saved theme library.", "主题路径包含链接或不在已保存主题库中。"),
        "recoveryPending" => Copy("A theme import needs recovery. Open the saved themes menu in the tray, then retry.", "主题导入尚需恢复，请先打开托盘中的已保存主题菜单，再重试。"),
        "recycleFailed" => Copy("The theme could not be moved to the Recycle Bin.", "未能将主题移到回收站。"),
        _ => Copy("Theme data could not be read or saved. Check the theme files and try again.", "无法读取或保存主题数据，请检查主题文件后重试。")
    };
}
