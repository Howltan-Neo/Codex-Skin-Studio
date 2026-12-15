using CodexDreamSkin.Manager;
using System.Buffers.Binary;
using System.Drawing.Imaging;

internal static class ScenePreviewFrameTests
{
  internal static async Task RunAsync()
  {
    static MemoryStream Packet(int size, byte[]? bytes = null)
    {
      var result = new MemoryStream();
      var prefix = new byte[4];
      BinaryPrimitives.WriteInt32LittleEndian(prefix, size);
      result.Write(prefix);
      if (bytes is not null) result.Write(bytes);
      result.Position = 0;
      return result;
    }

    static async Task RejectAsync<T>(Func<Task> action) where T : Exception
    {
      try { await action(); }
      catch (T) { return; }
      throw new InvalidOperationException($"Expected {typeof(T).Name} for invalid scene preview.");
    }

    foreach (var format in new[] { PixelFormat.Format24bppRgb, PixelFormat.Format32bppArgb,
      PixelFormat.Format32bppPArgb, PixelFormat.Format32bppRgb })
    {
      System.Windows.Media.Imaging.BitmapSource copy;
      using (var bitmap = new Bitmap(53, 37, format))
      {
        bitmap.SetResolution(300, 150);
        bitmap.SetPixel(52, 36, Color.FromArgb(255, 128, 227, 45));
        copy = ScenePreviewFrame.CopyStill(bitmap) ?? throw new InvalidOperationException("Still frame was not copied.");
      }
      var pixels = new byte[4];
      copy.CopyPixels(new System.Windows.Int32Rect(52, 36, 1, 1), pixels, 4, 0);
      if (!copy.IsFrozen || copy.DpiX != 300 || copy.DpiY != 150 || copy.PixelWidth != 53 || copy.PixelHeight != 37 ||
          pixels[0] != 45 || pixels[1] != 227 || pixels[2] != 128)
        throw new InvalidOperationException("Scene still must preserve DPI, stride and color after releasing its source.");
    }
    using (var large = new Bitmap(1921, 3))
    using (var indexed = new Bitmap(32, 16, PixelFormat.Format8bppIndexed))
      if (ScenePreviewFrame.CopyStill(large) is not null || ScenePreviewFrame.CopyStill(indexed) is not null)
        throw new InvalidOperationException("Oversized or indexed frames must use the scaled decoder.");

    var reader = new ScenePreviewFrame(80, 40);
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    await RejectAsync<OperationCanceledException>(() => reader.ReadAsync(Stream.Null, canceled.Token));
    foreach (int size in new[] { -1, 0, 15, 1_500_001, int.MaxValue })
    {
      using var invalid = Packet(size);
      await RejectAsync<InvalidDataException>(() => reader.ReadAsync(invalid, default));
    }
    using var truncated = Packet(100, new byte[9]);
    await RejectAsync<EndOfStreamException>(() => reader.ReadAsync(truncated, default));
    using var corrupt = Packet(18, new byte[18]);
    await RejectAsync<InvalidDataException>(() => reader.ReadAsync(corrupt, default));
    using var image = new Bitmap(80, 40);
    using (var graphics = Graphics.FromImage(image)) graphics.Clear(Color.CornflowerBlue);
    using var frame = new MemoryStream();
    image.Save(frame, ImageFormat.Jpeg);
    using var valid = Packet((int)frame.Length, frame.ToArray());
    await RejectAsync<InvalidDataException>(() => new ScenePreviewFrame(80, 42).ReadAsync(valid, default));
    valid.Position = 0;
    await reader.ReadAsync(valid, default);
    if (!reader.CopyJpeg().AsSpan().SequenceEqual(frame.ToArray()))
      throw new InvalidOperationException("Only the received bytes belong to the JPEG.");
    var frozen = reader.FrozenImage();
    if (!frozen.IsFrozen || frozen.PixelWidth != 80 || frozen.PixelHeight != 40)
      throw new InvalidOperationException("A widget snapshot must be safe to return from the preview worker.");
    using (var larger = Packet(310_000, new byte[310_000]))
      await RejectAsync<InvalidDataException>(() => reader.ReadAsync(larger, default));
    try { reader.CopyJpeg(); throw new InvalidDataException("Corrupt frame reused the old JPEG."); }
    catch (InvalidOperationException) { }
    try { reader.FrozenImage(); throw new InvalidDataException("Corrupt response reused a prior widget snapshot."); }
    catch (InvalidOperationException) { }
    Console.WriteLine("PASS stale widget snapshots are rejected and decoded stills can cross threads");
    valid.Position = 0;
    await reader.ReadAsync(valid, default);
    if (!reader.CopyJpeg().AsSpan().SequenceEqual(frame.ToArray()))
      throw new InvalidOperationException("Buffer growth must not pad shorter frames.");
    var target = reader.Present(null);
    if (target.PixelWidth != 80 || target.PixelHeight != 40 || !ReferenceEquals(target, reader.Present(target)))
      throw new InvalidOperationException("Scene preview must reuse the same display bitmap.");
    Console.WriteLine("PASS bounded inspector frames, cancellation, exact dimensions and surface reuse");
  }
}
