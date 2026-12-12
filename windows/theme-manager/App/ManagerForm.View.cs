using CodexDreamSkin.Manager;
using System.Drawing.Drawing2D;

namespace DreamSkin.ThemeManager;

internal sealed partial class ManagerForm
{
    private readonly ToolTip tips = new() { InitialDelay = 470, ReshowDelay = 100 };
    private readonly StudioSurface overview = new(), library = new();
    private readonly Label caption = LabelFor(9.5f);
    private readonly Label activeLabel = LabelFor(15f, FontStyle.Bold);
    private readonly Label setting = LabelFor(9.5f);
    private readonly Label libraryCaption = LabelFor(11.5f, FontStyle.Bold);
    private readonly Label total = LabelFor(9f);
    private readonly Label status = LabelFor(9f);
    private readonly Label noThemes = LabelFor(9.5f);
    private readonly StudioReadout valueLabel = new() { TextAlign = ContentAlignment.MiddleRight };
    private readonly StudioSlider slider = new() { Maximum = 100, Minimum = 0 };
    private readonly ActionButton follow = new(ActionGlyph.Reset), delete = new(ActionGlyph.Trash);
    private readonly ListBox themes = new()
    {
        IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed,
        DisplayMember = nameof(SavedTheme.Name)
    };
    private int hovered = -1;
    private Bitmap? mutedGlyph, accentGlyph;
    private int glyphDpi;
    private bool feedback, arranging;
    private int Px(int value) => LogicalToDeviceUnits(value);
    private static StudioTheme Theme => StudioTheme.Current;

    private static Label LabelFor(float size, FontStyle style = FontStyle.Regular) => new()
    {
        AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
        Font = StudioTypography.For(size, style)
    };

