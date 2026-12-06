using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace CodexDreamSkin.Manager;

internal static class StudioTypography
{
  private static readonly string Family = Installed("Noto Sans SC", "Microsoft YaHei UI", "Segoe UI");
  private static readonly string Medium = Family == "Noto Sans SC" ? Installed("Noto Sans SC Medium", Family) : Family;
  private static readonly Dictionary<(float Size, FontStyle Style), Font> Faces = new();
  internal static Font Body => For(9.5f, FontStyle.Regular);

  internal static Font For(float size, FontStyle style)
  {
    var key = (size, style);
    if (Faces.TryGetValue(key, out var font)) return font;
    bool medium = style == FontStyle.Bold && size < 15 && Medium != Family;
    return Faces[key] = new Font(medium ? Medium : Family, size, medium ? FontStyle.Regular : style, GraphicsUnit.Point);
  }

  private static string Installed(params string[] names)
  {
    foreach (var name in names)
    {
      using var probe = new Font(name, 10f);
      if (probe.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return probe.Name;
    }
    return SystemFonts.MessageBoxFont!.Name;
  }
}

internal sealed record StudioTheme(Color Canvas, Color Surface, Color Raised, Color Hover, Color Edge,
  Color Ink, Color Muted, Color Accent, Color Selection, Color OnAccent,
  Color Primary, Color PrimaryHover, Color OnPrimary, Color Sheen, bool IsDark)
{
  private static readonly StudioTheme Dark = new(
    Color.FromArgb(21, 21, 28), Color.FromArgb(29, 28, 38), Color.FromArgb(38, 36, 49),
    Color.FromArgb(49, 46, 64), Color.FromArgb(67, 63, 84), Color.FromArgb(245, 242, 252),
    Color.FromArgb(183, 178, 200), Color.FromArgb(193, 170, 255), Color.FromArgb(64, 53, 84),
    Color.FromArgb(33, 26, 50), Color.FromArgb(188, 164, 252), Color.FromArgb(208, 190, 255),
    Color.FromArgb(32, 24, 46), Color.FromArgb(52, 48, 66), true);
  private static readonly StudioTheme Light = new(
    Color.FromArgb(234, 243, 250), Color.FromArgb(249, 252, 255), Color.FromArgb(238, 245, 251),
    Color.FromArgb(224, 238, 249), Color.FromArgb(199, 217, 232), Color.FromArgb(21, 53, 78),
    Color.FromArgb(78, 102, 124), Color.FromArgb(21, 100, 168), Color.FromArgb(217, 235, 252),
    Color.FromArgb(247, 250, 255), Color.FromArgb(24, 95, 154), Color.FromArgb(17, 76, 127),
    Color.FromArgb(255, 255, 255), Color.FromArgb(243, 249, 254), false);

  private static readonly StudioTheme?[] Frames = new StudioTheme?[256];

  internal static Color Mix(Color light, Color dark, float t) => Color.FromArgb(
    (int)MathF.Round(light.R + (dark.R-light.R)*t),
    (int)MathF.Round(light.G + (dark.G-light.G)*t),
    (int)MathF.Round(light.B + (dark.B-light.B)*t));

  internal static StudioTheme At(float darkAmount)
  {
    int step = Math.Clamp((int)MathF.Round(darkAmount * 255), 0, 255);
    if (step == 0) return Light;
    if (step == 255) return Dark;
    if (Frames[step] is { } cached) return cached;
    var t = step / 255f;
    var colors = Light.Tokens.Zip(Dark.Tokens, (light, dark) => Mix(light, dark, t)).ToArray();
    return Frames[step] = new StudioTheme(colors[0], colors[1], colors[2], colors[3], colors[4],
      colors[5], colors[6], colors[7], colors[8], colors[9], colors[10], colors[11], colors[12], colors[13], step >= 128);
  }

  internal static StudioTheme Current { get; set; } = Dark;

  internal static StudioTheme Resolve(int preference) => preference switch
  {
    1 => Light,
    2 => Dark,
    _ => ResolveSystemTheme(),
  };

  private static StudioTheme ResolveSystemTheme()
  {
    try
    {
      return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
        "AppsUseLightTheme", 1) is 0 ? Dark : Light;
    }
    catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
    {
      return SystemColors.Window.GetBrightness() < 0.5f ? Dark : Light;
    }
  }

