using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace EchoRAM
{
    partial class DashboardForm
    {
        private void InitGamingView()
        {
            viewGaming = new Panel { Dock = DockStyle.Fill, BackColor = UITheme.BgDark, Padding = new Padding(20) };

            var lblGmHeader = new Label
            {
                Text = "ZERO-STUTTER GAME SHIELD",
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                Location = new Point(20, 16),
                AutoSize = true
            };
            viewGaming.Controls.Add(lblGmHeader);

            var heroGame = new Panel
            {
                Location = new Point(20, 48),
                BackColor = UITheme.BgCard,
                Padding = new Padding(16)
            };
            heroGame.Paint += (s, e) =>
            {
                Color borderC = context.IsGameActive ? UITheme.AccentPurple : UITheme.Border;
                UITheme.DrawCard(e.Graphics, new Rectangle(0, 0, heroGame.Width - 1, heroGame.Height - 1), 12, UITheme.BgCard, borderC);
            };

            lblGameHeroStatus = new Label
            {
                Text = "Status: Monitoring in Background",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = UITheme.AccentGreen,
                Location = new Point(16, 14),
                AutoSize = true
            };
            heroGame.Controls.Add(lblGameHeroStatus);

            lblGameExplain = new Label
            {
                Text = "3-Stage Intelligence: Pre-game deep clean + 90s post-load launcher sweep, zero-stutter Standby starvation guard (keeps True Free RAM healthy without SSD writes), and anti-thrash background trims (>= 25 MB) leaving games, anti-cheat services, and GPU drivers untouched.",
                Font = new Font("Segoe UI", 8.75f),
                ForeColor = UITheme.TextSecondary,
                Location = new Point(16, 40),
                Size = new Size(650, 44)
            };
            heroGame.Controls.Add(lblGameExplain);

            btnBoostGame = new Button
            {
                Text = "SURGICAL GAME MEMORY BOOST NOW",
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = UITheme.AccentPurple,
                ForeColor = Color.White,
                Cursor = Cursors.Hand
            };
            btnBoostGame.FlatAppearance.BorderSize = 0;
            btnBoostGame.Click += (s, e) =>
            {
                btnBoostGame.Text = "OPTIMIZING FOR GAMEPLAY...";
                btnBoostGame.Enabled = false;
                context.RunFlush(TrayAppContext.FlushLevel.GameModeBoost, "Manual Game Boost");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(1500);
                    if (this.IsHandleCreated && !this.IsDisposed)
                    {
                        try
                        {
                            this.BeginInvoke((MethodInvoker)delegate
                            {
                                if (!this.IsDisposed)
                                {
                                    btnBoostGame.Text = "SURGICAL GAME MEMORY BOOST NOW";
                                    btnBoostGame.Enabled = true;
                                }
                            });
                        }
                        catch { }
                    }
                });
            };
            heroGame.Controls.Add(btnBoostGame);
            viewGaming.Controls.Add(heroGame);

            var cardConfig = new Panel
            {
                BackColor = UITheme.BgCard,
                Padding = new Padding(16)
            };
            cardConfig.Paint += (s, e) =>
            {
                UITheme.DrawCard(e.Graphics, new Rectangle(0, 0, cardConfig.Width - 1, cardConfig.Height - 1), 12, UITheme.BgCard, UITheme.Border);
            };

            var lblCfgTitle = new Label
            {
                Text = "IN-GAME TUNING & ZERO-STUTTER THRESHOLDS",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = UITheme.AccentCyan,
                Location = new Point(16, 12),
                AutoSize = true
            };
            cardConfig.Controls.Add(lblCfgTitle);

            chkAggressiveGameTrim = CreateCheckBox("Trim heavy background apps (>= 25 MB) at launch & high RAM", 38);
            chkAggressiveGameTrim.ForeColor = UITheme.TextPrimary;
            cardConfig.Controls.Add(chkAggressiveGameTrim);

            chkGamePriority = CreateCheckBox("High CPU priority & disable Win11 EcoQoS/timer throttling", 66);
            chkGamePriority.ForeColor = UITheme.TextPrimary;
            cardConfig.Controls.Add(chkGamePriority);

            chkSuppressGameNotifs = new CheckBox
            {
                Text = "Silence tray popups in-game",
                Location = new Point(460, 38),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = UITheme.TextPrimary
            };
            cardConfig.Controls.Add(chkSuppressGameNotifs);

            var lblThresh = new Label
            {
                Text = "High RAM Trim (%):",
                Location = new Point(16, 102),
                AutoSize = true,
                ForeColor = UITheme.TextSecondary,
                Font = new Font("Segoe UI", 9f)
            };
            numGameHigh = new NumericUpDown
            {
                Location = new Point(145, 99),
                Width = 62,
                Minimum = 60,
                Maximum = 95,
                BackColor = UITheme.BgDark,
                ForeColor = UITheme.TextPrimary
            };
            cardConfig.Controls.Add(lblThresh);
            cardConfig.Controls.Add(numGameHigh);

            var lblMinFree = new Label
            {
                Text = "Min Free Standby Guard (MB):",
                Location = new Point(222, 102),
                AutoSize = true,
                ForeColor = UITheme.TextSecondary,
                Font = new Font("Segoe UI", 9f)
            };
            numMinFreeGameMB = new NumericUpDown
            {
                Location = new Point(412, 99),
                Width = 72,
                Minimum = 256,
                Maximum = 4096,
                Increment = 64,
                BackColor = UITheme.BgDark,
                ForeColor = UITheme.TextPrimary
            };
            cardConfig.Controls.Add(lblMinFree);
            cardConfig.Controls.Add(numMinFreeGameMB);

            var lblInt = new Label
            {
                Text = "Sweep (m):",
                Location = new Point(498, 102),
                AutoSize = true,
                ForeColor = UITheme.TextSecondary,
                Font = new Font("Segoe UI", 9f)
            };
            numGameInterval = new NumericUpDown
            {
                Location = new Point(572, 99),
                Width = 54,
                Minimum = 2,
                Maximum = 30,
                BackColor = UITheme.BgDark,
                ForeColor = UITheme.TextPrimary
            };
            cardConfig.Controls.Add(lblInt);
            cardConfig.Controls.Add(numGameInterval);

            var btnSaveGameCfg = new Button
            {
                Text = "Save Profile",
                Size = new Size(125, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                BackColor = UITheme.BgCardHover,
                ForeColor = UITheme.AccentCyan,
                Cursor = Cursors.Hand
            };
            btnSaveGameCfg.FlatAppearance.BorderColor = UITheme.Border;
            btnSaveGameCfg.Click += (s, e) =>
            {
                context.Settings.AggressiveBackgroundTrimInGame = chkAggressiveGameTrim.Checked;
                context.Settings.GamePriorityBoost = chkGamePriority.Checked;
                context.Settings.SuppressNotificationsInGame = chkSuppressGameNotifs.Checked;
                context.Settings.GameHighUsagePercent = (double)numGameHigh.Value;
                context.Settings.MinFreeRamMBInGame = (int)numMinFreeGameMB.Value;
                context.Settings.GameTrimIntervalMinutes = (int)numGameInterval.Value;
                AppSettings.Save(context.ConfigPath, context.Settings);
                MessageBox.Show("Gaming profile saved.", "Game Shield", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            cardConfig.Controls.Add(btnSaveGameCfg);

            viewGaming.Controls.Add(cardConfig);

            var lblListH = new Label
            {
                Text = "Watched Game Executables (Exact Match + Automatic *-Win64-Shipping UE Detection):",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = UITheme.TextPrimary,
                AutoSize = true
            };
            viewGaming.Controls.Add(lblListH);

            lbGameList = new ListBox
            {
                BackColor = UITheme.BgCard,
                ForeColor = UITheme.TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 10f)
            };
            viewGaming.Controls.Add(lbGameList);

            txtNewGame = new TextBox
            {
                BackColor = UITheme.BgCard,
                ForeColor = UITheme.TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f)
            };
            viewGaming.Controls.Add(txtNewGame);

            var btnAdd = new Button
            {
                Text = "Add Game",
                FlatStyle = FlatStyle.Flat,
                BackColor = UITheme.AccentCyan,
                ForeColor = Color.FromArgb(10, 20, 35),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnAdd.Click += (s, e) =>
            {
                string g = NativeMethods.NormalizeProcessName(txtNewGame.Text);
                if (!string.IsNullOrEmpty(g))
                {
                    var current = new List<string>(context.Settings.GameProcessNames ?? new string[0]);
                    bool exists = current.Exists(x => string.Equals(NativeMethods.NormalizeProcessName(x), g, StringComparison.OrdinalIgnoreCase));
                    if (!exists)
                    {
                        current.Add(g);
                        context.Settings.GameProcessNames = current.ToArray();
                        AppSettings.Save(context.ConfigPath, context.Settings);
                        txtNewGame.Clear();
                        RefreshGameList();
                    }
                }
            };
            viewGaming.Controls.Add(btnAdd);

            var btnRemove = new Button
            {
                Text = "Remove Selected",
                FlatStyle = FlatStyle.Flat,
                BackColor = UITheme.BgCardHover,
                ForeColor = UITheme.TextPrimary,
                Font = new Font("Segoe UI", 9f),
                Cursor = Cursors.Hand
            };
            btnRemove.Click += (s, e) =>
            {
                if (lbGameList.SelectedItem != null)
                {
                    string sel = lbGameList.SelectedItem.ToString();
                    var current = new List<string>(context.Settings.GameProcessNames ?? new string[0]);
                    current.Remove(sel);
                    context.Settings.GameProcessNames = current.ToArray();
                    AppSettings.Save(context.ConfigPath, context.Settings);
                    RefreshGameList();
                }
            };
            viewGaming.Controls.Add(btnRemove);

            viewGaming.Resize += (s, e) =>
            {
                int w = viewGaming.ClientSize.Width - 40;
                heroGame.Location = new Point(20, 48);
                heroGame.Size = new Size(w, 142);
                lblGameExplain.Size = new Size(w - 32, 46);
                btnBoostGame.Location = new Point(16, 94);
                btnBoostGame.Size = new Size(Math.Min(450, w - 32), 36);

                cardConfig.Location = new Point(20, heroGame.Bottom + 12);
                cardConfig.Size = new Size(w, 145);
                btnSaveGameCfg.Location = new Point(w - 141, 95);

                lblListH.Location = new Point(20, cardConfig.Bottom + 12);

                int listTop = lblListH.Bottom + 8;
                int listH = viewGaming.ClientSize.Height - listTop - 60;
                lbGameList.Location = new Point(20, listTop);
                lbGameList.Size = new Size(w, Math.Max(100, listH));

                txtNewGame.Location = new Point(20, lbGameList.Bottom + 10);
                txtNewGame.Size = new Size(w - 280, 30);

                btnAdd.Location = new Point(txtNewGame.Right + 10, lbGameList.Bottom + 9);
                btnAdd.Size = new Size(120, 32);

                btnRemove.Location = new Point(btnAdd.Right + 10, lbGameList.Bottom + 9);
                btnRemove.Size = new Size(140, 32);
            };

            panelContentArea.Controls.Add(viewGaming);
        }

        private void UpdateGamingLiveStatus()
        {
            if (lblGameHeroStatus == null) return;
            if (context.IsGameActive)
            {
                var mc = NativeMethods.GetMemoryComposition();
                lblGameHeroStatus.Text = string.Format("Status: ACTIVE [{0}] (PID {1} | True Free: {2:F0} MB | Power Unthrottled)",
                    context.ActiveGameName, context.ActiveGamePid, mc.FreeMB);
                lblGameHeroStatus.ForeColor = UITheme.AccentPurple;
            }
            else
            {
                lblGameHeroStatus.Text = "Status: Monitoring in Background (Ready for Watched & Unreal Engine Titles)";
                lblGameHeroStatus.ForeColor = UITheme.AccentGreen;
            }
        }

        private void RefreshGameList()
        {
            if (lbGameList == null) return;
            lbGameList.Items.Clear();
            if (context.Settings.GameProcessNames != null)
            {
                foreach (var g in context.Settings.GameProcessNames)
                    lbGameList.Items.Add(g);
            }

            if (chkAggressiveGameTrim != null)
                chkAggressiveGameTrim.Checked = context.Settings.AggressiveBackgroundTrimInGame;
            if (chkGamePriority != null)
                chkGamePriority.Checked = context.Settings.GamePriorityBoost;
            if (chkSuppressGameNotifs != null)
                chkSuppressGameNotifs.Checked = context.Settings.SuppressNotificationsInGame;
            if (numGameHigh != null)
                numGameHigh.Value = Math.Max(numGameHigh.Minimum, Math.Min(numGameHigh.Maximum, (decimal)context.Settings.GameHighUsagePercent));
            if (numMinFreeGameMB != null)
                numMinFreeGameMB.Value = Math.Max(numMinFreeGameMB.Minimum, Math.Min(numMinFreeGameMB.Maximum, context.Settings.MinFreeRamMBInGame));
            if (numGameInterval != null)
                numGameInterval.Value = Math.Max(numGameInterval.Minimum, Math.Min(numGameInterval.Maximum, context.Settings.GameTrimIntervalMinutes));

            UpdateGamingLiveStatus();
        }
    }
}