    private void BuildWindow()
    {
        SuspendLayout();
        Text = Copy("Codex Skin Studio  ·  Themes", "Codex Skin Studio  ·  主题管理");
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.None;
        Font = StudioTypography.Body;
        DoubleBuffered = true;
        StartPosition = FormStartPosition.CenterScreen;
        caption.Text = Copy("Current theme", "当前主题");
        activeLabel.Text = Copy("Loading…", "正在读取…");
        setting.Text = Copy("Transparency", "透明度");
        libraryCaption.Text = Copy("Saved themes", "已保存主题");
        total.TextAlign = ContentAlignment.MiddleRight;
        noThemes.TextAlign = ContentAlignment.MiddleCenter;
        noThemes.Text = Copy("Import a theme from the DreamSkin tray to get started.", "从 DreamSkin 托盘导入主题后即可在这里管理。");
        noThemes.Visible = false;
        slider.AccessibleName = setting.Text;
        slider.Enabled = follow.Enabled = delete.Enabled = false;
        slider.TabIndex = 0;
        valueLabel.TabIndex = 1;
        valueLabel.Attach(slider);
        valueLabel.AccessibleName = Copy("Enter transparency", "输入透明度");
        valueLabel.AccessibleDescription = Copy("Press Enter to edit, 0 to 100", "按回车编辑，可输入 0 到 100");
        follow.TabIndex = 2;
        themes.AccessibleName = libraryCaption.Text;
        themes.TabIndex = 0;
        delete.TabIndex = 2;
        themes.DrawItem += DrawTheme;
        themes.MouseMove += (_, e) => SetHot(themes.IndexFromPoint(e.Location));
        themes.MouseLeave += (_, _) => SetHot(-1);
        themes.KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Delete && delete.Enabled) { e.SuppressKeyPress = true; DeleteSelected(); }
        };
        overview.Controls.AddRange([caption, activeLabel, setting, slider, valueLabel, follow]);
        library.Controls.AddRange([libraryCaption, total, noThemes, themes]);
        overview.TabIndex = 0;
        library.TabIndex = 1;
        Controls.AddRange([overview, library, status, delete]);
        SetPalette(Theme);
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(Px(540), screen.Width - Px(20)), Math.Min(Px(462), screen.Height - Px(65)));
        Resize += (_, _) => Arrange();
        DpiChanged += (_, _) => BeginInvoke(Arrange);
        HandleCreated += (_, _) =>
        {
            Theme.StyleCaption(Handle);
            Arrange();
        };
        themes.HandleCreated += (_, _) => Theme.StyleNativeScroll(themes);
        Arrange();
        ResumeLayout();
    }

    private void SetPalette(StudioTheme theme)
    {
        ClearGlyphs();
        StudioTheme.Current = theme;
        BackColor = theme.Canvas;
        overview.BackColor = library.BackColor = slider.BackColor = themes.BackColor = theme.Surface;
        ForeColor = themes.ForeColor = setting.ForeColor = theme.Ink;
        caption.ForeColor = total.ForeColor = noThemes.ForeColor = status.ForeColor = theme.Muted;
        valueLabel.ForeColor = theme.Accent;
        theme.StyleButton(follow, Copy("Follow theme", "跟随主题"));
        theme.StyleButton(delete, Copy("Move to Recycle Bin…", "移到回收站…"));
        delete.BackColor = theme.Surface;
        delete.ForeColor = theme.Error;
        if (IsHandleCreated) theme.StyleCaption(Handle);
        if (themes.IsHandleCreated) theme.StyleNativeScroll(themes);
        Invalidate(true);
    }

    private void Arrange()
    {
        if (arranging || WindowState == FormWindowState.Minimized) return;
        arranging = true;
        try
        {
            var screen = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(Px(420), screen.Width), Math.Min(Px(374), screen.Height));
            var size = ClientSize;
            int pad = Px(15), x = Px(18), width = Math.Max(Px(284), size.Width - 2 * pad);
            int inner = width - 2 * x, followWidth = Px(chinese ? 111 : 136);
            overview.SetBounds(pad, pad, width, Px(154));
            caption.SetBounds(x, Px(12), inner - followWidth - Px(8), Px(23));
            activeLabel.SetBounds(x, Px(36), inner, Px(40));
            follow.SetBounds(width - x - followWidth, Px(10), followWidth, Px(30));
            setting.SetBounds(x, Px(85), inner - Px(65), Px(26));
            valueLabel.SetBounds(width - x - Px(64), Px(85), Px(64), Px(26));
            slider.SetBounds(x - Px(6), Px(111), inner + Px(12), Px(31));
            int bottom = size.Height - pad - Px(36);
            library.SetBounds(pad, overview.Bottom + Px(10), width, Math.Max(Px(88), bottom - overview.Bottom - Px(22)));
            libraryCaption.SetBounds(x, Px(8), inner - Px(78), Px(31));
            total.SetBounds(width - x - Px(77), Px(8), Px(77), Px(31));
            int rowPad = Px(9);
            themes.SetBounds(rowPad, Px(43), width - 2 * rowPad, Math.Max(Px(30), library.Height - Px(51)));
            themes.ItemHeight = Px(40);
            noThemes.SetBounds(x, Px(40), inner, library.Height - Px(47));
            int action = Px(chinese ? 140 : 197);
            delete.SetBounds(size.Width - pad - action, bottom, action, Px(36));
            status.SetBounds(pad + Px(3), bottom - Px(5), width - action - Px(14), Px(46));
        }
        finally { arranging = false; }
    }

    private void SetHot(int index)
    {
        if (hovered == index) return;
        if ((uint)hovered < themes.Items.Count) themes.Invalidate(themes.GetItemRectangle(hovered));
        hovered = index;
        if ((uint)index < themes.Items.Count) themes.Invalidate(themes.GetItemRectangle(index));
        tips.SetToolTip(themes, index >= 0 && index < themes.Items.Count &&
            themes.Items[index] is SavedTheme row ? row.Name : null);
    }

    private void ClearGlyphs()
    {
        mutedGlyph?.Dispose();
        accentGlyph?.Dispose();
        mutedGlyph = accentGlyph = null;
    }

    private void DrawTheme(object? sender, DrawItemEventArgs e)
    {
        var g = e.Graphics;
        using var bg = new SolidBrush(themes.BackColor);
        g.FillRectangle(bg, e.Bounds);
        if ((uint)e.Index >= themes.Items.Count || themes.Items[e.Index] is not SavedTheme row) return;
        bool current = active != null && ThemeStore.SameThemeId(row.Id, active.Id);
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        var theme = Theme;
        var area = Rectangle.Inflate(e.Bounds, -1, -Px(2));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var shape = ActionButton.Round(area, Px(13));
        if (selected || hovered == e.Index)
        {
            using var fill = new SolidBrush(selected ? theme.Selection : theme.Hover);
            g.FillPath(fill, shape);
        }
        if (e.State.HasFlag(DrawItemState.Focus) && themes.Focused && ShowFocusCues)
        {
            using var focus = new Pen(theme.Accent);
            g.DrawPath(focus, shape);
        }
        var color = selected ? theme.Accent : theme.Ink;
        if (glyphDpi != DeviceDpi) { ClearGlyphs(); glyphDpi = DeviceDpi; }
        var glyph = selected
            ? accentGlyph ??= ActionButton.DrawGlyph(ActionGlyph.SavedThemes, color, glyphDpi)
            : mutedGlyph ??= ActionButton.DrawGlyph(ActionGlyph.SavedThemes, theme.Muted, glyphDpi);
        g.DrawImageUnscaled(glyph, area.Left + Px(9), area.Top + (area.Height - glyph.Height)/2);
        int badge = current ? Px(chinese ? 66 : 88) : 0;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, row.Name, Font, new Rectangle(area.Left + Px(36), area.Y,
            Math.Max(1, area.Width - badge - Px(53)), area.Height), color, flags);
        if (!current) return;
        int left = area.Right - badge;
        using var dot = new SolidBrush(theme.IsDark ? Color.FromArgb(101, 219, 168) : Color.FromArgb(15, 147, 101));
        g.FillEllipse(dot, left, area.Y + (area.Height - Px(6))/2, Px(6), Px(6));
        TextRenderer.DrawText(g, Copy("In use", "使用中"), StudioTypography.For(9f, FontStyle.Regular),
            new Rectangle(left + Px(11), area.Y, badge - Px(13), area.Height), theme.Muted, flags);
    }

    private void SetStatus(string message, bool error = false)
    {
        feedback = true;
        status.Visible = true;
        status.ForeColor = error ? Theme.Error : Theme.Muted;
        status.Text = message;
        tips.SetToolTip(status, message);
        status.AccessibleDescription = message;
    }

    private void ShowSelectionHint()
    {
        var hint = themes.SelectedItem is not SavedTheme row
            ? Copy("Select a saved theme to manage it.", "选择已保存的主题进行管理。")
            : active != null && ThemeStore.SameThemeId(row.Id, active.Id)
                ? Copy("Switch themes to remove this one.", "此主题正在使用，切换后才可移除。")
                : Copy("You can restore it from the Recycle Bin.", "移除后可从回收站恢复。");
        SetStatus(hint);
        feedback = false;
    }

    private void Present(Snapshot snapshot)
    {
        rendering = true;
        try
        {
            var desired = StudioTheme.Resolve(snapshot.Theme);
            if (Theme != desired) SetPalette(desired);
            var selected = (themes.SelectedItem as SavedTheme)?.Directory;
            bool currentChanged = active != snapshot.Active || !storeReady;
            active = snapshot.Active;
            storeReady = true;
            activeLabel.Text = active?.Name ?? Copy("No active theme", "暂无当前主题");
            tips.SetToolTip(activeLabel, activeLabel.Text);
            slider.Enabled = follow.Enabled = active != null;
            slider.Value = (int)Math.Round(snapshot.Override ?? active?.AuthoredTransparency ?? 30, MidpointRounding.AwayFromZero);
            slider.ResetValue = active?.AuthoredTransparency;
            setting.Text = Copy("Transparency", "透明度") + (active != null && snapshot.Override == null
                ? Copy("   ·   Following theme", "   ·   跟随主题") : "");
            valueLabel.Text = active != null ? $"{slider.Value}%" : "—";
            follow.Enabled = active != null && snapshot.Override != null;
            var rows = snapshot.Rows;
            total.Text = Copy($"{rows.Count}", $"{rows.Count} 个");
            if (!themes.Items.Cast<SavedTheme>().SequenceEqual(rows))
            {
                int top = themes.TopIndex;
                themes.BeginUpdate();
                try
                {
                    SetHot(-1);
                    themes.Items.Clear();
                    themes.Items.AddRange(rows.Cast<object>().ToArray());
                    if (selected != null) themes.SelectedItem = rows.FirstOrDefault(r =>
                        string.Equals(r.Directory, selected, StringComparison.OrdinalIgnoreCase));
                    if (top >= 0 && top < rows.Count) themes.TopIndex = top;
                }
                finally { themes.EndUpdate(); }
            }
            if (currentChanged) themes.Invalidate();
            themes.Visible = rows.Count > 0;
            noThemes.Visible = rows.Count == 0;
            if (!feedback || currentChanged) ShowSelectionHint();
            status.Visible = rows.Count > 0 || feedback;
            UpdateDelete();
        }
        finally { rendering = false; }
    }
}
