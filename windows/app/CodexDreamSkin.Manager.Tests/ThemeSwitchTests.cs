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
      CheckThemeTransitions();
    }
    finally { WindowsFormsSynchronizationContext.AutoInstall = autoInstall; }
  }

  private static void CheckThemeTransitions()
  {
    var previous = StudioTheme.Resolve(1);
    using var window = new Panel { BackColor = previous.Canvas, ForeColor = previous.Ink };
    var caption = new Panel();
    var close = new Button { FlatStyle = FlatStyle.Flat };
    var gallery = new Panel { BackColor = previous.Surface, ForeColor = previous.Ink };
    var heading = new Label();
    var summary = new Label { ForeColor = previous.Muted };
    var apply = new ActionButton(ActionGlyph.Apply);
    previous.StyleButton(apply, "Apply", primary: true);
    var custom = new Panel { BackColor = Color.MediumOrchid, ForeColor = Color.Olive };
    window.Controls.AddRange([caption, gallery]);
    caption.Controls.Add(close);
    gallery.Controls.AddRange([heading, summary, apply, custom]);

    void Step(int frame)
    {
      var next = StudioTheme.At(frame / 255f);
      next.Restyle(window, previous, updateNativeMode: false);
      if (window.ForeColor != next.Ink || caption.ForeColor != next.Ink || close.ForeColor != next.Ink ||
          heading.ForeColor != next.Ink || summary.ForeColor != next.Muted)
        throw new InvalidOperationException($"A caption or gallery color was mapped twice at frame {frame}.");
      if (window.BackColor != next.Canvas || caption.BackColor != next.Canvas ||
          gallery.BackColor != next.Surface || heading.BackColor != next.Surface ||
          apply.BackColor != next.Primary || apply.ForeColor != next.OnPrimary ||
          apply.StudioFocusColor != next.OnPrimary || custom.BackColor != Color.MediumOrchid ||
          custom.ForeColor != Color.Olive)
        throw new InvalidOperationException($"A surface, button or custom color changed roles at frame {frame}.");
      previous = next;
    }

    // Skipped frames and quick reversals. At 182 -> 95 the new inherited
    // text color is identical to the previous palette's border.
    foreach (var step in new[] { 255, 182, 95, 0, 19, 244, 255, 0 }) Step(step);
    for (int i = 1; i <= 255; i++) Step(i);
    for (int i = 254; i >= 0; i--) Step(i);
    window.ForeColor = gallery.ForeColor = Color.Teal;
    window.BackColor = gallery.BackColor = Color.Beige;
    if (close.ForeColor != Color.Teal || heading.ForeColor != Color.Teal ||
        caption.BackColor != Color.Beige || heading.BackColor != Color.Beige)
      throw new InvalidOperationException("Theme changes must preserve inherited colors.");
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
