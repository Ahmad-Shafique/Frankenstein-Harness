using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using Harness.Core;
using Harness.Desktop;
using Harness.Infrastructure;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--smoke", var testPipe, var runId])
        {
            try
            {
                var reply = FixtureClient.SendAsync(testPipe, new Command(Guid.NewGuid(), "/status"),
                    CancellationToken.None).GetAwaiter().GetResult();
                Environment.ExitCode = reply.Run?.Id == Guid.Parse(runId) ? 0 : 3;
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                Environment.ExitCode = 3;
            }
            return;
        }

        if (args is ["--start-coordinator", var stateDirectory])
        {
            Environment.ExitCode = StartCoordinatorForSignIn(stateDirectory);
            return;
        }

        string pipe;
        bool demoMode;
        bool windowSmoke = false;
        if (args.Length == 0)
        {
            pipe = FixtureProtocol.PipeName;
            demoMode = false;
        }
        else if (args[0] == "--m4-host")
        {
            Console.Error.WriteLine("--m4-host was retired. Use the M4 desktop workspace.");
            Environment.ExitCode = 2;
            return;
        }
        else if (args[0] == "--m4-desktop" || args[0] == "--m4-desktop-demo")
        {
            var argsAfterSwitch = args[1..];
            windowSmoke = argsAfterSwitch.Contains("--smoke-handshake", StringComparer.Ordinal);
            demoMode = args[0] == "--m4-desktop-demo" || windowSmoke || argsAfterSwitch.Contains("--demo", StringComparer.Ordinal);
            var positional = argsAfterSwitch.Where(argument => argument is not "--demo" and not "--smoke-handshake").ToArray();
            if (positional.Length > 1 || positional.Any(argument => argument.StartsWith("--", StringComparison.Ordinal)))
            {
                Console.Error.WriteLine("Usage: Desktop.exe [--m4-desktop [--demo] [--smoke-handshake] [pipe]] | --m4-desktop-demo [pipe]");
                Environment.ExitCode = 2;
                return;
            }
            pipe = positional.FirstOrDefault() ?? FixtureProtocol.PipeName;
        }
        else if (args[0].StartsWith("--", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Unknown or retired Desktop switch: {args[0]}");
            Environment.ExitCode = 2;
            return;
        }
        else if (args.Length == 1)
        {
            // The developer fixture has historically passed only its pipe name.
            pipe = args[0];
            demoMode = false;
        }
        else
        {
            Console.Error.WriteLine("Usage: Desktop.exe [pipe]");
            Environment.ExitCode = 2;
            return;
        }

        RunM4Desktop(pipe, demoMode, windowSmoke);
        return;
    }

    private static void RunM4Desktop(string pipe, bool demoMode, bool windowSmoke)
    {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        application.Run(new M4DesktopWindow(pipe, demoMode, windowSmoke));
    }

    private static int StartCoordinatorForSignIn(string requestedStateDirectory)
    {
        var stateDirectory = requestedStateDirectory;
        Process? coordinatorProcess = null;
        Exception? lastFailure = null;
        try
        {
            stateDirectory = Path.GetFullPath(requestedStateDirectory);
            Directory.CreateDirectory(stateDirectory);

            var normalizedState = stateDirectory
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .ToUpperInvariant();
            var stateHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedState)));
            var pipeName = $"FrankensteinHarness.Fixture.{stateHash}";
            var coordinator = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "coordinator", "Coordinator.exe"));
            if (!File.Exists(coordinator))
                return WriteCoordinatorStartupFailure(stateDirectory, null);

            var lockPath = Path.Combine(stateDirectory, "coordinator.lock");
            var coordinatorAlreadyRunning = false;
            if (File.Exists(lockPath))
            {
                try
                {
                    using (new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }
                catch (IOException)
                {
                    coordinatorAlreadyRunning = true;
                }
            }

            if (!coordinatorAlreadyRunning)
            {
                var start = new ProcessStartInfo(coordinator)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    WorkingDirectory = Path.GetDirectoryName(coordinator)!
                };
                start.ArgumentList.Add("serve");
                start.ArgumentList.Add(stateDirectory);
                start.ArgumentList.Add(pipeName);
                coordinatorProcess = Process.Start(start);
                if (coordinatorProcess is null)
                    return WriteCoordinatorStartupFailure(stateDirectory, null);
            }

            var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (DateTimeOffset.UtcNow < deadline)
            {
                try
                {
                    using var attempt = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    _ = FixtureClient.SendAsync(pipeName,
                        new Command(Guid.NewGuid(), "/status"), attempt.Token).GetAwaiter().GetResult();
                    return 0;
                }
                catch (Exception error) when (error is IOException or OperationCanceledException or
                                               UnauthorizedAccessException or InvalidDataException or TimeoutException)
                {
                    lastFailure = error;
                    Thread.Sleep(100);
                }
            }

            if (coordinatorProcess is { HasExited: false })
            {
                coordinatorProcess.Kill(entireProcessTree: true);
                coordinatorProcess.WaitForExit(5000);
            }
            return WriteCoordinatorStartupFailure(stateDirectory, lastFailure);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
                                      InvalidOperationException or System.ComponentModel.Win32Exception or
                                      CryptographicException)
        {
            return WriteCoordinatorStartupFailure(stateDirectory, error);
        }
        finally
        {
            coordinatorProcess?.Dispose();
        }
    }

    private static int WriteCoordinatorStartupFailure(string stateDirectory, Exception? error)
    {
        try
        {
            Directory.CreateDirectory(stateDirectory);
            var failureType = error?.GetType().Name ?? "MissingPackageFile";
            File.AppendAllText(Path.Combine(stateDirectory, "startup-error.log"),
                $"{DateTimeOffset.UtcNow:O} Packaged coordinator startup failed ({failureType}).{Environment.NewLine}",
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }
        catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        return 1;
    }
}
