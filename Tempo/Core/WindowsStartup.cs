using System;
using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace Tempo.Core
{
    /// <summary>
    /// "Start with Windows". Normally this is a value in the user's Run registry key. Programs started from there
    /// never get administrator rights, so when "Run as administrator" is on too, Tempo registers a logon task in
    /// Task Scheduler instead. Windows starts that one as administrator without asking at every sign-in.
    /// </summary>
    public static class WindowsStartup
    {
        public const string TrayArg = "--tray";
        /// <summary>Marks a launch by the logon task.</summary>
        public const string TaskArg = "--startup-task";

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string TempoKey = @"Software\Tempo";
        private const string TaskValue = "StartupTask"; // the task's name while one exists; the uninstaller reads it
        private static readonly object Gate = new();

        private static string TaskName => $"Tempo startup ({Environment.UserName})";

        public static bool IsElevated
        {
            get
            {
                try
                {
                    using var id = WindowsIdentity.GetCurrent();
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
                catch { return false; }
            }
        }

        /// <summary>True when Windows' startup entries don't match the settings yet and this copy is able to fix that.</summary>
        public static bool NeedsSync(bool start, bool asAdmin) => IsElevated && ((start && asAdmin) || SavedTask() != null);

        /// <summary>
        /// Makes Windows' startup entries match the settings. Only an administrator can add or remove the task, so
        /// without those rights the plain Run entry is used, and the next start as administrator swaps it.
        /// </summary>
        public static void Sync(bool start, bool asAdmin)
        {
            lock (Gate)
            {
                bool elevated = IsElevated;
                bool useTask = start && asAdmin && elevated;
                if (useTask)
                {
                    try { RegisterTask(); }
                    catch { SetRunEntry(true); throw; } // still start with Windows, just with the prompt
                }
                SetRunEntry(start && !useTask);
                if (!useTask && elevated && SavedTask() is string old) DeleteTask(old);
            }
        }

        private static void SetRunEntry(bool on)
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
            if (on) key.SetValue("Tempo", $"\"{Environment.ProcessPath}\" {TrayArg}");
            else key.DeleteValue("Tempo", false);
        }

        private static string SavedTask()
        {
            using var key = Registry.CurrentUser.OpenSubKey(TempoKey);
            return key?.GetValue(TaskValue) as string;
        }

        // Task Scheduler's COM interface
        private const int CreateOrUpdate = 6, InteractiveToken = 3;

        private static dynamic RootFolder()
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            return service.GetFolder("\\");
        }

        private static void RegisterTask()
        {
            RootFolder().RegisterTask(TaskName, TaskXml(), CreateOrUpdate, null, null, InteractiveToken, null);
            using var key = Registry.CurrentUser.CreateSubKey(TempoKey, true);
            key.SetValue(TaskValue, TaskName);
        }

        private static void DeleteTask(string name)
        {
            try { RootFolder().DeleteTask(name, 0); }
            catch (FileNotFoundException) { } // already gone
            using var key = Registry.CurrentUser.CreateSubKey(TempoKey, true);
            key.DeleteValue(TaskValue, false);
        }

        // The defaults would stop Tempo after 3 days, skip it on battery, and run it at below-normal priority (7),
        // which makes a game starve it.
        private static string TaskXml()
        {
            using var id = WindowsIdentity.GetCurrent();
            string sid = id.User!.Value;
            return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>Starts Tempo as administrator when you sign in. Turn it off in Tempo's settings.</Description>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>
      <UserId>{sid}</UserId>
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{sid}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>4</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{SecurityElement.Escape(Environment.ProcessPath)}</Command>
      <Arguments>{TrayArg} {TaskArg}</Arguments>
    </Exec>
  </Actions>
</Task>";
        }
    }
}
