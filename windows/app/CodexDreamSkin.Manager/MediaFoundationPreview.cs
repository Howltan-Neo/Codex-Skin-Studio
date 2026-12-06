using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows;

namespace CodexDreamSkin.Manager;

// WPF MediaElement can lack a WebM handler even when the Windows Media Foundation
// source reader can decode the same file. Only the preview uses these muted frames.
internal sealed class MediaFoundationPreview
{
  private const uint VideoStream = 0xfffffffc; // MF_SOURCE_READER_FIRST_VIDEO_STREAM
  private const uint EndOfStream = 2, TypeChanged = 0x20;
  private static readonly Guid VideoProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
  private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
  private static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
  private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
  private static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");
  private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
  private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
  private static readonly Guid DisplayAperture = new("d7388766-18fe-48c6-a177-ee894867c8c4");
  private readonly object _gate = new();
  private bool _paused;
  private long _positionTicks;

  public TimeSpan Position => TimeSpan.FromTicks(Math.Max(0, Interlocked.Read(ref _positionTicks)));

  public void Pause(bool value)
  {
    lock (_gate) { _paused = value; Monitor.PulseAll(_gate); }
  }

  public void Play(string path, Action<BitmapSource> present, CancellationToken token, TimeSpan resumePosition = default)
  {
    using var wake = token.Register(() => { lock (_gate) Monitor.PulseAll(_gate); });
    token.ThrowIfCancellationRequested();
    MFStartup(0x20070, 0);
    try
    {
      // Reopen on loop. All COM objects and buffers belong to this decoder thread.
      do
      {
        ReadOnce(path, present, token, resumePosition);
        resumePosition = TimeSpan.Zero;
      } while (!token.IsCancellationRequested);
    }
    finally { MFShutdown(); }
  }

  private void ReadOnce(string path, Action<BitmapSource> present, CancellationToken token, TimeSpan resumePosition)
  {
    MFCreateAttributes(out var options, 1);
    ISourceReader? reader = null;
    IMediaType? output = null;
    try
    {
      options.SetUINT32(VideoProcessing, 1);
      MFCreateSourceReaderFromURL(path, options, out reader);
      MFCreateMediaType(out output);
      var attributes = (IAttributes)output;
      attributes.SetGUID(MajorType, Video);
      attributes.SetGUID(Subtype, Rgb32);
      reader.SetCurrentMediaType(VideoStream, IntPtr.Zero, output);
      if (resumePosition > TimeSpan.Zero)
      {
        var position = new PositionVariant { Type = 20, Ticks = resumePosition.Ticks }; // VT_I8 in 100 ns units.
        try { reader.SetCurrentPosition(Guid.Empty, in position); }
        catch (COMException) { resumePosition = TimeSpan.Zero; }
      }
      var format = GetFormat(reader);
      var clock = Stopwatch.StartNew();
      long? first = null;
      long end = 0;
      while (true)
      {
        WaitFor(clock, TimeSpan.Zero, token);
        reader.ReadSample(VideoStream, 0, out _, out var flags, out var timestamp, out var sample);
        try
        {
          if ((flags & 1) != 0) throw new InvalidDataException();
          if ((flags & TypeChanged) != 0) format = GetFormat(reader);
          if (sample is not null && (resumePosition <= TimeSpan.Zero || timestamp >= resumePosition.Ticks))
          {
            if (first is null) { first = timestamp; clock.Restart(); }
            var offset = checked(timestamp - first.Value);
            if (offset < 0 || offset > TimeSpan.TicksPerDay) throw new InvalidDataException();
            WaitFor(clock, TimeSpan.FromTicks(offset), token);
            present(CopyFrame(sample, format));
            Interlocked.Exchange(ref _positionTicks, Math.Max(0, timestamp));
            end = offset;
            if (sample.GetSampleDuration(out var duration) >= 0 && duration is > 0 and <= TimeSpan.TicksPerSecond)
              end += duration;
          }
          if ((flags & EndOfStream) != 0) break;
        }
        finally { if (sample is not null) Marshal.ReleaseComObject(sample); }
      }
      if (first is null && resumePosition > TimeSpan.Zero) return; // The file may have become shorter while hidden.
      if (first is null) throw new InvalidDataException();
      WaitFor(clock, TimeSpan.FromTicks(end), token);
    }
    finally
    {
      if (output is not null) Marshal.ReleaseComObject(output);
      if (reader is not null) Marshal.ReleaseComObject(reader);
      Marshal.ReleaseComObject(options);
    }
  }

  private void WaitFor(Stopwatch clock, TimeSpan deadline, CancellationToken token)
  {
    lock (_gate)
    {
      while (true)
      {
        token.ThrowIfCancellationRequested();
        if (_paused) { clock.Stop(); Monitor.Wait(_gate); continue; }
        clock.Start();
        var remaining = deadline - clock.Elapsed;
        if (remaining <= TimeSpan.Zero) return;
        Monitor.Wait(_gate, Math.Max(1, (int)Math.Ceiling(remaining.TotalMilliseconds)));
      }
    }
  }

