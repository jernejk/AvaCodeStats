using System.Text;
using AvaCodeStats.Core.Providers.Antigravity;
using AvaCodeStats.Core.Tokens;
using Microsoft.Data.Sqlite;

namespace AvaCodeStats.Core.Tests;

public sealed class AntigravityLogTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 16, 11, 31, 547, TimeSpan.Zero);
    private static readonly DateTimeOffset Changed = new(2026, 12, 8, 20, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"avacodestats-agy-{Guid.NewGuid():N}");

    public AntigravityLogTests() => Directory.CreateDirectory(Path.Combine(_dir, "conversations"));

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Protobuf wire format: a long is a varint, a string UTF-8 and a byte[] a nested message or bytes.</summary>
    private static byte[] Pb(params (int Field, object Value)[] fields)
    {
        var b = new List<byte>();
        void Varint(ulong v)
        {
            for (; v >= 0x80; v >>= 7) b.Add((byte)(v | 0x80));
            b.Add((byte)v);
        }
        foreach (var (field, value) in fields)
        {
            if (value is long n)
            {
                Varint((ulong)field << 3);
                Varint((ulong)n);
                continue;
            }
            var bytes = value as byte[] ?? Encoding.UTF8.GetBytes((string)value);
            Varint(((ulong)field << 3) | 2);
            Varint((ulong)bytes.Length);
            b.AddRange(bytes);
        }
        return b.ToArray();
    }

    private static byte[] Time(DateTimeOffset t) => Pb((1, t.ToUnixTimeSeconds()), (2, t.Ticks % TimeSpan.TicksPerSecond * 100));

    /// <summary>A call's usage as Antigravity records it: the model's enum value, counts, and its response id (11, 12) and message id (7).</summary>
    private static byte[] Usage(string? id, long input, long cached, long output, long thinking, long response, long model = 1532,
        string? message = null)
    {
        var fields = new List<(int, object)> { (1, model), (2, input), (3, output), (5, cached), (6, 24L), (9, thinking), (10, response) };
        if ((message ?? id) is { } m) fields.Add((7, m));
        if (id is not null) fields.AddRange([(11, id), (12, id)]);
        return Pb([.. fields]);
    }

    private static byte[] Step(DateTimeOffset created, DateTimeOffset finished, byte[]? usage) =>
        usage is null
            ? Pb((1, Time(created)), (3, 4L))
            : Pb((1, Time(created)), (3, 2L), (8, Time(finished)), (9, usage), (11, 1532L));

    private static byte[] Generation(byte[] usage, string model, long modelId = 1532, params byte[][] attempts) =>
        Pb([(1, Pb([(3, modelId), (4, usage), .. (attempts.Length > 0 ? attempts : new[] { usage }).Select(a => (17, (object)Pb((1, 1L), (2, a)))),
            (19, model), (20, Pb((1, "model_enum"), (2, "MODEL_PLACEHOLDER_M532")))])), (4, "531534de-1d6f-46a3-ae75-20ce4e909857")]);

    private static readonly byte[] First = Usage("MywYa47wNuK_3LUPw-O9yQE", 13654, 0, 283, 234, 49);
    private static readonly byte[] Second = Usage("OywYa5aEE__s694PsKrMkQE", 15893, 13655, 79, 27, 52);

    private static (long, byte[])[] Steps =>
    [
        (0, Step(T0, T0, null)),                                      // the prompt: no model call
        (1, Step(T0.AddSeconds(0.1), T0.AddSeconds(7.25), First)),
        (2, Step(T0.AddSeconds(7.3), T0.AddSeconds(7.3), null)),     // a tool call
        (3, Step(T0.AddSeconds(7.4), T0.AddSeconds(20.7), Second)),
    ];

    private static (long, byte[])[] Generations => [(0, Generation(First, "gemini-4-neon")), (1, Generation(Second, "gemini-4-neon"))];

    [Fact]
    public void A_call_in_its_step_its_generation_and_its_attempts_is_one_event_with_the_step_time_and_the_model_name()
    {
        var reading = AntigravityLogs.Parse("conv-1", Steps, Generations, Changed);

        Assert.Equal(2, reading.ExactTimes.Count);
        Assert.Equal(2, reading.Events.Count);
        var call = reading.Events[0];
        Assert.Equal(AntigravityLogs.Source, call.Source);
        Assert.Equal("MywYa47wNuK_3LUPw-O9yQE", call.EventId);
        Assert.Equal("conv-1", call.SessionId);
        Assert.Equal("gemini-4-neon", call.Model); // the step only has the model's enum value
        Assert.Equal(T0.AddSeconds(7.25), call.TimestampUtc);
        Assert.Equal(13654, call.Input); // uncached: the cached part is counted apart
        Assert.Equal(0, call.CacheRead);
        Assert.Equal(283, call.Output);  // 234 thinking + 49 response
        Assert.Equal((13654 * 3 + 283 * 15) / 1e6, new PriceTable().Cost(call).Total, 9);

        Assert.Equal(15893, reading.Events[1].Input);
        Assert.Equal(13655, reading.Events[1].CacheRead);
        Assert.Equal(79, reading.Events[1].Output);
    }

    [Fact]
    public void Calls_missing_a_time_an_id_or_a_model_name_still_count()
    {
        (long, byte[])[] steps =
        [
            (5, Step(T0, T0.AddSeconds(3), Usage(null, 100, 0, 10, 0, 10))),                   // no ids at all
            (6, Step(T0, T0.AddSeconds(4), Usage("other-model", 50, 0, 5, 0, 5, model: 999))),  // model never named
            (7, Step(T0, T0.AddSeconds(5), Usage(null, 40, 0, 4, 0, 4, message: "message-only"))),
            (8, Step(T0, T0.AddSeconds(6), Usage("nothing", 0, 0, 0, 0, 0))),                  // no tokens: skipped
            (9, new byte[] { 0xFF }),                                                          // not metadata: skipped
        ];
        (long, byte[])[] generations =
        [
            (0, Generation(Usage("generation-only", 70, 30, 7, 0, 7), "gemini-4-neon")),
            (1, Generation(Usage("other-model", 50, 0, 5, 0, 5, model: 999), "MODEL_PLACEHOLDER_M999", modelId: 999)),
        ];

        var reading = AntigravityLogs.Parse("conv-2", steps, generations, Changed);

        var events = reading.Events.ToDictionary(e => e.EventId);
        Assert.Equal(["conv-2:s5:u", "other-model", "message-only", "generation-only"], events.Keys);
        Assert.Equal("gemini-4-neon", events["conv-2:s5:u"].Model); // named by a generation of the same model
        Assert.Equal("unknown", events["other-model"].Model);      // only a placeholder name
        Assert.DoesNotContain("generation-only", reading.ExactTimes);
        Assert.Equal(T0.AddSeconds(4), events["generation-only"].TimestampUtc); // the call of the next generation
        Assert.Equal(30, events["generation-only"].CacheRead);
    }

    [Fact]
    public void A_message_id_joins_records_of_one_call_but_separate_attempts_stay_apart()
    {
        var finalAttempt = Usage("response-b", 900, 100, 9, 0, 9, message: "message-1");
        (long, byte[])[] steps = [(1, Step(T0, T0.AddSeconds(2), Usage(null, 900, 100, 9, 0, 9, message: "message-1")))];
        (long, byte[])[] generations =
        [
            (0, Generation(finalAttempt, "gemini-4-neon", attempts: [Usage("response-a", 800, 100, 0, 0, 0, message: "message-1"), finalAttempt])),
        ];

        var reading = AntigravityLogs.Parse("conv-3", steps, generations, Changed);
        var events = reading.Events;

        Assert.Equal(["response-b", "response-a"], events.Select(e => e.EventId));
        Assert.Equal(T0.AddSeconds(2), events[0].TimestampUtc); // the step, matched by message id and counts
        Assert.Equal(1000, events[0].Input + events[0].CacheRead);
        Assert.Equal(800, events[1].Input);
        Assert.Equal(T0.AddSeconds(2), events[1].TimestampUtc); // no step of its own: its generation's call
        Assert.Contains(("message-1", (string?)null), reading.Aliases); // both attempts' message id: can't say which
        Assert.Contains(("conv-3:s1:u", (string?)"response-b"), reading.Aliases);
    }

    [Fact]
    public void A_later_read_completes_what_an_earlier_one_had_to_guess()
    {
        var store = new TokenStore(Path.Combine(_dir, "usage.db"));
        void Store(AntigravityLogs.Reading r) => store.Refresh(AntigravityLogs.Source, r.Events, r.ExactTimes, r.Aliases);
        IReadOnlyDictionary<string, TokenEvent> Stored() => store.GetEvents(T0.AddDays(-1), T0.AddDays(1)).ToDictionary(e => e.EventId);
        var carbon = Usage("r-2", 15893, 13655, 79, 27, 52, model: 1600);
        var messageOnly = Usage(null, 60, 0, 6, 0, 6, message: "m-3");

        // First read: a step whose generation isn't written yet, a generation whose step isn't, and a step known only by
        // its message id.
        Store(AntigravityLogs.Parse("conv-5",
            [(1, Step(T0, T0.AddSeconds(7.25), First)), (5, Step(T0, T0.AddSeconds(30), messageOnly))],
            [(1, Generation(carbon, "gemini-4-carbon", modelId: 1600))], Changed));
        var first = Stored();
        Assert.Equal(["MywYa47wNuK_3LUPw-O9yQE", "m-3", "r-2"], first.Keys);
        Assert.Equal("unknown", first["MywYa47wNuK_3LUPw-O9yQE"].Model);
        Assert.Equal(Changed, first["r-2"].TimestampUtc);

        // Later read: the rest is written.
        Store(AntigravityLogs.Parse("conv-5",
            [(1, Step(T0, T0.AddSeconds(7.25), First)), (3, Step(T0, T0.AddMilliseconds(20_700), carbon)), (5, Step(T0, T0.AddSeconds(30), messageOnly))],
            [(0, Generation(First, "gemini-4-neon")), (1, Generation(carbon, "gemini-4-carbon", modelId: 1600)),
             (2, Generation(Usage("r-3", 60, 0, 6, 0, 6, message: "m-3"), "gemini-4-neon"))], Changed));
        var later = Stored();
        Assert.Equal(["MywYa47wNuK_3LUPw-O9yQE", "r-2", "r-3"], later.Keys); // "m-3" is now "r-3", not a second call
        Assert.Equal("gemini-4-neon", later["MywYa47wNuK_3LUPw-O9yQE"].Model);
        Assert.Equal(T0.AddMilliseconds(20_700), later["r-2"].TimestampUtc);
        Assert.Equal(T0.AddSeconds(30), later["r-3"].TimestampUtc);
    }

    [Fact]
    public void A_call_that_gets_a_new_id_keeps_what_was_stored_under_the_old_one()
    {
        var store = new TokenStore(Path.Combine(_dir, "usage.db"));
        void Store(AntigravityLogs.Reading r) => store.Refresh(AntigravityLogs.Source, r.Events, r.ExactTimes, r.Aliases);
        IReadOnlyList<TokenEvent> Stored() => store.GetEvents(T0.AddDays(-1), T0.AddDays(1));

        // A step known by its message id, then only its generation, which reports less, under a response id.
        Store(AntigravityLogs.Parse("conv-6", [(1, Step(T0, T0.AddSeconds(5), Usage(null, 900, 100, 9, 0, 9, message: "m-6")))], [], Changed));
        Store(AntigravityLogs.Parse("conv-6", [], [(0, Generation(Usage("r-6", 700, 100, 9, 0, 9, message: "m-6"), "gemini-4-neon"))], Changed));
        var call = Assert.Single(Stored());
        Assert.Equal("r-6", call.EventId);
        Assert.Equal(900, call.Input);                     // the larger count
        Assert.Equal(T0.AddSeconds(5), call.TimestampUtc); // the step's time, not the estimate
        Assert.Equal("gemini-4-neon", call.Model);

        // A usage with no ids yet is stored under its place, and moves when it gets one.
        Store(AntigravityLogs.Parse("conv-7", [(1, Step(T0, T0.AddSeconds(6), Usage(null, 100, 0, 10, 0, 10)))], [], Changed));
        Store(AntigravityLogs.Parse("conv-7", [(1, Step(T0, T0.AddSeconds(6), Usage("r-7", 100, 0, 10, 0, 10)))], [], Changed));
        Assert.Equal(["r-6", "r-7"], Stored().Select(e => e.EventId));
    }

    [Fact]
    public void Malformed_or_implausible_metadata_is_skipped()
    {
        byte[] overflowingVarint = [0x10, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x02]; // field 2, 65 bits
        (long, byte[])[] steps =
        [
            (1, Pb((9, overflowingVarint))),
            (2, Pb((9, Pb((1 << 29, 5L))))),                                           // field number over 29 bits
            (3, Step(T0, T0.AddSeconds(1), Usage("huge", 2_000_000_000_000, 0, 1, 0, 1))), // not a real count
            (4, Step(T0, T0.AddSeconds(2), Usage("2^63", long.MinValue, 0, 1, 0, 1))),       // a valid varint, still not a count
            (5, Step(T0, T0.AddSeconds(3), First)),
        ];

        var reading = AntigravityLogs.Parse("conv-4", steps, Generations, Changed);

        Assert.Equal(["MywYa47wNuK_3LUPw-O9yQE", "OywYa5aEE__s694PsKrMkQE"], reading.Events.Select(e => e.EventId));
    }

    private string Database(string name, bool withTables = true)
    {
        var path = Path.Combine(_dir, "conversations", name);
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = withTables
            ? """
              CREATE TABLE steps (idx integer, step_type integer NOT NULL DEFAULT 0, metadata blob, step_payload blob, PRIMARY KEY (idx));
              CREATE TABLE gen_metadata (idx integer, data blob, size integer NOT NULL DEFAULT 0, PRIMARY KEY (idx));
              """
            : "CREATE TABLE summaries (id text);";
        cmd.ExecuteNonQuery();
        return path;
    }

    private static void Insert(string path, string table, long idx, byte[] blob)
    {
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = table == "steps"
            ? "INSERT INTO steps (idx, metadata, step_payload) VALUES ($i, $b, zeroblob(20000));"
            : "INSERT INTO gen_metadata (idx, data) VALUES ($i, $b);";
        cmd.Parameters.AddWithValue("$i", idx);
        cmd.Parameters.AddWithValue("$b", blob);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Closed_wal_database_does_not_acquire_sidecars_and_live_wal_is_visible()
    {
        var path = Database("test #1.db");
        using (var live = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            live.Open();
            using var cmd = live.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=WAL";
            Assert.Equal("wal", cmd.ExecuteScalar());
            cmd.CommandText = "SELECT count(*) FROM steps";
            cmd.ExecuteScalar();
            foreach (var (idx, blob) in Steps.Take(2)) Insert(path, "steps", idx, blob);
            Insert(path, "gen_metadata", 0, Generations[0].Item2);
            Assert.True(File.Exists(path + "-wal"));
            Assert.Single(AntigravityLogs.Read(path, Changed).Events);
        }
        Assert.False(File.Exists(path + "-wal"));
        Assert.Single(AntigravityLogs.Read(path, Changed).Events);
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
    }

    [Fact]
    public void Conversation_databases_are_read_again_only_after_they_change()
    {
        var conversation = Database("0253f01c-33cd-4b43-8f65-c34d8c3923cc.db");
        foreach (var (idx, blob) in Steps.Take(2)) Insert(conversation, "steps", idx, blob);
        Insert(conversation, "gen_metadata", 0, Generations[0].Item2);
        Database("summaries.db", withTables: false);
        File.WriteAllText(Path.Combine(_dir, "conversations", "notes.txt"), "not a database");
        var store = new TokenStore(Path.Combine(_dir, "usage.db"));
        IReadOnlyList<TokenEvent> All() => store.GetEvents(T0.AddDays(-1), T0.AddDays(1));

        AntigravityLogs.Scan([_dir, Path.Combine(_dir, "missing")], store);
        var first = Assert.Single(All());
        Assert.Equal("0253f01c-33cd-4b43-8f65-c34d8c3923cc", first.SessionId);
        Assert.Equal("gemini-4-neon", first.Model);

        var reads = 0;
        store.ScanChanged(conversation, "unchanged", () => reads++);
        store.ScanChanged(conversation, "unchanged", () => reads++);
        Assert.Equal(1, reads);
        Assert.Throws<IOException>(() => store.ScanChanged(conversation, "failed", () => throw new IOException()));
        store.ScanChanged(conversation, "failed", () => reads++); // a scan that failed is run again
        Assert.Equal(2, reads);

        Insert(conversation, "steps", 3, Steps[3].Item2);
        AntigravityLogs.Scan([_dir], store);
        Assert.Equal(["MywYa47wNuK_3LUPw-O9yQE", "OywYa5aEE__s694PsKrMkQE"], All().Select(e => e.EventId));
    }

    private static AppSettings Settings(bool enabled = true) => new()
    {
        Subscriptions =
        [
            new() { Provider = "github-copilot", Account = "jk-avanade", Profile = Profiles.Work },
            new() { Provider = AntigravityProvider.Id, Account = "default", Profile = Profiles.Personal, Enabled = enabled },
            new() { Provider = AntigravityProvider.Id, Account = "second", Profile = Profiles.Work },
        ],
    };

    [Fact]
    public void Antigravity_conversations_show_in_the_profile_of_the_first_antigravity_subscription()
    {
        var s = Settings();
        Assert.Equal("default", AntigravityLogs.Account(s));
        Assert.Contains(AntigravityLogs.Source, s.ActiveSources(Profiles.Personal));
        Assert.Contains(AntigravityLogs.Source, s.ActiveSources(Profiles.Unified));
        Assert.DoesNotContain(AntigravityLogs.Source, s.ActiveSources(Profiles.Work));

        var off = Settings(enabled: false);
        Assert.Equal("second", AntigravityLogs.Account(off));
        Assert.Contains(AntigravityLogs.Source, off.ActiveSources(Profiles.Work));
        Assert.DoesNotContain(AntigravityLogs.Source, off.ActiveSources(Profiles.Personal));
    }
}
