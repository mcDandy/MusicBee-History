using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    public partial class Plugin
    {
        private MusicBeeApiInterface mbApiInterface;
        private PluginInfo about = new PluginInfo();
        System.Windows.Forms.ComboBox textBox;
        System.Windows.Forms.NumericUpDown skipThresholdBox;
        System.Windows.Forms.ComboBox themeBox;
        int? savedSeconds=null;
        int? savedSkipThreshold=null;
        string savedTheme;
        string themeDirectory;
        private Control dockablePanel;
        private EventHandler dockablePanelResizeHandler;

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            try
            {
                mbApiInterface = new MusicBeeApiInterface();
                mbApiInterface.Initialise(apiInterfacePtr);
                about.PluginInfoVersion = PluginInfoVersion;
                about.Name = "Detailed History";
                about.Description = "A history plugin for MusicBee. Sees (nearly) everything that happens to the playhead.";
                about.Author = "mkDaniel";
                about.TargetApplication = "Detailed History";   //  the name of a Plugin Storage device or panel header for a dockable panel
                about.Type = PluginType.General;
                about.VersionMajor = 1;  // your plugin version
                about.VersionMinor = 0;
                about.Revision = 1;
                about.MinInterfaceVersion = MinInterfaceVersion;
                about.MinApiRevision = MinApiRevision;
                about.ReceiveNotifications = (ReceiveNotificationFlags)0xff;
                about.ConfigurationPanelHeight = 25;   // height in pixels that musicbee should reserve in a panel for config settings. When set, a handle to an empty panel will be passed to the Configure function
                themeDirectory = ThemeManager.EnsureThemeDirectory(Path.GetDirectoryName(typeof(Plugin).Assembly.Location));
                InitDatabase();
                return about;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message + "\n\n" + ex.StackTrace);
                return null;
            }
        }

        public bool Configure(IntPtr panelHandle)
        {
            string dataPath = mbApiInterface.Setting_GetPersistentStoragePath();
            if (panelHandle != IntPtr.Zero)
            {
                Panel configPanel = (Panel)Control.FromHandle(panelHandle);
                Label prompt = new Label();
                prompt.AutoSize = true;
                prompt.Location = new Point(0, 0);
                prompt.Text = "time to show:";

                configPanel.Controls.Add(prompt);
                textBox = new System.Windows.Forms.ComboBox();

                var options = new[]
                {
                     new KeyValuePair<string, int>("1 hour", 3600),
                     new KeyValuePair<string, int>("6 hours", 21600),
                     new KeyValuePair<string, int>("12 hours", 43200),
                     new KeyValuePair<string, int>("1 day", 86400),
                     new KeyValuePair<string, int>("3 days", 259200),
                     new KeyValuePair<string, int>("1 week", 604800),
                     new KeyValuePair<string, int>("2 weeks", 1209600),
                     new KeyValuePair<string, int>("1 month", 2592000),
                     new KeyValuePair<string, int>("3 months", 5184000),
                     new KeyValuePair<string, int>("6 months", 15552000),
                     new KeyValuePair<string, int>("1 year", 31536000),
                     new KeyValuePair<string, int>("All time", int.MaxValue)
                };

                textBox.DisplayMember = "Key";
                textBox.ValueMember = "Value";
                textBox.DataSource = options;
                textBox.Bounds = new Rectangle(prompt.Location.X + prompt.Width + 10, 0, 100, textBox.Height);

                string appDataPath = mbApiInterface.Setting_GetPersistentStoragePath();
                string dbFullPath = Path.Combine(appDataPath, DBNAME);

                if (savedSeconds is null)
                {
                    using (SQLiteConnection conn = new SQLiteConnection($"Data Source={dbFullPath};Version=3;"))
                    {
                        conn.Open();
                        using (SQLiteCommand c = new SQLiteCommand("SELECT VALUE FROM SETTINGS WHERE ID='history_time'", conn))
                        {
                            object result = c.ExecuteScalar();
                            if (result != null && result != DBNull.Value)
                            {
                                savedSeconds = Convert.ToInt32(result);
                            }
                        }
                    }
                }

                configPanel.Controls.Add(textBox);
                textBox.SelectedValue = savedSeconds ?? options[5].Value;

                Label prompt2 = new Label();
                prompt2.AutoSize = true;
                prompt2.Location = new Point(textBox.Bounds.Right + 20, 0);
                prompt2.Text = "skip threshold:";
                configPanel.Controls.Add(prompt2);

                skipThresholdBox = new System.Windows.Forms.NumericUpDown();
                skipThresholdBox.Minimum = 0;
                skipThresholdBox.Maximum = 100;
                skipThresholdBox.Increment = 5;
                skipThresholdBox.DecimalPlaces = 0;
                skipThresholdBox.Bounds = new Rectangle(prompt2.Location.X + prompt2.Width + 10, 0, 50, skipThresholdBox.Height);

                if (savedSkipThreshold is null)
                {
                    using (SQLiteConnection conn = new SQLiteConnection($"Data Source={dbFullPath};Version=3;"))
                    {
                        conn.Open();
                        using (SQLiteCommand c = new SQLiteCommand("SELECT VALUE FROM SETTINGS WHERE ID='skip_threshold'", conn))
                        {
                            object result = c.ExecuteScalar();
                            if (result != null && result != DBNull.Value)
                            {
                                savedSkipThreshold = Convert.ToInt32(result);
                            }
                        }
                    }
                }

                configPanel.Controls.Add(skipThresholdBox);
                skipThresholdBox.Value = savedSkipThreshold ?? 30;

                Label themePrompt = new Label();
                themePrompt.AutoSize = true;
                themePrompt.Location = new Point(skipThresholdBox.Bounds.Right + 20, 0);
                themePrompt.Text = "theme:";
                configPanel.Controls.Add(themePrompt);

                themeBox = new System.Windows.Forms.ComboBox();
                themeBox.DropDownStyle = ComboBoxStyle.DropDownList;
                themeBox.DisplayMember = "Key";
                themeBox.ValueMember = "Value";
                List<string> themeErrors;
                themeBox.DataSource = ThemeManager.GetThemeChoices(themeDirectory, out themeErrors);
                if (themeErrors.Count > 0)
                {
                    MessageBox.Show("Some theme files could not be loaded:\n\n" + string.Join("\n", themeErrors), "Detailed History Themes");
                }
                themeBox.Bounds = new Rectangle(themePrompt.Bounds.Right + 10, 0, 150, themeBox.Height);

                savedTheme = null;
                using (SQLiteConnection conn = new SQLiteConnection($"Data Source={dbFullPath};Version=3;"))
                {
                    conn.Open();
                    using (SQLiteCommand c = new SQLiteCommand("SELECT CAST(VALUE AS TEXT) FROM SETTINGS WHERE ID='musicbee_theme'", conn))
                    {
                        object result = c.ExecuteScalar();
                        if (result != null && result != DBNull.Value)
                        {
                            string storedTheme = result.ToString();
                            savedTheme = storedTheme == "0" || storedTheme == "legacy" ? ThemeManager.LegacyFileName
                                : storedTheme == "1" ? "follow-musicbee"
                                : storedTheme;
                        }
                    }
                }

                configPanel.Controls.Add(themeBox);
                themeBox.SelectedValue = savedTheme ?? "follow-musicbee";
                if (themeBox.SelectedIndex < 0)
                {
                    themeBox.SelectedValue = "follow-musicbee";
                }
                savedTheme = themeBox.SelectedValue.ToString();
            }
            return true;
        }

        // called by MusicBee when the user clicks Apply or Save in the MusicBee Preferences screen.
        // its up to you to figure out whether anything has changed and needs updating
        public void SaveSettings()
        {
            string appDataPath = mbApiInterface.Setting_GetPersistentStoragePath();
            string dbFullPath = Path.Combine(appDataPath, DBNAME);

            if (textBox.SelectedValue != null)
            {
                savedSeconds = (int?)textBox.SelectedValue;

                using (SQLiteConnection conn = new SQLiteConnection($"Data Source={dbFullPath};Version=3;"))
                {
                    conn.Open();
                    using (SQLiteCommand c = new SQLiteCommand("INSERT OR REPLACE INTO SETTINGS (ID, VALUE) VALUES ('history_time', @value)", conn))
                    {
                        c.Parameters.AddWithValue("@value", savedSeconds);
                        c.ExecuteNonQuery();
                    }
                }
            }

            savedSkipThreshold = (int)skipThresholdBox.Value;

            using (SQLiteConnection conn = new SQLiteConnection($"Data Source={dbFullPath};Version=3;"))
            {
                conn.Open();
                using (SQLiteCommand c = new SQLiteCommand("INSERT OR REPLACE INTO SETTINGS (ID, VALUE) VALUES ('skip_threshold', @value)", conn))
                {
                    c.Parameters.AddWithValue("@value", savedSkipThreshold);
                    c.ExecuteNonQuery();
                }

                if (themeBox.SelectedValue == null)
                {
                    throw new InvalidOperationException("No theme is selected.");
                }

                savedTheme = themeBox.SelectedValue.ToString();
                using (SQLiteCommand c = new SQLiteCommand("INSERT OR REPLACE INTO SETTINGS (ID, VALUE) VALUES ('musicbee_theme', @value)", conn))
                {
                    c.Parameters.AddWithValue("@value", savedTheme);
                    c.ExecuteNonQuery();
                }
            }

            if (dockablePanel != null && !dockablePanel.IsDisposed)
            {
                OnDockablePanelCreated(dockablePanel);
            }
        }

        // MusicBee is closing the plugin (plugin is being disabled by user or MusicBee is shutting down)
        public void Close(PluginCloseReason reason)
        {
            ReceiveNotification("", NotificationType.ShutdownStarted);
        }

        // uninstall this plugin - clean up any persisted files
        public void Uninstall()
        {
        }



        // return an array of lyric or artwork provider names this plugin supports
        // the providers will be iterated through one by one and passed to the RetrieveLyrics/ RetrieveArtwork function in order set by the user in the MusicBee Tags(2) preferences screen until a match is found
        //public string[] GetProviders()
        //{
        //    return null;
        //}

        // return lyrics for the requested artist/title from the requested provider
        // only required if PluginType = LyricsRetrieval
        // return null if no lyrics are found
        //public string RetrieveLyrics(string sourceFileUrl, string artist, string trackTitle, string album, bool synchronisedPreferred, string provider)
        //{
        //    return null;
        //}

        // return Base64 string representation of the artwork binary data from the requested provider
        // only required if PluginType = ArtworkRetrieval
        // return null if no artwork is found
        //public string RetrieveArtwork(string sourceFileUrl, string albumArtist, string album, string provider)
        //{
        //    //Return Convert.ToBase64String(artworkBinaryData)
        //    return null;
        //}

        //  presence of this function indicates to MusicBee that this plugin has a dockable panel. MusicBee will create the control and pass it as the panel parameter
        //  you can add your own controls to the panel if needed
        //  you can control the scrollable area of the panel using the mbApiInterface.MB_SetPanelScrollableArea function
        //  to set a MusicBee header for the panel, set about.TargetApplication in the Initialise function above to the panel header text
        public int OnDockablePanelCreated(Control panel)
        {
            dockablePanel = panel;

            void BuildPanel()
            {
                panel.SuspendLayout();
                if (dockablePanelResizeHandler != null)
                {
                    panel.Resize -= dockablePanelResizeHandler;
                }
                panel.Controls.Clear();

                var historyPanel = new HistoryControl(Path.Combine(mbApiInterface.Setting_GetPersistentStoragePath(), DBNAME), mbApiInterface)
                {
                    AutoSize = false,
                    Dock = DockStyle.None,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };

                panel.Controls.Add(historyPanel);

                dockablePanelResizeHandler = (s, e) => historyPanel.Bounds = panel.ClientRectangle;
                panel.Resize += dockablePanelResizeHandler;
                dockablePanelResizeHandler(panel, EventArgs.Empty);

                panel.ResumeLayout(true);
            }

            if (panel.InvokeRequired) panel.Invoke((MethodInvoker)BuildPanel);
            else BuildPanel();

            return -1;
        }

        // presence of this function indicates to MusicBee that the dockable panel created above will show menu items when the panel header is clicked
        // return the list of ToolStripMenuItems that will be displayed
        //public List<ToolStripItem> GetHeaderMenuItems()
        //{
        //    List<ToolStripItem> list = new List<ToolStripItem>();
        //    list.Add(new ToolStripMenuItem("A menu item"));
        //    return list;
        //}

        //private void panel_Paint(object sender, PaintEventArgs e)
        //{
        //    e.Graphics.Clear(Color.Red);
        //    TextRenderer.DrawText(e.Graphics, "hello", SystemFonts.CaptionFont, new Point(10, 10), Color.Blue);
        //}

    }
}
