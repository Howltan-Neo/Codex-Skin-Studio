using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

// A small map of Codex's glass surfaces. Selection changes only the inspector;
// it does not itself write any appearance setting.
internal sealed class StudioGlassMap : Control
{
  internal static readonly string[] RegionKeys = ["menu", "sidebar", "titlebar", "user", "assistant", "composer"];
  private static readonly string[] Labels = ["顶部菜单", "侧栏", "会话标题栏", "我的消息", "助手回复", "输入框"];
  private static readonly string[][] RegionFields = RegionKeys
    .Select(key => (key == "composer" ? new[] { "enabled", "blur", "gloss", "transparency", "breathing" } :
      new[] { "enabled", "blur", "gloss", "transparency" }).Select(field => $"region-{key}-{field}").ToArray())
    .ToArray();
  private int _selected = 1, _hover = -1, _customized, _previewGloss;

  internal void PreviewGloss(int value)
  {
    value = Math.Clamp(value, 0, 100);
    if (value == _previewGloss) return;
    _previewGloss = value;
    Invalidate(Rectangle.Inflate(RegionBounds(_selected), Px(2), Px(2)));
  }

  internal void RefreshOverrides(IReadOnlyDictionary<string, int> values)
  {
    int mask = 0;
    for (var i = 0; i < RegionFields.Length; i++)
    {
      foreach (var key in RegionFields[i])
      {
        if (!values.ContainsKey(key)) continue;
        mask |= 1 << i;
        break;
      }
    }
    if (mask == _customized) return;
    _customized = mask;
    Invalidate();
  }

  private bool IsCustom(int index) => (_customized & (1 << index)) != 0;

  internal StudioGlassMap()
  {
    SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
      ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    TabStop = true;
    Cursor = Cursors.Hand;
    Height = 133;
    AccessibleName = "选择玻璃区域";
    AccessibleDescription = "选择示意图中的区域，或用方向键切换后调整下方设置。";
    AccessibleRole = AccessibleRole.Pane;
  }

  internal string SelectedKey => RegionKeys[_selected];
  internal string SelectedLabel => Labels[_selected];
  internal event EventHandler? SelectedChanged;
  private int Px(int value) => Math.Max(1, (int)Math.Round(value * DeviceDpi / 96d));

  private Rectangle RegionBounds(int index)
  {
    int pad = Px(4), gap = Px(3), width = Math.Max(1, Width - 2 * pad), height = Math.Max(1, Height - 2 * pad);
    int top = Math.Max(Px(20), height * 15 / 100);
    int sidebar = Math.Max(Px(42), width * 24 / 100);
    int contentX = pad + sidebar + gap;
    int contentWidth = Math.Max(1, width - sidebar - gap);
    int remaining = Math.Max(1, height - top - gap);
    int titleHeight = Math.Max(Px(20), remaining * 18 / 100);
    int composerHeight = Math.Max(Px(22), remaining * 23 / 100);
    int messagesY = pad + top + gap + titleHeight + gap;
    int composerY = pad + height - composerHeight;
    int messageHeight = Math.Max(2, (composerY - messagesY - 2 * gap) / 2);
    return index switch
    {
      0 => new Rectangle(pad, pad, width, top),
      1 => new Rectangle(pad, pad + top + gap, sidebar, remaining),
      2 => new Rectangle(contentX, pad + top + gap, contentWidth, titleHeight),
      3 => new Rectangle(contentX + contentWidth / 4, messagesY, contentWidth - contentWidth / 4, messageHeight),
      4 => new Rectangle(contentX, messagesY + messageHeight + gap, contentWidth - contentWidth / 4, messageHeight),
      _ => new Rectangle(contentX, composerY, contentWidth, composerHeight),
    };
  }

