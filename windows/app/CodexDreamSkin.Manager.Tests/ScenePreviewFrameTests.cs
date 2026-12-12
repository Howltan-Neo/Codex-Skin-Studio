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
    var target = reader.Present(null);
    if (target.PixelWidth != 80 || target.PixelHeight != 40 || !ReferenceEquals(target, reader.Present(target)))
      throw new InvalidOperationException("Scene preview must reuse the same display bitmap.");
    Console.WriteLine("PASS bounded inspector frames, cancellation, exact dimensions and surface reuse");
  }
}
