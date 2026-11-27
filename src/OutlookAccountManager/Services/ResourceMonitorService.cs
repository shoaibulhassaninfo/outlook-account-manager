using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace OutlookAccountManager.Services;

// CPU / RAM monitoring. Warns before resource-heavy launches.
// Low Resource Mode caps emulator starts at 1 until resources allow more.
public sealed class ResourceMonitorService
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad;
        public ulong ullTotalPhys; public ulong ullAvailPhys;
        public ulong ullTotalPageFile; public ulong ullAvailPageFile;
        public ulong ullTotalVirtual; public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    // PerformanceCounter can throw on machines where the counter category
    // is missing or corrupt — that must never kill the app at startup.
    // A missing counter just means CPU reads 0%.
    private readonly PerformanceCounter? _cpu;

    public ResourceMonitorService()
    {
        try { _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total"); }
        catch { _cpu = null; }
    }
    private double _lastCpu; private ulong _lastAvailMb; private int _lastLoad;

    public double CpuPercent { get; private set; }
    public ulong AvailableRamMb { get; private set; }
    public ulong TotalRamMb { get; private set; }
    public int MemoryLoadPercent { get; private set; }
    public bool IsHighMemory => MemoryLoadPercent >= 85;
    public bool IsHighCpu => CpuPercent >= 85;

    // Returns null when the launch is safe, otherwise a plain warning.
    public string? CheckLaunch(int browserWindows, int emulatorCount, bool lowResourceMode)
    {
        Refresh();
        if (lowResourceMode && emulatorCount > 1 && AvailableRamMb < 4096)
            return $"Low Resource Mode: only 1 emulator is safe right now ({AvailableRamMb} MB free). Start 1 emulator first, then add more only if memory allows.";
        if (AvailableRamMb < 1024)
            return $"Very low free memory ({AvailableRamMb} MB). Close other apps or reduce the window/instance count before launching.";
        if (browserWindows > 6 && AvailableRamMb < 2048)
            return $"Opening {browserWindows} browser windows with only {AvailableRamMb} MB free may slow this PC. Try 4 or fewer first.";
        if (emulatorCount >= 2 && TotalRamMb <= 8192)
            return "This PC has 8 GB RAM. Multiple emulators may run slowly - this is not guaranteed to be smooth. Start with 1 and add more only if it stays responsive.";
        if (IsHighCpu) return $"CPU is already at {CpuPercent:F0}%. Wait for it to settle before launching more windows.";
        return null;
    }

    public void Refresh()
    {
        try { _lastCpu = _cpu?.NextValue() ?? 0; } catch { _lastCpu = 0; }
        var s = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref s))
        {
            _lastAvailMb = s.ullAvailPhys / 1024 / 1024;
            _lastLoad = (int)s.dwMemoryLoad;
            TotalRamMb = s.ullTotalPhys / 1024 / 1024;
        }
        // Only publish when the value actually changed (keeps UI calm).
        if (Math.Abs(_lastCpu - CpuPercent) > 0.5) CpuPercent = _lastCpu;
        if (_lastAvailMb != AvailableRamMb) AvailableRamMb = _lastAvailMb;
        if (_lastLoad != MemoryLoadPercent) MemoryLoadPercent = _lastLoad;
    }

    public static long FreeDiskMb(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "C:\\";
            var drive = new DriveInfo(root);
            return drive.AvailableFreeSpace / 1024 / 1024;
        }
        catch { return -1; }
    }
}
