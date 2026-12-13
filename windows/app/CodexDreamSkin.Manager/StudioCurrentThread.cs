using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CodexDreamSkin.Manager;

// A restart is opt-in. Query only the selected accessibility group of the
// verified Store window and discard its name immediately after hashing it.
// This never opens a clipboard or reads message bodies, files or other rows.
internal static partial class StudioCurrentThread
{
  internal static string? Capture(CodexWindowIdentity target)
  {
    if (CodexClientViewport.SingleWindow() is not { } current || current != target) return null;
    nint uia = 0, unknown = 0, root = 0, active = 0, groups = 0, combined = 0, matches = 0, row = 0;
    object? instance = null;
    try
    {
      instance = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))!);
      if (instance is null) return null;
      unknown = Marshal.GetIUnknownForObject(instance);
      var id = new Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
      Check(Marshal.QueryInterface(unknown, ref id, out uia));
      Check(Method<ElementFromHandle>(uia, 6)(uia, current.Window, out root));
      // UIA_AriaPropertiesPropertyId, PropertyConditionFlags_MatchSubstring.
      Check(Method<PropertyConditionEx>(uia, 24)(uia, 30102, "current=page", 2, out active));
      Check(Method<PropertyCondition>(uia, 23)(uia, 30003, 50026, out groups));
      Check(Method<AndCondition>(uia, 25)(uia, active, groups, out combined));
      // Chromium can publish its accessibility tree just after the first
      // query. Retry only an empty result, never an ambiguous selection.
      for (var attempt = 0; ; attempt++)
      {
        Check(Method<FindAll>(root, 6)(root, 4, combined, out matches));
        Check(Method<Count>(matches, 3)(matches, out int count));
        if (count == 1) break;
        if (count != 0 || attempt >= 4) return null;
        Marshal.Release(matches);
        matches = 0;
        Thread.Sleep(140);
        if (CodexClientViewport.SingleWindow() != target) return null;
      }
      Check(Method<ElementAt>(matches, 4)(matches, 0, out row));
      var property = Method<ReadValue>(row, 10);
      Check(property(row, 30102, out var aria));
      if (aria is not string text || text.Length > 2048 || !text.Split(';').Contains("current=page")) return null;
      Check(property(row, 30005, out var value));
      if (value is not string name || name.Length is < 1 or > 512) return null;
      var normalized = Whitespace().Replace(name.Trim().Normalize(), " ");
      if (normalized.Length == 0 || CodexClientViewport.SingleWindow() != target) return null;
      var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
      return salt + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(salt + normalized)));
    }
    catch (Exception error) when (error is COMException or InvalidComObjectException or ArgumentException
      or InvalidOperationException or NotSupportedException or System.Reflection.TargetInvocationException or ExternalException)
    { return null; }
    finally
    {
      foreach (var pointer in new[] { row, matches, combined, groups, active, root, uia, unknown })
        if (pointer != 0) Marshal.Release(pointer);
      if (instance is not null && Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
    }
  }

  [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
  private static partial Regex Whitespace();

  // These methods belong to IUIAutomation, IUIAutomationElement and
  // IUIAutomationElementArray. The managed UIA facade does not expose
  // CreatePropertyConditionEx. Resolve slots by index for either pointer size.
  private static T Method<T>(nint self, int slot) where T : Delegate
  {
    if (self == 0) throw new InvalidOperationException();
    return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));
  }
  private static void Check(int result) => Marshal.ThrowExceptionForHR(result);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ElementFromHandle(nint self, nint hwnd, out nint element);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PropertyCondition(nint self, int property, [MarshalAs(UnmanagedType.Struct)] object value, out nint condition);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PropertyConditionEx(nint self, int property, [MarshalAs(UnmanagedType.Struct)] object value, int flags, out nint condition);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AndCondition(nint self, nint left, nint right, out nint condition);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FindAll(nint self, int scope, nint condition, out nint array);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Count(nint self, out int count);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ElementAt(nint self, int index, out nint item);
  [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReadValue(nint self, int property, [MarshalAs(UnmanagedType.Struct)] out object? result);
}
