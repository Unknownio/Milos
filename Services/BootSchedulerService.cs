using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace Milos.Services;

public static class BootSchedulerService
{
    public const string TaskName = @"Milos\BootGuard";
    private const string LegacyTaskName = @"SvcTrim\BootGuard";

    public static bool IsBootTaskRegistered()
    {
        var (exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
        return exitCode == 0;
    }

    public static void MigrateLegacyBootTaskIfNeeded()
    {
        if (!SecurityHelper.IsAdministrator())
            return;

        var (legacyCode, _) = RunSchtasks($"/Query /TN \"{LegacyTaskName}\"");
        if (legacyCode == 0)
        {
            RunSchtasks($"/Delete /TN \"{LegacyTaskName}\" /F");
            RunSchtasks("/Delete /TN \"SvcTrim\" /F");
            SetBootEnforcementEnabled(true);
        }
    }

    public static (bool Success, string Message) SetBootEnforcementEnabled(bool enabled)
    {
        if (!SecurityHelper.IsAdministrator())
            return (false, "Administrator privileges are required to modify boot scheduled tasks.");

        // Always clean up legacy SvcTrim task if present
        RunSchtasks($"/Delete /TN \"{LegacyTaskName}\" /F");
        RunSchtasks("/Delete /TN \"SvcTrim\" /F");

        if (!enabled)
        {
            var (delCode, delOut) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            RunSchtasks("/Delete /TN \"Milos\" /F");
            if (delCode == 0 || !IsBootTaskRegistered())
                return (true, "Boot enforcement disabled and scheduled task removed.");
            return (false, string.IsNullOrWhiteSpace(delOut) ? "Could not remove scheduled task." : delOut.Trim());
        }

        string exePath = SecurityHelper.GetCurrentExecutablePath();
        string workDir = Path.GetDirectoryName(exePath) ?? AppContext.BaseDirectory;
        string currentUser = WindowsIdentity.GetCurrent().Name;

        string xmlContent = BuildTaskXml(currentUser, exePath, "--tray --enforce", workDir);
        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"milos_task_{Guid.NewGuid():N}.xml");

        try
        {
            File.WriteAllText(tempXmlPath, xmlContent, Encoding.Unicode);
            var (code, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            if (code == 0)
                return (true, "Boot enforcement enabled: Milos will keep selected services off at startup and run in tray.");
            return (false, string.IsNullOrWhiteSpace(output) ? "Failed to register boot scheduled task." : output.Trim());
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                    File.Delete(tempXmlPath);
            }
            catch
            {
                // Ignore temp cleanup errors
            }
        }
    }

    private static string BuildTaskXml(string userId, string exePath, string arguments, string workingDir)
    {
        string escapedUser = SecurityElement.Escape(userId) ?? userId;
        string escapedExe = SecurityElement.Escape(exePath) ?? exePath;
        string escapedArgs = SecurityElement.Escape(arguments) ?? arguments;
        string escapedDir = SecurityElement.Escape(workingDir) ?? workingDir;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts Milos in the system tray at logon and keeps suppressed Microsoft and selected User services stopped.</Description>
                <Author>{escapedUser}</Author>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>
                  <Delay>PT5S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <DisallowStartOnRemoteAppSession>false</DisallowStartOnRemoteAppSession>
                <UseUnifiedSchedulingEngine>true</UseUnifiedSchedulingEngine>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <Arguments>{escapedArgs}</Arguments>
                  <WorkingDirectory>{escapedDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "schtasks.exe"),
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return (-1, "Unable to start schtasks.exe");

            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(8000);
            return (proc.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
