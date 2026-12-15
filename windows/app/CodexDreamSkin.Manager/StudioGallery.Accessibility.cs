namespace CodexDreamSkin.Manager;

internal sealed partial class StudioGallery
{
  protected override AccessibleObject CreateAccessibilityInstance() => new ListAccessibility(this);

  private sealed class ListAccessibility(StudioGallery owner) : ControlAccessibleObject(owner)
  {
    public override string? Description => owner._items.Count == 0 ? owner._emptyText : base.Description;
    public override string? DefaultAction => owner.HasEmptyAction ? owner.EmptyLabel : base.DefaultAction;
    public override void DoDefaultAction()
    {
      if (owner.HasEmptyAction && owner.Enabled) owner.EmptyAction?.Invoke();
      else base.DoDefaultAction();
    }
    private LocateOverlay? Locator => owner._locate is { Visible: true } button ? button : null;
    public override int GetChildCount() => owner._items.Count + (Locator is null ? 0 : 1);
    public override AccessibleObject? GetChild(int index) => owner.Item(index) is { } item
      ? new ItemAccessibility(owner, item.Id, this) : index == owner._items.Count ? Locator?.AccessibilityObject : null;
    public override AccessibleObject? GetSelected() => GetChild(owner._selection);
    public override AccessibleObject? GetFocused() => owner.Focused ? GetSelected() : Locator is { Focused: true } button ? button.AccessibilityObject : null;
    public override AccessibleObject? HitTest(int x, int y)
    {
      var point = new Point(x, y);
      if (Locator is { } button && button.Region?.IsVisible(button.PointToClient(point)) == true)
        return button.AccessibilityObject;
      return GetChild(owner.ItemAt(owner.PointToClient(point))) ?? base.HitTest(x, y);
    }
  }

  private sealed class ItemAccessibility(StudioGallery owner, string id, AccessibleObject parent) : AccessibleObject
  {
    private int Index => owner.Index(id);
    private WallpaperEngineGalleryItem? Entry => owner.Item(Index);
    public override AccessibleObject Parent => parent;
    public override AccessibleRole Role => AccessibleRole.ListItem;
    public override string? Name { get => Entry?.Title; set { } }
    public override string? Description => Entry is { } item ?
      item.TypeLabel + (owner.ActiveId == id ? "，使用中" : "") + (owner.IsFavorite?.Invoke(id) == true ? "，已收藏" : "") +
        (owner.DraftOrder?.TryGetValue(id, out var ordinal) == true ? $"，播放列表第 {ordinal} 项" : "") +
      (item.CanApply ? "" : "，无法应用") : null;
    public override Rectangle Bounds => Index < 0 || owner.IsDisposed ? Rectangle.Empty
      : owner.RectangleToScreen(Rectangle.Intersect(owner.ClientRectangle, owner.ItemBounds(Index)));
    public override AccessibleStates State => AccessibleStates.Selectable | AccessibleStates.Focusable |
      (Index == owner._selection ? AccessibleStates.Selected | (owner.Focused ? AccessibleStates.Focused : 0) : 0) |
      (Index < 0 || !owner.Visible || Bounds.IsEmpty ? AccessibleStates.Offscreen : 0);
    public override string DefaultAction => owner.DraftOrder is null ? "预览" : "切换列表选择";
    public override void Select(AccessibleSelection flags)
    {
      if (Index < 0 || owner.IsDisposed) return;
      if (flags.HasFlag(AccessibleSelection.TakeFocus)) owner.Focus();
      owner.SelectIndex(Index, true, owner.DraftOrder is null);
    }
    public override void DoDefaultAction()
    {
      Select(AccessibleSelection.TakeFocus);
      if (Entry is not { } item || !owner.Enabled) return;
      if (owner.DraftOrder is not null) owner.Activated?.Invoke(item);
      else owner.PreviewRequested?.Invoke();
    }
  }
}
