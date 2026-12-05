using CodexDreamSkin.Manager;

internal static class ThemeSwitchTests
{
  internal static void Run()
  {
    // This console test runner has no message loop for async continuations.
    var autoInstall = WindowsFormsSynchronizationContext.AutoInstall;
    try
    {
      WindowsFormsSynchronizationContext.AutoInstall = false;
      CheckSelector();
    }
    finally { WindowsFormsSynchronizationContext.AutoInstall = autoInstall; }
  }

  private static void CheckSelector()
  {
    using var selector = new StudioThemeSwitch();
    var radios = selector.Controls.OfType<RadioButton>().OrderBy(radio => radio.TabIndex).ToArray();
    if (!radios.Select(radio => radio.AccessibleName).SequenceEqual(new[] { "浅色", "跟随系统", "深色" }))
      throw new InvalidOperationException("Theme choices must be ordered light, system, dark.");

    foreach (var vertical in new[] { false, true })
    {
      selector.Vertical = vertical;
      selector.Size = vertical ? new Size(42, 92) : new Size(132, 38);
      selector.PerformLayout();
      foreach (var (index, preference) in new[] { (0, 1), (1, 0), (2, 2) })
      {
        selector.SetAppearance(preference, preference == 2, animate: false);
        var radio = radios[index];
        if (!radio.Checked || !radio.TabStop || radios.Count(item => item.Checked) != 1 ||
            !selector.ClientRectangle.Contains(radio.Bounds) || radio.Width < 24 || radio.Height < 24 ||
            radios.Any(other => other != radio && other.Bounds.IntersectsWith(radio.Bounds)))
          throw new InvalidOperationException($"Invalid visible target or preference mapping for {radio.Text}.");
      }
    }

    // A system notification changes the resolved colors while keeping the middle radio selected.
    selector.SetAppearance(0, true, animate: false);
    selector.SetAppearance(0, false, animate: false);
    if (!radios[1].Checked) throw new InvalidOperationException("Following the OS moved the selection.");

    var light = StudioTheme.Resolve(1);
    var dark = StudioTheme.Resolve(2);
    if (StudioTheme.At(0) != light || StudioTheme.At(1) != dark ||
        StudioTheme.At(.5f).Canvas == light.Canvas || StudioTheme.At(.5f).Canvas == dark.Canvas)
      throw new InvalidOperationException("Theme interpolation lost an endpoint or its intermediate palette.");
    Console.WriteLine("Manager theme switch checks passed.");
  }
}
