using System.Net;
using System.Runtime.InteropServices;

namespace Harness.LinuxHost;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (!TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine(error);
            Console.Error.WriteLine("Usage: LinuxHost --pipe <name> --ui-dir <path> [--demo] [--smoke-handshake]");
            return 2;
        }

        using var shutdown = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;
        using var signal = OperatingSystem.IsLinux()
            ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                shutdown.Cancel();
            })
            : null;

        try
        {
            var host = new LoopbackWebHost(options.PipeName!, options.UiDirectory!, options.Demo,
                options.SmokeHandshake);
            await host.RunAsync(shutdown.Token);
            return 0;
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"LinuxHost failed: {exception.GetType().Name}: {exception.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static bool TryParse(string[] args, out HostOptions options, out string error)
    {
        string? pipeName = null;
        string? uiDirectory = null;
        var demo = false;
        var smokeHandshake = false;
        error = "";
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--pipe" when index + 1 < args.Length:
                    pipeName = args[++index];
                    break;
                case "--ui-dir" when index + 1 < args.Length:
                    uiDirectory = args[++index];
                    break;
                case "--demo":
                    demo = true;
                    break;
                case "--smoke-handshake":
                    smokeHandshake = true;
                    break;
                default:
                    error = $"Unknown or incomplete option: {args[index]}";
                    options = default;
                    return false;
            }
        }

        if (string.IsNullOrWhiteSpace(pipeName) || string.IsNullOrWhiteSpace(uiDirectory))
        {
            error = "Both --pipe and --ui-dir are required.";
            options = default;
            return false;
        }

        options = new HostOptions(pipeName, uiDirectory, demo, smokeHandshake);
        return true;
    }

    private readonly record struct HostOptions(string? PipeName, string? UiDirectory, bool Demo, bool SmokeHandshake);
}
