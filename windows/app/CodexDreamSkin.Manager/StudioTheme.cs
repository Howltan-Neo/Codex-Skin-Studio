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
  // Keep functional ink independent of the wallpaper. Only the small preview
  // surround borrows colour from the selected image.
  private static readonly StudioTheme Dark = new(
    Color.FromArgb(21, 22, 27), Color.FromArgb(30, 32, 39), Color.FromArgb(40, 43, 53),
    Color.FromArgb(50, 54, 66), Color.FromArgb(62, 66, 79), Color.FromArgb(241, 243, 250),
    Color.FromArgb(175, 181, 198), Color.FromArgb(166, 178, 255), Color.FromArgb(48, 55, 90),
    Color.FromArgb(27, 32, 62), Color.FromArgb(162, 175, 255), Color.FromArgb(184, 194, 255),
    Color.FromArgb(21, 26, 53), Color.FromArgb(45, 48, 59), true);
  private static readonly StudioTheme Light = new(
    Color.FromArgb(241, 243, 248), Color.FromArgb(255, 255, 255), Color.FromArgb(244, 246, 250),
    Color.FromArgb(231, 235, 245), Color.FromArgb(218, 223, 234), Color.FromArgb(28, 33, 47),
    Color.FromArgb(92, 101, 124), Color.FromArgb(61, 79, 191), Color.FromArgb(225, 231, 255),
    Color.FromArgb(249, 250, 255), Color.FromArgb(64, 82, 203), Color.FromArgb(48, 65, 176),
    Color.FromArgb(255, 255, 254), Color.FromArgb(247, 248, 253), false);

  private static readonly StudioTheme?[] Frames = new StudioTheme?[256];

  internal static Color Mix(Color light, Color dark, float t) => Color.FromArgb(
    (int)MathF.Round(light.R + (dark.R - light.R) * t),
    (int)MathF.Round(light.G + (dark.G - light.G) * t),
    (int)MathF.Round(light.B + (dark.B - light.B) * t));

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
    button.FlatAppearance.BorderSize = 0;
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
    // Rounding can give a surface and the text on a primary button the
    // same RGB mid-transition. Resolve fills and text independently.
    var fills = new Dictionary<int, Color>
    {
      [previous.Canvas.ToArgb()] = Canvas, [previous.Surface.ToArgb()] = Surface,
      [previous.Raised.ToArgb()] = Raised, [previous.Hover.ToArgb()] = Hover,
      [previous.Edge.ToArgb()] = Edge, [previous.Accent.ToArgb()] = Accent,
      [previous.Selection.ToArgb()] = Selection, [previous.Primary.ToArgb()] = Primary,
      [previous.PrimaryHover.ToArgb()] = PrimaryHover, [previous.Sheen.ToArgb()] = Sheen
    };
    var inks = new Dictionary<int, Color>
    {
      [previous.Ink.ToArgb()] = Ink, [previous.Muted.ToArgb()] = Muted,
      [previous.Accent.ToArgb()] = Accent, [previous.OnAccent.ToArgb()] = OnAccent,
      [previous.OnPrimary.ToArgb()] = OnPrimary, [previous.Error.ToArgb()] = Error
    };
    Color Fill(Color color) => fills.GetValueOrDefault(color.ToArgb(), color);
    Color Text(Color color) => inks.GetValueOrDefault(color.ToArgb(), color);

    // WinForms propagates an ancestor's colors immediately. Read the old
    // frame first, then apply parent-first and leave inherited values unset.
    var frame = new List<(Control Control, Color Background, Color Foreground)>();
    void Capture(Control control)
    {
      frame.Add((control, Fill(control.BackColor), Text(control.ForeColor)));
      foreach (Control child in control.Controls) Capture(child);
    }
    Capture(root);
    foreach (var (control, background, foreground) in frame)
    {
      if (control.BackColor.ToArgb() != background.ToArgb()) control.BackColor = background;
      if (control.ForeColor.ToArgb() != foreground.ToArgb()) control.ForeColor = foreground;
      if (control is Button button)
      {
        button.FlatAppearance.BorderColor = Fill(button.FlatAppearance.BorderColor);
        button.FlatAppearance.MouseOverBackColor = Fill(button.FlatAppearance.MouseOverBackColor);
      }
      if (control is ActionButton action)
      {
        action.StudioSelectionColor = Fill(action.StudioSelectionColor);
        action.StudioFocusColor = Text(action.StudioFocusColor);
      }
      if (updateNativeMode && (control is ListView || control is ScrollableControl { AutoScroll: true }))
        StyleNativeScroll(control);
    }
    root.Invalidate(true);
  }
}
