using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EchoRAM
{
    static class NativeMethods
    {
        public const int SystemMemoryListInformation = 80;
        public const int MemoryCaptureAccessedBits = 0;
        public const int MemoryCaptureAndResetAccessedBits = 1;
        public const int MemoryEmptyWorkingSets = 2;
        public const int MemoryFlushModifiedList = 3;
        public const int MemoryPurgeStandbyList = 4;
        public const int MemoryPurgeLowPriorityStandbyList = 5;

        public const int PROCESS_QUERY_INFORMATION = 0x0400;
        public const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const int PROCESS_SET_QUOTA = 0x0100;
        public const int PROCESS_SET_INFORMATION = 0x0200;

        [DllImport("ntdll.dll")]
        public static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

        [DllImport("ntdll.dll")]
        public static extern int NtQuerySystemInformation(
            int SystemInformationClass,
            out SYSTEM_MEMORY_LIST_INFORMATION SystemInformation,
            int SystemInformationLength,
            out int ReturnLength);

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_MEMORY_LIST_INFORMATION
        {
            public UIntPtr ZeroPageCount;
            public UIntPtr FreePageCount;
            public UIntPtr ModifiedPageCount;
            public UIntPtr ModifiedNoWritePageCount;
            public UIntPtr BadPageCount;
            public UIntPtr PageCountByPriority0;
            public UIntPtr PageCountByPriority1;
            public UIntPtr PageCountByPriority2;
            public UIntPtr PageCountByPriority3;
            public UIntPtr PageCountByPriority4;
            public UIntPtr PageCountByPriority5;
            public UIntPtr PageCountByPriority6;
            public UIntPtr PageCountByPriority7;
            public UIntPtr RepurposedPagesByPriority0;
            public UIntPtr RepurposedPagesByPriority1;
            public UIntPtr RepurposedPagesByPriority2;
            public UIntPtr RepurposedPagesByPriority3;
            public UIntPtr RepurposedPagesByPriority4;
            public UIntPtr RepurposedPagesByPriority5;
            public UIntPtr RepurposedPagesByPriority6;
            public UIntPtr RepurposedPagesByPriority7;
            public UIntPtr ModifiedPageCountPageFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetSystemFileCacheSize(IntPtr MinimumFileCacheSize, IntPtr MaximumFileCacheSize, int Flags);

        [DllImport("psapi.dll")]
        public static extern int EmptyWorkingSet(IntPtr hwProc);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessInformation(
            IntPtr hProcess,
            int ProcessInformationClass,
            ref PROCESS_POWER_THROTTLING_STATE ProcessInformation,
            int ProcessInformationSize);

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_POWER_THROTTLING_STATE
        {
            public uint Version;
            public uint ControlMask;
            public uint StateMask;
        }

        private const int ProcessPowerThrottling = 4;
        private const uint PROCESS_POWER_THROTTLING_CURRENT_VERSION = 1;
        private const uint PROCESS_POWER_THROTTLING_EXECUTION_SPEED = 0x1;
        private const uint PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION = 0x4;

        // Core Windows kernel, input, audio, compositor, GPU driver, and anti-cheat processes
        // that must NEVER have their working sets trimmed during gameplay.
        private static readonly HashSet<string> AlwaysProtectedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EchoRAM",
            // Core Windows NT & Desktop Input / Compositor / Audio
            "System", "Idle", "Registry", "Memory Compression", "MemCompression",
            "smss", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso",
            "dwm", "audiodg", "sihost", "fontdrvhost", "explorer", "ctfmon",
            "StartMenuExperienceHost", "ShellExperienceHost", "ShellHost",
            // Game webview helpers & Anti-Cheat Expert (ACE) services
            "Client-Win64-Shipping", "Wuthering Waves", "KRWebClient", "ZFGameBrowser",
            "ACE-Base", "ACE-Guard", "AntiCheatExpert", "SGuard64", "SGuard32", "SGuardSvc64", "SGuardUpdate64",
            "HoYoKProtect",
            // Other major PC Anti-Cheats (EAC, BattlEye, Vanguard, GameGuard, EA, PunkBuster, XIGNCODE)
            "EasyAntiCheat", "EasyAntiCheat_EOS", "BEService", "BEDaisy",
            "vgc", "vgk", "RiotClientServices",
            "EAAntiCheat.GameService", "EAAntiCheat.Installer",
            "GameMon", "GameMon64", "PnkBstrA", "PnkBstrB", "xhunter1",
            // AMD Radeon (Adrenalin), NVIDIA GeForce, Intel Graphics & Frame/Overlay Daemons
            "AMDRSServ", "AMDRSSrcExt", "RadeonSoftware", "atieclxx", "atiesrxx", "AMDow",
            "NVDisplay.Container", "nvcontainer", "NVIDIA Overlay", "NVIDIA Share", "nvsphelper64",
            "igfxEM", "igfxHK", "IntelGraphicsSoftware",
            "RTSS", "RTSSHooksLoader64", "MSIAfterburner", "PresentMon",
            // Steam client core (protects Steam Input controller polling & overlay IPC; steamwebhelper IS still trimmed)
            "steam", "steamservice"
        };

        public static int PurgeWorkingSets()
        {
            int cmd = MemoryEmptyWorkingSets;
            return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        }

        public static bool PurgeSystemWorkingSet()
        {
            return SetSystemFileCacheSize(new IntPtr(-1), new IntPtr(-1), 0);
        }

        public static int PurgeModifiedPages()
        {
            int cmd = MemoryFlushModifiedList;
            return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        }

        public static int PurgeStandbyList()
        {
            int cmd = MemoryPurgeStandbyList;
            return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        }

        public static int PurgeLowPriorityStandbyList()
        {
            int cmd = MemoryPurgeLowPriorityStandbyList;
            return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int));
        }

        /// <summary>
        /// Elevates a game process to High CPU priority and disables Windows 11 EcoQoS / background timer throttling
        /// so Alt-Tabbing or heavy scene streaming never throttles the active game.
        /// Called once per game PID so kernel anti-cheats are not repeatedly probed.
        /// </summary>
        public static bool OptimizeGameProcess(int pid)
        {
            bool changed = false;
            IntPtr hProc = IntPtr.Zero;
            try
            {
                hProc = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero)
                    hProc = OpenProcess(PROCESS_SET_INFORMATION, false, pid);

                if (hProc != IntPtr.Zero)
                {
                    // Disable Windows 10/11 EcoQoS execution throttling + Win11 timer-resolution throttling
                    var state = new PROCESS_POWER_THROTTLING_STATE
                    {
                        Version = PROCESS_POWER_THROTTLING_CURRENT_VERSION,
                        ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION,
                        StateMask = 0
                    };
                    int sz = Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE));
                    if (!SetProcessInformation(hProc, ProcessPowerThrottling, ref state, sz))
                    {
                        state.ControlMask = PROCESS_POWER_THROTTLING_EXECUTION_SPEED;
                        SetProcessInformation(hProc, ProcessPowerThrottling, ref state, sz);
                    }
                }
            }
            catch { }
            finally
            {
                if (hProc != IntPtr.Zero)
                    CloseHandle(hProc);
            }

            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    if (p.PriorityClass != ProcessPriorityClass.High &&
                        p.PriorityClass != ProcessPriorityClass.RealTime)
                    {
                        p.PriorityClass = ProcessPriorityClass.High;
                    }
                    changed = true;
                }
            }
            catch { }

            return changed;
        }

        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string clean = name.Trim();
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                clean = clean.Substring(0, clean.Length - 4).Trim();
            return clean;
        }

        public static HashSet<string> BuildNormalizedSet(IEnumerable<string> names)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (names == null) return set;
            foreach (string n in names)
            {
                string clean = NormalizeProcessName(n);
                if (!string.IsNullOrEmpty(clean))
                    set.Add(clean);
            }
            return set;
        }

        public static bool IsProtectedProcess(string processName, IEnumerable<string> gameNames, IEnumerable<string> excludedNames = null)
        {
            return IsProtectedProcessFast(
                processName,
                gameNames as HashSet<string> ?? BuildNormalizedSet(gameNames),
                excludedNames as HashSet<string> ?? BuildNormalizedSet(excludedNames));
        }

        public static bool IsProtectedProcessFast(string processName, HashSet<string> gameSet, HashSet<string> excludedSet)
        {
            if (string.IsNullOrEmpty(processName)) return true;

            if (AlwaysProtectedProcesses.Contains(processName)) return true;

            // Prefix/substring match for anti-cheat services with dynamic suffixes
            if (processName.IndexOf("anticheat", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (processName.IndexOf("easyanticheat", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (processName.StartsWith("ace_", StringComparison.OrdinalIgnoreCase) ||
                processName.StartsWith("ACE-", StringComparison.OrdinalIgnoreCase) ||
                processName.StartsWith("SGuard", StringComparison.OrdinalIgnoreCase)) return true;

            // Protect Unreal Engine games automatically (*-Win64-Shipping, *-WinGDK-Shipping)
            if (processName.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
                processName.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase)) return true;

            if (excludedSet != null && excludedSet.Contains(processName)) return true;

            // Exact match against watched game executables (prevents "cod" from falsely protecting VS Code "Code.exe")
            if (gameSet != null && gameSet.Contains(processName)) return true;

            return false;
        }

        /// <summary>
        /// Trims background process working sets safely while skipping protected system/driver/anti-cheat/game processes,
        /// optionally ignoring tiny services (&lt; minWorkingSetMB) to prevent page-fault storms during active gameplay.
        /// Properly disposes every Process object to avoid Win32 kernel handle leaks.
        /// </summary>
        public static int TrimBackgroundProcesses(
            IEnumerable<string> gameNames,
            IEnumerable<string> excludedNames = null,
            int minWorkingSetMB = 0,
            int extraProtectedPid = 0)
        {
            int count = 0;
            long minBytes = (long)Math.Max(0, minWorkingSetMB) * 1024L * 1024L;
            HashSet<string> gameSet = gameNames as HashSet<string> ?? BuildNormalizedSet(gameNames);
            HashSet<string> exclSet = excludedNames as HashSet<string> ?? BuildNormalizedSet(excludedNames);

            Process[] procs = null;
            try
            {
                procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        int pid = p.Id;
                        if (pid <= 4 || pid == extraProtectedPid) continue;
                        if (minBytes > 0 && p.WorkingSet64 < minBytes) continue;
                        if (IsProtectedProcessFast(p.ProcessName, gameSet, exclSet)) continue;

                        IntPtr hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                        if (hProc == IntPtr.Zero)
                            hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, pid);

                        if (hProc != IntPtr.Zero)
                        {
                            try
                            {
                                if (EmptyWorkingSet(hProc) != 0) count++;
                            }
                            finally
                            {
                                CloseHandle(hProc);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                DisposeProcesses(procs);
            }
            return count;
        }

        public static void DisposeProcesses(Process[] procs)
        {
            if (procs == null) return;
            foreach (Process p in procs)
            {
                if (p != null)
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }

        public static int TrimProcessWorkingSets(string excludeProcessName, IEnumerable<string> excludedNames = null)
        {
            var list = new List<string>();
            if (!string.IsNullOrEmpty(excludeProcessName)) list.Add(excludeProcessName);
            return TrimBackgroundProcesses(list, excludedNames, 5);
        }

        public static bool TrimSingleProcess(int pid)
        {
            try
            {
                IntPtr hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (hProc == IntPtr.Zero)
                    hProc = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, pid);

                if (hProc != IntPtr.Zero)
                {
                    try
                    {
                        return EmptyWorkingSet(hProc) != 0;
                    }
                    finally
                    {
                        CloseHandle(hProc);
                    }
                }
            }
            catch { }
            return false;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        public static extern bool LookupPrivilegeValue(string lpSystemName, string lpName, out LUID lpLuid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AdjustTokenPrivileges(IntPtr TokenHandle, bool DisableAllPrivileges,
            ref TOKEN_PRIVILEGES NewState, int BufferLength, IntPtr PreviousState, IntPtr ReturnLength);

        [DllImport("kernel32.dll")]
        public static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        const uint TOKEN_QUERY = 0x0008;
        const int SE_PRIVILEGE_ENABLED = 0x00000002;

        [StructLayout(LayoutKind.Sequential)]
        public struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        public struct TOKEN_PRIVILEGES
        {
            public int PrivilegeCount;
            public LUID Luid;
            public int Attributes;
        }

        public static bool EnablePrivileges()
        {
            bool ok = true;
            ok &= EnablePrivilege("SeProfileSingleProcessPrivilege");
            ok &= EnablePrivilege("SeIncreaseQuotaPrivilege");
            ok &= EnablePrivilege("SeDebugPrivilege");
            return ok;
        }

        private static bool EnablePrivilege(string privilegeName)
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token))
                return false;

            try
            {
                var tp = new TOKEN_PRIVILEGES();
                tp.PrivilegeCount = 1;
                tp.Attributes = SE_PRIVILEGE_ENABLED;
                if (!LookupPrivilegeValue(null, privilegeName, out tp.Luid))
                    return false;

                bool res = AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                return res && Marshal.GetLastWin32Error() == 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public static MEMORYSTATUSEX GetMemoryInfo()
        {
            var mem = new MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            GlobalMemoryStatusEx(ref mem);
            return mem;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        public static extern bool GetPerformanceInfo(out PERFORMANCE_INFORMATION pPerformanceInformation, int cb);

        [StructLayout(LayoutKind.Sequential)]
        public struct PERFORMANCE_INFORMATION
        {
            public int cb;
            public IntPtr CommitTotal;
            public IntPtr CommitLimit;
            public IntPtr CommitPeak;
            public IntPtr PhysicalTotal;
            public IntPtr PhysicalAvailable;
            public IntPtr SystemCache;
            public IntPtr KernelTotal;
            public IntPtr KernelPaged;
            public IntPtr KernelNonpaged;
            public IntPtr PageSize;
            public int HandleCount;
            public int ProcessCount;
            public int ThreadCount;
        }

        public struct MemoryComposition
        {
            public double TotalGB;
            public double InUseGB;
            public double StandbyGB;
            public double LowPriorityStandbyGB;
            public double FreeGB;
            public double ModifiedGB;
            public double FreeMB;
            public double StandbyMB;
            public double RamPercent;
            public int ProcessCount;
            public int ThreadCount;
            public bool ExactKernelLists;
        }

        public static MemoryComposition GetMemoryComposition()
        {
            var mc = new MemoryComposition();
            var pi = new PERFORMANCE_INFORMATION();
            pi.cb = Marshal.SizeOf(typeof(PERFORMANCE_INFORMATION));
            bool hasPi = GetPerformanceInfo(out pi, pi.cb);

            long pageSize = hasPi ? pi.PageSize.ToInt64() : 4096L;
            if (pageSize <= 0) pageSize = 4096L;

            if (hasPi)
            {
                mc.TotalGB = (pi.PhysicalTotal.ToInt64() * pageSize) / (1024.0 * 1024 * 1024);
                mc.ProcessCount = pi.ProcessCount;
                mc.ThreadCount = pi.ThreadCount;
            }
            else
            {
                var mem = GetMemoryInfo();
                mc.TotalGB = mem.ullTotalPhys / (1024.0 * 1024 * 1024);
            }

            // Query exact Windows NT kernel memory lists (Zeroed, Free, Modified, Standby 0..7) like RAMMap / ISLC
            SYSTEM_MEMORY_LIST_INFORMATION mli;
            int retLen;
            int structSize = Marshal.SizeOf(typeof(SYSTEM_MEMORY_LIST_INFORMATION));
            int status = NtQuerySystemInformation(SystemMemoryListInformation, out mli, structSize, out retLen);
            if (status != 0 && structSize > 8)
            {
                // Fallback for older Windows builds without ModifiedPageCountPageFile
                status = NtQuerySystemInformation(SystemMemoryListInformation, out mli, structSize - IntPtr.Size, out retLen);
            }

            if (status == 0)
            {
                ulong freePages = mli.ZeroPageCount.ToUInt64() + mli.FreePageCount.ToUInt64();
                ulong modPages = mli.ModifiedPageCount.ToUInt64() + mli.ModifiedNoWritePageCount.ToUInt64();
                ulong prio0Pages = mli.PageCountByPriority0.ToUInt64();
                ulong standbyPages = prio0Pages
                    + mli.PageCountByPriority1.ToUInt64()
                    + mli.PageCountByPriority2.ToUInt64()
                    + mli.PageCountByPriority3.ToUInt64()
                    + mli.PageCountByPriority4.ToUInt64()
                    + mli.PageCountByPriority5.ToUInt64()
                    + mli.PageCountByPriority6.ToUInt64()
                    + mli.PageCountByPriority7.ToUInt64();

                double bytesToGB = 1.0 / (1024.0 * 1024.0 * 1024.0);
                double bytesToMB = 1.0 / (1024.0 * 1024.0);

                mc.FreeGB = (freePages * (ulong)pageSize) * bytesToGB;
                mc.FreeMB = (freePages * (ulong)pageSize) * bytesToMB;
                mc.ModifiedGB = (modPages * (ulong)pageSize) * bytesToGB;
                mc.StandbyGB = (standbyPages * (ulong)pageSize) * bytesToGB;
                mc.StandbyMB = (standbyPages * (ulong)pageSize) * bytesToMB;
                mc.LowPriorityStandbyGB = (prio0Pages * (ulong)pageSize) * bytesToGB;

                double availGB = mc.FreeGB + mc.StandbyGB;
                mc.InUseGB = Math.Max(0.0, mc.TotalGB - availGB - mc.ModifiedGB);
                mc.RamPercent = mc.TotalGB > 0 ? ((mc.TotalGB - availGB) / mc.TotalGB) * 100.0 : 0.0;
                mc.ExactKernelLists = true;
                return mc;
            }

            if (hasPi)
            {
                double availGB = (pi.PhysicalAvailable.ToInt64() * pageSize) / (1024.0 * 1024 * 1024);
                double cacheGB = (pi.SystemCache.ToInt64() * pageSize) / (1024.0 * 1024 * 1024);
                mc.StandbyGB = Math.Min(availGB, cacheGB);
                mc.StandbyMB = mc.StandbyGB * 1024.0;
                mc.InUseGB = Math.Max(0.0, mc.TotalGB - availGB);
                mc.FreeGB = Math.Max(0.0, availGB - mc.StandbyGB);
                mc.FreeMB = mc.FreeGB * 1024.0;
                mc.ModifiedGB = 0.0;
                mc.RamPercent = mc.TotalGB > 0 ? (mc.InUseGB / mc.TotalGB) * 100.0 : 0.0;
            }
            else
            {
                var mem = GetMemoryInfo();
                double avail = mem.ullAvailPhys / (1024.0 * 1024 * 1024);
                mc.InUseGB = Math.Max(0.0, mc.TotalGB - avail);
                mc.StandbyGB = avail * 0.5;
                mc.StandbyMB = mc.StandbyGB * 1024.0;
                mc.FreeGB = avail * 0.5;
                mc.FreeMB = mc.FreeGB * 1024.0;
                mc.RamPercent = mem.dwMemoryLoad;
            }
            return mc;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        public static TimeSpan GetIdleTime()
        {
            var lii = new LASTINPUTINFO();
            lii.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (GetLastInputInfo(ref lii))
            {
                uint elapsed = unchecked((uint)Environment.TickCount - lii.dwTime);
                return TimeSpan.FromMilliseconds(elapsed);
            }
            return TimeSpan.Zero;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetSystemTimes(out System.Runtime.InteropServices.ComTypes.FILETIME lpIdleTime,
                                                 out System.Runtime.InteropServices.ComTypes.FILETIME lpKernelTime,
                                                 out System.Runtime.InteropServices.ComTypes.FILETIME lpUserTime);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        public static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;
        public const int WM_HOTKEY = 0x0312;
    }
}
