using CodexDreamSkin.Manager;
using System.Runtime.ExceptionServices;
using System.Windows.Media.Imaging;
using Wpf = System.Windows;
using Controls = System.Windows.Controls;
using Media = System.Windows.Media;

internal static class WallpaperEyedropperTests
{
  internal static void Run()
  {
    ExceptionDispatchInfo? failure = null;
    var worker = new Thread(() =>
    {
      try { CheckFrame(); }
      catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
    }) { IsBackground = true };
    worker.SetApartmentState(ApartmentState.STA);
    worker.Start();
    if (!worker.Join(TimeSpan.FromSeconds(20))) throw new TimeoutException("Picker tests did not finish.");
    failure?.Throw();
  }

  private static void Check(bool ok, string name)
  {
    if (!ok) throw new InvalidOperationException(name);
    Console.WriteLine("PASS " + name);
  }

  private static void CheckFrame()
  {
    var image = new WriteableBitmap(4, 1, 96, 96, Media.PixelFormats.Pbgra32, null);
    var row = new Wpf.Int32Rect(0, 0, 4, 1);
    image.WritePixels(row, new byte[] { 0, 0, 0, 255, 185, 160, 1, 255, 255, 255, 255, 255, 0, 0, 0, 0 }, 16, 0);
    var art = new Controls.Image { Source = image, Width = 160, Height = 40, Stretch = Media.Stretch.Fill };
    Media.RenderOptions.SetBitmapScalingMode(art, Media.BitmapScalingMode.NearestNeighbor);
    var picture = new Controls.Grid { ClipToBounds = true, RenderTransformOrigin = new Wpf.Point(.5, .5) };
    picture.Children.Add(art);
    var area = new Wpf.Size(160, 80);
    picture.Measure(area);
    picture.Arrange(new Wpf.Rect(area));
    picture.UpdateLayout();
    var frame = WallpaperEyedropper.Snapshot(picture);
    var accent = Color.FromArgb(1, 160, 185);
    var committed = new List<Color?>();
    var picker = new WallpaperEyedropper(frame, committed.Add);
    picker.Measure(new Wpf.Size(320, 160));
    picker.Arrange(new Wpf.Rect(0, 0, 320, 160));
    Color? At(double x, double y) => picker.Sample((int)(frame.PixelWidth * x), (int)(frame.PixelHeight * y));
    Check(At(.12, .5)?.ToArgb() == Color.Black.ToArgb() && At(.625, .5)?.ToArgb() == Color.White.ToArgb(),
      "Real black and white pixels stay selectable");
    Check(At(.12, .1) is null && At(.9, .5) is null && picker.Sample(-1, 0) is null &&
      picker.Sample(frame.PixelWidth, 0) is null && picker.Sample(0, frame.PixelHeight) is null,
      "Matte, transparent and out-of-bounds pixels do not supply a theme color");
    picker.AimAt(new Wpf.Point(120, 80));
    Check(committed.Count == 0, "Hovering does not write settings");
    picker.HandleKey(Keys.Enter);
    Check(committed.Single() == accent, "Pointer coordinates account for display scale and preserve leading zeroes");
    picker.HandleKey(Keys.Escape);
    Check(committed.Count == 2 && committed[1] is null, "Escape cancels without selecting a color");
    picker.AimAt(new Wpf.Point(159.99, 80));
    picker.HandleKey(Keys.Right);
    picker.HandleKey(Keys.Enter);
    Check(committed.Last()?.ToArgb() == Color.White.ToArgb(), "An arrow moves by one sampled pixel");
    picture.RenderTransform = new Media.ScaleTransform(-1, 1);
    picture.Arrange(new Wpf.Rect(area));
    var mirror = WallpaperEyedropper.Snapshot(picture);
    Check(new WallpaperEyedropper(mirror, _ => { }).Sample(mirror.PixelWidth * 5 / 8, mirror.PixelHeight / 2) == accent,
      "Sampling includes the preview's horizontal flip");
    picture.RenderTransform = Media.Transform.Identity;
    art.RenderTransform = new Media.MatrixTransform(2, 0, 0, 2, -40, -20);
    picture.Arrange(new Wpf.Rect(area));
    var crop = WallpaperEyedropper.Snapshot(picture);
    Check(new WallpaperEyedropper(crop, _ => { }).Sample(crop.PixelWidth / 2, crop.PixelHeight / 2) == accent,
      "Sampling includes the displayed zoom and pan");
    image.WritePixels(row, new byte[16], 16, 0);
    Check(frame.IsFrozen && At(.375, .5) == accent, "Live frame updates cannot move a frozen sample");
    Color[] original = [Color.Red, Color.Green, Color.Blue, Color.Black, Color.White];
    var custom = StudioSwatches.Palette(original, accent);
    Check(custom.Length == 6 && custom.First() == accent && custom.Skip(1).SequenceEqual(original) &&
      StudioSwatches.Palette(original, Color.FromArgb(0, 0, 0)).SequenceEqual(original) &&
      StudioSwatches.Palette(original, null).SequenceEqual(original), "Custom colors preserve all five suggestions and never duplicate one");
  }
}
