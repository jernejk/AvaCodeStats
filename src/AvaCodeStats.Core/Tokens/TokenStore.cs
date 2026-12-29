using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace AvaCodeStats.Core.Tokens;

/// <summary>
/// Keeps token events copied out of tool logs, so history survives the tools cleaning up their own logs,
/// and remembers how far each log file has been read (or how each database looked) so every scan only parses what's new.
/// </summary>
public sealed class TokenStore
{
    private readonly string _connectionString;
    private readonly string _rangeConnectionString;
    private long _revision;

    /// <summary>Changes whenever events are written, so a reader can tell whether what it read is still current.</summary>
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>Largest slice of a log read into memory at once by <see cref="ScanAppended"/>.</summary>
    public int ScanChunkBytes { get; init; } = 4 * 1024 * 1024;

    public TokenStore(string databasePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString();
        _rangeConnectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS token_events (
                source TEXT NOT NULL, event_id TEXT NOT NULL, ts_utc TEXT NOT NULL, session_id TEXT NOT NULL,
                model TEXT NOT NULL, input INTEGER NOT NULL, cache_read INTEGER NOT NULL,
                cache_write_5m INTEGER NOT NULL, cache_write_1h INTEGER NOT NULL, output INTEGER NOT NULL,
                speed TEXT NOT NULL,
                PRIMARY KEY (source, event_id));
            CREATE INDEX IF NOT EXISTS ix_token_events_ts ON token_events (ts_utc);
            CREATE INDEX IF NOT EXISTS ix_token_events_source_ts ON token_events (source, ts_utc);
            CREATE TABLE IF NOT EXISTS scan_state (
                path TEXT PRIMARY KEY, offset INTEGER NOT NULL, context TEXT);
            CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open() => Open(_connectionString);

    /// <summary>
    /// For reading a whole range: its rows come through the source index, so every source walks the same pages again,
    /// and SQLite's 2 MB default cache reads most of them from the file each time. Not pooled, so the larger cache is
    /// freed with the connection.
    /// </summary>
    private SqliteConnection OpenForRange() => Open(_rangeConnectionString, "PRAGMA cache_size = -16384;");

    private static SqliteConnection Open(string connectionString, string pragmas = "")
    {
        var c = new SqliteConnection(connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA busy_timeout = 5000;" + pragmas; // the UI reads while a poll writes
        cmd.ExecuteNonQuery();
        return c;
    }

    private const string KeepLarger = """
        input = MAX(input, excluded.input), cache_read = MAX(cache_read, excluded.cache_read),
        cache_write_5m = MAX(cache_write_5m, excluded.cache_write_5m),
        cache_write_1h = MAX(cache_write_1h, excluded.cache_write_1h),
        output = MAX(output, excluded.output)
        """;

    /// <summary>Inserts events; a repeated event keeps the larger counts (logs repeat a message while it streams).</summary>
    public void Upsert(IReadOnlyCollection<TokenEvent> events) => Write(events, null, null, []);

    /// <summary>
    /// For a source whose records are read again whole after they change (see <see cref="ScanChanged"/>), so a later read
    /// can know more about a call. A repeated event keeps the larger counts, takes the new model unless that is "unknown",
    /// and takes the new time only when it is exact (its id is in <paramref name="exactTimes"/>). <paramref name="aliases"/>
    /// are ids of <paramref name="source"/> an earlier read may have stored a call under before it knew more: each such
    /// row is merged into the call's row (the larger counts, its model if the call's is "unknown") and deleted; one
    /// without a call id is only deleted. One transaction.
    /// </summary>
    public void Refresh(string source, IReadOnlyCollection<TokenEvent> events, IReadOnlySet<string> exactTimes,
        IReadOnlyCollection<(string Alias, string? Id)> aliases) =>
        Write(events, source, exactTimes, aliases);

    private void Write(IReadOnlyCollection<TokenEvent> events, string? source, IReadOnlySet<string>? exactTimes,
        IReadOnlyCollection<(string Alias, string? Id)> aliases)
    {
        if (events.Count == 0 && aliases.Count == 0) return;
        using var c = Open();
        using var tx = c.BeginTransaction();
        if (aliases.Count > 0)
        {
            using var merge = c.CreateCommand();
            merge.Transaction = tx;
            merge.CommandText = $"""
                INSERT INTO token_events
                SELECT source, $to, ts_utc, session_id, model, input, cache_read, cache_write_5m, cache_write_1h, output, speed
                FROM token_events WHERE source = $s AND event_id = $from AND $to IS NOT NULL
                ON CONFLICT (source, event_id) DO UPDATE SET
                    model = CASE WHEN model = 'unknown' THEN excluded.model ELSE model END, {KeepLarger};
                DELETE FROM token_events WHERE source = $s AND event_id = $from;
                """;
            merge.Parameters.AddWithValue("$s", source);
            var from = merge.Parameters.Add("$from", SqliteType.Text);
            var to = merge.Parameters.Add("$to", SqliteType.Text);
            foreach (var (alias, id) in aliases)
            {
                from.Value = alias;
                to.Value = (object?)id ?? DBNull.Value;
                merge.ExecuteNonQuery();
            }
        }

        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            INSERT INTO token_events VALUES ($s, $id, $ts, $sid, $m, $in, $cr, $cw5, $cw1, $out, $sp)
            ON CONFLICT (source, event_id) DO UPDATE SET
                {(exactTimes is null ? "" : "ts_utc = CASE WHEN $exact THEN excluded.ts_utc ELSE ts_utc END, model = CASE WHEN excluded.model = 'unknown' THEN model ELSE excluded.model END,")}
                {KeepLarger};
            """;
        var p = new[] { "$s", "$id", "$ts", "$sid", "$m", "$in", "$cr", "$cw5", "$cw1", "$out", "$sp" }
            .Select((n, i) => cmd.Parameters.Add(n, i is >= 5 and <= 9 ? SqliteType.Integer : SqliteType.Text)).ToArray();
        var exact = exactTimes is null ? null : cmd.Parameters.Add("$exact", SqliteType.Integer);
        foreach (var e in events)
        {
            p[0].Value = e.Source; p[1].Value = e.EventId; p[2].Value = Iso(e.TimestampUtc); p[3].Value = e.SessionId;
            p[4].Value = e.Model; p[5].Value = e.Input; p[6].Value = e.CacheRead; p[7].Value = e.CacheWrite5m;
            p[8].Value = e.CacheWrite1h; p[9].Value = e.Output; p[10].Value = e.Speed;
            if (exact is not null) exact.Value = exactTimes!.Contains(e.EventId) ? 1 : 0;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        Interlocked.Increment(ref _revision);
    }

    /// <param name="sources">Only these sources ("provider:account"); null = all.</param>
    public IReadOnlyList<TokenEvent> GetEvents(DateTimeOffset fromUtc, DateTimeOffset toUtc, IReadOnlySet<string>? sources = null) =>
        ReadEvents(fromUtc, toUtc, sources).ToList();

    /// <summary>Stream events directly into a report without retaining a second copy of the entire range.</summary>
    public IEnumerable<TokenEvent> ReadEvents(DateTimeOffset fromUtc, DateTimeOffset toUtc, IReadOnlySet<string>? sources, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (sources is { Count: 0 }) yield break;
        using var c = OpenForRange();
        using var cmd = c.CreateCommand();
        var filter = "";
        if (sources is not null)
        {
            var names = sources.Select((s, i) =>
            {
                cmd.Parameters.AddWithValue($"$s{i}", s);
                return $"$s{i}";
            }).ToList();
            filter = $" AND source IN ({string.Join(", ", names)})";
        }
        cmd.CommandText = $"SELECT * FROM token_events WHERE ts_utc >= $from AND ts_utc < $to{filter} ORDER BY ts_utc;";
        cmd.Parameters.AddWithValue("$from", Iso(fromUtc));
        cmd.Parameters.AddWithValue("$to", Iso(toUtc));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            ct.ThrowIfCancellationRequested();
            yield return new TokenEvent(r.GetString(0), r.GetString(1), ParseIso(r.GetString(2)), r.GetString(3), r.GetString(4),
                r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetString(10));
        }
    }

    public string? GetValue(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM kv WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetValue(string key, string value)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO kv VALUES ($k, $v) ON CONFLICT (key) DO UPDATE SET value = excluded.value;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Reads the complete lines appended to <paramref name="path"/> since the last scan and hands them to
    /// <paramref name="processLines"/> with the per-file context string it returned last time.
    /// A file that shrank is read again from the start. Large appends arrive in several calls, each with the context
    /// returned by the previous one.
    /// </summary>
    public void ScanAppended(string path, Func<IEnumerable<string>, string?, string?> processLines)
    {
        long offset = 0;
        string? context = null;
        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT offset, context FROM scan_state WHERE path = $p;";
            cmd.Parameters.AddWithValue("$p", path);
            using var r = cmd.ExecuteReader();
            if (r.Read()) { offset = r.GetInt64(0); context = r.IsDBNull(1) ? null : r.GetString(1); }
        }

        long consumed;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (fs.Length < offset) { offset = 0; context = null; }
            var length = fs.Length; // bytes appended after this are picked up by the next scan
            if (length == offset) return;
            fs.Seek(offset, SeekOrigin.Begin);

            // Read in bounded chunks so a huge log is never loaded at once; a partial trailing line is carried over.
            consumed = offset;
            var buffer = new byte[(int)Math.Min(ScanChunkBytes, length - offset)];
            var filled = 0;
            while (consumed + filled < length)
            {
                if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2); // a single line longer than a chunk
                var read = fs.Read(buffer, filled, (int)Math.Min(buffer.Length - filled, length - consumed - filled));
                if (read == 0) break; // truncated while reading
                filled += read;

                var end = Array.LastIndexOf(buffer, (byte)'\n', filled - 1);
                if (end < 0) continue; // no complete line yet
                var lines = Encoding.UTF8.GetString(buffer, 0, end + 1)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                context = processLines(lines, context);
                consumed += end + 1;
                filled -= end + 1;
                Buffer.BlockCopy(buffer, end + 1, buffer, 0, filled);
            }
        }
        if (consumed == offset) return; // no complete line yet

        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO scan_state VALUES ($p, $o, $c) ON CONFLICT (path) DO UPDATE SET offset = excluded.offset, context = excluded.context;";
            cmd.Parameters.AddWithValue("$p", path);
            cmd.Parameters.AddWithValue("$o", consumed);
            cmd.Parameters.AddWithValue("$c", (object?)context ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// For files changed in place rather than appended to, such as SQLite databases: runs <paramref name="scan"/> when
    /// <paramref name="stamp"/> (e.g. the file's size and write time) differs from the stamp stored for
    /// <paramref name="path"/> by the last scan that finished, then stores it. A scan that throws stores nothing, so
    /// the next call runs it again.
    /// </summary>
    public void ScanChanged(string path, string stamp, Action scan)
    {
        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT context FROM scan_state WHERE path = $p;";
            cmd.Parameters.AddWithValue("$p", path);
            if (cmd.ExecuteScalar() is string last && last == stamp) return;
        }

        scan();

        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO scan_state VALUES ($p, 0, $c) ON CONFLICT (path) DO UPDATE SET offset = 0, context = excluded.context;";
            cmd.Parameters.AddWithValue("$p", path);
            cmd.Parameters.AddWithValue("$c", stamp);
            cmd.ExecuteNonQuery();
        }
    }

    internal static string Iso(DateTimeOffset d) =>
        d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    internal static DateTimeOffset ParseIso(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