  private Color[] Tokens => [Canvas, Surface, Raised, Hover, Edge, Ink, Muted, Accent, Selection, OnAccent,
    Primary, PrimaryHover, OnPrimary, Sheen];

  [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
  private static extern int SetWindowTheme(nint handle, string? application, string? classList);

  [DllImport("dwmapi.dll")]
  private static extern int DwmSetWindowAttribute(nint handle, int attribute, ref int value, int valueSize);

  internal void StyleCaption(nint handle, bool updateMode = true)
  {
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
    var dark = IsDark && !SystemInformation.HighContrast ? 1 : 0;
    if (updateMode) _ = DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
    if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
    // Keep the system caption buttons, Snap layouts, drag and resize hit targets.
    void SetCaptionColor(int attribute, Color color)
    {
      var value = SystemInformation.HighContrast ? -1 : ColorTranslator.ToWin32(color);
      _ = DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
    }
    SetCaptionColor(34, Edge);
    SetCaptionColor(35, Canvas);
    SetCaptionColor(36, Ink);
  }

  internal Color Error => IsDark ? Color.FromArgb(255, 157, 155) : Color.FromArgb(152, 41, 48);

  internal void StyleNativeScroll(Control control)
  {
    if (control.IsHandleCreated)
      _ = SetWindowTheme(control.Handle, IsDark && !SystemInformation.HighContrast ? "DarkMode_Explorer" : null, null);
  }

  internal void StyleButton(ActionButton button, string text, bool primary = false)
  {
    button.StudioMaterial = true;
    button.Text = text;
    button.FlatStyle = FlatStyle.Flat;
    button.FlatAppearance.BorderSize = primary ? 0 : 1;
    button.FlatAppearance.BorderColor = Edge;
    button.BackColor = primary ? Primary : Raised;
    button.ForeColor = primary ? OnPrimary : Ink;
    button.Cursor = Cursors.Hand;
    button.FlatAppearance.MouseOverBackColor = primary ? PrimaryHover : Hover;
    button.StudioSelectionColor = Selection;
    button.StudioFocusColor = primary ? OnPrimary : Accent;
  }

  internal void Restyle(Control root, StudioTheme previous, bool updateNativeMode)
  {
    var oldTokens = previous.Tokens;
    var newTokens = Tokens;
    var roles = new Dictionary<int, Color>(oldTokens.Length);
    for (int i = 0; i < oldTokens.Length; i++) roles[oldTokens[i].ToArgb()] = newTokens[i];
    Color Map(Color color) => roles.GetValueOrDefault(color.ToArgb(), color);
    void Apply(Control control)
    {
      var background = Map(control.BackColor);
      var foreground = Map(control.ForeColor);
      if (control.BackColor.ToArgb() != background.ToArgb()) control.BackColor = background;
      if (control.ForeColor.ToArgb() != foreground.ToArgb()) control.ForeColor = foreground;
      if (control is Button button)
      {
        button.FlatAppearance.BorderColor = Map(button.FlatAppearance.BorderColor);
        button.FlatAppearance.MouseOverBackColor = Map(button.FlatAppearance.MouseOverBackColor);
      }
      if (control is ActionButton action)
      {
        action.StudioSelectionColor = Map(action.StudioSelectionColor);
        action.StudioFocusColor = Map(action.StudioFocusColor);
      }
      if (updateNativeMode && (control is ListView || control is ScrollableControl { AutoScroll: true }))
        StyleNativeScroll(control);
      foreach (Control child in control.Controls) Apply(child);
    }
    Apply(root);
    root.Invalidate(true);
  }
}
