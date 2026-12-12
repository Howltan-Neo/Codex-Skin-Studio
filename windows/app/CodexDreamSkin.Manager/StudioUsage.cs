using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CodexDreamSkin.Manager;

internal readonly record struct StudioUsageSample(double? CpuPercent, long WorkingSetBytes, int ProcessCount);
// Roots must come from Studio's own live Process instances, never from a name
// search. Creation time disambiguates a PID after the process exits.
internal readonly record struct StudioUsageRoot(int ProcessId, long StartedUtcTicks);
internal readonly record struct StudioUsageProcess(int Id, int ParentId, long StartedUtcTicks, long CpuTicks, long WorkingSetBytes);

internal sealed class StudioUsage
{
  private const int MaxProcesses = 16_384;
  private const int MaxOwned = 1_024;
  private readonly Func<IReadOnlyList<StudioUsageRoot>> _sceneRoots;
  private readonly Func<StudioUsageRoot?>? _watcher;
  private readonly int _self = Environment.ProcessId;
  private Dictionary<int, StudioUsageProcess>? _previous;
  private long _previousTimestamp;

  internal StudioUsage(Func<IReadOnlyList<StudioUsageRoot>>? sceneRoots = null, Func<StudioUsageRoot?>? watcher = null)
  {
    _sceneRoots = sceneRoots ?? (() => Array.Empty<StudioUsageRoot>());
    _watcher = watcher;
  }

  internal static StudioUsageRoot? Identify(Process? process)
  {
    try
    {
      return process is null || process.HasExited ? null :
        new StudioUsageRoot(process.Id, process.StartTime.ToUniversalTime().Ticks);
    }
    catch (Exception error) when (error is InvalidOperationException or Win32Exception or NotSupportedException)
    { return null; }
  }

  private StudioUsageSample Summarize(List<StudioUsageProcess> owned, long timestamp)
  {
    // A verified wallpaper watcher can survive a manager restart. Count
    // this process alone, never its parent or the entire Codex tree.
    if (_watcher?.Invoke() is { } watcher && !owned.Any(item => item.Id == watcher.ProcessId) &&
        ReadProcess(watcher.ProcessId, 0) is { } node && node.StartedUtcTicks == watcher.StartedUtcTicks)
      owned.Add(node);
    var result = Calculate(owned, _previous, timestamp - _previousTimestamp, Stopwatch.Frequency, Environment.ProcessorCount);
    _previous = owned.ToDictionary(item => item.Id);
    _previousTimestamp = timestamp;
    return result;
  }

  // Call serially on a worker. Creating a fresh instance after hiding the
  // window intentionally makes the first visible sample an unknown CPU value.
  internal StudioUsageSample Read()
  {
    long timestamp = Stopwatch.GetTimestamp();
    var processes = new Dictionary<int, StudioUsageProcess>();
    var self = ReadProcess(_self, 0);
    if (self is { } own) processes[_self] = own;

    IReadOnlyList<StudioUsageRoot> roots;
    try { roots = _sceneRoots() ?? Array.Empty<StudioUsageRoot>(); }
    catch (Exception error) when (error is InvalidOperationException or ArgumentException or Win32Exception)
    { roots = Array.Empty<StudioUsageRoot>(); }

    if (roots.Count == 0)
    {
      return Summarize(processes.Values.ToList(), timestamp);
    }
    var candidates = CaptureParentIds();
    // Build adjacency from the snapshot, but query counters only for verified
    // roots and their descendants. Other browser and Codex trees are untouched.
    var children = new Dictionary<int, List<int>>();
    foreach (var (id, parent) in candidates)
    {
      if (!children.TryGetValue(parent, out var list)) children[parent] = list = [];
      list.Add(id);
    }
    var pending = new Queue<(int Id, int Parent)>();
    foreach (var root in roots.Take(MaxOwned))
    {
      if (root.ProcessId <= 0 || root.ProcessId == _self || root.StartedUtcTicks <= 0 ||
          !candidates.TryGetValue(root.ProcessId, out int parent) || parent != _self) continue;
      var process = ReadProcess(root.ProcessId, parent);
      if (process is not { } scene || scene.StartedUtcTicks != root.StartedUtcTicks ||
          self is not { } manager || scene.StartedUtcTicks < manager.StartedUtcTicks) continue;
      processes[scene.Id] = scene;
      pending.Enqueue((scene.Id, scene.ParentId));
    }
    while (pending.Count > 0 && processes.Count < MaxOwned)
    {
      var (parentId, _) = pending.Dequeue();
      if (!processes.TryGetValue(parentId, out var parent) || !children.TryGetValue(parentId, out var descendants)) continue;
      foreach (int id in descendants)
      {
        if (id == _self || processes.ContainsKey(id) || processes.Count >= MaxOwned) continue;
        var process = ReadProcess(id, parentId);
        if (process is not { } child || child.StartedUtcTicks < parent.StartedUtcTicks) continue;
        processes[id] = child;
        pending.Enqueue((id, parentId));
      }
    }

    var owned = SelectOwned(_self, roots, processes.Values);
    if (owned.Count > 1)
    {
      // PID/parent observations can race an exit and reuse. Recheck both the
      // parent link and process creation time before admitting descendants.
      var confirmedParents = CaptureParentIds();
      var confirmed = new List<StudioUsageProcess> { owned.First(item => item.Id == _self) };
      foreach (var prior in owned.Where(item => item.Id != _self))
      {
        if (!confirmedParents.TryGetValue(prior.Id, out var parent) || parent != prior.ParentId) continue;
        var fresh = ReadProcess(prior.Id, parent);
        if (fresh is { } item && item.StartedUtcTicks == prior.StartedUtcTicks) confirmed.Add(item);
      }
      owned = SelectOwned(_self, roots, confirmed);
    }
    return Summarize(owned, timestamp);
  }

