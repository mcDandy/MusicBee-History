using System;
using System.Data;
using System.Data.SQLite;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    public partial class HistoryControl : UserControl, IMessageFilter
    {
        private const int WmMouseWheel = 0x020A;
        private readonly string _dbPath;
        private readonly Plugin.MusicBeeApiInterface _mbApi;
        private string _themeSelection;
        private CustomTheme _customTheme;
        private bool _mouseWheelFilterRegistered;

        public HistoryControl(string dbPath, Plugin.MusicBeeApiInterface mbApi)
        {
            InitializeComponent();
            _dbPath = dbPath;
            _mbApi = mbApi;
            _themeSelection = GetThemeSelection();
            if (_themeSelection != "legacy" && _themeSelection != "follow-musicbee")
            {
                try
                {
                    string themeDirectory = ThemeManager.EnsureThemeDirectory(Path.GetDirectoryName(typeof(Plugin).Assembly.Location));
                    _customTheme = ThemeManager.LoadTheme(themeDirectory, _themeSelection);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException || ex is ArgumentException)
                {
                    MessageBox.Show("The selected theme could not be loaded: " + ex.Message, "Detailed History Themes");
                    _themeSelection = "follow-musicbee";
                }
            }

            Dock = DockStyle.Fill;
            AutoSize = false;
            ApplyThemeToTabs();

            Load += HistoryControl_Load;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_themeSelection != "legacy" && !_mouseWheelFilterRegistered)
            {
                Application.AddMessageFilter(this);
                _mouseWheelFilterRegistered = true;
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_mouseWheelFilterRegistered)
            {
                Application.RemoveMessageFilter(this);
                _mouseWheelFilterRegistered = false;
            }
            base.OnHandleDestroyed(e);
        }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg != WmMouseWheel || historyTabControl.SelectedTab == null)
            {
                return false;
            }

            DataGridView grid = historyTabControl.SelectedTab == tabPage1 ? dataGridView1
                : historyTabControl.SelectedTab == tabPage2 ? dataGridView2
                : historyTabControl.SelectedTab == tabPage3 ? dataGridView3
                : null;
            if (grid == null || grid.Parent == null)
            {
                return false;
            }

            Point cursor = Control.MousePosition;
            if (!grid.Parent.RectangleToScreen(grid.Parent.ClientRectangle).Contains(cursor))
            {
                return false;
            }

            int delta = unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF));
            ((ThemedDataGridView)grid).ScrollByWheelDelta(delta);
            return true;
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null && _themeSelection != "legacy")
            {
                Parent.BackColor = GetThemeColor("Background", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            }
        }

        private void HistoryControl_Load(object sender, EventArgs e)
        {
            LoadArtistTimeGrid();
            LoadHistoryGrid();
            LoadTopSongsGrid();
        }

        private int GetSettingInt(string id, int defaultValue)
        {
            string value = GetSettingString(id);
            return int.TryParse(value, out int result) ? result : defaultValue;
        }

        private string GetSettingString(string id)
        {
            using (SQLiteConnection connection = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
            using (SQLiteCommand command = new SQLiteCommand("SELECT CAST(VALUE AS TEXT) FROM SETTINGS WHERE ID=@id", connection))
            {
                command.Parameters.AddWithValue("@id", id);
                connection.Open();
                object result = command.ExecuteScalar();
                return result == null || result == DBNull.Value ? null : result.ToString();
            }
        }

        private string GetThemeSelection()
        {
            string selection = GetSettingString("musicbee_theme");
            if (selection == "0" || selection == "legacy")
            {
                return ThemeManager.LegacyFileName;
            }
            if (selection == "1" || string.IsNullOrWhiteSpace(selection))
            {
                return "follow-musicbee";
            }
            return selection;
        }

        private Color GetThemeColor(string propertyName, Color musicBeeColor)
        {
            return _customTheme == null ? musicBeeColor : _customTheme.GetColor(propertyName);
        }

        private void ApplyThemeToTabs()
        {
            Color background = GetThemeColor("Background", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            Color foreground = GetThemeColor("Foreground", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentForeground));
            BackColor = background;
            historyTabControl.BackColor = background;
            historyTabControl.ForeColor = foreground;
            ((ThemedTabControl)historyTabControl).TabStripBackColor = background;
            ((ThemedTabControl)historyTabControl).UseThemedTabStrip = true;
            historyTabControl.DrawMode = TabDrawMode.OwnerDrawFixed;
            historyTabControl.DrawItem += HistoryTabControl_DrawItem;

            foreach (TabPage page in historyTabControl.TabPages)
            {
                page.UseVisualStyleBackColor = false;
                page.BackColor = background;
                page.ForeColor = foreground;
                page.Padding = Padding.Empty;
            }

            Color scrollbarTrack = GetThemeColor("ScrollbarTrack", background);
            Color scrollbarThumb = GetThemeColor("ScrollbarThumb", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateModified, Plugin.ElementComponent.ComponentBackground));
            WrapGridWithThemedScrollBar(tabPage1, dataGridView1, scrollbarTrack, scrollbarThumb);
            WrapGridWithThemedScrollBar(tabPage2, dataGridView2, scrollbarTrack, scrollbarThumb);
            WrapGridWithThemedScrollBar(tabPage3, dataGridView3, scrollbarTrack, scrollbarThumb);
        }

        private void WrapGridWithThemedScrollBar(TabPage page, DataGridView grid, Color trackColor, Color thumbColor)
        {
            page.Controls.Remove(grid);

            Panel container = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = trackColor,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };
            ThemedGridScrollBar scrollBar = new ThemedGridScrollBar(grid, trackColor, thumbColor, _customTheme != null);
            grid.ScrollBars = ScrollBars.None;
            grid.Margin = Padding.Empty;
            grid.Dock = DockStyle.None;
            grid.MouseEnter += Grid_MouseEnter;
            scrollBar.Dock = DockStyle.None;
            scrollBar.MouseEnter += Grid_MouseEnter;
            container.Controls.Add(grid);
            container.Controls.Add(scrollBar);

            void LayoutGridAndScrollBar(object sender, EventArgs e)
            {
                int scrollBarWidth = Math.Min(16, container.ClientSize.Width);
                grid.Bounds = new Rectangle(0, 0, Math.Max(0, container.ClientSize.Width - scrollBarWidth), container.ClientSize.Height);
                scrollBar.Bounds = new Rectangle(container.ClientSize.Width - scrollBarWidth, 0, scrollBarWidth, container.ClientSize.Height);
            }

            container.Resize += LayoutGridAndScrollBar;
            page.Controls.Add(container);
            LayoutGridAndScrollBar(container, EventArgs.Empty);
        }

        private void Grid_MouseEnter(object sender, EventArgs e)
        {
            DataGridView grid = sender as DataGridView;
            if (grid == null && sender is ThemedGridScrollBar scrollBar)
            {
                grid = scrollBar.Grid;
            }

            if (grid != null && !grid.Focused)
            {
                grid.Focus();
            }
        }

        private void HistoryTabControl_DrawItem(object sender, DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color background = selected
                ? GetThemeColor("SelectedTabBackground", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateModified, Plugin.ElementComponent.ComponentBackground))
                : GetThemeColor("TabBackground", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            Color foreground = selected
                ? GetThemeColor("SelectedTabForeground", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateModified, Plugin.ElementComponent.ComponentForeground))
                : GetThemeColor("TabForeground", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentForeground));

            using (SolidBrush backgroundBrush = new SolidBrush(background))
            {
                e.Graphics.FillRectangle(backgroundBrush, e.Bounds);
            }

            TextRenderer.DrawText(
                e.Graphics,
                historyTabControl.TabPages[e.Index].Text,
                historyTabControl.Font,
                e.Bounds,
                foreground,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        private void ApplyMusicBeeTheme(DataGridView grid)
        {
            Color background = GetThemeColor("Background", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            Color foreground = GetThemeColor("Foreground", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentForeground));
            Color alternateBackground = GetThemeColor("AlternateBackground", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            Color headerBackground = GetThemeColor("HeaderBackground", GetMusicBeeColor(Plugin.SkinElement.SkinInputPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBackground));
            Color headerForeground = GetThemeColor("HeaderForeground", GetMusicBeeColor(Plugin.SkinElement.SkinInputPanelLabel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentForeground));
            Color selectionBackground = GetThemeColor("SelectionBackground", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateModified, Plugin.ElementComponent.ComponentBackground));
            Color selectionForeground = GetThemeColor("SelectionForeground", GetMusicBeeColor(Plugin.SkinElement.SkinInputControl, Plugin.ElementState.ElementStateModified, Plugin.ElementComponent.ComponentForeground));

            grid.EnableHeadersVisualStyles = false;
            grid.BackgroundColor = background;
            grid.DefaultCellStyle.BackColor = background;
            grid.DefaultCellStyle.ForeColor = foreground;
            grid.DefaultCellStyle.SelectionBackColor = selectionBackground;
            grid.DefaultCellStyle.SelectionForeColor = selectionForeground;
            grid.AlternatingRowsDefaultCellStyle.BackColor = alternateBackground;
            grid.AlternatingRowsDefaultCellStyle.ForeColor = foreground;
            grid.AlternatingRowsDefaultCellStyle.SelectionBackColor = selectionBackground;
            grid.AlternatingRowsDefaultCellStyle.SelectionForeColor = selectionForeground;
            grid.ColumnHeadersDefaultCellStyle.BackColor = headerBackground;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = headerForeground;
            grid.GridColor = GetThemeColor("GridColor", GetMusicBeeColor(Plugin.SkinElement.SkinSubPanel, Plugin.ElementState.ElementStateDefault, Plugin.ElementComponent.ComponentBorder));
        }

        private Color GetMusicBeeColor(Plugin.SkinElement element, Plugin.ElementState state, Plugin.ElementComponent component)
        {
            return Color.FromArgb(_mbApi.Setting_GetSkinElementColour(element, state, component));
        }

        private sealed class ThemedTabControl : TabControl
        {
            private const int WmPaint = 0x000F;

            public Color TabStripBackColor { get; set; } = SystemColors.Control;
            public bool UseThemedTabStrip { get; set; }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (!UseThemedTabStrip || m.Msg != WmPaint || !IsHandleCreated || TabCount == 0)
                {
                    return;
                }

                Rectangle stripBounds = new Rectangle(0, 0, ClientSize.Width, DisplayRectangle.Top);
                if (stripBounds.Width <= 0 || stripBounds.Height <= 0)
                {
                    return;
                }

                using (Region blankStrip = new Region(stripBounds))
                using (SolidBrush brush = new SolidBrush(TabStripBackColor))
                using (Graphics graphics = Graphics.FromHwnd(Handle))
                {
                    for (int i = 0; i < TabCount; i++)
                    {
                        blankStrip.Exclude(GetTabRect(i));
                    }
                    graphics.FillRegion(brush, blankStrip);
                }
            }
        }

        private sealed class ThemedDataGridView : DataGridView
        {
            private int _wheelDeltaRemainder;

            public void ScrollByWheelDelta(int delta)
            {
                if (RowCount == 0)
                {
                    return;
                }

                _wheelDeltaRemainder += delta;
                int notches = _wheelDeltaRemainder / 120;
                _wheelDeltaRemainder %= 120;
                if (notches == 0)
                {
                    return;
                }

                int displayedRows = Math.Max(1, DisplayedRowCount(false));
                int lines = SystemInformation.MouseWheelScrollLines;
                int rowsToScroll = lines < 0 ? displayedRows : Math.Max(1, lines) * Math.Abs(notches);
                int currentFirstRow = Math.Max(0, FirstDisplayedScrollingRowIndex);
                int maxFirstRow = Math.Max(0, RowCount - displayedRows);
                int newFirstRow = Math.Max(0, Math.Min(maxFirstRow, currentFirstRow - Math.Sign(notches) * rowsToScroll));
                if (newFirstRow != currentFirstRow)
                {
                    FirstDisplayedScrollingRowIndex = newFirstRow;
                }
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x020A)
                {
                    ScrollByWheelDelta(unchecked((short)((m.WParam.ToInt64() >> 16) & 0xFFFF)));
                    return;
                }

                base.WndProc(ref m);
            }
        }

        private sealed class ThemedGridScrollBar : Control
        {
            private readonly DataGridView _grid;
            private readonly Color _trackColor;
            private readonly Color _preferredThumbColor;
            private readonly bool _useExactThumbColor;

            public DataGridView Grid => _grid;
            private int _dragOffset = -1;

            public ThemedGridScrollBar(DataGridView grid, Color trackColor, Color preferredThumbColor, bool useExactThumbColor)
            {
                _grid = grid;
                _trackColor = trackColor;
                _preferredThumbColor = preferredThumbColor;
                _useExactThumbColor = useExactThumbColor;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
                _grid.Scroll += GridChanged;
                _grid.DataBindingComplete += GridDataBindingComplete;
                _grid.RowsAdded += GridRowsChanged;
                _grid.RowsRemoved += GridRowsChanged;
                _grid.SizeChanged += GridChanged;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(_trackColor);
                Rectangle thumb = GetThumbBounds();
                Color thumbColor = _useExactThumbColor ? _preferredThumbColor : GetContrastingThumbColor(_trackColor, _preferredThumbColor);
                using (SolidBrush brush = new SolidBrush(thumbColor))
                using (Pen outline = new Pen(GetBrightness(_trackColor) > 127 ? Color.Black : Color.White))
                {
                    e.Graphics.FillRectangle(brush, thumb);
                    e.Graphics.DrawRectangle(outline, thumb.X, thumb.Y, thumb.Width - 1, thumb.Height - 1);
                }
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left || _grid.RowCount == 0)
                {
                    return;
                }

                Rectangle thumb = GetThumbBounds();
                if (thumb.Contains(e.Location))
                {
                    _dragOffset = e.Y - thumb.Y;
                    Capture = true;
                }
                else
                {
                    SetFirstDisplayedRow(e.Y - thumb.Height / 2);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_dragOffset >= 0 && Capture)
                {
                    SetFirstDisplayedRow(e.Y - _dragOffset);
                }
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                _dragOffset = -1;
                Capture = false;
            }

            private Rectangle GetThumbBounds()
            {
                int trackHeight = Math.Max(1, ClientSize.Height - 8);
                int thumbHeight = trackHeight;
                int thumbTop = 4;

                if (_grid.RowCount > 0 && _grid.DisplayedRowCount(false) > 0)
                {
                    int displayedRows = _grid.DisplayedRowCount(false);
                    thumbHeight = Math.Min(trackHeight, Math.Max(24, trackHeight * displayedRows / _grid.RowCount));
                    int maxFirstRow = Math.Max(0, _grid.RowCount - displayedRows);
                    int firstRow = Math.Max(0, _grid.FirstDisplayedScrollingRowIndex);
                    int maxThumbTop = trackHeight - thumbHeight;
                    thumbTop += maxFirstRow == 0 ? 0 : maxThumbTop * Math.Min(firstRow, maxFirstRow) / maxFirstRow;
                }

                return new Rectangle(4, thumbTop, Math.Max(1, ClientSize.Width - 8), thumbHeight);
            }

            private void SetFirstDisplayedRow(int proposedTop)
            {
                if (_grid.RowCount == 0)
                {
                    return;
                }

                int displayedRows = Math.Max(1, _grid.DisplayedRowCount(false));
                int maxFirstRow = Math.Max(0, _grid.RowCount - displayedRows);
                Rectangle thumb = GetThumbBounds();
                int maxThumbTop = Math.Max(0, ClientSize.Height - 8 - thumb.Height);
                int position = Math.Max(0, Math.Min(maxThumbTop, proposedTop - 4));
                if (maxFirstRow > 0 && maxThumbTop > 0)
                {
                    int firstRow = position * maxFirstRow / maxThumbTop;
                    if (firstRow != _grid.FirstDisplayedScrollingRowIndex)
                    {
                        _grid.FirstDisplayedScrollingRowIndex = firstRow;
                    }
                }
                Invalidate();
                Update();
            }

            private static Color GetContrastingThumbColor(Color track, Color preferred)
            {
                if (Math.Abs(GetBrightness(track) - GetBrightness(preferred)) >= 70)
                {
                    return preferred;
                }

                return GetBrightness(track) >= 128 ? Color.Black : Color.White;
            }

            private static int GetBrightness(Color color)
            {
                return (299 * color.R + 587 * color.G + 114 * color.B) / 1000;
            }

            private void GridChanged(object sender, EventArgs e)
            {
                RefreshThumb();
            }

            private void GridDataBindingComplete(object sender, DataGridViewBindingCompleteEventArgs e)
            {
                RefreshThumb();
            }

            private void GridRowsChanged(object sender, DataGridViewRowsAddedEventArgs e)
            {
                RefreshThumb();
            }

            private void GridRowsChanged(object sender, DataGridViewRowsRemovedEventArgs e)
            {
                RefreshThumb();
            }

            private void RefreshThumb()
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    Invalidate();
                    Update();
                }
            }
        }

        private void ConfigureGrid(DataGridView grid)
        {
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            if (_themeSelection != "legacy")
            {
                grid.Margin = Padding.Empty;
                grid.ScrollBars = ScrollBars.None;
                ApplyMusicBeeTheme(grid);
            }
            else
            {
                grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(250, 250, 250);
                grid.GridColor = Color.FromArgb(230, 230, 230);
            }
            grid.CellFormatting += dataGridView_Formatting;
            grid.CellDoubleClick += Grid_CellDoubleClick;
            grid.Columns["URL"].Visible = false;
        }

        private void Grid_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            var grid = (DataGridView)sender;
            var row = grid.Rows[e.RowIndex];

            string url = row.Cells["URL"]?.Value?.ToString();
            if (!string.IsNullOrEmpty(url))
            {
                _mbApi.NowPlayingList_PlayNow(url);
            }
        }

        private void LoadArtistTimeGrid()
        {
            int showSeconds = GetSettingInt("history_time", 30 * 24 * 60 * 60);
            int skipThreshold = GetSettingInt("skip_threshold", 30);
            long minTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - showSeconds;

            try
            {
                    var sql = @"
WITH minid AS (
    SELECT COALESCE(MIN(""ID""), 0) AS ""ID0""
    FROM ""HISTORY"" WHERE ""TIME"" >= @MinTime
),
br AS (
    SELECT h.""ID"", h.""EVENT_TYPE"",
           LAG(h.""EVENT_TYPE"") OVER (ORDER BY h.""ID"") AS ""PEV""
    FROM ""HISTORY"" h WHERE h.""EVENT_TYPE"" IN (1, 16)
),
bnd AS (
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 16
    UNION ALL
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 1 AND COALESCE(""PEV"", 0) <> 16
),
flag AS (
    SELECT h.""ID"", h.""TIME"", h.""PLAY_HEAD"", h.""SPEED"", h.""SAMPLE_RATE"", h.""EVENT_TYPE"",
           h.""PLAYER_STATE"", h.""TRACK_ID"",
           CASE WHEN b.""ID"" IS NOT NULL AND h.""EVENT_TYPE"" = 16
                THEN tr.""URL_ID"" END AS ""ANCHOR_URL"",
           CASE WHEN LEAD(h.""EVENT_TYPE"") OVER w = 16
                THEN LEAD(h.""PLAY_HEAD"") OVER w END AS ""END_PH"",
           SUM(CASE WHEN b.""ID"" IS NOT NULL THEN 1 ELSE 0 END) OVER (ORDER BY h.""ID"") AS ""LISTEN""
    FROM ""HISTORY"" h
    LEFT JOIN bnd b       ON b.""ID""  = h.""ID""
    LEFT JOIN ""TRACKS"" tr ON tr.""ID"" = h.""TRACK_ID""
    WHERE h.""ID"" >= (SELECT ""ID0"" FROM minid)
    WINDOW w AS (ORDER BY h.""ID"")
),
head AS (
    SELECT ""LISTEN"", MIN(""TIME"") AS ""START_TIME"",
           MAX(CASE WHEN ""EVENT_TYPE"" = 1 THEN ""TRACK_ID"" END) AS ""TC_TID"",
           MIN(""ANCHOR_URL"") AS ""ANCHOR_URL"", MAX(""END_PH"") AS ""END_PH""
    FROM flag WHERE ""LISTEN"" > 0 GROUP BY ""LISTEN""
),
inside AS (
    SELECT f.*, LAG(f.""PLAY_HEAD"")    OVER w2 AS ""PH0"",
           LAG(f.""PLAYER_STATE"")      OVER w2 AS ""PS0"",
           CASE WHEN LAG(f.""PLAYER_STATE"") OVER w2 = 3
                THEN (f.""TIME"" - LAG(f.""TIME"") OVER w2) * 1000.0
                     * (100 + COALESCE(LAG(f.""SPEED"")       OVER w2, 0))
                     * (100 + COALESCE(LAG(f.""SAMPLE_RATE"") OVER w2, 0)) / 10000.0
                ELSE 0 END AS ""ADV""
    FROM flag f
    WHERE f.""LISTEN"" > 0 AND f.""EVENT_TYPE"" <> 16
      AND NOT (f.""PLAYER_STATE"" = 7 AND f.""PLAY_HEAD"" = 0)
    WINDOW w2 AS (PARTITION BY f.""LISTEN"" ORDER BY f.""ID"")
),
marked AS (
    SELECT i.*,
           CASE WHEN i.""PH0"" IS NULL THEN 1
                WHEN i.""PLAYER_STATE"" = 6 AND i.""PS0"" = 3 THEN 0
                WHEN i.""PLAY_HEAD"" < i.""PH0"" + i.""ADV"" - 100 THEN 1
                WHEN i.""PLAY_HEAD"" > i.""PH0"" + i.""ADV"" + 100 THEN 1
                ELSE 0 END AS ""IS_NEW""
    FROM inside i
),
seg AS (
    SELECT m.*, SUM(m.""IS_NEW"") OVER (PARTITION BY m.""LISTEN"" ORDER BY m.""ID"") AS ""SEG_NO""
    FROM marked m
),
bounds AS (
    SELECT s.""LISTEN"", s.""SEG_NO"",
           MIN(s.""PLAY_HEAD"") AS ""FROM_POS"", MAX(s.""PLAY_HEAD"") AS ""TO_POS"",
           MAX(s.""SEG_NO"") OVER (PARTITION BY s.""LISTEN"") AS ""MAX_SEG"",
           MAX(s.""END_PH"")  AS ""END_PH""
    FROM seg s GROUP BY s.""LISTEN"", s.""SEG_NO""
),
all_bounds AS (
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"", ""TO_POS"", ""MAX_SEG"", ""END_PH""
    FROM bounds
    UNION ALL
    SELECT h.""LISTEN"", 1, 0, h.""END_PH"", 1, h.""END_PH""
    FROM head h
    WHERE COALESCE(h.""END_PH"", 0) > 0
      AND NOT EXISTS (SELECT 1 FROM bounds b WHERE b.""LISTEN"" = h.""LISTEN"")
),
bounds2 AS (
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"",
           CASE WHEN ""SEG_NO"" = ""MAX_SEG"" AND COALESCE(""END_PH"", 0) > ""TO_POS""
                THEN ""END_PH"" ELSE ""TO_POS"" END AS ""TO_POS""
    FROM all_bounds
),
per_listen AS (
    SELECT ""LISTEN"",
           SUM(CASE WHEN ""TO_POS"" > ""FROM_POS"" THEN ""TO_POS"" - ""FROM_POS"" ELSE 0 END) AS ""PLAYED_MS""
    FROM bounds2 GROUP BY ""LISTEN""
),
resolved AS (
    SELECT h.""LISTEN"", t.""ID"" AS ""TID"",
           ROW_NUMBER() OVER (PARTITION BY h.""LISTEN""
               ORDER BY CASE WHEN h.""END_PH"" > 0 AND t.""LENGTH"" > 0
                             THEN abs(t.""LENGTH"" - h.""END_PH"") ELSE 0 END, t.""ID"") AS ""RN""
    FROM head h
    JOIN ""TRACKS"" t ON t.""URL_ID"" = h.""ANCHOR_URL""
    WHERE h.""TC_TID"" IS NULL
),
listens AS (
    SELECT h.""LISTEN"", h.""START_TIME"",
           COALESCE(a.""Value"", '(neznámý interpret)') AS ""ARTIST"",
           COALESCE(al.""Value"", '(neznámé album)')    AS ""ALBUM"",
           COALESCE(ti.""Value"", '(neznámý název)')    AS ""TRACK"",
           COALESCE(tr.""LENGTH"", 0)                   AS ""LENGTH"",
           COALESCE(p.""PLAYED_MS"", 0)                 AS ""PLAYED_MS"",
           CASE WHEN 100.0 * COALESCE(p.""PLAYED_MS"", 0)
                     >= @SkipThreshold * COALESCE(tr.""LENGTH"", 0) THEN 1 ELSE 0 END AS ""OK"",
           u.""Value""                                  AS ""URL""
    FROM head h
    LEFT JOIN resolved r   ON r.""LISTEN"" = h.""LISTEN"" AND r.""RN"" = 1
    JOIN ""TRACKS"" tr       ON tr.""ID"" = COALESCE(h.""TC_TID"", r.""TID"")
    LEFT JOIN per_listen p ON p.""LISTEN"" = h.""LISTEN""
    LEFT JOIN ""ARTISTS"" a  ON a.""ID"" = tr.""ARTIST_ID""
    LEFT JOIN ""ALBUMS""  al ON al.""ID"" = tr.""ALBUM_ID""
    LEFT JOIN ""TITLES""  ti ON ti.""ID"" = tr.""TITLE_ID""
    LEFT JOIN ""URLS""    u  ON u.""ID""  = tr.""URL_ID""
    WHERE h.""START_TIME"" >= @MinTime
)
SELECT ""ARTIST"",
       ROUND(SUM(""PLAYED_MS"") / 1000.0, 1)                        AS ""PLAYED_TIME"",
       ROUND(100.0 * SUM(""PLAYED_MS"")
             / NULLIF(SUM(""LENGTH""), 0), 1)                       AS ""PLAY_PERCENTAGE"",
       COUNT(*)                                                   AS ""PLAYED"",
       SUM(""OK"")                                                  AS ""SONGS_LISTENED"",
       COUNT(*) - SUM(""OK"")                                       AS ""SONGS_SKIPPED"",
       ROUND(100.0 * (COUNT(*) - SUM(""OK"")) / COUNT(*), 1)        AS ""SKIP_PERCENT"",
       COUNT(DISTINCT ""ALBUM"")                                    AS ""ALBUMS"",
       COUNT(DISTINCT ""ALBUM"" || ' ' || ""TRACK"")                  AS ""SONGS"",
       datetime(MAX(""START_TIME""), 'unixepoch', 'localtime')      AS ""LAST_PLAY"",
       MIN(""URL"")                                                 AS ""URL""
FROM listens
GROUP BY ""ARTIST""
ORDER BY SUM(""PLAYED_MS"") DESC, ""LAST_PLAY"" DESC;
                                ";

                    var table = new DataTable();
                    using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
                    using (var cmd = new SQLiteCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@MinTime", minTime);
                        cmd.Parameters.AddWithValue("@SkipThreshold", skipThreshold);
                        using (var adapter = new SQLiteDataAdapter(cmd))
                        {
                            adapter.Fill(table);
                        }
                    }

                    dataGridView1.AutoGenerateColumns = true;
                    dataGridView1.DataSource = table;
                    ConfigureGrid(dataGridView1);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Error loading history (artist): " + ex.ToString());
                }

        }
        private void LoadTopSongsGrid()
        {
            int showSeconds = GetSettingInt("history_time", 30 * 24 * 60 * 60);
            int skipThreshold = GetSettingInt("skip_threshold", 30);
            long minTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - showSeconds;

            try
            {
                    var sql = @"
WITH minid AS (
    SELECT COALESCE(MIN(""ID""), 0) AS ""ID0""
    FROM ""HISTORY"" WHERE ""TIME"" >= @MinTime
),
br AS (
    SELECT h.""ID"", h.""EVENT_TYPE"",
           LAG(h.""EVENT_TYPE"") OVER (ORDER BY h.""ID"") AS ""PEV""
    FROM ""HISTORY"" h WHERE h.""EVENT_TYPE"" IN (1, 16)
),
bnd AS (
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 16
    UNION ALL
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 1 AND COALESCE(""PEV"", 0) <> 16
),
flag AS (
    SELECT h.""ID"", h.""TIME"", h.""PLAY_HEAD"", h.""SPEED"", h.""SAMPLE_RATE"", h.""EVENT_TYPE"",
           h.""PLAYER_STATE"", h.""TRACK_ID"",
           CASE WHEN b.""ID"" IS NOT NULL AND h.""EVENT_TYPE"" = 16
                THEN tr.""URL_ID"" END AS ""ANCHOR_URL"",
           CASE WHEN LEAD(h.""EVENT_TYPE"") OVER w = 16
                THEN LEAD(h.""PLAY_HEAD"") OVER w END AS ""END_PH"",
           SUM(CASE WHEN b.""ID"" IS NOT NULL THEN 1 ELSE 0 END) OVER (ORDER BY h.""ID"") AS ""LISTEN""
    FROM ""HISTORY"" h
    LEFT JOIN bnd b       ON b.""ID""  = h.""ID""
    LEFT JOIN ""TRACKS"" tr ON tr.""ID"" = h.""TRACK_ID""
    WHERE h.""ID"" >= (SELECT ""ID0"" FROM minid)
    WINDOW w AS (ORDER BY h.""ID"")
),
head AS (
    SELECT ""LISTEN"", MIN(""TIME"") AS ""START_TIME"",
           MAX(CASE WHEN ""EVENT_TYPE"" = 1 THEN ""TRACK_ID"" END) AS ""TC_TID"",
           MIN(""ANCHOR_URL"") AS ""ANCHOR_URL"", MAX(""END_PH"") AS ""END_PH""
    FROM flag WHERE ""LISTEN"" > 0 GROUP BY ""LISTEN""
),
inside AS (
    SELECT f.*, LAG(f.""PLAY_HEAD"")    OVER w2 AS ""PH0"",
           LAG(f.""PLAYER_STATE"")      OVER w2 AS ""PS0"",
           CASE WHEN LAG(f.""PLAYER_STATE"") OVER w2 = 3
                THEN (f.""TIME"" - LAG(f.""TIME"") OVER w2) * 1000.0
                     * (100 + COALESCE(LAG(f.""SPEED"")       OVER w2, 0))
                     * (100 + COALESCE(LAG(f.""SAMPLE_RATE"") OVER w2, 0)) / 10000.0
                ELSE 0 END AS ""ADV""
    FROM flag f
    WHERE f.""LISTEN"" > 0 AND f.""EVENT_TYPE"" <> 16
      AND NOT (f.""PLAYER_STATE"" = 7 AND f.""PLAY_HEAD"" = 0)
    WINDOW w2 AS (PARTITION BY f.""LISTEN"" ORDER BY f.""ID"")
),
marked AS (
    SELECT i.*,
           CASE WHEN i.""PH0"" IS NULL THEN 1
                WHEN i.""PLAYER_STATE"" = 6 AND i.""PS0"" = 3 THEN 0
                WHEN i.""PLAY_HEAD"" < i.""PH0"" + i.""ADV"" - 100 THEN 1
                WHEN i.""PLAY_HEAD"" > i.""PH0"" + i.""ADV"" + 100 THEN 1
                ELSE 0 END AS ""IS_NEW""
    FROM inside i
),
seg AS (
    SELECT m.*, SUM(m.""IS_NEW"") OVER (PARTITION BY m.""LISTEN"" ORDER BY m.""ID"") AS ""SEG_NO""
    FROM marked m
),
bounds AS (
    SELECT s.""LISTEN"", s.""SEG_NO"",
           MIN(s.""PLAY_HEAD"") AS ""FROM_POS"", MAX(s.""PLAY_HEAD"") AS ""TO_POS"",
           MAX(s.""SEG_NO"") OVER (PARTITION BY s.""LISTEN"") AS ""MAX_SEG"",
           MAX(s.""END_PH"")  AS ""END_PH""
    FROM seg s GROUP BY s.""LISTEN"", s.""SEG_NO""
),
all_bounds AS (
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"", ""TO_POS"", ""MAX_SEG"", ""END_PH""
    FROM bounds
    UNION ALL
    SELECT h.""LISTEN"", 1, 0, h.""END_PH"", 1, h.""END_PH""
    FROM head h
    WHERE COALESCE(h.""END_PH"", 0) > 0
      AND NOT EXISTS (SELECT 1 FROM bounds b WHERE b.""LISTEN"" = h.""LISTEN"")
),
bounds2 AS (
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"",
           CASE WHEN ""SEG_NO"" = ""MAX_SEG"" AND COALESCE(""END_PH"", 0) > ""TO_POS""
                THEN ""END_PH"" ELSE ""TO_POS"" END AS ""TO_POS""
    FROM all_bounds
),
per_listen AS (
    SELECT ""LISTEN"",
           SUM(CASE WHEN ""TO_POS"" > ""FROM_POS"" THEN ""TO_POS"" - ""FROM_POS"" ELSE 0 END) AS ""PLAYED_MS""
    FROM bounds2 GROUP BY ""LISTEN""
),
resolved AS (
    SELECT h.""LISTEN"", t.""ID"" AS ""TID"",
           ROW_NUMBER() OVER (PARTITION BY h.""LISTEN""
               ORDER BY CASE WHEN h.""END_PH"" > 0 AND t.""LENGTH"" > 0
                             THEN abs(t.""LENGTH"" - h.""END_PH"") ELSE 0 END, t.""ID"") AS ""RN""
    FROM head h
    JOIN ""TRACKS"" t ON t.""URL_ID"" = h.""ANCHOR_URL""
    WHERE h.""TC_TID"" IS NULL
),
listens AS (
    SELECT h.""LISTEN"", h.""START_TIME"",
           COALESCE(a.""Value"", '(neznámý interpret)') AS ""ARTIST"",
           COALESCE(al.""Value"", '(neznámé album)')    AS ""ALBUM"",
           COALESCE(ti.""Value"", '(neznámý název)')    AS ""TRACK"",
           COALESCE(tr.""LENGTH"", 0)                   AS ""LENGTH"",
           COALESCE(p.""PLAYED_MS"", 0)                 AS ""PLAYED_MS"",
           CASE WHEN 100.0 * COALESCE(p.""PLAYED_MS"", 0)
                     >= @SkipThreshold * COALESCE(tr.""LENGTH"", 0) THEN 1 ELSE 0 END AS ""OK"",
           u.""Value""                                  AS ""URL""
    FROM head h
    LEFT JOIN resolved r   ON r.""LISTEN"" = h.""LISTEN"" AND r.""RN"" = 1
    JOIN ""TRACKS"" tr       ON tr.""ID"" = COALESCE(h.""TC_TID"", r.""TID"")
    LEFT JOIN per_listen p ON p.""LISTEN"" = h.""LISTEN""
    LEFT JOIN ""ARTISTS"" a  ON a.""ID"" = tr.""ARTIST_ID""
    LEFT JOIN ""ALBUMS""  al ON al.""ID"" = tr.""ALBUM_ID""
    LEFT JOIN ""TITLES""  ti ON ti.""ID"" = tr.""TITLE_ID""
    LEFT JOIN ""URLS""    u  ON u.""ID""  = tr.""URL_ID""
    WHERE h.""START_TIME"" >= @MinTime
)
SELECT ""ARTIST"",
       ""ALBUM"",
       ""TRACK"",
       ROUND(SUM(""PLAYED_MS"") / 1000.0, 1)                        AS ""PLAYED_TIME"",
       ROUND(100.0 * SUM(""PLAYED_MS"")
             / NULLIF(SUM(""LENGTH""), 0), 1)                       AS ""PLAY_PERCENTAGE"",
       COUNT(*)                                                   AS ""PLAYED"",
       SUM(""OK"")                                                  AS ""SONGS_LISTENED"",
       COUNT(*) - SUM(""OK"")                                       AS ""SONGS_SKIPPED"",
       ROUND(100.0 * (COUNT(*) - SUM(""OK"")) / COUNT(*), 1)        AS ""SKIP_PERCENT"",
       datetime(MAX(""START_TIME""), 'unixepoch', 'localtime')      AS ""LAST_PLAY"",
       MIN(""URL"")                                                 AS ""URL""
FROM listens
GROUP BY ""ARTIST"", ""ALBUM"", ""TRACK""
ORDER BY SUM(""PLAYED_MS"") DESC, ""LAST_PLAY"" DESC;

                                ";

                    var table = new DataTable();
                using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@MinTime", minTime);
                    cmd.Parameters.AddWithValue("@SkipThreshold", skipThreshold);
                    using (var adapter = new SQLiteDataAdapter(cmd))
                    {
                        adapter.Fill(table);
                    }
                }

                dataGridView2.AutoGenerateColumns = true;
                dataGridView2.DataSource = table;
                ConfigureGrid(dataGridView2);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading history (songs): " + ex.ToString());
            }
        }
        private void LoadHistoryGrid()
        {
            int showSeconds = GetSettingInt("history_time", 30 * 24 * 60 * 60);
            int skipThreshold = GetSettingInt("skip_threshold", 30);
            long minTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - showSeconds;

            try
            {
                string sql = @"
WITH minid AS (                   -- lowest ID that is still inside the window
    SELECT COALESCE(MIN(""ID""), 0) AS ""ID0""
    FROM ""HISTORY"" WHERE ""TIME"" >= @MinTime
),
br AS (                           -- NO time filter here: LAG needs the previous
                                  -- event however far back it is
    SELECT h.""ID"", h.""EVENT_TYPE"",
           LAG(h.""EVENT_TYPE"") OVER (ORDER BY h.""ID"") AS ""PEV""
    FROM ""HISTORY"" h WHERE h.""EVENT_TYPE"" IN (1, 16)
),
bnd AS (                          -- rows that start a listen
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 16
    UNION ALL
    SELECT ""ID"" FROM br WHERE ""EVENT_TYPE"" = 1 AND COALESCE(""PEV"", 0) <> 16
),
flag AS (                         -- tag every row with the listen it belongs to
    SELECT h.""ID"", h.""TIME"", h.""PLAY_HEAD"", h.""SPEED"", h.""SAMPLE_RATE"", h.""EVENT_TYPE"",
           h.""PLAYER_STATE"", h.""TRACK_ID"",
           CASE WHEN b.""ID"" IS NOT NULL AND h.""EVENT_TYPE"" = 16
                THEN tr.""URL_ID"" END AS ""ANCHOR_URL"",
           CASE WHEN LEAD(h.""EVENT_TYPE"") OVER w = 16
                THEN LEAD(h.""PLAY_HEAD"") OVER w END AS ""END_PH"",
           SUM(CASE WHEN b.""ID"" IS NOT NULL THEN 1 ELSE 0 END) OVER (ORDER BY h.""ID"") AS ""LISTEN""
    FROM ""HISTORY"" h
    LEFT JOIN bnd b       ON b.""ID""  = h.""ID""
    LEFT JOIN ""TRACKS"" tr ON tr.""ID"" = h.""TRACK_ID""
    WHERE h.""ID"" >= (SELECT ""ID0"" FROM minid)
    WINDOW w AS (ORDER BY h.""ID"")
),
head AS (                         -- track + start time + end position of the listen
    SELECT ""LISTEN"", MIN(""TIME"") AS ""START_TIME"",
           MAX(CASE WHEN ""EVENT_TYPE"" = 1 THEN ""TRACK_ID"" END) AS ""TC_TID"",
           MIN(""ANCHOR_URL"") AS ""ANCHOR_URL"", MAX(""END_PH"") AS ""END_PH""
    FROM flag WHERE ""LISTEN"" > 0 GROUP BY ""LISTEN""
),
inside AS (                       -- previous row inside the same listen
    SELECT f.*, LAG(f.""PLAY_HEAD"")    OVER w2 AS ""PH0"",
           LAG(f.""PLAYER_STATE"")      OVER w2 AS ""PS0"",
           CASE WHEN LAG(f.""PLAYER_STATE"") OVER w2 = 3
                THEN (f.""TIME"" - LAG(f.""TIME"") OVER w2) * 1000.0
                     * (100 + COALESCE(LAG(f.""SPEED"")       OVER w2, 0))
                     * (100 + COALESCE(LAG(f.""SAMPLE_RATE"") OVER w2, 0)) / 10000.0
                ELSE 0 END AS ""ADV""
    FROM flag f
    WHERE f.""LISTEN"" > 0 AND f.""EVENT_TYPE"" <> 16
      AND NOT (f.""PLAYER_STATE"" = 7 AND f.""PLAY_HEAD"" = 0)
    WINDOW w2 AS (PARTITION BY f.""LISTEN"" ORDER BY f.""ID"")
),
marked AS (
    SELECT i.*,
           CASE WHEN i.""PH0"" IS NULL THEN 1
                WHEN i.""PLAYER_STATE"" = 6 AND i.""PS0"" = 3 THEN 0
                WHEN i.""PLAY_HEAD"" < i.""PH0"" + i.""ADV"" - 100 THEN 1
                WHEN i.""PLAY_HEAD"" > i.""PH0"" + i.""ADV"" + 100 THEN 1
                ELSE 0 END AS ""IS_NEW""
    FROM inside i
),
seg AS (
    SELECT m.*, SUM(m.""IS_NEW"") OVER (PARTITION BY m.""LISTEN"" ORDER BY m.""ID"") AS ""SEG_NO""
    FROM marked m
),
bounds AS (
    SELECT s.""LISTEN"", s.""SEG_NO"",
           MIN(s.""PLAY_HEAD"") AS ""FROM_POS"", MAX(s.""PLAY_HEAD"") AS ""TO_POS"",
           MAX(s.""SEG_NO"") OVER (PARTITION BY s.""LISTEN"") AS ""MAX_SEG"",
           MAX(s.""END_PH"")  AS ""END_PH""
    FROM seg s GROUP BY s.""LISTEN"", s.""SEG_NO""
),
all_bounds AS (                   -- + listens with no row between their boundaries
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"", ""TO_POS"", ""MAX_SEG"", ""END_PH""
    FROM bounds
    UNION ALL
    SELECT h.""LISTEN"", 1, 0, h.""END_PH"", 1, h.""END_PH""
    FROM head h
    WHERE COALESCE(h.""END_PH"", 0) > 0
      AND NOT EXISTS (SELECT 1 FROM bounds b WHERE b.""LISTEN"" = h.""LISTEN"")
),
bounds2 AS (                      -- last segment ends at the next TrackChanging's playhead
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"",
           CASE WHEN ""SEG_NO"" = ""MAX_SEG"" AND COALESCE(""END_PH"", 0) > ""TO_POS""
                THEN ""END_PH"" ELSE ""TO_POS"" END AS ""TO_POS""
    FROM all_bounds
),
per_listen AS (
    SELECT ""LISTEN"",
           SUM(CASE WHEN ""TO_POS"" > ""FROM_POS"" THEN ""TO_POS"" - ""FROM_POS"" ELSE 0 END) AS ""PLAYED_MS""
    FROM bounds2 GROUP BY ""LISTEN""
),
resolved AS (                     -- listens whose TrackChanged row was never saved
    SELECT h.""LISTEN"", t.""ID"" AS ""TID"",
           ROW_NUMBER() OVER (PARTITION BY h.""LISTEN""
               ORDER BY CASE WHEN h.""END_PH"" > 0 AND t.""LENGTH"" > 0
                             THEN abs(t.""LENGTH"" - h.""END_PH"") ELSE 0 END, t.""ID"") AS ""RN""
    FROM head h
    JOIN ""TRACKS"" t ON t.""URL_ID"" = h.""ANCHOR_URL""
    WHERE h.""TC_TID"" IS NULL
)
SELECT datetime(h.""START_TIME"", 'unixepoch', 'localtime')   AS ""TIME"",
       COALESCE(a.""Value"", '(neznámý interpret)')           AS ""ARTIST"",
       COALESCE(al.""Value"", '(neznámé album)')              AS ""ALBUM"",
       COALESCE(ti.""Value"", '(neznámý název)')              AS ""TRACK"",
       ROUND(COALESCE(p.""PLAYED_MS"", 0) / 1000.0, 1)        AS ""PLAYED_TIME"",
       ROUND(100.0 * COALESCE(p.""PLAYED_MS"", 0)
             / NULLIF(tr.""LENGTH"", 0), 1)                   AS ""PLAY_PERCENTAGE"",
       CASE WHEN 100.0 * COALESCE(p.""PLAYED_MS"", 0)
                 >= @SkipThreshold * COALESCE(tr.""LENGTH"", 0)
            THEN 'Listened' ELSE 'Skipped' END              AS ""STATUS"",
       u.""Value""                                            AS ""URL""
FROM head h
LEFT JOIN resolved r   ON r.""LISTEN"" = h.""LISTEN"" AND r.""RN"" = 1
JOIN ""TRACKS"" tr       ON tr.""ID"" = COALESCE(h.""TC_TID"", r.""TID"")
LEFT JOIN per_listen p ON p.""LISTEN"" = h.""LISTEN""
LEFT JOIN ""ARTISTS"" a  ON a.""ID"" = tr.""ARTIST_ID""
LEFT JOIN ""ALBUMS""  al ON al.""ID"" = tr.""ALBUM_ID""
LEFT JOIN ""TITLES""  ti ON ti.""ID"" = tr.""TITLE_ID""
LEFT JOIN ""URLS""    u  ON u.""ID""  = tr.""URL_ID""
WHERE h.""START_TIME"" >= @MinTime
ORDER BY h.""START_TIME"" DESC, h.""LISTEN"" DESC;
";

                var table = new DataTable();
                using (var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;"))
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@MinTime", minTime);
                    cmd.Parameters.AddWithValue("@SkipThreshold", skipThreshold);
                    using (var adapter = new SQLiteDataAdapter(cmd))
                    {
                        adapter.Fill(table);
                    }
                }
                dataGridView3.AutoGenerateColumns = true;
                dataGridView3.DataSource = table;
                ConfigureGrid(dataGridView3);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading history (full): " + ex.ToString());
            }
        }

        private void HistoryTabControl_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (historyTabControl.SelectedTab == tabPage1)
            {
                LoadArtistTimeGrid();
            }
            if (historyTabControl.SelectedTab == tabPage2)
            {
                LoadTopSongsGrid();

            }
            if (historyTabControl.SelectedTab == tabPage3)
            {
                LoadHistoryGrid();
            }
        }

        private void dataGridView2_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }

        private void tabPage1_Click(object sender, EventArgs e)
        {

        }

        private void dataGridView1_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }

        private void tabPage2_Click(object sender, EventArgs e)
        {

        }

        private void tabPage3_Click(object sender, EventArgs e)
        {

        }

        private void dataGridView3_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {

        }
        private void dataGridView_Formatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null || e.Value == DBNull.Value) return;

            string columnName = ((DataGridView)sender).Columns[e.ColumnIndex].Name;

            if (columnName == "PLAY_PERCENTAGE" || columnName == "SKIP_PERCENT")
            {
                if (double.TryParse(e.Value.ToString(), out double percent))
                {
                    e.Value = $"{percent:F1} %";
                    e.FormattingApplied = true;
                }
            }
            else if (columnName == "PLAYED_TIME")
            {
                if (double.TryParse(e.Value.ToString(), out double totalSeconds))
                {
                    int seconds = (int)totalSeconds;
                    int days = seconds / 86400;
                    int remainder = seconds % 86400;

                    TimeSpan ts = TimeSpan.FromSeconds(remainder);
                    string timePart = ts.ToString(@"hh\:mm\:ss");
                    e.Value = days > 0 ? $"{days} d, {timePart}" : timePart;
                    e.FormattingApplied = true;
                }
            }
        }
    }
}
