using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

// Read-only Windows.Media.Control projection for the optional "Now playing"
// widget. Use a dedicated MTA, never the window message loop or the audio
// meter. There is no microphone, playback control, album art, or network call.
internal sealed class NowPlayingReader : IDisposable
{
  private const string ManagerClass = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
  // WinRT IInspectable has six slots before the first interface method. Verify
  // each returned interface (including the two distinct IAsyncOperation<T>s)
  // before calling it. Only use the read methods from Windows.Media.winmd.
  private const string Statics = "2050c4ee-11a0-57de-aed7-c97c70338245";
  private const string Request = "3eec115e-7346-5c27-8c5f-da78514a277b";
  private const string Manager = "cace8eac-e86e-504a-ab31-5ff8ff1bce49";
  private const string Session = "7148c835-9b14-5ae2-ab85-dc9b1c14e1a8";
  private const string Playback = "94b4b6cf-e8ba-51ad-87a7-c10ade106127";
  private const string PropertiesRequest = "b185e6f3-e0d8-51cb-913f-c98d48c93c46";
  private const string Properties = "68856cf6-adb4-54b2-ac16-05837907acb6";
  private const string AsyncInfo = "00000036-0000-0000-c000-000000000046";

  [DllImport("combase.dll")] private static extern int RoInitialize(uint mode);
  [DllImport("combase.dll")] private static extern void RoUninitialize();
  [DllImport("combase.dll")] private static extern int RoGetActivationFactory(nint name, in Guid id, out nint instance);
  [DllImport("combase.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int WindowsCreateString(string text, int length, out nint value);
  [DllImport("combase.dll")] private static extern int WindowsDeleteString(nint value);
  [DllImport("combase.dll")] private static extern nint WindowsGetStringRawBuffer(nint value, out uint length);

  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetObject(nint self, out nint value);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetStatus(nint self, out int value);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Cancel(nint self);

  private sealed class Reference : IDisposable
  {
    private nint pointer;

    internal Reference(nint value, string iid)
    {
      if (value == 0) return;
      try
      {
        Guid id = new(iid);
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(value, ref id, out pointer));
      }
      finally { Marshal.Release(value); }
    }

    internal bool Empty => pointer == 0;
    private T Method<T>(int slot) where T : Delegate
    {
      if (pointer == 0) throw new InvalidOperationException();
      return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(pointer), slot * IntPtr.Size));
    }

    internal int Status()
    {
      Marshal.ThrowExceptionForHR(Method<GetStatus>(7)(pointer, out int status));
      return status;
    }

    private nint At(int slot)
    {
      Marshal.ThrowExceptionForHR(Method<GetObject>(slot)(pointer, out nint value));
      return value;
    }

    internal Reference Get(int slot, string iid) => new(At(slot), iid);

    internal Reference Await(string resultInterface)
    {
      if (Empty) throw new InvalidOperationException();
      Marshal.AddRef(pointer);
      using var info = new Reference(pointer, AsyncInfo);
      long deadline = Environment.TickCount64 + 850;
      while (true)
      {
        switch (info.Status())
        {
          case 1: return Get(8, resultInterface); // IAsyncOperation<T>.GetResults
          case 0 when Environment.TickCount64 < deadline: Thread.Sleep(20); continue;
          case 0: _ = info.Method<Cancel>(9)(info.pointer); break;
        }
        return new Reference(0, resultInterface);
      }
    }

    internal string Text(int slot)
    {
      nint value = At(slot);
      if (value == 0) return "";
      try
      {
        nint chars = WindowsGetStringRawBuffer(value, out uint length);
        if (length == 0 || chars == 0) return "";
        var text = Marshal.PtrToStringUni(chars, (int)Math.Min(80u, length)) ?? "";
        if (text.Length > 0 && char.IsHighSurrogate(text[^1])) text = text[..^1];
        return string.Concat(text.Where(c => !char.IsControl(c))).Trim();
      }
      finally { WindowsDeleteString(value); }
    }

    public void Dispose()
    {
      if (pointer != 0) { Marshal.Release(pointer); pointer = 0; }
    }
  }

  private bool initialized;
  private Reference? manager;
  internal bool Connected => manager is { Empty: false };

  private Reference Connect()
  {
    if (!initialized)
    {
      Marshal.ThrowExceptionForHR(RoInitialize(1)); // RO_INIT_MULTITHREADED
      initialized = true;
    }
    Marshal.ThrowExceptionForHR(WindowsCreateString(ManagerClass, ManagerClass.Length, out nint name));
    try
    {
      var id = new Guid(Statics);
      Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, in id, out nint factory));
      using var statics = new Reference(factory, Statics);
      using var request = statics.Get(6, Request);
      return request.Await(Manager);
    }
    finally { WindowsDeleteString(name); }
  }

  internal (string Title, string Artist) Read()
  {
    try
    {
      if (!Connected) { manager?.Dispose(); manager = Connect(); }
      if (manager!.Empty) return ("", "");
      using var session = manager.Get(6, Session); // GetCurrentSession
      if (session.Empty) return ("", "");
      using var info = session.Get(9, Playback); // GetPlaybackInfo
      if (info.Empty || info.Status() != 4) return ("", ""); // Playing
      using var operation = session.Get(7, PropertiesRequest); // TryGetMediaPropertiesAsync
      using var properties = operation.Await(Properties);
      if (properties.Empty) return ("", "");
      return (properties.Text(6), properties.Text(9));
    }
    // A Windows broker or a third-party session can disappear on any read.
    // Exceptions crossing a raw worker thread would terminate the manager.
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
      manager?.Dispose();
      manager = null;
      return ("", "");
    }
  }

  public void Dispose()
  {
    manager?.Dispose();
    manager = null;
    if (initialized) { RoUninitialize(); initialized = false; }
  }
}