  // A verified root must be a direct child of this manager, have the expected
  // creation time, and precede every descendant in its ancestry.
  internal static List<StudioUsageProcess> SelectOwned(int self, IReadOnlyList<StudioUsageRoot> roots,
    IEnumerable<StudioUsageProcess> snapshot)
  {
    var byId = new Dictionary<int, StudioUsageProcess>();
    foreach (var process in snapshot.Take(MaxOwned))
      if (process.Id > 0 && process.StartedUtcTicks > 0 && process.CpuTicks >= 0 && process.WorkingSetBytes >= 0)
        byId.TryAdd(process.Id, process);
    var selected = new Dictionary<int, StudioUsageProcess>();
    if (!byId.TryGetValue(self, out var manager)) return [];
    selected[self] = manager;
    var queue = new Queue<int>();
    foreach (var root in roots.Take(MaxOwned))
      if (root.ProcessId != self && byId.TryGetValue(root.ProcessId, out var process) &&
          process.ParentId == self && process.StartedUtcTicks == root.StartedUtcTicks &&
          process.StartedUtcTicks >= manager.StartedUtcTicks && selected.TryAdd(process.Id, process))
        queue.Enqueue(process.Id);
    var byParent = new Dictionary<int, List<StudioUsageProcess>>();
    foreach (var process in byId.Values)
    {
      if (!byParent.TryGetValue(process.ParentId, out var list)) byParent[process.ParentId] = list = [];
      list.Add(process);
    }
    while (queue.TryDequeue(out int id) && selected.Count < MaxOwned)
    {
      if (!byParent.TryGetValue(id, out var children)) continue;
      foreach (var child in children)
      {
        if (child.Id == self || child.StartedUtcTicks < selected[id].StartedUtcTicks ||
            selected.Count >= MaxOwned || !selected.TryAdd(child.Id, child)) continue;
        queue.Enqueue(child.Id);
      }
    }
    return selected.Values.ToList();
  }

  internal static StudioUsageSample Calculate(IReadOnlyList<StudioUsageProcess> current,
    IReadOnlyDictionary<int, StudioUsageProcess>? previous, long elapsedTicks, long frequency, int logicalProcessors)
  {
    long workingSet = 0;
    double cpuTicks = 0;
    foreach (var process in current)
    {
      workingSet = process.WorkingSetBytes > long.MaxValue - workingSet ? long.MaxValue : workingSet + process.WorkingSetBytes;
      if (previous is not null && previous.TryGetValue(process.Id, out var before) &&
          before.StartedUtcTicks == process.StartedUtcTicks && process.CpuTicks >= before.CpuTicks)
        cpuTicks += (double)(process.CpuTicks - before.CpuTicks);
    }
    double? percent = null;
    if (current.Count > 0 && previous is { Count: > 0 } && elapsedTicks > 0 && frequency > 0 && logicalProcessors > 0)
    {
      double elapsedSeconds = elapsedTicks / (double)frequency;
      percent = Math.Clamp(cpuTicks / TimeSpan.TicksPerSecond / elapsedSeconds / logicalProcessors * 100, 0, 100);
    }
    return new StudioUsageSample(percent, workingSet, current.Count);
  }

  private static StudioUsageProcess? ReadProcess(int pid, int parent)
  {
    try
    {
      using var process = Process.GetProcessById(pid);
      if (process.HasExited) return null;
      long started = process.StartTime.ToUniversalTime().Ticks;
      long cpu = process.TotalProcessorTime.Ticks;
      long memory = process.WorkingSet64;
      if (process.HasExited || started <= 0 || cpu < 0 || memory < 0) return null;
      return new StudioUsageProcess(pid, parent, started, cpu, memory);
    }
    catch (Exception error) when (error is ArgumentException or InvalidOperationException or
      Win32Exception or NotSupportedException or System.IO.IOException)
    { return null; }
  }

  private static Dictionary<int, int> CaptureParentIds()
  {
    var result = new Dictionary<int, int>();
    using var snapshot = CreateToolhelp32Snapshot(0x00000002, 0);
    if (snapshot.IsInvalid) return result;
    var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf<ProcessEntry>() };
    if (!Process32First(snapshot, ref entry)) return result;
    do
    {
      if (entry.ProcessId <= int.MaxValue && entry.ParentId <= int.MaxValue)
        result.TryAdd((int)entry.ProcessId, (int)entry.ParentId);
      if (result.Count >= MaxProcesses) break;
    } while (Process32Next(snapshot, ref entry));
    return result;
  }

  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
  private struct ProcessEntry
  {
    public uint Size, Usage, ProcessId;
    public nuint DefaultHeapId;
    public uint ModuleId, Threads, ParentId;
    public int BasePriority;
    public uint Flags;
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string? ExeFile;
  }

  [DllImport("kernel32.dll", SetLastError = true)]
  private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32FirstW")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool Process32First(SafeFileHandle snapshot, ref ProcessEntry entry);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "Process32NextW")]
  [return: MarshalAs(UnmanagedType.Bool)]
  private static extern bool Process32Next(SafeFileHandle snapshot, ref ProcessEntry entry);
}
