using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Tempo.Core
{
    /// <summary>
    /// Keeps Tempo to one copy, and lets another launch (or the installer) reach the running one. The signals are
    /// opened up to normal programs of the same user, so this also works while Tempo runs as administrator.
    /// </summary>
    public sealed class SingleInstance
    {
        private const string MutexName = "Tempo.Macro.SingleInstance";
        private const string ShowName = "Tempo.Macro.Show";
        private const string QuitName = "Tempo.Macro.Quit"; // also used by installer/tempo.nsi

        private Mutex _mutex;

        /// <summary>True if this is the only copy. Call on the UI thread.</summary>
        public bool TryClaim()
        {
            try
            {
                _mutex = new Mutex(true, MutexName, out bool first);
                if (first) return true;
                _mutex.Dispose();
            }
            catch (UnauthorizedAccessException) { } // a copy running as administrator owns it
            _mutex = null;
            return false;
        }

        public void Release()
        {
            try { _mutex?.ReleaseMutex(); _mutex?.Dispose(); } catch { }
            _mutex = null;
        }

        /// <summary>Asks the running copy to open its window.</summary>
        public static void ShowOther()
        {
            try { if (EventWaitHandle.TryOpenExisting(ShowName, out var ev)) using (ev) ev.Set(); }
            catch (UnauthorizedAccessException) { }
        }

        /// <summary>Calls back (on a background thread) when another launch wants the window, or the installer wants Tempo closed.</summary>
        public static void Listen(Action show, Action quit)
        {
            var events = new WaitHandle[] { CreateSignal(ShowName), CreateSignal(QuitName) };
            new Thread(() =>
            {
                while (true)
                {
                    if (WaitHandle.WaitAny(events) == 0) show(); else quit();
                }
            }) { IsBackground = true, Name = "Tempo signals" }.Start();
        }

        private static EventWaitHandle CreateSignal(string name)
        {
            var sd = IntPtr.Zero;
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                // Full access for this user and the system; "medium" label so non-administrator programs may signal it.
                string sddl = $"D:(A;;GA;;;{id.User!.Value})(A;;GA;;;SY)S:(ML;;NW;;;ME)";
                if (ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out sd, IntPtr.Zero))
                {
                    var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = sd };
                    var h = CreateEvent(ref sa, false, false, name);
                    if (h != IntPtr.Zero)
                    {
                        var ev = new EventWaitHandle(false, EventResetMode.AutoReset);
                        ev.SafeWaitHandle.Dispose();
                        ev.SafeWaitHandle = new SafeWaitHandle(h, true);
                        return ev;
                    }
                }
            }
            catch { }
            finally { if (sd != IntPtr.Zero) LocalFree(sd); }
            return new EventWaitHandle(false, EventResetMode.AutoReset, name);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle; }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW")]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr sd, IntPtr size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateEventW")]
        private static extern IntPtr CreateEvent(ref SECURITY_ATTRIBUTES sa, bool manualReset, bool initialState, string name);
        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr p);
    }
}
