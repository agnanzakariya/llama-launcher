using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LlamaLauncher;

static class Autostart
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "LlamaLauncher"; // sama dengan installer/LlamaLauncher.iss
    static string Command => $"\"{Environment.ProcessPath}\" --auto";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (value) key.SetValue(Name, Command);
            else key.DeleteValue(Name, false);
        }
    }
}

static class Foreground
{
    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int process);

    /// <summary>Izinkan proses launcher yang sudah berjalan maju ke depan.</summary>
    public static void AllowOthers() => AllowSetForegroundWindow(-1);
}

static class Memory
{
    [StructLayout(LayoutKind.Sequential)]
    struct Status { public uint Length, Load; public ulong Total, Avail, TotalPage, AvailPage, TotalVirtual, AvailVirtual, Extended; }

    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref Status status);

    public static long Free
    {
        get
        {
            var s = new Status { Length = (uint)Marshal.SizeOf<Status>() };
            return GlobalMemoryStatusEx(ref s) ? (long)s.Avail : long.MaxValue;
        }
    }
}

/// <summary>Memastikan llama-server ikut mati walau launcher dihentikan paksa.</summary>
static class ChildProcesses
{
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime, JobTime; public uint Flags; public nuint MinSet, MaxSet; public uint Active;
        public nuint Affinity; public uint Priority, Scheduling;
        public ulong R1, R2, R3, R4, R5, R6; // IO_COUNTERS
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint CreateJobObjectW(nint security, string? name);
    [DllImport("kernel32.dll")]
    static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, uint size);
    [DllImport("kernel32.dll")]
    static extern bool AssignProcessToJobObject(nint job, nint process);

    static readonly nint Job = Create();

    static nint Create()
    {
        var job = CreateJobObjectW(0, null);
        var limits = new Limits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
        SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<Limits>());
        return job;
    }

    public static void Track(Process process) => AssignProcessToJobObject(Job, process.Handle);
}
