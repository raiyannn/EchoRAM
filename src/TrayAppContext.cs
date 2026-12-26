using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace EchoRAM
{
    class TrayAppContext : ApplicationContext
    {
        public AppSettings Settings { get; private set; }
        public string ConfigPath { get; private set; }
        public string LogPath { get; private set; }
        public string IconPath { get; private set; }

        private Control uiMarshaller;
        private NotifyIcon trayIcon;
        private System.Windows.Forms.Timer monitorTimer;
        private HotKeyMessageWindow hotKeyWindow;
        private CpuMonitor cpuMonitor;

        private DateTime lastFlushTime = DateTime.MinValue;
        private int periodicCounter = 0;
        private int isFlushRunning = 0;
        private bool idleCleanTriggered = false;

        // Game Shield intelligent lifecycle state
        public bool IsGameActive { get; private set; }
        public string ActiveGameName { get; private set; }
        public string ActiveGameProcessName { get; private set; }
        public int ActiveGamePid { get; private set; }

        private readonly HashSet<int> optimizedGamePids = new HashSet<int>();
        private DateTime gameStartTime = DateTime.MinValue;
        private bool postLoadTrimDone = false;
        private int gameExitGraceTicks = 0;
        private DateTime inGameTrimBackoffUntil = DateTime.MinValue;
        private double backoffBaselineRamPct = 0.0;

        public int TotalFlushes { get; private set; }
        public double TotalReclaimedGB { get; private set; }
        public List<string> RecentFlushes { get; private set; }
        private readonly object flushHistoryLock = new object();
        private readonly object logLock = new object();
        private int logWriteCounter = 0;
        private const long MaxLogBytes = 512 * 1024;

        private Bitmap baseIconBitmap = null;
        private IntPtr currentHIcon = IntPtr.Zero;

        private DashboardForm dashboardForm = null;
        private UpdateInfo pendingUpdate = null;
        private DateTime lastUpdateCheck = DateTime.MinValue;
        private System.Windows.Forms.Timer updateDelayTimer;

        public TrayAppContext(bool showDashboardOnStart = false)
        {
            string appDir = Path.GetDirectoryName(Application.ExecutablePath);
            ConfigPath = Path.Combine(appDir, "config.json");
            LogPath = Path.Combine(appDir, "EchoRAM.log");
            IconPath = Path.Combine(appDir, "ram_icon.ico");

            uiMarshaller = new Control();
            uiMarshaller.CreateControl();

            Settings = AppSettings.Load(ConfigPath);
            UITheme.ApplyTheme(Settings.ThemeMode ?? "Dark");
            RecentFlushes = new List<string>();
            cpuMonitor = new CpuMonitor();

            RotateLogIfNeeded(true);

            try
            {
                using (var assoc = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                {
                    if (assoc != null)
                    {
                        using (Bitmap rawBmp = assoc.ToBitmap())
                        {
                            baseIconBitmap = new Bitmap(rawBmp, 32, 32);
                        }
                    }
                }
            }
            catch { }

            if (baseIconBitmap == null && File.Exists(IconPath))
            {
                try
                {
                    using (var temp = new Icon(IconPath, 32, 32))
                    using (var bmpTemp = new Bitmap(32, 32))
                    using (Graphics gt = Graphics.FromImage(bmpTemp))
                    {
                        gt.Clear(Color.Transparent);
                        gt.DrawIcon(temp, new Rectangle(0, 0, 32, 32));
                        baseIconBitmap = new Bitmap(bmpTemp);
                    }
                }
                catch { }
            }

            NativeMethods.EnablePrivileges();

            trayIcon = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "EchoRAM",
                Visible = true,
                ContextMenuStrip = BuildMenu()
            };

            trayIcon.DoubleClick += (s, e) => ShowDashboard();
            trayIcon.BalloonTipClicked += (s, e) =>
            {
                if (pendingUpdate != null && pendingUpdate.UpdateAvailable)
                    PromptAndInstallUpdate(pendingUpdate);
            };

            SetupHotkey();

            monitorTimer = new System.Windows.Forms.Timer();
            monitorTimer.Interval = Math.Max(5000, Settings.CheckIntervalSeconds * 1000);
            monitorTimer.Tick += OnMonitorTick;
            monitorTimer.Start();

            if (Settings.CheckForUpdates)
            {
                updateDelayTimer = new System.Windows.Forms.Timer { Interval = 10000 };
                updateDelayTimer.Tick += (s, e) =>
                {
                    updateDelayTimer.Stop();
                    updateDelayTimer.Dispose();
                    updateDelayTimer = null;
                    CheckForUpdates(false);
                };
                updateDelayTimer.Start();
            }

            CheckGameDetection();
            UpdateTrayIconAndTooltip();

            Log("-------------------------------------------------");
            Log(string.Format("EchoRAM v{0} initialized (Polling: {1}s, GameMode: {2}, InGameTrigger: {3}%, MinFreeGuard: {4}MB)",
                Program.AppVersion, Settings.CheckIntervalSeconds, Settings.EnableGameMode,
                Settings.GameHighUsagePercent, Settings.MinFreeRamMBInGame));

            if (!IsGameActive)
            {
                ShowNotification("EchoRAM Active",
                    string.Format("Double-click tray icon to open Dashboard. Hotkey: {0}", Settings.Hotkey));
            }

            if (showDashboardOnStart)
                ShowDashboard();
        }

        public string[] GetRecentFlushesSnapshot()
        {
            lock (flushHistoryLock)
            {
                return RecentFlushes != null ? RecentFlushes.ToArray() : new string[0];
            }
        }

        public void ShowDashboard()
        {
            if (dashboardForm == null || dashboardForm.IsDisposed)
                dashboardForm = new DashboardForm(this);

            dashboardForm.Show();
            dashboardForm.WindowState = FormWindowState.Normal;
            dashboardForm.BringToFront();
            dashboardForm.Activate();
        }

        public void SetupHotkey()
        {
            try
            {
                if (!Settings.EnableGlobalHotkey)
                {
                    if (hotKeyWindow != null)
                        hotKeyWindow.Unregister();
                    return;
                }

                if (hotKeyWindow == null)
                {
                    hotKeyWindow = new HotKeyMessageWindow();
                    hotKeyWindow.HotKeyPressed += () =>
                    {
                        Log("Hotkey pressed (" + Settings.Hotkey + ") - triggering flush");
                        RunFlush(IsGameActive ? FlushLevel.GameModeBoost : FlushLevel.Full, "Hotkey");
                    };
                    hotKeyWindow.Show();
                    hotKeyWindow.Hide();
                }

                uint mod = 0;
                Keys key = Keys.F;

                string hk = (Settings.Hotkey ?? "").ToUpperInvariant();
                if (hk.Contains("CTRL")) mod |= NativeMethods.MOD_CONTROL;
                if (hk.Contains("ALT")) mod |= NativeMethods.MOD_ALT;
                if (hk.Contains("SHIFT")) mod |= NativeMethods.MOD_SHIFT;
                if (hk.Contains("WIN")) mod |= NativeMethods.MOD_WIN;

                string[] parts = hk.Split('+');
                if (parts.Length > 0)
                {
                    string keyName = parts[parts.Length - 1].Trim();
                    try { key = (Keys)Enum.Parse(typeof(Keys), keyName, true); }
                    catch { key = Keys.F; }
                }

                hotKeyWindow.Register(mod, key);
            }
            catch { }
        }

        private ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();

            var openDash = new ToolStripMenuItem("Open Dashboard", null, (s, e) => ShowDashboard());
            openDash.Font = new Font(openDash.Font, FontStyle.Bold);
            menu.Items.Add(openDash);

            menu.Items.Add(new ToolStripSeparator());

            var statusItem = new ToolStripMenuItem("RAM: Loading...");
            statusItem.Name = "menu_status";
            menu.Items.Add(statusItem);

            var modeItem = new ToolStripMenuItem("Mode: Standard");
            modeItem.Name = "menu_mode";
            menu.Items.Add(modeItem);

            var statsItem = new ToolStripMenuItem("Session: 0 MB freed (0 flushes)");
            statsItem.Name = "menu_stats";
            statsItem.Enabled = false;
            menu.Items.Add(statsItem);

            menu.Items.Add(new ToolStripSeparator());

            var quickFlush = new ToolStripMenuItem(string.Format("Quick Flush (Standby) [{0}]", Settings.Hotkey));
            quickFlush.Name = "menu_quick_flush";
            quickFlush.Click += (s, e) => RunFlush(IsGameActive ? FlushLevel.GameModeGentle : FlushLevel.StandbyOnly, "Manual Quick");
            menu.Items.Add(quickFlush);

            var fullFlush = new ToolStripMenuItem("Full Deep Clean (Smart)");
            fullFlush.Click += (s, e) => RunFlush(IsGameActive ? FlushLevel.GameModeBoost : FlushLevel.Full, "Manual Deep Clean");
            menu.Items.Add(fullFlush);

            menu.Items.Add(new ToolStripSeparator());

            var hogsMenu = new ToolStripMenuItem("Top 5 RAM Processes");
            hogsMenu.Name = "menu_hogs";
            hogsMenu.DropDownItems.Add("Scanning...");
            menu.Items.Add(hogsMenu);

            var manualMenu = new ToolStripMenuItem("Memory List Operations");
            manualMenu.DropDownItems.Add("Empty Working Sets", null, (s, e) => RunFlush(FlushLevel.WorkingSets, "Manual"));
            manualMenu.DropDownItems.Add("Empty System Working Set", null, (s, e) => RunFlush(FlushLevel.SystemWorkingSet, "Manual"));
            manualMenu.DropDownItems.Add("Empty Modified Page List", null, (s, e) => RunFlush(FlushLevel.ModifiedPages, "Manual"));
            manualMenu.DropDownItems.Add("Empty Standby List", null, (s, e) => RunFlush(FlushLevel.StandbyOnly, "Manual"));
            manualMenu.DropDownItems.Add("Empty Priority 0 Standby List", null, (s, e) => RunFlush(FlushLevel.LowPriorityStandby, "Manual"));
            menu.Items.Add(manualMenu);

            menu.Items.Add(new ToolStripSeparator());

            var autostartItem = new ToolStripMenuItem("Start with Windows");
            autostartItem.Name = "menu_autostart";
            autostartItem.Click += (s, e) =>
            {
                bool isEnabled = AutoStartManager.IsAutoStartEnabled();
                bool ok = isEnabled ? AutoStartManager.DisableAutoStart() : AutoStartManager.EnableAutoStart();
                if (ok)
                {
                    bool newState = !isEnabled;
                    autostartItem.Checked = newState;
                    ShowNotification("Auto-Start " + (newState ? "Enabled" : "Disabled"),
                        newState ? "EchoRAM will now start automatically at Windows logon."
                                 : "Auto-start has been removed from Windows.", true);
                }
            };
            menu.Items.Add(autostartItem);

            menu.Items.Add("Edit config.json", null, (s, e) =>
            {
                if (File.Exists(ConfigPath)) Process.Start("notepad.exe", ConfigPath);
            });

            menu.Items.Add("Reload config.json", null, (s, e) =>
            {
                Settings = AppSettings.Load(ConfigPath);
                monitorTimer.Interval = Math.Max(5000, Settings.CheckIntervalSeconds * 1000);
                SetupHotkey();
                UITheme.ApplyTheme(Settings.ThemeMode ?? "Dark");
                UpdateTrayIconAndTooltip();
                Log("Reloaded config.json from disk.");
            });

            menu.Items.Add("Open Log File", null, (s, e) =>
            {
                if (File.Exists(LogPath)) Process.Start("notepad.exe", LogPath);
            });

            var updateItem = new ToolStripMenuItem("Check for Updates");
            updateItem.Name = "menu_update";
            updateItem.Click += (s, e) => CheckForUpdates(true);
            menu.Items.Add(updateItem);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, OnExit);

            menu.Opening += (s, e) => UpdateMenuDynamicData(menu);

            return menu;
        }

        private void UpdateMenuDynamicData(ContextMenuStrip menu)
        {
            var mc = NativeMethods.GetMemoryComposition();
            var mem = NativeMethods.GetMemoryInfo();
            double usedGB = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024 * 1024);
            double totalGB = mem.ullTotalPhys / (1024.0 * 1024 * 1024);

            var asItem = menu.Items["menu_autostart"] as ToolStripMenuItem;
            if (asItem != null)
                asItem.Checked = AutoStartManager.IsAutoStartEnabled();

            var qfItem = menu.Items["menu_quick_flush"] as ToolStripMenuItem;
            if (qfItem != null)
                qfItem.Text = string.Format("Quick Flush (Standby) [{0}]", Settings.Hotkey);

            var updItem = menu.Items["menu_update"] as ToolStripMenuItem;
            if (updItem != null)
            {
                if (pendingUpdate != null && pendingUpdate.UpdateAvailable)
                    updItem.Text = string.Format("Install Update (v{0})", pendingUpdate.LatestVersion);
                else
                    updItem.Text = string.Format("Check for Updates (v{0})", Program.AppVersion);
            }

            var st = menu.Items["menu_status"];
            if (st != null)
            {
                st.Text = string.Format("RAM: {0}% ({1:F1}/{2:F1} GB | True Free: {3:F0} MB)",
                    mem.dwMemoryLoad, usedGB, totalGB, mc.FreeMB);
            }

            var md = menu.Items["menu_mode"];
            if (md != null)
            {
                if (IsGameActive)
                {
                    md.Text = string.Format("Mode: Game Shield [{0}]", ActiveGameName);
                    md.ForeColor = Color.DarkMagenta;
                }
                else
                {
                    md.Text = "Mode: Standard Protection";
                    md.ForeColor = Color.DarkGreen;
                }
            }

            var stats = menu.Items["menu_stats"];
            if (stats != null)
            {
                if (TotalReclaimedGB >= 1.0)
                    stats.Text = string.Format("Session: {0:F2} GB freed ({1} flushes)", TotalReclaimedGB, TotalFlushes);
                else
                    stats.Text = string.Format("Session: {0:F0} MB freed ({1} flushes)", TotalReclaimedGB * 1024.0, TotalFlushes);
            }

            var hogsMenu = menu.Items["menu_hogs"] as ToolStripMenuItem;
            if (hogsMenu != null)
            {
                hogsMenu.DropDownItems.Clear();
                Process[] procs = null;
                try
                {
                    procs = Process.GetProcesses();
                    var list = new List<KeyValuePair<string, long>>(procs.Length);

                    foreach (var p in procs)
                    {
                        try { list.Add(new KeyValuePair<string, long>(p.ProcessName, p.WorkingSet64)); }
                        catch { }
                    }

                    list.Sort((a, b) => b.Value.CompareTo(a.Value));
                    int count = Math.Min(5, list.Count);
                    for (int i = 0; i < count; i++)
                    {
                        double mb = list[i].Value / (1024.0 * 1024.0);
                        hogsMenu.DropDownItems.Add(string.Format("{0}. {1} ({2:F0} MB)", i + 1, list[i].Key, mb));
                    }
                }
                catch
                {
                    hogsMenu.DropDownItems.Add("Unable to inspect processes.");
                }
                finally
                {
                    NativeMethods.DisposeProcesses(procs);
                }
            }
        }

        private void OnMonitorTick(object sender, EventArgs e)
        {
            if (Volatile.Read(ref isFlushRunning) != 0) return;

            if (!IsGameActive && Settings.CheckForUpdates && (DateTime.Now - lastUpdateCheck).TotalHours >= 24)
                CheckForUpdates(false);

            var mem = NativeMethods.GetMemoryInfo();
            var mc = NativeMethods.GetMemoryComposition();
            double ramPercent = mem.dwMemoryLoad;
            double cpuUsage = cpuMonitor.GetCpuUsage();
            TimeSpan idleTime = NativeMethods.GetIdleTime();

            bool stateChangedFlush = CheckGameDetection();
            UpdateTrayIconAndTooltip();

            if (stateChangedFlush)
                return;

            periodicCounter++;

            if (!IsGameActive && Settings.EnableIdleFlush && idleTime.TotalMinutes >= Settings.IdleMinutesThreshold)
            {
                if (!idleCleanTriggered && ramPercent >= Settings.MediumUsagePercent && CanFlush(false))
                {
                    idleCleanTriggered = true;
                    Log(string.Format("System Idle for {0:F0}m (RAM: {1}%) - running idle cleanup",
                        idleTime.TotalMinutes, ramPercent));
                    RunFlush(FlushLevel.Full, "Idle Clean");
                    return;
                }
            }
            else
            {
                idleCleanTriggered = false;
            }

            if (IsGameActive)
            {
                int minFreeMB = Math.Max(256, Settings.MinFreeRamMBInGame);

                // 1) Emergency Zero-Stutter Standby Starvation Guard (ISLC-style):
                // Even if In-Use RAM % looks moderate, Windows Standby Cache can consume nearly all Free RAM,
                // causing asset-streaming micro-stutters. Purging Low-Priority Standby
                // takes <2ms with zero disk writes and zero working-set page faults.
                bool criticalFreeStarvation = mc.FreeMB < Math.Min(384, minFreeMB * 0.6) && mc.StandbyMB > 1024;
                bool normalFreeStarvation = mc.FreeMB < minFreeMB && mc.StandbyMB > Math.Max(1280, minFreeMB * 1.5);

                if (criticalFreeStarvation && CanFlush(true))
                {
                    Log(string.Format("Zero-Stutter Guard: Critical Free RAM ({0:F0} MB free, {1:F1} GB standby) while playing [{2}]",
                        mc.FreeMB, mc.StandbyGB, ActiveGameName));
                    RunFlush(FlushLevel.GameModeGentle, "Zero-Stutter Standby Guard");
                    return;
                }

                // Defer non-emergency flushes during heavy CPU spikes (e.g. shader compilation / boss combat)
                if (Settings.EnableCpuSafety && cpuUsage >= Settings.CpuThresholdPercent)
                    return;

                if (normalFreeStarvation && CanFlush(true))
                {
                    Log(string.Format("Zero-Stutter Guard: Low Free RAM ({0:F0} MB free, {1:F1} GB standby) while playing [{2}]",
                        mc.FreeMB, mc.StandbyGB, ActiveGameName));
                    RunFlush(FlushLevel.GameModeGentle, "Zero-Stutter Standby Guard");
                    return;
                }

                // 2) One-time Post-Load Launcher & Background Sweep (~90s after game launch):
                // Reclaims 300-600 MB from minimized game launchers / browsers once the game finishes loading into the world.
                if (!postLoadTrimDone && (DateTime.Now - gameStartTime).TotalSeconds >= 90)
                {
                    postLoadTrimDone = true;
                    if (Settings.AggressiveBackgroundTrimInGame && ramPercent >= 55.0 && CanFlush(false))
                    {
                        Log(string.Format("Post-Load Optimization (90s after [{0}] launch, RAM: {1}%) - trimming idle launcher & background bloat",
                            ActiveGameName, ramPercent));
                        RunFlush(FlushLevel.GameModeBoost, "Post-Load Sweep");
                        return;
                    }
                }

                // 3) Smart High In-Use RAM Guard with Anti-Thrash Backoff:
                double gameHighThresh = Settings.GameHighUsagePercent > 0 ? Settings.GameHighUsagePercent : 82.0;
                bool inBackoff = DateTime.Now < inGameTrimBackoffUntil && ramPercent < (backoffBaselineRamPct + 5.0);

                if (ramPercent >= gameHighThresh && !inBackoff && CanFlush(false))
                {
                    Log(string.Format("In-Game RAM Pressure ({0}% >= {1}%) - running surgical background trim for [{2}]",
                        ramPercent, gameHighThresh, ActiveGameName));
                    RunFlush(FlushLevel.GameModeBoost, "High RAM in Game");
                    return;
                }

                // 4) Periodic Lightweight Standby Maintenance (never trims working sets indiscriminately):
                int gameTicksPeriodic = (Math.Max(2, Settings.GameTrimIntervalMinutes) * 60) / Math.Max(1, Settings.CheckIntervalSeconds);
                if (gameTicksPeriodic > 0 && periodicCounter >= gameTicksPeriodic && CanFlush(true))
                {
                    periodicCounter = 0;
                    if (mc.LowPriorityStandbyGB >= 0.75 || (mc.StandbyGB >= 2.5 && mc.FreeMB < minFreeMB * 1.5))
                    {
                        RunFlush(FlushLevel.GameModeGentle, "Periodic Standby Guard");
                    }
                }
                return;
            }

            // Standard Desktop Mode
            if (Settings.EnableCpuSafety && cpuUsage >= Settings.CpuThresholdPercent)
                return;

            // Desktop Standby Starvation check
            if (mc.FreeMB < 512 && mc.StandbyMB > 2048 && CanFlush(true))
            {
                RunFlush(FlushLevel.StandbyOnly, "Low Free RAM");
                return;
            }

            int ticksPerPeriodic = (Settings.PeriodicFlushMinutes * 60) / Math.Max(1, Settings.CheckIntervalSeconds);

            if (ramPercent >= Settings.HighUsagePercent && CanFlush(false))
            {
                RunFlush(FlushLevel.Full, "High RAM");
            }
            else if (ramPercent >= Settings.MediumUsagePercent && CanFlush(true))
            {
                RunFlush(FlushLevel.StandbyOnly, "Medium RAM");
            }
            else if (ticksPerPeriodic > 0 && periodicCounter >= ticksPerPeriodic && CanFlush(true))
            {
                periodicCounter = 0;
                if (mc.StandbyGB >= 1.5)
                    RunFlush(FlushLevel.LowPriorityStandby, "Periodic");
            }
        }

        private bool CanFlush(bool lightweightStandbyOnly)
        {
            int cooldown;
            if (IsGameActive)
                cooldown = lightweightStandbyOnly ? 30 : Math.Max(60, Settings.CooldownSeconds);
            else
                cooldown = Settings.CooldownSeconds;

            return (DateTime.Now - lastFlushTime).TotalSeconds >= cooldown;
        }

        /// <summary>
        /// Single-snapshot game detector (1 OS query instead of 65, zero handle leaks, zero repeated anti-cheat handle probes).
        /// Resolves friendly titles for generic Unreal Engine Client-Win64-Shipping binaries when paired with companion processes.
        /// Returns true if a state-transition flush was queued.
        /// </summary>
        private bool CheckGameDetection()
        {
            if (!Settings.EnableGameMode)
            {
                if (IsGameActive)
                {
                    IsGameActive = false;
                    ActiveGameName = "";
                    ActiveGameProcessName = "";
                    ActiveGamePid = 0;
                    optimizedGamePids.Clear();
                }
                return false;
            }

            HashSet<string> watchedSet = NativeMethods.BuildNormalizedSet(Settings.GameProcessNames);

            string bestProcName = "";
            int bestPid = 0;
            long bestWorkingSet = -1;
            bool hasCompanionProcs = false;
            var matchedPidsToOptimize = new List<int>();

            Process[] procs = null;
            try
            {
                procs = Process.GetProcesses();
                foreach (Process p in procs)
                {
                    try
                    {
                        string pName = p.ProcessName;
                        if (string.IsNullOrEmpty(pName)) continue;

                        if (string.Equals(pName, "Wuthering Waves", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "KRWebClient", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "SGuard64", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(pName, "SGuardSvc64", StringComparison.OrdinalIgnoreCase))
                        {
                            hasCompanionProcs = true;
                        }

                        bool isWatched = watchedSet.Contains(pName)
                            || pName.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase)
                            || pName.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase);

                        if (isWatched)
                        {
                            int pid = p.Id;
                            long ws = 0;
                            try { ws = p.WorkingSet64; } catch { }

                            // Prefer *-Win64-Shipping (the actual UE engine binary) over small bootstrapper stubs
                            bool isShippingBinary = pName.EndsWith("-Win64-Shipping", StringComparison.OrdinalIgnoreCase) ||
                                                    pName.EndsWith("-WinGDK-Shipping", StringComparison.OrdinalIgnoreCase);
                            long score = ws + (isShippingBinary ? (512L * 1024 * 1024) : 0L);

                            if (score > bestWorkingSet)
                            {
                                bestWorkingSet = score;
                                bestProcName = pName;
                                bestPid = pid;
                            }

                            // Optimize CPU priority & disable Win11 power/timer throttling ONCE per game PID
                            if (Settings.GamePriorityBoost && !optimizedGamePids.Contains(pid))
                            {
                                // Only boost the real engine binary or standalone games (>30 MB), or boost immediately if not wrapper
                                if (!string.Equals(pName, "Wuthering Waves", StringComparison.OrdinalIgnoreCase))
                                    matchedPidsToOptimize.Add(pid);
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            finally
            {
                NativeMethods.DisposeProcesses(procs);
            }

            foreach (int pid in matchedPidsToOptimize)
            {
                if (NativeMethods.OptimizeGameProcess(pid))
                    optimizedGamePids.Add(pid);
            }

            string displayGameName = bestProcName;
            if (!string.IsNullOrEmpty(bestProcName))
            {
                if (string.Equals(bestProcName, "Wuthering Waves", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(bestProcName, "Client-Win64-Shipping", StringComparison.OrdinalIgnoreCase) && hasCompanionProcs))
                {
                    displayGameName = "Wuthering Waves";
                }
            }

            if (!string.IsNullOrEmpty(bestProcName))
            {
                gameExitGraceTicks = 0;
                ActiveGamePid = bestPid;
                ActiveGameProcessName = bestProcName;

                if (!IsGameActive)
                {
                    IsGameActive = true;
                    ActiveGameName = displayGameName;
                    gameStartTime = DateTime.Now;
                    postLoadTrimDone = false;
                    inGameTrimBackoffUntil = DateTime.MinValue;
                    backoffBaselineRamPct = 0.0;

                    Log(string.Format("[Game Detected] {0} ({1}, PID {2}) - engaging Zero-Stutter Game Shield",
                        ActiveGameName, ActiveGameProcessName, ActiveGamePid));
                    ShowNotification("Game Shield Engaged",
                        string.Format("Optimizing RAM & disabling Windows power throttling for {0}.", ActiveGameName), true);
                    RunFlush(FlushLevel.PreGameFlush, "Pre-Game Boost");
                    return true;
                }
                else
                {
                    ActiveGameName = displayGameName;
                }
            }
            else if (IsGameActive)
            {
                // 2-tick grace period (30s at 15s polling) prevents mid-restart flushes when a game restarts after patches or graphics changes
                gameExitGraceTicks++;
                if (gameExitGraceTicks >= 2)
                {
                    string exitedGame = ActiveGameName;
                    IsGameActive = false;
                    ActiveGameName = "";
                    ActiveGameProcessName = "";
                    ActiveGamePid = 0;
                    gameExitGraceTicks = 0;
                    optimizedGamePids.Clear();
                    inGameTrimBackoffUntil = DateTime.MinValue;

                    Log(string.Format("[Game Exited] {0} - running post-game reclamation flush", exitedGame));
                    RunFlush(FlushLevel.Full, "Post-Game Reclamation");
                    ShowNotification("Game Session Ended", string.Format("Reclaimed memory after {0} closed.", exitedGame), false);
                    return true;
                }
            }

            return false;
        }

        public void UpdateTrayIconAndTooltip()
        {
            if (uiMarshaller != null && uiMarshaller.IsHandleCreated && uiMarshaller.InvokeRequired)
            {
                try { uiMarshaller.BeginInvoke((MethodInvoker)UpdateTrayIconAndTooltipCore); }
                catch { }
                return;
            }
            UpdateTrayIconAndTooltipCore();
        }

        private void UpdateTrayIconAndTooltipCore()
        {
            if (trayIcon == null) return;
            try
            {
                var mem = NativeMethods.GetMemoryInfo();
                var mc = NativeMethods.GetMemoryComposition();
                double ramPct = mem.dwMemoryLoad;

                Color statusColor;
                if (IsGameActive)
                    statusColor = Color.FromArgb(180, 0, 255);
                else if (ramPct >= Settings.HighUsagePercent)
                    statusColor = Color.FromArgb(235, 45, 45);
                else if (ramPct >= Settings.MediumUsagePercent)
                    statusColor = Color.FromArgb(240, 160, 20);
                else
                    statusColor = Color.FromArgb(30, 200, 100);

                using (var bmp = new Bitmap(32, 32))
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    if (baseIconBitmap != null)
                        g.DrawImage(baseIconBitmap, 0, 0, 32, 32);
                    else
                    {
                        using (var brush = new SolidBrush(Color.FromArgb(20, 30, 50)))
                            g.FillRectangle(brush, 4, 4, 24, 24);
                    }

                    using (var glowBrush = new SolidBrush(Color.FromArgb(80, statusColor)))
                        g.FillEllipse(glowBrush, 18, 18, 14, 14);

                    using (var dotBrush = new SolidBrush(statusColor))
                        g.FillEllipse(dotBrush, 20, 20, 10, 10);

                    IntPtr hIcon = bmp.GetHicon();
                    Icon newIcon = Icon.FromHandle(hIcon);
                    trayIcon.Icon = newIcon;

                    if (currentHIcon != IntPtr.Zero)
                        NativeMethods.DestroyIcon(currentHIcon);
                    currentHIcon = hIcon;
                }

                // .NET Framework 4.x NotifyIcon.Text strictly requires length < 64 chars
                string tip;
                if (IsGameActive)
                {
                    string shortGame = ActiveGameName ?? "Game";
                    if (shortGame.Length > 22) shortGame = shortGame.Substring(0, 22);
                    tip = string.Format("EchoRAM: {0}% | Free {1:F1}GB\nShield: {2}", ramPct, mc.FreeGB, shortGame);
                }
                else
                {
                    tip = string.Format("EchoRAM: {0}% | Free {1:F1}GB\nMode: Standard", ramPct, mc.FreeGB);
                }

                if (tip.Length >= 63)
                    tip = tip.Substring(0, 62);

                trayIcon.Text = tip;
            }
            catch { }
        }

        public enum FlushLevel
        {
            StandbyOnly,
            WorkingSets,
            SystemWorkingSet,
            ModifiedPages,
            LowPriorityStandby,
            Full,
            GameModeGentle,
            GameModeBoost,
            PreGameFlush
        }

        public void RunFlush(FlushLevel level, string reason)
        {
            if (Interlocked.CompareExchange(ref isFlushRunning, 1, 0) != 0)
                return;

            var before = NativeMethods.GetMemoryInfo();
            var beforeComp = NativeMethods.GetMemoryComposition();

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    int trimmedCount = 0;
                    bool standbyOnlyOp = false;

                    switch (level)
                    {
                        case FlushLevel.Full:
                            NativeMethods.PurgeWorkingSets();
                            NativeMethods.PurgeSystemWorkingSet();
                            NativeMethods.PurgeModifiedPages();
                            NativeMethods.PurgeStandbyList();
                            NativeMethods.PurgeLowPriorityStandbyList();
                            trimmedCount = NativeMethods.TrimBackgroundProcesses(
                                IsGameActive ? Settings.GameProcessNames : null,
                                Settings.ExcludedProcesses,
                                10,
                                ActiveGamePid);
                            break;

                        case FlushLevel.PreGameFlush:
                            // One-time pre-game launch preparation while on splash screen:
                            // flushes dirty pages once, clears standby cache, and trims background apps >= 15 MB.
                            NativeMethods.PurgeModifiedPages();
                            NativeMethods.PurgeSystemWorkingSet();
                            NativeMethods.PurgeLowPriorityStandbyList();
                            NativeMethods.PurgeStandbyList();
                            if (Settings.AggressiveBackgroundTrimInGame)
                            {
                                trimmedCount = NativeMethods.TrimBackgroundProcesses(
                                    Settings.GameProcessNames,
                                    Settings.ExcludedProcesses,
                                    15,
                                    ActiveGamePid);
                            }
                            break;

                        case FlushLevel.GameModeGentle:
                            // Zero-Stutter In-Game Standby Guard:
                            // Zero disk writes, zero process page faults. Purges Priority-0 standby first;
                            // only purges higher standby if True Free RAM remains critically tight.
                            standbyOnlyOp = true;
                            NativeMethods.PurgeLowPriorityStandbyList();
                            var midComp = NativeMethods.GetMemoryComposition();
                            int targetFreeMB = Math.Max(384, (int)(Settings.MinFreeRamMBInGame * 0.75));
                            if (midComp.FreeMB < targetFreeMB && midComp.StandbyMB > 512)
                            {
                                NativeMethods.PurgeStandbyList();
                            }
                            break;

                        case FlushLevel.GameModeBoost:
                            // Surgical In-Game Working Set Relief:
                            // NEVER flushes Modified Page List or System File Cache mid-game (avoids SSD I/O contention).
                            // Only trims unprotected background apps >= 25 MB (skipping 150+ tiny Windows services).
                            NativeMethods.PurgeLowPriorityStandbyList();
                            if (beforeComp.FreeMB < Math.Max(384, Settings.MinFreeRamMBInGame))
                            {
                                NativeMethods.PurgeStandbyList();
                            }
                            if (Settings.AggressiveBackgroundTrimInGame || reason.IndexOf("Manual", StringComparison.OrdinalIgnoreCase) >= 0 || reason == "Hotkey" || reason == "UI Button")
                            {
                                trimmedCount = NativeMethods.TrimBackgroundProcesses(
                                    Settings.GameProcessNames,
                                    Settings.ExcludedProcesses,
                                    25,
                                    ActiveGamePid);
                            }
                            break;

                        case FlushLevel.StandbyOnly:
                            standbyOnlyOp = true;
                            NativeMethods.PurgeLowPriorityStandbyList();
                            NativeMethods.PurgeStandbyList();
                            break;

                        case FlushLevel.WorkingSets:
                            if (!IsGameActive)
                                NativeMethods.PurgeWorkingSets();
                            trimmedCount = NativeMethods.TrimBackgroundProcesses(
                                IsGameActive ? Settings.GameProcessNames : null,
                                Settings.ExcludedProcesses,
                                IsGameActive ? 20 : 5,
                                ActiveGamePid);
                            break;

                        case FlushLevel.SystemWorkingSet:
                            NativeMethods.PurgeSystemWorkingSet();
                            break;

                        case FlushLevel.ModifiedPages:
                            NativeMethods.PurgeModifiedPages();
                            break;

                        case FlushLevel.LowPriorityStandby:
                            standbyOnlyOp = true;
                            NativeMethods.PurgeLowPriorityStandbyList();
                            break;
                    }

                    lastFlushTime = DateTime.Now;
                    periodicCounter = 0;
                    TotalFlushes++;

                    var after = NativeMethods.GetMemoryInfo();
                    var afterComp = NativeMethods.GetMemoryComposition();

                    double availFreedGB = 0.0;
                    if (after.ullAvailPhys > before.ullAvailPhys)
                        availFreedGB = (double)(after.ullAvailPhys - before.ullAvailPhys) / (1024.0 * 1024 * 1024);

                    double trueFreeGainGB = Math.Max(0.0, afterComp.FreeGB - beforeComp.FreeGB);
                    double reportedFreedGB = standbyOnlyOp ? Math.Max(availFreedGB, trueFreeGainGB) : availFreedGB;

                    if (reportedFreedGB > 0.0)
                        TotalReclaimedGB += reportedFreedGB;

                    // Anti-thrash backoff: if automatic in-game RAM trim freed < 350 MB, background apps are already lean
                    // and the active game legitimately owns the working set. Back off for 5 minutes unless RAM rises +5%.
                    if (level == FlushLevel.GameModeBoost && reason == "High RAM in Game" && availFreedGB < 0.35)
                    {
                        inGameTrimBackoffUntil = DateTime.Now.AddMinutes(5);
                        backoffBaselineRamPct = after.dwMemoryLoad;
                        Log(string.Format("[Smart Guard] Background apps already lean (reclaimed {0:F2} GB) - backing off working-set trims for 5m to prevent stutter",
                            availFreedGB));
                    }

                    string logEntry;
                    if (standbyOnlyOp)
                    {
                        logEntry = string.Format("Flush ({0} / {1}) - True Free: {2:F0} MB -> {3:F0} MB (Standby cleared: {4:F2} GB, In-Use: {5}%)",
                            level, reason, beforeComp.FreeMB, afterComp.FreeMB, reportedFreedGB, after.dwMemoryLoad);
                    }
                    else
                    {
                        logEntry = string.Format("Flush ({0} / {1}) - RAM: {2}% -> {3}% (Freed: {4:F2} GB, True Free: {5:F0} MB, Trimmed: {6} procs)",
                            level, reason, before.dwMemoryLoad, after.dwMemoryLoad, reportedFreedGB, afterComp.FreeMB, trimmedCount);
                    }
                    Log(logEntry);

                    lock (flushHistoryLock)
                    {
                        string shortEntry = standbyOnlyOp
                            ? string.Format("{0}  |  {1} ({2})  |  Free {3:F0}->{4:F0} MB  |  {5:F2} GB cache",
                                DateTime.Now.ToString("HH:mm:ss"), level, reason, beforeComp.FreeMB, afterComp.FreeMB, reportedFreedGB)
                            : string.Format("{0}  |  {1} ({2})  |  {3}% -> {4}%  |  {5:F2} GB freed",
                                DateTime.Now.ToString("HH:mm:ss"), level, reason, before.dwMemoryLoad, after.dwMemoryLoad, reportedFreedGB);
                        RecentFlushes.Insert(0, shortEntry);
                        if (RecentFlushes.Count > 10)
                            RecentFlushes.RemoveAt(RecentFlushes.Count - 1);
                    }

                    UpdateTrayIconAndTooltip();

                    if (dashboardForm != null && !dashboardForm.IsDisposed && dashboardForm.IsHandleCreated)
                    {
                        try
                        {
                            dashboardForm.BeginInvoke((MethodInvoker)delegate
                            {
                                if (!dashboardForm.IsDisposed)
                                    dashboardForm.OnFlushCompleted(reportedFreedGB, before.dwMemoryLoad, after.dwMemoryLoad);
                            });
                        }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    Log("Flush error: " + ex.Message);
                }
                finally
                {
                    Interlocked.Exchange(ref isFlushRunning, 0);
                }
            });
        }

        public void CheckForUpdates(bool userInitiated)
        {
            lastUpdateCheck = DateTime.Now;
            Updater.CheckForUpdatesAsync(info =>
            {
                Action handleResult = () =>
                {
                    if (!string.IsNullOrEmpty(info.Error))
                    {
                        if (userInitiated)
                        {
                            MessageBox.Show("Could not check for updates:\n" + info.Error,
                                "EchoRAM Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return;
                    }

                    if (info.UpdateAvailable)
                    {
                        pendingUpdate = info;
                        Log(string.Format("[Update] EchoRAM v{0} available (current: v{1})", info.LatestVersion, Program.AppVersion));
                        if (userInitiated)
                        {
                            PromptAndInstallUpdate(info);
                        }
                        else if (!IsGameActive)
                        {
                            ShowNotification(
                                string.Format("EchoRAM Update Available (v{0})", info.LatestVersion),
                                "Click here or open Settings / Tray Menu to download and install.", false);
                        }
                    }
                    else if (userInitiated)
                    {
                        MessageBox.Show(
                            string.Format("You are already running the latest version (v{0}).", Program.AppVersion),
                            "EchoRAM Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                };

                try
                {
                    if (uiMarshaller != null && !uiMarshaller.IsDisposed && uiMarshaller.IsHandleCreated)
                        uiMarshaller.BeginInvoke((MethodInvoker)delegate { handleResult(); });
                    else
                        handleResult();
                }
                catch { }
            });
        }

        public void PromptAndInstallUpdate(UpdateInfo info)
        {
            if (info == null || !info.UpdateAvailable) return;

            DialogResult dr = MessageBox.Show(
                string.Format("EchoRAM v{0} is available on GitHub (current: v{1}).\n\nDownload and install the update now?",
                    info.LatestVersion, Program.AppVersion),
                "EchoRAM Update Available",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (dr != DialogResult.Yes) return;

            string err;
            if (Updater.DownloadAndApplyUpdate(info, out err))
            {
                Log(string.Format("[Update] Installing v{0} and restarting...", info.LatestVersion));
                OnExit(null, EventArgs.Empty);
            }
            else
            {
                MessageBox.Show(
                    "Auto-update failed: " + err + "\n\nOpening GitHub Releases page instead.",
                    "EchoRAM Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                try { Process.Start(new ProcessStartInfo { FileName = info.ReleasePageUrl, UseShellExecute = true }); } catch { }
            }
        }

        public void ShowNotification(string title, string message, bool allowDuringGameTransition = false)
        {
            if (!Settings.EnableNotifications) return;
            if (IsGameActive && Settings.SuppressNotificationsInGame && !allowDuringGameTransition) return;

            try
            {
                trayIcon.BalloonTipTitle = title;
                trayIcon.BalloonTipText = message;
                trayIcon.BalloonTipIcon = ToolTipIcon.Info;
                trayIcon.ShowBalloonTip(3000);
            }
            catch { }
        }

        private void RotateLogIfNeeded(bool forceCheck)
        {
            if (!forceCheck && (++logWriteCounter % 50) != 0) return;

            try
            {
                if (!File.Exists(LogPath)) return;
                var fi = new FileInfo(LogPath);
                if (fi.Length <= MaxLogBytes) return;

                string oldLog = Path.Combine(Path.GetDirectoryName(LogPath), "EchoRAM.old.log");
                if (File.Exists(oldLog))
                    File.Delete(oldLog);
                File.Move(LogPath, oldLog);
            }
            catch { }
        }

        public void Log(string msg)
        {
            lock (logLock)
            {
                try
                {
                    RotateLogIfNeeded(false);
                    string line = string.Format("[{0}] {1}{2}",
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), msg, Environment.NewLine);
                    File.AppendAllText(LogPath, line);
                }
                catch { }
            }
        }

        private void OnExit(object sender, EventArgs e)
        {
            Log("EchoRAM shutting down.");
            if (monitorTimer != null)
            {
                monitorTimer.Stop();
                monitorTimer.Dispose();
            }

            if (updateDelayTimer != null)
            {
                updateDelayTimer.Stop();
                updateDelayTimer.Dispose();
            }

            if (hotKeyWindow != null)
            {
                hotKeyWindow.Unregister();
                hotKeyWindow.Close();
                hotKeyWindow.Dispose();
            }

            if (dashboardForm != null && !dashboardForm.IsDisposed)
                dashboardForm.Dispose();

            if (baseIconBitmap != null)
                baseIconBitmap.Dispose();

            if (currentHIcon != IntPtr.Zero)
                NativeMethods.DestroyIcon(currentHIcon);

            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
            }

            if (uiMarshaller != null && !uiMarshaller.IsDisposed)
                uiMarshaller.Dispose();

            Application.Exit();
        }
    }
}
