using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

// WinForms lays out a native window hierarchy. Suppress painting only while
// its children change position in a *synchronous* input handler. This scope
// never spans a decode, await, external call or mouse-capture gesture.
internal readonly struct StudioRepaint : IDisposable
{
  private readonly Control? _control;
  private readonly nint _handle;
  private const uint SetRedraw = 0x000B;
  private const uint InvalidateChildren = 0x0001 | 0x0080 | 0x0400;

  [DllImport("user32.dll", EntryPoint = "SendMessageW")]
  private static extern nint Send(nint handle, uint message, nint wParam, nint lParam);

  [DllImport("user32.dll")]
  private static extern bool RedrawWindow(nint handle, nint rect, nint region, uint flags);

  private StudioRepaint(Control control)
  {
    _control = control;
    _handle = control.Handle;
    Send(_handle, SetRedraw, 0, 0);
  }

  internal static StudioRepaint Begin(Control control, bool needed = true) =>
    needed && control.IsHandleCreated && control.Visible && !control.IsDisposed ? new(control) : default;

  public void Dispose()
  {
    if (_control is not { IsDisposed: false, IsHandleCreated: true } || _control.Handle != _handle) return;
    Send(_handle, SetRedraw, 1, 0);
    RedrawWindow(_handle, 0, 0, InvalidateChildren);
  }
}