  private static (int Width, int Height, int Stride, Int32Rect Visible) GetFormat(ISourceReader reader)
  {
    reader.GetCurrentMediaType(VideoStream, out var type);
    try
    {
      var attr = (IAttributes)type;
      attr.GetUINT64(FrameSize, out var size);
      int width = checked((int)(size >> 32)), height = checked((int)(size & uint.MaxValue));
      if (width is <= 0 or > 16384 || height is <= 0 or > 16384 || (long)width * height > 16_777_216)
        throw new InvalidDataException();
      var stride = attr.GetUINT32(DefaultStride, out var value) >= 0 ? unchecked((int)value) : width * 4;
      if (Math.Abs((long)stride) < width * 4 || Math.Abs((long)stride) * height > 80 * 1024 * 1024)
        throw new InvalidDataException();
      var visible = new Int32Rect(0, 0, width, height);
      // MFVideoArea describes the visible pixels inside a macroblock-aligned sample.
      if (attr.GetBlob(DisplayAperture, out var area, 16, out var bytes) >= 0 && bytes == 16)
      {
        if (area.X < 0 || area.Y < 0 || area.Width <= 0 || area.Height <= 0 ||
            area.Width > width - area.X || area.Height > height - area.Y) throw new InvalidDataException();
        visible = new Int32Rect(area.X, area.Y, area.Width, area.Height);
      }
      return (width, height, stride, visible);
    }
    finally { Marshal.ReleaseComObject(type); }
  }

  private static BitmapSource CopyFrame(ISample sample, (int Width, int Height, int Stride, Int32Rect Visible) format)
  {
    sample.ConvertToContiguousBuffer(out var buffer);
    try
    {
      buffer.Lock(out var start, out _, out var length);
      try
      {
        var (width, height, stride, visible) = format;
        var bytes = checked(Math.Abs(stride) * height);
        if (length < bytes) throw new InvalidDataException();
        BitmapSource source;
        if (stride > 0)
          source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, start, bytes, stride);
        else
        {
          var pixels = new byte[width * 4 * height];
          for (int row = 0; row < height; row++)
            Marshal.Copy(start + (height - 1 - row) * -stride, pixels, row * width * 4, width * 4);
          source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        }
        if (visible.Width != width || visible.Height != height) source = new CroppedBitmap(source, visible);
        source.Freeze();
        return source;
      }
      finally { buffer.Unlock(); }
    }
    finally { Marshal.ReleaseComObject(buffer); }
  }

  [StructLayout(LayoutKind.Explicit, Size = 24)]
  private struct PositionVariant
  {
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public long Ticks;
  }
  [StructLayout(LayoutKind.Sequential)]
  private struct VideoArea { public ushort FractionX; public short X; public ushort FractionY; public short Y; public int Width; public int Height; }

  [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFStartup(uint version, uint flags);
  [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFShutdown();
  [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFCreateAttributes(out IAttributes attributes, uint size);
  [DllImport("mfplat.dll", PreserveSig = false)] private static extern void MFCreateMediaType(out IMediaType mediaType);
  [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
  private static extern void MFCreateSourceReaderFromURL(string path, IAttributes attributes, out ISourceReader reader);

  // Native interfaces from mfobjects.h and mfreadwrite.h. Vtable gaps skip unused SDK methods.
  [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAttributes
  {
    void _VtblGap1_4();
    [PreserveSig] int GetUINT32(in Guid key, out uint value);
    void GetUINT64(in Guid key, out ulong value);
    void _VtblGap2_6();
    [PreserveSig] int GetBlob(in Guid key, out VideoArea area, uint size, out uint bytes);
    void _VtblGap3_5();
    void SetUINT32(in Guid key, uint value);
    void _VtblGap4_2();
    void SetGUID(in Guid key, in Guid value);
  }
  [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMediaType { }
  [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface ISourceReader
  {
    void _VtblGap1_3();
    void GetCurrentMediaType(uint stream, out IMediaType type);
    void SetCurrentMediaType(uint stream, IntPtr reserved, IMediaType type);
    void SetCurrentPosition(in Guid timeFormat, in PositionVariant position);
    void ReadSample(uint stream, uint control, out uint actual, out uint flags, out long timestamp, out ISample? sample);
  }
  [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface ISample
  {
    void _VtblGap1_34();
    [PreserveSig] int GetSampleDuration(out long duration);
    void _VtblGap2_3();
    void ConvertToContiguousBuffer(out IMediaBuffer buffer);
  }
  [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMediaBuffer
  {
    void Lock(out IntPtr data, out uint capacity, out uint length);
    void Unlock();
  }
}
