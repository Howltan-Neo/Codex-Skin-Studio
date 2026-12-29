using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace CodexDreamSkin.Manager;

// WScript.Shell can convert the .lnk filename through the system ANSI code
// page. Use wide strings for both the link itself and the fields it stores.
internal static class WindowsShortcut
{
  private static readonly Guid ShellLink = new("00021401-0000-0000-C000-000000000046");

  [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
  private interface IShellLinkW
  {
    void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, nint data, uint flags);
    void GetIDList(out nint pidl);
    void SetIDList(nint pidl);
    void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
    void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size);
    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
    void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments, int size);
    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
    void GetHotkey(out ushort hotkey);
    void SetHotkey(ushort hotkey);
    void GetShowCmd(out int command);
    void SetShowCmd(int command);
    void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
    void Resolve(nint parent, uint flags);
    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
  }

  private static IShellLinkW Create() =>
    (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(ShellLink, throwOnError: true)!)!;

  internal static (string Target, string Directory, string Arguments) Read(string file)
  {
    var link = Create();
    try
    {
      ((IPersistFile)link).Load(file, 0); // STGM_READ. Never resolve or launch a candidate link.
      var buffer = new StringBuilder(32768);
      link.GetPath(buffer, buffer.Capacity, 0, 4); // SLGP_RAWPATH
      var target = buffer.ToString();
      link.GetWorkingDirectory(buffer.Clear(), buffer.Capacity);
      var directory = buffer.ToString();
      link.GetArguments(buffer.Clear(), buffer.Capacity);
      return (target, directory, buffer.ToString());
    }
    finally { Marshal.FinalReleaseComObject(link); }
  }

  internal static void Save(string file, string target, string directory, string arguments, string icon)
  {
    var link = Create();
    try
    {
      link.SetPath(target);
      link.SetWorkingDirectory(directory);
      link.SetArguments(arguments);
      link.SetIconLocation(icon, 0);
      ((IPersistFile)link).Save(file, true);
    }
    finally { Marshal.FinalReleaseComObject(link); }
  }
}
