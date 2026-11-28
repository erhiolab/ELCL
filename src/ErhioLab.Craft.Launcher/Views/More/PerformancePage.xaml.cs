using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.SystemTools;

namespace ErhioLab.Craft.Launcher.Views.More;

public partial class PerformancePage
{
    private static readonly int[] Intervals = [500, 1000, 2000, 5000, 10000];
    private readonly HashSet<string> _failedSamples = [];
    private PeriodicTimer? _timer;
    private Task _samplingTask = Task.CompletedTask;
    private UsageSnapshot? _usage;
    private bool _initializing = true;
    private bool _hardwareLoading;
    private bool _hardwareLoaded;
    private string _cpuName = "";
    private GraphicsAdapterInfo[] _graphicsAdapters = [];
    private ProcessorTopology? _topology;

    public PerformancePage()
    {
        InitializeComponent();
        RefreshLanguage();
        IsVisibleChanged += (_, _) => UpdateSampling();
        Loaded += (_, _) => UpdateSampling();
        Unloaded += (_, _) => StopSampling();
        LocalizationManager.Changed += (_, _) => RefreshLanguage();
    }

    private async Task LoadHardwareAsync()
    {
        _hardwareLoading = true;
        (_cpuName, _topology, _graphicsAdapters) = await Task.Run(() =>
            (ReadHardware(SystemPerformanceSampler.CpuName, "", "处理器型号"),
             ReadHardware(ProcessorTopology.Read, null, "处理器拓扑"),
             ReadHardware(SystemPerformanceSampler.DisplayAdapters, Array.Empty<GraphicsAdapterInfo>(), "硬件显卡")));
        _hardwareLoaded = true;
        _hardwareLoading = false;
        App.Logger.Information("Performance", $"硬件信息已读取: CPU={_cpuName}, 核心={_topology?.Cores}, 线程={_topology?.Threads}, 性能核={_topology?.PerformanceCores}, 能效核={_topology?.EfficiencyCores}, 硬件显卡={string.Join(", ", _graphicsAdapters.Select(adapter => adapter.Name + " (" + adapter.Kind + ")"))}.");
        RefreshHardwareText();
    }

    private static T ReadHardware<T>(Func<T> read, T fallback, string name)
    {
        try { return read(); }
        catch (Exception error)
        {
            App.Logger.Error("Performance", $"读取{name}失败.", error);
            return fallback;
        }
    }

    private void RefreshHardwareText()
    {
        CpuModelText.Text = !_hardwareLoaded ? L("performance.loading") : string.IsNullOrWhiteSpace(_cpuName) ? L("performance.unavailable") : _cpuName;
        CpuTopologyText.Text = !_hardwareLoaded ? L("performance.loading") : _topology switch
        {
            { PerformanceCores: { } performance, EfficiencyCores: { } efficiency } topology =>
                string.Format(L("performance.hybridCores"), performance, efficiency, topology.Threads),
            { } topology => string.Format(L("performance.cores"), topology.Cores, topology.Threads),
            _ => string.Format(L("performance.threadsOnly"), Environment.ProcessorCount)
        };
        GraphicsCards.ItemsSource = _graphicsAdapters.Length > 0
            ? _graphicsAdapters.Select((adapter, index) => new GraphicsRow(string.Format(L("performance.graphicsNumber"), index + 1), adapter.Name,
                L(adapter.Kind == GraphicsAdapterKind.Integrated ? "performance.integratedGraphics" : "performance.discreteGraphics"))).ToArray()
            : [new GraphicsRow(L("performance.graphics"), L(_hardwareLoaded ? "performance.unavailable" : "performance.loading"))];
        SystemNameText.Text = RuntimeInformation.OSDescription;
        SystemArchitectureText.Text = string.Format(L("performance.architectures"), RuntimeInformation.OSArchitecture, RuntimeInformation.ProcessArchitecture);
    }

    private void RefreshLanguage()
    {
        _initializing = true;
        IntervalBox.ItemsSource = Intervals.Select(ms => string.Format(CultureInfo.CurrentCulture, L("performance.refreshEvery"), ms / 1000d)).ToArray();
        IntervalBox.SelectedIndex = Array.IndexOf(Intervals, App.Settings.PerformanceRefreshMilliseconds);
        _initializing = false;
        RefreshHardwareText();
        RefreshUsageText(TimeSpan.Zero);
    }

