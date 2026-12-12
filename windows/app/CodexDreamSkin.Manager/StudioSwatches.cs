using System.Drawing.Drawing2D;
using System.Windows.Media.Imaging;
using WpfMedia = System.Windows.Media;

namespace CodexDreamSkin.Manager;

// A tiny, stable palette sampled from the chosen still, never from a running
// video or scene. Nothing depends on monitor frame rate or an idle timer.
internal sealed class StudioSwatches : Control
{
  private readonly ToolTip _tip = new() { InitialDelay = 250, ReshowDelay = 60 };
  private Color[] _colors = [];
  private int _hot = -1;
  private int _focus;
  private int _pressed = -1;
  private int _version;

  internal StudioSwatches()
  {
    SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint |
      ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    TabStop = true;
    Visible = false;
    Cursor = Cursors.Hand;
    AccessibleRole = AccessibleRole.PushButton;
    AccessibleName = "壁纸色板";
    AccessibleDescription = "左右键选择颜色，回车复制色值";
  }

  internal event Action<Color>? TintChanged;

  internal void Clear()
  {
    _version++;
    _colors = [];
    _hot = _pressed = -1;
    _focus = 0;
    Visible = false;
    _tip.Hide(this);
    TintChanged?.Invoke(Color.Empty);
  }

  internal async void Sample(BitmapSource source, CancellationToken token)
  {
    var version = ++_version;
    try
    {
      var colors = await Task.Run(() => Extract(source), token);
      if (IsDisposed || version != _version || token.IsCancellationRequested) return;
      _colors = colors;
      _focus = 0;
      _hot = _pressed = -1;
      Visible = _colors.Length > 0;
      if (colors.Length > 0) { Describe(0); TintChanged?.Invoke(colors[colors.Length / 2]); }
      Invalidate();
    }
    catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or IOException
      or NotSupportedException or System.Runtime.InteropServices.COMException)
    {
      // Unsupported colour profiles must never prevent media preview.
      if (!IsDisposed && version == _version) Clear();
    }
  }

  internal static Color[] Extract(BitmapSource source)
  {
    double scale = Math.Min(1, 52d / Math.Max(source.PixelWidth, source.PixelHeight));
    BitmapSource sample = scale >= 1 ? source : new TransformedBitmap(source, new WpfMedia.ScaleTransform(
      Math.Max(1d / source.PixelWidth, scale), Math.Max(1d / source.PixelHeight, scale)));
    if (sample.Format != WpfMedia.PixelFormats.Bgra32)
      sample = new FormatConvertedBitmap(sample, WpfMedia.PixelFormats.Bgra32, null, 0);
    int stride = checked(sample.PixelWidth * 4);
    var pixels = new byte[checked(stride * sample.PixelHeight)];
    sample.CopyPixels(pixels, stride, 0);
    var buckets = new Dictionary<int, (int R, int G, int B, int Count)>();
    for (var i = 0; i < pixels.Length; i += 4)
    {
      if (pixels[i + 3] < 128) continue;
      var (r, g, b) = (pixels[i + 2], pixels[i + 1], pixels[i]);
      int key = (r >> 4) << 8 | (g >> 4) << 4 | (b >> 4);
      var c = buckets.GetValueOrDefault(key);
      buckets[key] = (c.R + r, c.G + g, c.B + b, c.Count + 1);
    }
    var candidates = buckets.Values.Select(v => (Color: Color.FromArgb(v.R / v.Count, v.G / v.Count, v.B / v.Count), v.Count)).ToList();
    List<Color> chosen = [];
    static double Distance(Color a, Color b) =>
      2 * Math.Pow(a.R - b.R, 2) + 4 * Math.Pow(a.G - b.G, 2) + 3 * Math.Pow(a.B - b.B, 2);
    while (chosen.Count < 5 && candidates.Count > 0)
    {
      var best = candidates.MaxBy(c => Math.Sqrt(c.Count) *
        (chosen.Count == 0 ? 1d : chosen.Min(other => Distance(other, c.Color))));
      chosen.Add(best.Color);
      candidates.RemoveAll(c => Distance(c.Color, best.Color) < 2100);
    }
    return chosen.OrderBy(c => c.R * 3 + c.G * 6 + c.B).ToArray();
  }

  private int Cell => Math.Min(Width / 5, LogicalToDeviceUnits(21));
  private int At(Point point)
  {
    if (Cell <= 0 || !ClientRectangle.Contains(point)) return -1;
    int i = _colors.Length - 1 - (Width - point.X - 1) / Cell;
    return i < 0 ? -1 : i;
  }

  private string Hex(int i) => $"#{_colors[i].R:X2}{_colors[i].G:X2}{_colors[i].B:X2}";
  private void Describe(int i)
  {
    if (i < 0 || i >= _colors.Length) return;
    AccessibleName = $"壁纸色板 · 复制 {Hex(i)}";
    _tip.SetToolTip(this, $"复制 {Hex(i)}");
  }

  private void Copy(int i)
  {
    if (i < 0 || i >= _colors.Length) return;
    try
    {
      Clipboard.SetText(Hex(i));
      _tip.Show($"已复制 {Hex(i)}", this, Math.Max(0, Width - Cell * (_colors.Length - i)), -LogicalToDeviceUnits(25), 1200);
    }
    catch (System.Runtime.InteropServices.ExternalException)
    {
      _tip.Show("剪贴板正忙，请重试", this, 0, 0, 1500);
    }
  }

  protected override void OnMouseMove(MouseEventArgs e)
  {
    base.OnMouseMove(e);
    var next = At(e.Location);
    if (_hot == next) return;
    _hot = next;
    Describe(_hot);
    Invalidate();
  }
  protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = -1; Invalidate(); }
  protected override void OnMouseDown(MouseEventArgs e)
  {
    base.OnMouseDown(e);
    if (e.Button == MouseButtons.Left && At(e.Location) is var i && i >= 0)
    {
      _pressed = _focus = i;
      Focus();
      Invalidate();
    }
  }
  protected override void OnMouseUp(MouseEventArgs e)
  {
    base.OnMouseUp(e);
    if (e.Button == MouseButtons.Left && _pressed == At(e.Location)) Copy(_pressed);
    _pressed = -1;
    Invalidate();
  }
  protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Enter or Keys.Space || base.IsInputKey(keyData);
  protected override void OnKeyDown(KeyEventArgs e)
  {
    base.OnKeyDown(e);
    if (_colors.Length == 0) return;
    if (e.KeyCode is Keys.Left or Keys.Right)
    {
      _focus = (_focus + (e.KeyCode == Keys.Right ? 1 : _colors.Length - 1)) % _colors.Length;
      Describe(_focus);
      Invalidate();
    }
    else if (e.KeyCode is Keys.Enter or Keys.Space) Copy(_focus);
    else return;
    e.SuppressKeyPress = true;
  }
  protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
  protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
  protected override void OnPaint(PaintEventArgs e)
  {
    var g = e.Graphics;
    g.SmoothingMode = SmoothingMode.AntiAlias;
    for (int i = 0; i < _colors.Length; i++)
    {
      int size = Math.Min(Height - 5, Cell - LogicalToDeviceUnits(i == _pressed ? 8 : i == _hot ? 4 : 6));
      if (size < 2) return;
      var dot = new Rectangle(Width - (_colors.Length - i) * Cell + (Cell - size) / 2, (Height - size) / 2, size, size);
      using var fill = new SolidBrush(_colors[i]);
      using var edge = new Pen(Color.FromArgb(38, StudioTheme.Current.Ink));
      g.FillEllipse(fill, dot);
      g.DrawEllipse(edge, dot);
      if (Focused && ShowFocusCues && i == _focus)
      {
        dot.Inflate(2, 2);
        using var focus = new Pen(StudioTheme.Current.Accent, 1.5f);
        g.DrawEllipse(focus, dot);
      }
    }
  }

  protected override void Dispose(bool disposing)
  {
    if (disposing) _tip.Dispose();
    base.Dispose(disposing);
  }
}
