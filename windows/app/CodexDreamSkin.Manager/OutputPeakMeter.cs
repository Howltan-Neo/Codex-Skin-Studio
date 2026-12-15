using System;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

// Create, read and dispose on the same dedicated thread. This observes the default
// multimedia render endpoint's peak only; it does not capture audio samples.
internal sealed class OutputPeakMeter : IDisposable
{
  private const int RefreshMilliseconds = 2000;
  private IMMDeviceEnumerator? enumerator;
  private IAudioMeterInformation? meter;
  private string? endpointId;
  private long nextRefresh;
  private bool disposed;

  internal int ReadPercent()
  {
    if (disposed) return 0;
    try
    {
      long now = Environment.TickCount64;
      if (now >= nextRefresh)
      {
        nextRefresh = now + RefreshMilliseconds;
        RefreshEndpoint();
      }

      if (meter == null) return 0;
      if (meter.GetPeakValue(out float peak) < 0)
      {
        ReleaseMeter();
        return 0;
      }
      if (!float.IsFinite(peak)) return 0;
      return (int)Math.Round(Math.Clamp(peak, 0f, 1f) * 100f);
    }
    catch (Exception ex) when (ex is COMException or InvalidCastException or InvalidComObjectException or UnauthorizedAccessException)
    {
      ReleaseMeter();
      ReleaseEnumerator();
      return 0;
    }
  }

  private void RefreshEndpoint()
  {
    IMMDevice? device = null;
    try
    {
      enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumerator();
      if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) < 0 || device == null ||
        device.GetId(out string id) < 0)
      {
        ReleaseMeter();
        ReleaseEnumerator();
        return;
      }
      if (meter != null && StringComparer.Ordinal.Equals(endpointId, id)) return;
      ReleaseMeter();
      Guid iid = typeof(IAudioMeterInformation).GUID;
      if (device.Activate(ref iid, 23, IntPtr.Zero, out object activated) >= 0)
      {
        meter = (IAudioMeterInformation)activated;
        endpointId = id;
      }
    }
    finally
    {
      if (device != null) Marshal.ReleaseComObject(device);
    }
  }

  private void ReleaseMeter()
  {
    if (meter != null) Marshal.ReleaseComObject(meter);
    meter = null;
    endpointId = null;
  }

  private void ReleaseEnumerator()
  {
    if (enumerator != null) Marshal.ReleaseComObject(enumerator);
    enumerator = null;
  }

  public void Dispose()
  {
    if (disposed) return;
    disposed = true;
    ReleaseMeter();
    ReleaseEnumerator();
  }

  [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
  private class MMDeviceEnumerator { }

  [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDeviceEnumerator
  {
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
  }

  [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IMMDevice
  {
    [PreserveSig] int Activate(ref Guid iid, int clsctx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
  }

  [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IAudioMeterInformation
  {
    [PreserveSig] int GetPeakValue(out float peak);
  }
}
