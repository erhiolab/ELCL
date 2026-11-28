using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Win32;

namespace ErhioLab.Craft.Launcher.SystemTools;

internal readonly record struct SystemPerformanceReading(double? Cpu, double? ProcessCpu, long WorkingSet);

internal sealed class SystemPerformanceSampler : IDisposable
{
    private long _idle, _kernel, _user, _ticks;
    private double _processSeconds;
    private ProcessorUtilityCounter? _utility;
    private readonly Action<Exception>? _onUtilityUnavailable;

    internal SystemPerformanceSampler(Action<Exception>? onUtilityUnavailable = null)
    {
        _onUtilityUnavailable = onUtilityUnavailable;
        try { _utility = new ProcessorUtilityCounter(); }
        catch (Exception error) when (error is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            _onUtilityUnavailable?.Invoke(error);
        }
    }

    internal static string CpuName()
    {
        using var cpu = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (cpu?.GetValue("ProcessorNameString") as string)?.Trim() ?? RuntimeInformation.ProcessArchitecture.ToString();
    }

    internal static GraphicsAdapterInfo[] DisplayAdapters() => GraphicsHardware.Read();

    internal SystemPerformanceReading Sample()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user)) throw new Win32Exception(Marshal.GetLastWin32Error());
        using var process = Process.GetCurrentProcess();
        var ticks = Stopwatch.GetTimestamp();
        double processSeconds = process.TotalProcessorTime.TotalSeconds;
        // 第一次读取只建立计算使用率所需的基线, 内存占用无需等待下一次采样.
        bool hasBaseline = _ticks != 0;
        long total = kernel - _kernel + user - _user;
        double? cpu = !hasBaseline || total <= 0 ? null : Math.Clamp((total - (idle - _idle)) * 100d / total, 0, 100);
        if (hasBaseline && _utility is not null)
        {
            try { cpu = _utility.Sample(); }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                _utility.Dispose();
                _utility = null;
                _onUtilityUnavailable?.Invoke(error);
            }
        }
        double? processCpu = !hasBaseline
            ? null
            : Math.Clamp((processSeconds - _processSeconds) * 100 / Stopwatch.GetElapsedTime(_ticks, ticks).TotalSeconds / Environment.ProcessorCount, 0, 100);
        (_idle, _kernel, _user, _ticks, _processSeconds) = (idle, kernel, user, ticks, processSeconds);
        return new(cpu, processCpu, process.WorkingSet64);
    }

    public void Dispose()
    {
        _utility?.Dispose();
        _utility = null;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
