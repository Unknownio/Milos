using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace SvcTrim.Services;

public static class SecurityHelper
{
    public const string SingleInstancePipeName = "SvcTrim_SingleInstance_IPC_v2";

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string GetCurrentExecutablePath()
    {
        return Environment.ProcessPath
            ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? Path.Combine(AppContext.BaseDirectory, "SvcTrim.exe");
    }

    /// <summary>
    /// Attempts to relaunch the current executable elevated via UAC ("runas").
    /// Returns true if the elevated process started, false if the user declined UAC.
    /// </summary>
    public static bool TryRelaunchAsAdministrator(string arguments = "")
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = GetCurrentExecutablePath(),
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool SignalExistingInstanceToShow()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out);
            client.Connect(400);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("SHOW");
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void TerminateOtherSvcTrimInstances()
    {
        int currentPid = Environment.ProcessId;
        foreach (var proc in Process.GetProcessesByName("SvcTrim"))
        {
            using (proc)
            {
                if (proc.Id == currentPid)
                    continue;
                try
                {
                    proc.Kill();
                    proc.WaitForExit(2000);
                }
                catch
                {
                    // Ignore if insufficient privileges or already exited
                }
            }
        }
    }

    public static CancellationTokenSource StartSingleInstancePipeServer(Action onShowRequested)
    {
        var cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                try
                {
                    var pipeSecurity = new PipeSecurity();
                    pipeSecurity.AddAccessRule(new PipeAccessRule(
                        new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                        PipeAccessRights.ReadWrite,
                        AccessControlType.Allow));

                    await using var server = NamedPipeServerStreamAcl.Create(
                        SingleInstancePipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,
                        0,
                        0,
                        pipeSecurity);

                    await server.WaitForConnectionAsync(cts.Token);
                    using var reader = new StreamReader(server);
                    string? cmd = await reader.ReadLineAsync(cts.Token);
                    if (string.Equals(cmd, "SHOW", StringComparison.OrdinalIgnoreCase))
                    {
                        onShowRequested();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(250, cts.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }
        });
        return cts;
    }

    #region Windows 11 Immersive Dark Titlebar P/Invoke

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWCP_ROUNDSMALL = 3;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static void ApplyWin11DarkWindowChrome(IntPtr hwnd, bool smallRounded = false)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int corner = smallRounded ? DWMWCP_ROUNDSMALL : DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        }
        catch
        {
            // Older Windows 10 builds safely ignore unsupported DWM attributes
        }
    }

    #endregion
}
