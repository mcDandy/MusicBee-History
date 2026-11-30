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
                    var sql = @"WITH BASE_HISTORY AS (
                                    SELECT
                                        h.ID, h.TIME, h.PLAY_HEAD, h.EVENT_TYPE, h.PLAYER_STATE,
                                        ((100.0 + h.SPEED) / 100.0) AS SPEED_MULT,
                                        ((100.0 + h.SAMPLE_RATE) / 100.0) AS SAMPLE_RATE_MULT,
                                        tr.TITLE_ID, tr.ARTIST_ID, tr.ALBUM_ID, tr.GENRE_ID, tr.LENGTH, tr.URL_ID,
                                        LAG(tr.TITLE_ID) OVER (ORDER BY h.ID) AS PREV_TITLE_ID,
                                        LAG(tr.ARTIST_ID) OVER (ORDER BY h.ID) AS PREV_ARTIST_ID,
                                        LAG(tr.ALBUM_ID) OVER (ORDER BY h.ID) AS PREV_ALBUM_ID,
                                        LAG(h.EVENT_TYPE) OVER (ORDER BY h.ID) AS PREV_EVENT_TYPE,
                                        LAG(h.PLAY_HEAD) OVER (ORDER BY h.ID) AS PREV_PLAY_HEAD,
                                        LAG(h.TIME) OVER (ORDER BY h.ID) AS PREV_TIME
                                    FROM HISTORY h
                                    LEFT JOIN TRACKS tr ON tr.ID = h.TRACK_ID
                                    WHERE h.EVENT_TYPE <> 16
                                      AND (h.EVENT_TYPE IN (0, 1, 2, 17, 48) OR h.PLAYER_STATE = 3)
                                      AND h.TIME > @MinTime
                                ),
                                SESSIONS AS (
                                    SELECT *,
                                        SUM(CASE
                                            WHEN PREV_EVENT_TYPE IS NULL THEN 1
                                            WHEN EVENT_TYPE = 1 THEN 1
                                            WHEN PREV_TITLE_ID IS NOT NULL AND TITLE_ID IS NOT NULL AND (
                                                 TITLE_ID  IS NOT PREV_TITLE_ID OR
                                                 ARTIST_ID IS NOT PREV_ARTIST_ID OR
                                                 ALBUM_ID  IS NOT PREV_ALBUM_ID) THEN 1
                                            ELSE 0
                                        END) OVER (ORDER BY ID ROWS UNBOUNDED PRECEDING) AS SESSION_ID
                                    FROM BASE_HISTORY
                                ),
                                ORDERED_SESSIONS AS (
                                    SELECT *,
                                        LAG(SESSION_ID) OVER (ORDER BY ID) AS PREV_SESSION_ID
                                    FROM SESSIONS
                                ),
                                CLEANED_DELTAS AS (
                                    SELECT
                                        SESSION_ID, TITLE_ID, ARTIST_ID, ALBUM_ID, TIME, SPEED_MULT, SAMPLE_RATE_MULT, LENGTH, URL_ID,
                                        CASE
                                            WHEN PREV_SESSION_ID IS NOT SESSION_ID THEN 0
                                            WHEN TITLE_ID IS NULL THEN 0
                                            WHEN PREV_EVENT_TYPE IN (0, 17) THEN 0
                                            WHEN PREV_PLAY_HEAD IS NULL OR PLAY_HEAD < PREV_PLAY_HEAD THEN 0
                                            WHEN (PLAY_HEAD - PREV_PLAY_HEAD) > ((TIME - PREV_TIME) * 3000.0 * MAX(1.0, SPEED_MULT) * MAX(1.0, SAMPLE_RATE_MULT)) THEN 0
                                            ELSE (PLAY_HEAD - PREV_PLAY_HEAD)
                                        END AS DELTA_POS_MS
                                    FROM ORDERED_SESSIONS
                                ),
                                AGGREGATED_PER_SESSION AS (
                                    SELECT
                                        SESSION_ID, ARTIST_ID,
                                        (SELECT cd.URL_ID
                                         FROM CLEANED_DELTAS cd
                                         WHERE cd.SESSION_ID = CLEANED_DELTAS.SESSION_ID
                                           AND cd.ARTIST_ID IS CLEANED_DELTAS.ARTIST_ID
                                           AND cd.URL_ID IS NOT NULL
                                         ORDER BY cd.TIME DESC
                                         LIMIT 1) AS URL_ID,
                                        SUM(DELTA_POS_MS / (SPEED_MULT * SAMPLE_RATE_MULT)) / 1000.0 AS SessionRealtimeSec,
                                        CASE
                                            WHEN MAX(LENGTH) > 0
                                            THEN (SUM(DELTA_POS_MS) / CAST(MAX(LENGTH) AS REAL)) * 100.0
                                            ELSE 0
                                        END AS SessionPercentage,
                                        MAX(TIME) AS MaxSessionTime
                                    FROM CLEANED_DELTAS
                                    GROUP BY SESSION_ID, ARTIST_ID
                                    HAVING SUM(DELTA_POS_MS) > 0
                                ),
                                FINAL_SUMS AS (
                                    SELECT
                                        ARTIST_ID,
                                        SUM(SessionRealtimeSec) AS TotalRealtimeSec,
                                        AVG(SessionPercentage) AS AvgPlayPercentage,
                                        MAX(MaxSessionTime) AS LastPlayTime,
                                        COUNT(*) AS TotalSessions,
                                        (SELECT ap.URL_ID
                                         FROM AGGREGATED_PER_SESSION ap
                                         WHERE ap.ARTIST_ID IS AGGREGATED_PER_SESSION.ARTIST_ID
                                           AND ap.URL_ID IS NOT NULL
                                         ORDER BY ap.MaxSessionTime DESC
                                         LIMIT 1) AS URL_ID,
                                        SUM(CASE WHEN SessionPercentage >= @SkipThreshold THEN 1 ELSE 0 END) AS SongsListened,
                                        SUM(CASE WHEN SessionPercentage < @SkipThreshold THEN 1 ELSE 0 END) AS SongsSkipped
                                    FROM AGGREGATED_PER_SESSION
                                    GROUP BY ARTIST_ID
                                )
                                SELECT
                                    a.VALUE AS ARTIST,
                                    TotalRealtimeSec AS PLAYED_TIME,
                                    AvgPlayPercentage AS PLAY_PERCENTAGE,
                                    TotalSessions AS PLAYED,
                                    SongsListened AS SONGS_LISTENED,
                                    SongsSkipped AS SONGS_SKIPPED,
                                    CAST(SongsSkipped AS REAL) * 100.0 / NULLIF(TotalSessions, 0) AS SKIP_PERCENT,
                                    datetime(LastPlayTime, 'unixepoch', 'localtime') AS LAST_PLAY,
                                    u.VALUE AS URL
                                FROM FINAL_SUMS f
                                LEFT JOIN ARTISTS a ON a.ID = f.ARTIST_ID
                                LEFT JOIN URLS u ON u.ID = f.URL_ID
                                ORDER BY TotalRealtimeSec DESC;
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
                    var sql = @"WITH BASE_HISTORY AS (
                                    SELECT
                                        h.ID, h.TIME, h.PLAY_HEAD, h.EVENT_TYPE, h.PLAYER_STATE,
                                        ((100.0 + h.SPEED) / 100.0) AS SPEED_MULT,
                                        ((100.0 + h.SAMPLE_RATE) / 100.0) AS SAMPLE_RATE_MULT,
                                        tr.TITLE_ID, tr.ARTIST_ID, tr.ALBUM_ID, tr.GENRE_ID, tr.LENGTH, tr.URL_ID,
                                        LAG(tr.TITLE_ID) OVER (ORDER BY h.ID) AS PREV_TITLE_ID,
                                        LAG(tr.ARTIST_ID) OVER (ORDER BY h.ID) AS PREV_ARTIST_ID,
                                        LAG(tr.ALBUM_ID) OVER (ORDER BY h.ID) AS PREV_ALBUM_ID,
                                        LAG(h.EVENT_TYPE) OVER (ORDER BY h.ID) AS PREV_EVENT_TYPE,
                                        LAG(h.PLAY_HEAD) OVER (ORDER BY h.ID) AS PREV_PLAY_HEAD,
                                        LAG(h.TIME) OVER (ORDER BY h.ID) AS PREV_TIME
                                    FROM HISTORY h
                                    LEFT JOIN TRACKS tr ON tr.ID = h.TRACK_ID
                                    WHERE h.EVENT_TYPE <> 16
                                      AND (h.EVENT_TYPE IN (0, 1, 2, 17, 48) OR h.PLAYER_STATE = 3)
                                      AND h.TIME > @MinTime
                                ),
                                SESSIONS AS (
                                    SELECT *,
                                        SUM(CASE
                                            WHEN PREV_EVENT_TYPE IS NULL THEN 1
                                            WHEN EVENT_TYPE = 1 THEN 1
                                            WHEN PREV_TITLE_ID IS NOT NULL AND TITLE_ID IS NOT NULL AND (
                                                 TITLE_ID  IS NOT PREV_TITLE_ID OR
                                                 ARTIST_ID IS NOT PREV_ARTIST_ID OR
                                                 ALBUM_ID  IS NOT PREV_ALBUM_ID) THEN 1
                                            ELSE 0
                                        END) OVER (ORDER BY ID ROWS UNBOUNDED PRECEDING) AS SESSION_ID
                                    FROM BASE_HISTORY
                                ),
                                ORDERED_SESSIONS AS (
                                    SELECT *,
                                        LAG(SESSION_ID) OVER (ORDER BY ID) AS PREV_SESSION_ID
                                    FROM SESSIONS
                                ),
                                CLEANED_DELTAS AS (
                                    SELECT
                                        SESSION_ID, TITLE_ID, ARTIST_ID, ALBUM_ID, TIME, SPEED_MULT, SAMPLE_RATE_MULT, LENGTH, URL_ID,
                                        CASE
                                            WHEN PREV_SESSION_ID IS NOT SESSION_ID THEN 0
                                            WHEN TITLE_ID IS NULL THEN 0
                                            WHEN PREV_EVENT_TYPE IN (0, 17) THEN 0
                                            WHEN PREV_PLAY_HEAD IS NULL OR PLAY_HEAD < PREV_PLAY_HEAD THEN 0
                                            WHEN (PLAY_HEAD - PREV_PLAY_HEAD) > ((TIME - PREV_TIME) * 3000.0 * MAX(1.0, SPEED_MULT) * MAX(1.0, SAMPLE_RATE_MULT)) THEN 0
                                            ELSE (PLAY_HEAD - PREV_PLAY_HEAD)
                                        END AS DELTA_POS_MS
                                    FROM ORDERED_SESSIONS
                                ),
                                AGGREGATED_PER_SESSION AS (
                                    SELECT
                                        SESSION_ID, TITLE_ID, ARTIST_ID, ALBUM_ID,
                                        (SELECT cd.URL_ID
                                         FROM CLEANED_DELTAS cd
                                         WHERE cd.SESSION_ID = CLEANED_DELTAS.SESSION_ID
                                           AND cd.TITLE_ID IS CLEANED_DELTAS.TITLE_ID
                                           AND cd.ARTIST_ID IS CLEANED_DELTAS.ARTIST_ID
                                           AND cd.ALBUM_ID IS CLEANED_DELTAS.ALBUM_ID
                                           AND cd.URL_ID IS NOT NULL
                                         ORDER BY cd.TIME DESC
                                         LIMIT 1) AS URL_ID,
                                        SUM(DELTA_POS_MS / (SPEED_MULT * SAMPLE_RATE_MULT)) / 1000.0 AS SessionRealtimeSec,
                                        CASE
                                            WHEN MAX(LENGTH) > 0
                                            THEN (SUM(DELTA_POS_MS) / CAST(MAX(LENGTH) AS REAL)) * 100.0
                                            ELSE 0
                                        END AS SessionPercentage,
                                        MAX(TIME) AS MaxSessionTime
                                    FROM CLEANED_DELTAS
                                    GROUP BY SESSION_ID, TITLE_ID, ARTIST_ID, ALBUM_ID
                                    HAVING SUM(DELTA_POS_MS) > 0
                                ),
                                FINAL_SUMS AS (
                                    SELECT
                                        TITLE_ID, ARTIST_ID, ALBUM_ID,
                                        SUM(SessionRealtimeSec) AS TotalRealtimeSec,
                                        AVG(SessionPercentage) AS AvgPlayPercentage,
                                        MAX(MaxSessionTime) AS LastPlayTime,
                                        COUNT(*) AS TotalSessions,
                                        SUM(CASE WHEN SessionPercentage >= @SkipThreshold THEN 1 ELSE 0 END) AS SongsListened,
                                        SUM(CASE WHEN SessionPercentage < @SkipThreshold THEN 1 ELSE 0 END) AS SongsSkipped,
                                        (SELECT ap.URL_ID
                                         FROM AGGREGATED_PER_SESSION ap
                                         WHERE ap.TITLE_ID IS AGGREGATED_PER_SESSION.TITLE_ID
                                           AND ap.ARTIST_ID IS AGGREGATED_PER_SESSION.ARTIST_ID
                                           AND ap.ALBUM_ID IS AGGREGATED_PER_SESSION.ALBUM_ID
                                           AND ap.URL_ID IS NOT NULL
                                         ORDER BY ap.MaxSessionTime DESC
                                         LIMIT 1) AS URL_ID
                                    FROM AGGREGATED_PER_SESSION
                                    GROUP BY TITLE_ID, ARTIST_ID, ALBUM_ID
                                )
                                SELECT
                                    a.VALUE AS ARTIST,
                                    al.VALUE AS ALBUM,
                                    ti.VALUE AS TRACK,
                                    TotalRealtimeSec AS PLAYED_TIME,
                                    AvgPlayPercentage AS PLAY_PERCENTAGE,
                                    TotalSessions AS PLAYED,
                                    SongsListened AS SONGS_LISTENED,
                                    SongsSkipped AS SONGS_SKIPPED,
                                    CAST(SongsSkipped AS REAL) * 100.0 / NULLIF(TotalSessions, 0) AS SKIP_PERCENT,
                                    datetime(LastPlayTime, 'unixepoch', 'localtime') AS LAST_PLAY,
                                    u.VALUE AS URL
                                FROM FINAL_SUMS f
                                    LEFT JOIN ARTISTS a ON a.ID = f.ARTIST_ID
                                    LEFT JOIN ALBUMS al ON al.ID = f.ALBUM_ID
                                    LEFT JOIN TITLES ti ON ti.ID = f.TITLE_ID
                                    LEFT JOIN URLS u ON u.ID = f.URL_ID
                                ORDER BY TotalRealtimeSec DESC;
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
WITH br AS (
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
                THEN tr.""URL_ID"" END AS ""ANCHOR_URL"",      -- URL of the track starting here
           CASE WHEN LEAD(h.""EVENT_TYPE"") OVER w = 16
                THEN LEAD(h.""PLAY_HEAD"") OVER w END AS ""END_PH"",  -- where it ended
           SUM(CASE WHEN b.""ID"" IS NOT NULL THEN 1 ELSE 0 END) OVER (ORDER BY h.""ID"") AS ""LISTEN""
    FROM ""HISTORY"" h
    LEFT JOIN bnd b       ON b.""ID""  = h.""ID""
    LEFT JOIN ""TRACKS"" tr ON tr.""ID"" = h.""TRACK_ID""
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
           CASE WHEN LAG(f.""PLAYER_STATE"") OVER w2 = 3     -- it played through the gap
                THEN (f.""TIME"" - LAG(f.""TIME"") OVER w2) * 1000.0
                     * (100 + COALESCE(LAG(f.""SPEED"")       OVER w2, 0))
                     * (100 + COALESCE(LAG(f.""SAMPLE_RATE"") OVER w2, 0)) / 10000.0
                ELSE 0 END AS ""ADV""                        -- ms expected to advance
    FROM flag f
    WHERE f.""LISTEN"" > 0 AND f.""EVENT_TYPE"" <> 16
      AND NOT (f.""PLAYER_STATE"" = 7 AND f.""PLAY_HEAD"" = 0)
    WINDOW w2 AS (PARTITION BY f.""LISTEN"" ORDER BY f.""ID"")
),
marked AS (
    SELECT i.*,
           CASE WHEN i.""PH0"" IS NULL THEN 1
                WHEN i.""PLAYER_STATE"" = 6 AND i.""PS0"" = 3 THEN 0              -- pause row: lag, not a jump
                WHEN i.""PLAY_HEAD"" < i.""PH0"" + i.""ADV"" - 100 THEN 1           -- seek back
                WHEN i.""PLAY_HEAD"" > i.""PH0"" + i.""ADV"" + 100 THEN 1           -- skip forward
                ELSE 0 END AS ""IS_NEW"",
           CASE WHEN i.""PH0"" IS NOT NULL
                     AND NOT (i.""PLAYER_STATE"" = 6 AND i.""PS0"" = 3)
                     AND i.""PLAY_HEAD"" > i.""PH0"" + i.""ADV"" + 100
                THEN i.""PLAY_HEAD"" - i.""PH0"" - i.""ADV"" ELSE 0 END AS ""SKIPPED""
    FROM inside i
),
seg AS (
    SELECT m.*, SUM(m.""IS_NEW"") OVER (PARTITION BY m.""LISTEN"" ORDER BY m.""ID"") AS ""SEG_NO""
    FROM marked m
),
bounds AS (                       -- one continuous segment
    SELECT s.""LISTEN"", s.""SEG_NO"",
           MIN(s.""PLAY_HEAD"") AS ""FROM_POS"", MAX(s.""PLAY_HEAD"") AS ""TO_POS"",
           MAX(s.""SKIPPED"")   AS ""SKIP_MS"",
           MAX(s.""SEG_NO"") OVER (PARTITION BY s.""LISTEN"") AS ""MAX_SEG"",
           MAX(s.""END_PH"")  AS ""END_PH""
    FROM seg s GROUP BY s.""LISTEN"", s.""SEG_NO""
),
all_bounds AS (                   -- + listens that have no row between their boundaries
    SELECT ""LISTEN"", ""SEG_NO"", ""FROM_POS"", ""TO_POS"", ""SKIP_MS"", ""MAX_SEG"", ""END_PH""
    FROM bounds
    UNION ALL
    SELECT h.""LISTEN"", 1, 0, h.""END_PH"", 0, 1, h.""END_PH""
    FROM head h
    WHERE COALESCE(h.""END_PH"", 0) > 0
      AND NOT EXISTS (SELECT 1 FROM bounds b WHERE b.""LISTEN"" = h.""LISTEN"")
),
bounds2 AS (                      -- the last segment ends at the next TrackChanging's playhead
    SELECT ""LISTEN"", ""SEG_NO"", ""SKIP_MS"", ""FROM_POS"",
           CASE WHEN ""SEG_NO"" = ""MAX_SEG"" AND COALESCE(""END_PH"", 0) > ""TO_POS""
                THEN ""END_PH"" ELSE ""TO_POS"" END AS ""TO_POS""
    FROM all_bounds
),
cov AS (                          -- how much of each segment is not already covered
    SELECT b.*, MAX(b.""TO_POS"") OVER (PARTITION BY b.""LISTEN"" ORDER BY b.""FROM_POS""
                                      ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING) AS ""PREV_MAX""
    FROM bounds2 b
),
per_listen AS (
    SELECT ""LISTEN"",
           SUM(CASE WHEN ""TO_POS"" > ""FROM_POS"" THEN ""TO_POS"" - ""FROM_POS"" ELSE 0 END) AS ""PLAYED_MS"",
           SUM(MAX(0, ""TO_POS"" - MAX(""FROM_POS"", COALESCE(""PREV_MAX"", -1))))          AS ""COVERED_MS"",
           COUNT(*)                                       AS ""SEGMENTS"",
           SUM(CASE WHEN ""SKIP_MS"" > 0 THEN 1 ELSE 0 END) AS ""SKIPS"",
           SUM(""SKIP_MS"")                                 AS ""SKIPPED_MS""
    FROM cov GROUP BY ""LISTEN""
),
resolved AS (                     -- only for listens whose TrackChanged row was never saved
    SELECT h.""LISTEN"", t.""ID"" AS ""TID"",
           ROW_NUMBER() OVER (PARTITION BY h.""LISTEN""
               ORDER BY CASE WHEN h.""END_PH"" > 0 AND t.""LENGTH"" > 0
                             THEN abs(t.""LENGTH"" - h.""END_PH"") ELSE 0 END, t.""ID"") AS ""RN""
    FROM head h
    JOIN ""TRACKS"" t ON t.""URL_ID"" = h.""ANCHOR_URL""
    WHERE h.""TC_TID"" IS NULL
)
SELECT datetime(h.""START_TIME"", 'unixepoch', 'localtime')   AS ""TIME"",
       a.""Value""                                            AS ""ARTIST"",
       al.""Value""                                           AS ""ALBUM"",
       ti.""Value""                                           AS ""TRACK"",
       time(COALESCE(p.""PLAYED_MS"", 0) / 1000, 'unixepoch') AS ""PLAYED_TIME"",
       ROUND(100.0 * COALESCE(p.""PLAYED_MS"", 0)
             / NULLIF(tr.""LENGTH"", 0), 1)                   AS ""PLAY_PERCENTAGE"",
       CASE WHEN 100.0 * COALESCE(p.""PLAYED_MS"", 0)
                 >= 30.0 * COALESCE(tr.""LENGTH"", 0)
            THEN 'Listened' ELSE 'Skipped' END              AS ""LISTENED/SKIPPED"",
       u.""Value""                                            AS ""URL"",
       ROUND(100.0 * COALESCE(p.""COVERED_MS"", 0)
             / NULLIF(tr.""LENGTH"", 0), 1)                   AS ""COVERED_PERCENTAGE"",
       COALESCE(p.""SEGMENTS"", 0)                            AS ""SEGMENTS"",
       COALESCE(p.""SKIPS"", 0)                               AS ""SKIPS"",
       time(COALESCE(p.""SKIPPED_MS"", 0) / 1000, 'unixepoch') AS ""SKIPPED""
FROM head h
LEFT JOIN resolved r ON r.""LISTEN"" = h.""LISTEN"" AND r.""RN"" = 1
JOIN ""TRACKS"" tr     ON tr.""ID"" = COALESCE(h.""TC_TID"", r.""TID"")
LEFT JOIN per_listen p ON p.""LISTEN"" = h.""LISTEN""
LEFT JOIN ""ARTISTS"" a  ON a.""ID""  = tr.""ARTIST_ID""
LEFT JOIN ""ALBUMS""  al ON al.""ID""  = tr.""ALBUM_ID""
LEFT JOIN ""TITLES""  ti ON ti.""ID""  = tr.""TITLE_ID""
LEFT JOIN ""URLS""    u  ON u.""ID""  = tr.""URL_ID""
ORDER BY h.""START_TIME"" DESC, h.""LISTEN"" DESC;";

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
