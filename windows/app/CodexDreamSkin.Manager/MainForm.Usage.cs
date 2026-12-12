using System.Drawing.Drawing2D;

namespace CodexDreamSkin.Manager;

internal sealed partial class MainForm
{
  private readonly StudioUsageIndicator _usage = new();
  private readonly System.Windows.Forms.Timer _usageTimer = new() { Interval = 3200 };
  private StudioUsage? _sampler;
  private bool _sampling;

  private void ConnectUsage()
  {
    _usageTimer.Tick += (_, _) => SampleUsage();
    _usage.VisibleChanged += (_, _) => SyncUsage();
    _toolTip.SetToolTip(_usage, "Studio 管理器、已连接的壁纸服务及场景渲染进程\nCPU 为采样间隔内的平均值，内存为工作集之和，不含 Codex 客户端。");
  }

  private void SyncUsage()
  {
    if (_disposed) return;
    var watch = _shown && Visible && WindowState != FormWindowState.Minimized && _usage.Visible;
    _usageTimer.Enabled = watch;
    if (!watch)
    {
      _sampler = null;
      _usage.UpdateSample(default);
    }
    else if (_sampler is null)
    {
      _sampler = _service.CreateUsageSampler();
      SampleUsage();
    }
  }

  private async void SampleUsage()
  {
    if (_sampling || _disposed || _draggingWindow || _sampler is not { } sampler || !_usage.Visible) return;
    _sampling = true;
    try
    {
      var sample = await Task.Run(sampler.Read, _lifetime.Token);
      if (!_disposed && ReferenceEquals(_sampler, sampler)) _usage.UpdateSample(sample);
    }
    catch (Exception error) when (error is OperationCanceledException or System.ComponentModel.Win32Exception
      or InvalidOperationException or UnauthorizedAccessException or IOException or NotSupportedException)
    {
      if (!_disposed && ReferenceEquals(_sampler, sampler)) _usage.UpdateSample(default);
    }
    finally { _sampling = false; }
  }

  private sealed class StudioUsageIndicator : Control
  {
    private string _cpu = "—", _memory = "—";
    private int _count;

    internal StudioUsageIndicator()
    {
      DoubleBuffered = true;
      ResizeRedraw = true;
      TabStop = false;
      Font = StudioTypography.For(8.8f, FontStyle.Regular);
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = "Studio 资源占用";
    }

    internal void UpdateSample(StudioUsageSample sample)
    {
      string cpu = sample.CpuPercent is double n ? $"{n:0.0}%" : "—";
      double mib = sample.WorkingSetBytes / 1048576d;
      string memory = sample.ProcessCount == 0 ? "—" : mib >= 1024 ? $"{mib / 1024:0.00} GB" : $"{mib:0} MB";
      if (cpu == _cpu && memory == _memory && _count == sample.ProcessCount) return;
      _cpu = cpu;
      _memory = memory;
      _count = sample.ProcessCount;
      AccessibleDescription = $"CPU {cpu}，内存 {memory}，共 {_count} 个 Studio 进程";
      Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
      base.OnPaint(e);
      var theme = StudioTheme.Current;
      var g = e.Graphics;
      float scale = DeviceDpi / 96f;
      int Px(int n) => LogicalToDeviceUnits(n);
      int mid = Height / 2;
      bool compact = Width < Px(186);
      var ink = theme.Muted;
      var accent = SystemInformation.HighContrast ? ink : StudioTheme.Mix(ink, theme.Accent, .44f);
      using var pen = new Pen(accent, Math.Max(1.15f, scale * 1.35f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.DrawLines(pen, new Point[] { new(Px(2), mid), new(Px(5), mid), new(Px(8), mid - Px(5)),
        new(Px(11), mid + Px(5)), new(Px(14), mid), new(Px(17), mid) });
      const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
      int column = Px(compact ? 83 : 99);
      TextRenderer.DrawText(g, $"CPU {_cpu}", Font, new Rectangle(Px(24), 0, column - Px(24), Height), ink, flags);
      using var divider = new Pen(StudioTheme.Mix(BackColor, ink, .34f), Math.Max(1, scale));
      g.DrawLine(divider, column, mid - Px(5), column, mid + Px(5));
      TextRenderer.DrawText(g, compact ? _memory : "内存 " + _memory, Font,
        new Rectangle(column + Px(10), 0, Math.Max(1, Width - column - Px(10)), Height), ink, flags);
    }
  }
}
