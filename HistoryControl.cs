using System;
using System.Data;
using System.Data.SQLite;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    public partial class HistoryControl : UserControl
    {
        private readonly string _dbPath;
        private readonly Plugin.MusicBeeApiInterface _mbApi;

        public HistoryControl(string dbPath, Plugin.MusicBeeApiInterface mbApi)
        {
            InitializeComponent();
            _dbPath = dbPath;
            _mbApi = mbApi;

            Dock = DockStyle.Fill;
            AutoSize = false;

            Load += HistoryControl_Load;
        }

        private void HistoryControl_Load(object sender, EventArgs e)
        {
            LoadArtistTimeGrid();
            LoadHistoryGrid();
            LoadTopSongsGrid();
        }

        private int GetSettingInt(string id, int defaultValue)
        {
            using (SQLiteCommand cmd = new SQLiteCommand("SELECT VALUE FROM SETTINGS WHERE ID=@id", new SQLiteConnection($"Data Source={_dbPath};Version=3;")))
            {
                cmd.Parameters.AddWithValue("@id", id);
                cmd.Connection.Open();
                var result = cmd.ExecuteScalar();
                if (result != null && int.TryParse(result.ToString(), out int value))
                {
                    return value;
                }
            }
            return defaultValue;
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
            grid.AlternatingRowsDefaultCellStyle.BackColor = System.Drawing.Color.FromArgb(250, 250, 250);
            grid.GridColor = System.Drawing.Color.FromArgb(230, 230, 230);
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
