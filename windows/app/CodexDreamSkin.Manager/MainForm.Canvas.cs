namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private TableLayoutPanel _previewFooter = null!;
  private TableLayoutPanel _cropActions = null!;
  private readonly Panel _precisionTools = new();
  private readonly Label _zoomCaption = new();
  private readonly StudioReadout _zoomReadout = new();
  private readonly StudioNumber _cropX = new() { Minimum = 0, Maximum = 100 };
  private readonly StudioNumber _cropY = new() { Minimum = 0, Maximum = 100 };
  private readonly StudioToggle _thirds = new();
  private readonly Label _cropHelp = new();
  private readonly StudioNavigator _navigator = new() { Visible = false };
  private bool _expandedLayout, _wideCanvas, _updatingPosition, _splitInspector;

  private readonly ActionButton _compareButton = new(ActionGlyph.Compare);
  private bool _comparing;

  private void CreateComparison()
  {
    ConfigureButton(_compareButton, "按住对比", false);
    _compareButton.ForeColor = TextMuted;
    _compareButton.BackColor = SurfaceRaised;
    _compareButton.AccessibleName = "按住查看原图，松开恢复调整";
    _toolTip.SetToolTip(_compareButton, @"按住查看原图，松开恢复调整   \");
    _compareButton.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) CompareOriginal(true); };
    _compareButton.MouseUp += (_, _) => CompareOriginal(false);
    _compareButton.MouseCaptureChanged += (_, _) => { if (!_compareButton.Capture) CompareOriginal(false); };
    _compareButton.KeyDown += (_, e) => { if (e.KeyData == Keys.Space) CompareOriginal(true); };
    _compareButton.KeyUp += (_, e) => { if (e.KeyCode == Keys.Space) CompareOriginal(false); };
    _compareButton.LostFocus += (_, _) => CompareOriginal(false);
    _compareButton.VisibleChanged += (_, _) => { if (!_compareButton.Visible) CompareOriginal(false); };
  }

  private void CompareOriginal(bool pressed)
  {
    if (_comparing == pressed || _disposed || (pressed && (!_compareButton.Visible || !_preview.HasMedia))) return;
    _comparing = pressed;
    _preview.CompareOriginal(pressed);
    _compareButton.StudioSelected = pressed;
    UpdateActionState();
  }

  protected override bool ProcessKeyPreview(ref Message m)
  {
    const int KeyDownMessage = 0x100, KeyUpMessage = 0x101;
    if (m.WParam == (nint)Keys.OemPipe)
    {
      if (m.Msg == KeyUpMessage && _comparing)
      {
        CompareOriginal(false);
        return true;
      }
      if (m.Msg == KeyDownMessage && ModifierKeys == Keys.None && _compareButton.Visible &&
          Control.FromHandle(m.HWnd) is not TextBoxBase)
      {
        CompareOriginal(true);
        return true;
      }
    }
    return base.ProcessKeyPreview(ref m);
  }

  private bool _navigatorReady;

  private void RefreshNavigator(bool sourceChanged = false)
  {
    if (_disposed) return;
    bool show = _editingCrop && _wideCanvas && _navigator.Visible && !_previewSuspended && _preview.HasMedia;
    if (_navigatorReady == show && (!show || !sourceChanged)) return;
    _navigatorReady = show;
    if (show) _navigator.SetSource(_preview.SourceSize, _preview.NavigatorSource);
    else _navigator.SetSource(Size.Empty, null);
  }

  private void CreatePrecisionTools()
  {
    _precisionTools.Visible = false;
    _precisionTools.Dock = DockStyle.Top;
    _zoomCaption.Text = "缩放";
    _zoomCaption.ForeColor = TextPrimary;
    _zoomCaption.TextAlign = ContentAlignment.MiddleLeft;
    _zoomReadout.TextAlign = ContentAlignment.MiddleRight;
    _zoomReadout.ForeColor = Accent;
    _zoomReadout.Attach(_cropZoom);
    _cropHelp.Text = "Ctrl + 0  重置      Ctrl + Enter  应用";
    _cropHelp.ForeColor = TextMuted;
    _cropHelp.Font = StudioTypography.For(9f, FontStyle.Regular);
    var x = CreateLabel("水平位置", 9.5f, FontStyle.Regular, TextPrimary);
    var y = CreateLabel("垂直位置", 9.5f, FontStyle.Regular, TextPrimary);
    x.TextAlign = y.TextAlign = ContentAlignment.MiddleLeft;
    _cropX.AccessibleName = "水平位置百分比";
    _cropY.AccessibleName = "垂直位置百分比";
    _cropX.BackColor = _cropY.BackColor = SurfaceRaised;
    _cropX.ForeColor = _cropY.ForeColor = TextPrimary;
    _cropX.ValueChanged += (_, _) => Position(true);
    _cropY.ValueChanged += (_, _) => Position(false);
    void Position(bool horizontal)
    {
      if (_updatingPosition || _updatingCropTools || !_editingCrop || _busy) return;
      _draftFraming = horizontal ? _draftFraming with { X = (double)_cropX.Value / 100 }
        : _draftFraming with { Y = (double)_cropY.Value / 100 };
      _preview.SetFraming(_draftFraming, true);
      UpdateCropHint();
    }
    _thirds.Text = "三分构图线";
    _thirds.AccessibleName = "三分构图线";
    _thirds.BackColor = Surface;
    _thirds.ForeColor = TextPrimary;
    _thirds.CheckedChanged += (_, _) => _preview.SetGuides(_editingCrop && _thirds.Checked);
    _navigator.BackColor = Surface;
    _navigator.VisibleChanged += (_, _) => RefreshNavigator();
    _navigator.Moved += next =>
    {
      if (_busy || !_editingCrop || _comparing) return;
      _draftFraming = next.Normalize();
      _preview.SetFraming(_draftFraming, true);
      UpdateCropHint();
    };
    _toolTip.SetToolTip(_navigator, "拖动取景框调整位置，也可以用方向键移动，按住 Shift 微调。");
    _precisionTools.Controls.AddRange([x, _cropX, y, _cropY, _thirds, _navigator, _cropHelp]);
    _precisionTools.Resize += (_, _) =>
    {
      int Px(int value) => _precisionTools.LogicalToDeviceUnits(value);
      var width = _precisionTools.Width;
      int input = Math.Min(width / 2, Px(98));
      for (int row = 0; row < 2; row++)
      {
        var caption = row == 0 ? x : y;
        var number = row == 0 ? _cropX : _cropY;
        caption.SetBounds(0, Px(8 + row * 40), Math.Max(1, width - input), Px(32));
        number.SetBounds(width - input, Px(8 + row * 40), input, Px(32));
      }
      _thirds.SetBounds(Px(2), Px(89), Math.Max(1, width - Px(4)), Px(34));
      int available = _precisionTools.Height;
      int mapHeight = Math.Min(Px(26) + width * 9 / 16, available - Px(174));
      bool showMap = mapHeight >= Px(114) && width >= Px(208);
      if (showMap) _navigator.SetBounds(0, Px(133), width, mapHeight);
      _navigator.Visible = showMap;
      int helpTop = showMap ? _navigator.Bottom + Px(8) : Px(138);
      _cropHelp.SetBounds(Px(2), helpTop, Math.Max(1, width - Px(4)), Px(30));
      _cropHelp.Visible = available >= _cropHelp.Bottom;
    };
    _designTools.Controls.AddRange([_zoomCaption, _zoomReadout, _precisionTools]);
    _zoomCaption.Visible = _zoomReadout.Visible = false;
  }

  private void ArrangeFooter(bool insideCanvas)
  {
    _previewFooter.Height = LogicalToDeviceUnits(43);
    _previewFooter.Dock = insideCanvas ? DockStyle.None : DockStyle.Bottom;
    _previewSlot.Active = insideCanvas;
    _preview.UseSquareCorners(insideCanvas);
  }

  // A short split-screen window has room beside the image, but very little
  // space below it. The two panes share the same draft and focused controls.
  private void LayoutSplitInspector(Panel panel, bool show)
  {
    int Px(int n) => panel.LogicalToDeviceUnits(n);
    if (show != _splitInspector)
    {
      _splitInspector = show;
      _previewSlot.Dock = _previewActionsSlot.Dock = _appearanceControls[1].Dock =
        show ? DockStyle.None : DockStyle.Top;
      _appearanceControls[0].Dock = show ? DockStyle.None : DockStyle.Fill;
      if (!show) _appearanceControls[1].Height = Px(44);
      ArrangeFooter(show);
    }
    if (!show) return;
    var size = panel.ClientSize;
    int gap = Px(16), footer = Px(43), tab = Px(40), title = Px(29), meta = Px(23);
    int right = Math.Clamp((int)Math.Round((size.Width - gap) * .49), Px(232), Px(317));
    int left = Math.Max(1, size.Width - gap - right);
    int stage = Math.Max(1, size.Height - footer - title - meta - Px(10));
    panel.SuspendLayout();
    try
    {
      _selectionTitle.Height = title;
      _selectionTitle.Padding = new Padding(0, Px(4), 0, 0);
      _selectionMeta.Parent!.Height = meta;
      _previewSlot.SetBounds(0, 0, left, stage);
      _previewActionsSlot.SetBounds(0, stage, left, title + meta);
      _previewActions.SetBounds(0, 0, left, title + meta);
      _previewFooter.SetBounds(0, size.Height - footer, left, footer);
      _appearanceControls[1].SetBounds(left + gap, 0, right, tab);
      _appearanceControls[0].SetBounds(left + gap, tab, right, Math.Max(1, size.Height - tab));
      var target = _pictureSelected && !_previewTarget.IsEmpty ? _previewTarget
        : _preview.HasMedia ? _preview.SourceSize : new Size(16, 9);
      FitStage(target, Px(8));
    }
    finally { panel.ResumeLayout(true); }
  }

  private void FitStage(Size target, int margin)
  {
    int stageWidth = Math.Max(1, _previewSlot.Width - 2 * margin);
    int stageHeight = Math.Max(1, _previewSlot.Height - 2 * margin);
    double scale = Math.Min(stageWidth / (double)Math.Max(1, target.Width),
      stageHeight / (double)Math.Max(1, target.Height));
    int width = Math.Max(1, (int)Math.Round(target.Width * scale));
    int height = Math.Max(1, (int)Math.Round(target.Height * scale));
    _preview.SetBounds((_previewSlot.Width - width) / 2, (_previewSlot.Height - height) / 2, width, height);
  }

  private void LayoutCanvas(Panel panel)
  {
    int Px(int value) => panel.LogicalToDeviceUnits(value);
    bool expanded = _editingCrop || _focusPreview;
    if (expanded != _expandedLayout)
    {
      _expandedLayout = expanded;
      _previewSlot.Dock = _previewActionsSlot.Dock = expanded ? DockStyle.None : DockStyle.Top;
      ArrangeFooter(expanded);
      if (!expanded)
      {
        _previewFooter.ColumnStyles[0].Width = Px(43);
        _favoriteCurrent.Visible = true;
        _selectionTitle.Visible = true;
        _selectionMeta.Parent!.Visible = true;
        _previewSlot.BackColor = Surface;
        _designTools.Visible = _precisionTools.Visible = false;
        _zoomCaption.Visible = _zoomReadout.Visible = false;
        _preview.BackColor = Surface;
        return;
      }
    }
    if (!expanded) return;
    int w = panel.ClientSize.Width, h = panel.ClientSize.Height;
    if (w < 8 || h < 8) return;
    _wideCanvas = _editingCrop && w >= Px(790) && h >= Px(414);
    bool compact = h < Px(460);
    int pad = Px(_wideCanvas ? 17 : 9);
    int side = Math.Clamp((int)Math.Round(w * .255), Px(255), Px(326));
    _selectionTitle.Height = Px(compact ? 24 : 32);
    _selectionTitle.Padding = new Padding(0, Px(compact ? 0 : 4), 0, 0);
    _selectionMeta.Parent!.Height = Px(23);
    _selectionMeta.Parent.Visible = !(_editingCrop && compact && !_wideCanvas);
    _selectionTitle.Visible = !(_editingCrop && h < Px(350));
    _previewFooter.ColumnStyles[0].Width = _editingCrop ? 0 : Px(43);
    _favoriteCurrent.Visible = !_editingCrop;
    _designTools.Visible = _editingCrop;
    int titleH = (_selectionTitle.Visible ? _selectionTitle.Height : 0) +
      (_selectionMeta.Parent.Visible ? _selectionMeta.Parent.Height : 0);
    _previewSlot.SuspendLayout();
    _previewActionsSlot.SuspendLayout();
    _designTools.SuspendLayout();
    try
    {
      if (_wideCanvas)
      {
        _previewSlot.SetBounds(0, 0, w - side - pad, h);
        _previewActionsSlot.SetBounds(w - side, 0, side, h - Px(49));
        _previewFooter.SetBounds(w - side, h - Px(43), side, Px(43));
        _previewActions.SetBounds(0, 0, side, _previewActionsSlot.Height);
      }
      else if (_editingCrop)
      {
        int toolsH = Px(compact ? 101 : 122);
        int band = titleH + toolsH;
        int stageH = Math.Max(Px(42), h - band - Px(48) - pad);
        int actions = Math.Min(w, Px(520));
        _previewSlot.SetBounds(0, 0, w, stageH);
        _previewActionsSlot.SetBounds((w - actions) / 2, stageH + pad, actions, band);
        _previewActions.SetBounds(0, 0, actions, band);
        _previewFooter.SetBounds((w - actions) / 2, h - Px(43), actions, Px(43));
      }
      else
      {
        int band = Math.Max(Px(45), titleH);
        int buttons = Math.Min(w / 2, Px(260));
        _previewSlot.SetBounds(0, 0, w, Math.Max(1, h - band - pad));
        _previewActionsSlot.SetBounds(0, h - band, Math.Max(1, w - buttons - pad), band);
        _previewActions.SetBounds(0, 0, _previewActionsSlot.Width, band);
        _previewFooter.SetBounds(w - buttons, h - band + (band - Px(43)) / 2, buttons, Px(43));
      }
      if (_editingCrop) ArrangeCropControls(compact, titleH);
      RefreshNavigator();
      var target = _editingCrop && !_previewTarget.IsEmpty ? _previewTarget
        : _preview.HasMedia ? _preview.SourceSize : new Size(16, 9);
      int margin = Math.Min(Px(_wideCanvas ? 18 : 10), _previewSlot.Height / 10);
      FitStage(target, margin);
      UpdateCropHint();
    }
    finally
    {
      _designTools.ResumeLayout(true);
      _previewActionsSlot.ResumeLayout(true);
      _previewSlot.ResumeLayout(true);
    }
  }

  private void ArrangeCropControls(bool compact, int titleH)
  {
    int Px(int n) => LogicalToDeviceUnits(n);
    int width = _previewActions.Width;
    _designTools.Height = Math.Max(1, _previewActions.Height - titleH);
    int height = _designTools.Height;
    _precisionTools.Visible = _zoomCaption.Visible = _zoomReadout.Visible = _wideCanvas;
    _cropMode.Dock = _cropHint.Dock = _cropZoom.Dock = _cropActions.Dock = _precisionTools.Dock = DockStyle.None;
    if (_wideCanvas)
    {
      _cropHint.SetBounds(0, Px(12), width, Px(26));
      _cropMode.SetBounds(0, Px(42), width, Px(33));
      _zoomCaption.SetBounds(0, Px(85), width / 2, Px(24));
      _zoomReadout.SetBounds(width / 2, Px(85), width - width / 2, Px(24));
      _cropZoom.SetBounds(0, Px(109), width, Px(25));
      _precisionTools.SetBounds(0, Px(134), width, Math.Max(1, height - Px(182)));
      _cropActions.SetBounds(0, height - Px(42), width, Px(42));
    }
    else
    {
      int choice = Px(compact ? 27 : 32), hint = Px(compact ? 20 : 25);
      _cropMode.SetBounds(0, 0, width, choice);
      _cropHint.SetBounds(0, choice, width, hint);
      int actionH = Px(compact ? 34 : 40);
      _cropZoom.SetBounds(0, choice + hint, width, Math.Max(1, height - actionH - choice - hint));
      _cropActions.SetBounds(0, height - actionH, width, actionH);
    }
  }
}
