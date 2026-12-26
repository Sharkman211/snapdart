using System;
using System.Runtime.InteropServices;

namespace SnapDart
{
    /// <summary>
    /// Detects a low-integrity (restricted/sandboxed) launch. Windows can launch an app with the Low integrity
    /// token (e.g. when a file link is opened from a sandboxed host). Such a process is blocked by UIPI from
    /// adding a tray icon (Shell_NotifyIcon to Explorer) and may never receive global hotkey notifications while
    /// a medium-integrity window has focus. In that case SnapDart asks Windows to relaunch itself elevated.
    /// </summary>
    internal static class Integrity
    {
        private const int TokenIntegrityLevel = 25;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass,
            IntPtr tokenInformation, int tokenInformationLength, out int returnLength);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);

        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint subAuthorityIndex);

        public static bool IsLowIntegrity()
        {
            IntPtr token = IntPtr.Zero;
            IntPtr buffer = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, out token)) return false;
                int length = 0;
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out length);
                if (length <= 0) return false;
                buffer = Marshal.AllocHGlobal(length);
                int written;
                if (!GetTokenInformation(token, TokenIntegrityLevel, buffer, length, out written)) return false;
                IntPtr sid = Marshal.ReadIntPtr(buffer); // TOKEN_MANDATORY_LABEL.Label.Sid
                if (sid == IntPtr.Zero) return false;
                byte count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                if (count == 0) return false;
                IntPtr last = GetSidSubAuthority(sid, (uint)(count - 1));
                int rid = Marshal.ReadInt32(last);
                return rid < 0x2000; // SECURITY_MANDATORY_LOW_RID (0x1000) or untrusted (0x0)
            }
            catch { return false; }
            finally
            {
                if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }
    }
}
