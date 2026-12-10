using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Microsoft.Win32.SafeHandles;

internal static class CoordinatorProcessLifetime
{
    private const int ExtendedLimitInformation = 9;
    private const uint KillOnJobClose = 0x00002000;
    private const int PrSetParentDeathSignal = 1;
    private const int SignalInterrupt = 2;
    private const int SignalTerminate = 15;
    private const int SignalKill = 9;

    // The coordinator is a member. Keep the sole handle rooted until process exit.
    private static SafeFileHandle? lifetimeJob;
    private static PosixSignalRegistration? terminateRegistration;
    private static PosixSignalRegistration? interruptRegistration;
    private static int linuxBound;
    private static int cleanupStarted;

    [ModuleInitializer]
    internal static void InitializeCoordinatorChildLifetime()
    {
        if (!OperatingSystem.IsLinux()) return;
        var args = Environment.GetCommandLineArgs();
        if (args.Length < 2 || args[1] is not ("fixture-process-parent" or "fixture-process-leaf" or
            "f10-browser-host" or "f10-local-target")) return;
        BindLinux();
        ArmParentDeathSignal();
    }

    public static void Bind()
    {
        if (OperatingSystem.IsLinux())
        {
            BindLinux();
            return;
        }
        if (!OperatingSystem.IsWindows()) return;
        var job = CreateJobObject(IntPtr.Zero, IntPtr.Zero);
        try
        {
            if (job.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var limits = new ExtendedLimits { Basic = new BasicLimits { Flags = KillOnJobClose } };
            if (!SetInformationJobObject(job, ExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<ExtendedLimits>()) ||
                !AssignProcessToJobObject(job, GetCurrentProcess()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            lifetimeJob = job;
        }
        catch
        {
            job.Dispose();
            throw;
        }
    }

    /// <summary>Arms a coordinator-launched Linux sub-mode to terminate when its parent exits.</summary>
    public static void ArmParentDeathSignal()
    {
        if (!OperatingSystem.IsLinux()) return;
        var parent = getppid();
        if (parent <= 0 || prctl(PrSetParentDeathSignal, (nuint)SignalTerminate, 0, 0, 0) != 0)
            throw new IOException("Could not configure Linux parent-death supervision.");
        if (getppid() != parent)
        {
            Environment.ExitCode = 128 + SignalTerminate;
            Environment.Exit(128 + SignalTerminate);
        }
    }

    private static void BindLinux()
    {
        if (Interlocked.Exchange(ref linuxBound, 1) != 0) return;
        _ = setpgid(0, 0);
        terminateRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            ShutdownForSignal(128 + SignalTerminate);
        });
        interruptRegistration = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
        {
            context.Cancel = true;
            ShutdownForSignal(128 + SignalInterrupt);
        });
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    private static void ShutdownForSignal(int exitCode)
    {
        CleanupChildProcesses();
        Environment.ExitCode = exitCode;
        Environment.Exit(exitCode);
    }

    private static void OnProcessExit(object? sender, EventArgs args) => CleanupChildProcesses();

    private static void CleanupChildProcesses()
    {
        if (Interlocked.Exchange(ref cleanupStarted, 1) != 0) return;
        try
        {
            var descendants = FindDescendants(Environment.ProcessId);
            foreach (var process in descendants.OrderByDescending(item => item.Depth))
                SignalIfSameProcess(process, SignalTerminate);

            var deadline = Stopwatch.StartNew();
            while (deadline.Elapsed < TimeSpan.FromMilliseconds(700) && descendants.Any(IsSameProcessAlive))
                Thread.Sleep(20);

            foreach (var process in descendants.Where(IsSameProcessAlive))
                SignalIfSameProcess(process, SignalKill);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException)
        {
            // Exit cleanup is best effort; never prevent the coordinator from terminating.
        }
    }

    private sealed record ProcessInfo(int Pid, int ParentPid, ulong StartTime, int Depth = 0);

    private static ProcessInfo[] FindDescendants(int parentPid)
    {
        var entries = new Dictionary<int, ProcessInfo>();
        foreach (var directory in Directory.EnumerateDirectories("/proc"))
        {
            var name = Path.GetFileName(directory);
            if (!int.TryParse(name, out var pid) || !TryReadProcessInfo(pid, out var info)) continue;
            entries[pid] = info;
        }

        var found = new List<ProcessInfo>();
        var frontier = new Queue<(int Pid, int Depth)>();
        frontier.Enqueue((parentPid, 0));
        var visited = new HashSet<int> { parentPid };
        while (frontier.Count > 0)
        {
            var (current, depth) = frontier.Dequeue();
            foreach (var child in entries.Values.Where(item => item.ParentPid == current && visited.Add(item.Pid)))
            {
                var descendant = child with { Depth = depth + 1 };
                found.Add(descendant);
                frontier.Enqueue((descendant.Pid, descendant.Depth));
            }
        }
        return [.. found];
    }

    private static bool TryReadProcessInfo(int pid, out ProcessInfo info)
    {
        info = default!;
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var close = stat.LastIndexOf(')');
            if (close < 0) return false;
            var fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 20 || !int.TryParse(fields[1], out var parentPid) ||
                !ulong.TryParse(fields[19], out var startTime)) return false;
            info = new(pid, parentPid, startTime);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static bool IsSameProcessAlive(ProcessInfo process) =>
        TryReadProcessInfo(process.Pid, out var current) && current.StartTime == process.StartTime;

    private static void SignalIfSameProcess(ProcessInfo process, int signal)
    {
        if (IsSameProcessAlive(process)) _ = kill(process.Pid, signal);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long ProcessTime;
        public long JobTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public ulong ReadOperations, WriteOperations, OtherOperations;
        public ulong ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(IntPtr attributes, IntPtr name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("libc", SetLastError = true)]
    private static extern int prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);

    [DllImport("libc")]
    private static extern int getppid();

    [DllImport("libc")]
    private static extern int getpid();

    [DllImport("libc")]
    private static extern int setpgid(int pid, int pgid);

    [DllImport("libc")]
    private static extern int kill(int pid, int signal);
}