    private void Interval_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || IntervalBox.SelectedIndex < 0) return;
        int milliseconds = Intervals[IntervalBox.SelectedIndex];
        if (!App.UpdateSettings(App.Settings with { PerformanceRefreshMilliseconds = milliseconds })) return;
        if (_timer is { } timer && timer.Period != Timeout.InfiniteTimeSpan)
            timer.Period = TimeSpan.FromMilliseconds(milliseconds);
        App.Logger.Information("Performance", $"性能采样间隔调整为 {milliseconds} ms.");
    }

    private void UpdateSampling()
    {
        if (!IsVisible || !IsLoaded)
        {
            StopSampling();
            return;
        }

        if (_timer is not null) return;
        var timer = new PeriodicTimer(Timeout.InfiniteTimeSpan);
        _timer = timer;
        _samplingTask = SampleWhileVisibleAsync(timer, _samplingTask);
    }

    private void StopSampling()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private async Task SampleWhileVisibleAsync(PeriodicTimer timer, Task previous)
    {
        SystemPerformanceSampler? sampler = null;
        try
        {
            await Dispatcher.Yield(DispatcherPriority.Background);
            // 快速切回时先等上一轮结束, 避免叠加无法立刻中断的系统读取.
            await previous;
            if (!ReferenceEquals(_timer, timer)) return;
            if (!_hardwareLoaded && !_hardwareLoading) _ = LoadHardwareAsync();

            do
            {
                string path = App.Settings.SelectedGameFolderPath ?? AppContext.BaseDirectory;
                var snapshot = await Task.Run(() => new UsageSnapshot(path,
                    ReadSample("CPU", () => (sampler ??= CreateSampler()).Sample()),
                    ReadSample("Memory", GameMemoryAllocation.ReadPhysicalMemory),
                    ReadSample("Disk", () => ReadDisk(path))));
                if (!ReferenceEquals(_timer, timer)) return;

                _usage = snapshot;
                int milliseconds = App.Settings.PerformanceRefreshMilliseconds;
                RefreshUsageText(TimeSpan.FromMilliseconds(Math.Min(600, milliseconds)));
                if (timer.Period == Timeout.InfiniteTimeSpan)
                    timer.Period = TimeSpan.FromMilliseconds(milliseconds);
            } while (await timer.WaitForNextTickAsync() && ReferenceEquals(_timer, timer));
        }
        catch (Exception error)
        {
            App.Logger.Error("Performance", "性能采样已停止.", error);
        }
        finally
        {
            if (ReferenceEquals(_timer, timer)) StopSampling();
            if (sampler is not null) await Task.Run(sampler.Dispose);
        }
    }

    private static SystemPerformanceSampler CreateSampler() => new(error =>
        App.Logger.Error("Performance", "CPU 效用计数器不可用, 回退到处理器忙碌时间指标.", error));

    private static DiskReading ReadDisk(string path)
    {
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!);
        if (!drive.IsReady) throw new IOException("游戏所在磁盘未就绪.");
        return new(drive.Name, drive.VolumeLabel, drive.TotalSize, drive.TotalFreeSpace, drive.AvailableFreeSpace);
    }

    private void RefreshUsageText(TimeSpan animation)
    {
        string sampling = L("performance.sampling");
        string status = _usage is null ? sampling : L("performance.unavailable");
        var unit = App.Settings.MemoryUnit;
        string Capacity(double bytes)
        {
            var displayUnit = DataSizeFormatter.SelectUnit(bytes, unit);
            return string.Format(CultureInfo.CurrentCulture, L("performance.capacityValue"), displayUnit.Convert(bytes), displayUnit.Symbol);
        }

        string Usage(double? value) => value is { } percentage
            ? string.Format(CultureInfo.CurrentCulture, L("performance.percentValue"), percentage) : sampling;

        if (_usage?.Cpu is { } cpu)
        {
            CpuUsage.Value = Usage(cpu.Cpu);
            ProcessCpuUsage.Value = Usage(cpu.ProcessCpu);
            double used = cpu.Cpu ?? 0;
            CpuBar.SetValues(used, 100 - used, 0, animation);
        }
        else
        {
            CpuUsage.Value = ProcessCpuUsage.Value = status;
            CpuBar.SetValues(0, 1, 0, animation);
        }

        if (_usage?.Memory is { } memory)
        {
            MemoryCapacityText.Text = string.Format(L("performance.physicalMemory"), Capacity(memory.TotalBytes));
            MemoryUsed.Value = Capacity(memory.UsedBytes);
            MemoryAvailable.Value = Capacity(memory.ClampedAvailableBytes);
            ProcessMemory.Value = _usage.Cpu is { } process ? Capacity(process.WorkingSet) : status;
            MemoryBar.SetValues(memory.UsedBytes, memory.ClampedAvailableBytes, 0, animation);
        }
        else
        {
            MemoryCapacityText.Text = MemoryUsed.Value = MemoryAvailable.Value = ProcessMemory.Value = status;
            MemoryBar.SetValues(0, 1, 0, animation);
        }

        DiskPathText.Text = string.Format(L("performance.gameDirectory"), _usage?.Path ?? App.Settings.SelectedGameFolderPath ?? AppContext.BaseDirectory);
        if (_usage?.Disk is { } disk)
        {
            DiskNameText.Text = string.IsNullOrWhiteSpace(disk.Label) ? disk.Name : string.Format(L("performance.volumeName"), disk.Name, disk.Label);
            DiskUsed.Value = Capacity(disk.Total - disk.Free);
            DiskAvailable.Value = Capacity(disk.Available);
            DiskCapacity.Value = Capacity(disk.Total);
            DiskBar.SetValues(disk.Total - disk.Free, disk.Free, 0, animation);
        }
        else
        {
            DiskNameText.Text = DiskUsed.Value = DiskAvailable.Value = DiskCapacity.Value = status;
            DiskBar.SetValues(0, 1, 0, animation);
        }
    }

    private T? ReadSample<T>(string component, Func<T> sample) where T : struct
    {
        try
        {
            T result = sample();
            if (_failedSamples.Remove(component)) App.Logger.Information("Performance", $"{component} 采样已恢复.");
            return result;
        }
        catch (Exception error)
        {
            if (_failedSamples.Add(component)) App.Logger.Error("Performance", $"{component} 采样失败.", error);
            return null;
        }
    }

    private static string L(string key) => LocalizationManager.Get(key);

    private sealed record UsageSnapshot(string Path, SystemPerformanceReading? Cpu, PhysicalMemorySnapshot? Memory, DiskReading? Disk);
    private readonly record struct DiskReading(string Name, string Label, long Total, long Free, long Available);

    public sealed record GraphicsRow(string Title, string Name, string? Badge = null)
    {
        public bool HasBadge => !string.IsNullOrWhiteSpace(Badge);
    }
}