  private void SelectRegion(int index)
  {
    if (index < 0 || index >= RegionKeys.Length || index == _selected) return;
    _selected = index;
    Invalidate();
    if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Selection, index + 1);
    SelectedChanged?.Invoke(this, EventArgs.Empty);
  }

  protected override void OnPaint(PaintEventArgs e)
  {
    base.OnPaint(e);
    var t = StudioTheme.Current;
    var g = e.Graphics;
    g.Clear(Parent?.BackColor ?? t.Surface);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.Half;
    for (int i = 0; i < RegionKeys.Length; i++)
    {
      var rect = RegionBounds(i);
      if (rect.Width < 4 || rect.Height < 4) continue;
      bool active = i == _selected;
      var fillColor = SystemInformation.HighContrast ? active ? SystemColors.Highlight : SystemColors.Window :
        active ? t.Accent : i == _hover ? t.Selection : t.Raised;
      var edgeColor = SystemInformation.HighContrast ? SystemColors.WindowText : active ? t.Accent : t.Raised;
      var ink = SystemInformation.HighContrast ? active ? SystemColors.HighlightText : SystemColors.WindowText : active ? t.OnAccent : i == _hover ? t.Accent : t.Muted;
      using var path = ActionButton.Round(rect, Math.Min(Math.Min(rect.Width, rect.Height), Px(10)));
      using var fill = new SolidBrush(fillColor);
      using var edge = new Pen(edgeColor, active ? Math.Max(1f, DeviceDpi / 96f * 1.5f) : 1f);
      g.FillPath(fill, path);
      g.DrawPath(edge, path);
      if (active && _previewGloss > 0 && !SystemInformation.HighContrast)
      {
        // Show the two grazing edges at the selected intensity. The fill and
        // label stay on their original accessible accent colour.
        Color Light(float gain) => Color.FromArgb((int)(_previewGloss * gain), Color.White);
        using var shine = new LinearGradientBrush(rect, Color.White, Color.White, 24f)
        {
          InterpolationColors = new ColorBlend
          {
            Colors = [Light(2.3f), Light(.8f), Light(0), Light(0), Light(1.45f)],
            Positions = [0f, .19f, .4f, .65f, 1f],
          },
        };
        using var rim = new Pen(shine, Math.Max(1.5f, DeviceDpi / 96f * 1.7f)) { Alignment = PenAlignment.Inset };
        g.DrawPath(rim, path);
      }
      if (!SystemInformation.HighContrast && i == 1)
      {
        using var line = new Pen(StudioTheme.Mix(fillColor, ink, .24f), Math.Max(1, Px(1)));
        for (int j = 0; j < 3; j++)
          foreach (var dy in new[] { rect.Top + Px(13 + j * 5), rect.Bottom - Px(13 + j * 5) })
            g.DrawLine(line, rect.Left + rect.Width / 5, dy, rect.Right - rect.Width / 5, dy);
      }
      if (i == 0)
      {
        using var dots = new SolidBrush(ink);
        for (int j = 0; j < 3; j++)
          g.FillEllipse(dots, rect.Left + Px(8 + j * 6), rect.Top + (rect.Height - Px(3)) / 2, Px(3), Px(3));
      }
      if (IsCustom(i))
      {
        using var marker = new SolidBrush(active || SystemInformation.HighContrast ? ink : t.Accent);
        int size = Px(4);
        g.FillEllipse(marker, rect.Right - Px(10), i == 1 ? rect.Top + Px(5) : rect.Top + (rect.Height - size) / 2, size, size);
      }
      TextRenderer.DrawText(g, Labels[i], StudioTypography.For(8.5f, active ? FontStyle.Bold : FontStyle.Regular),
        Rectangle.Inflate(rect, -Px(3), 0), ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
      if (active && Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(rect, -Px(3), -Px(3)));
    }
  }

  private int Hit(Point location)
  {
    for (int i = 0; i < RegionKeys.Length; i++) if (RegionBounds(i).Contains(location)) return i;
    return -1;
  }

  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button != MouseButtons.Left) return;
    Focus();
    SelectRegion(Hit(e.Location));
  }
  protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int hit = Hit(e.Location); if (hit != _hover) { _hover = hit; Invalidate(); } }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = -1; Invalidate(); }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(keyData);
  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    int index = e.KeyCode switch
    {
      Keys.Left or Keys.Up => Math.Max(0, _selected - 1),
      Keys.Right or Keys.Down => Math.Min(RegionKeys.Length - 1, _selected + 1),
      Keys.Home => 0,
      Keys.End => RegionKeys.Length - 1,
      _ => -1,
    };
    if (index < 0) return;
    SelectRegion(index);
    e.Handled = e.SuppressKeyPress = true;
  }

  protected override AccessibleObject CreateAccessibilityInstance() => new MapAccessibleObject(this);

  private sealed class MapAccessibleObject(StudioGlassMap owner) : ControlAccessibleObject(owner)
  {
    public override int GetChildCount() => RegionKeys.Length;
    public override AccessibleObject? GetChild(int index) => index >= 0 && index < RegionKeys.Length ? new RegionAccessibleObject(owner, this, index) : null;
    public override AccessibleObject? GetSelected() => GetChild(owner._selected);
    public override AccessibleObject? GetFocused() => owner.Focused ? GetChild(owner._selected) : null;
  }

  private sealed class RegionAccessibleObject(StudioGlassMap owner, AccessibleObject parent, int index) : AccessibleObject
  {
    public override string? Name { get => Labels[index]; set { } }
    public override string? Description => owner.IsCustom(index) ? "已自定义" : "跟随这张壁纸的默认值";
    public override AccessibleRole Role => AccessibleRole.RadioButton;
    public override AccessibleObject? Parent => parent;
    public override Rectangle Bounds => owner.IsHandleCreated ? owner.RectangleToScreen(owner.RegionBounds(index)) : Rectangle.Empty;
    public override string? DefaultAction => "选择";
    public override AccessibleStates State => AccessibleStates.Focusable | AccessibleStates.Selectable |
      (index == owner._selected ? AccessibleStates.Selected | AccessibleStates.Checked : 0) |
      (index == owner._selected && owner.Focused ? AccessibleStates.Focused : 0);
    public override void DoDefaultAction() { owner.Focus(); owner.SelectRegion(index); }
    public override void Select(AccessibleSelection flags) { if ((flags & AccessibleSelection.TakeFocus) != 0) owner.Focus(); if ((flags & AccessibleSelection.TakeSelection) != 0) owner.SelectRegion(index); }
  }
}
