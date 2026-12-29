using Microsoft.Data.Sqlite;
using System.IO.Compression;
record Entry(string id, string path, bool folder, long logical, long allocated, string cloud, string? stamp, string? identity, bool shared, long modified, bool hardLink = false, bool clone = false, string? change = null);
record Snapshot(string id, string[] roots, string coverage, long started, long ended, string state, int gaps, string[] errors, string clones, Entry[] items);
class History
{
    readonly SqliteConnection db = new("Data Source=" + Store + "/history.sqlite;Pooling=False");
    readonly object gate = new();
    int days = 30, limit = 20; long bytes = 1L << 30;
    SqliteCommand Cmd(string sql, params object[] args)
    {
        var c = db.CreateCommand(); c.CommandText = sql; for (int i = 0; i < args.Length; i++) c.Parameters.AddWithValue("$p" + i, args[i]); return c;
    }
    public History()
    {
        db.Open();
        var settings = Store + "/settings.json";
        if (File.Exists(settings))
        {
            var cfg = JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(settings))!;
            days = (int)Math.Clamp(cfg.GetValueOrDefault("days", 30), 1, 3650); limit = (int)Math.Clamp(cfg.GetValueOrDefault("scans", 20), 1, 100); bytes = Math.Max(1024, cfg.GetValueOrDefault("bytes", bytes));
        }
        Cmd("pragma journal_mode=WAL;pragma synchronous=FULL").ExecuteNonQuery();
        var v = (long)Cmd("pragma user_version").ExecuteScalar()!;
        if (v > 1) throw new InvalidOperationException();
        if (v == 0)
        {
            if ((long)Cmd("select count(*) from sqlite_master").ExecuteScalar()! > 0) Cmd("vacuum into $p0", Store + "/backup-" + Id()).ExecuteNonQuery();
            Cmd("create table if not exists scans(id text primary key,root text,started integer,summary text,data blob);pragma user_version=1").ExecuteNonQuery();
        }
        Prune();
    }
    void Prune() => Cmd(@"delete from scans where started<$p0 or id in
 (select id from (select id,row_number() over(partition by root order by started desc,rowid desc) n,sum(length(data)) over(order by started desc,rowid desc) total from scans) where n>$p1 or total>$p2)", Now - days * 86400L, limit, bytes).ExecuteNonQuery();
    public void Save(Snapshot s)
    {
        using var m = new MemoryStream(); using (var z = new BrotliStream(m, CompressionLevel.Fastest, true)) JsonSerializer.Serialize(z, s);
        lock (gate) { Cmd("insert into scans values($p0,$p1,$p2,$p3,$p4)", s.id, JsonSerializer.Serialize(s.roots), s.started, JsonSerializer.Serialize(s with { items = [] }), m.ToArray()).ExecuteNonQuery(); Prune(); }
    }
    public Snapshot? Read(string id)
    {
        byte[]? buf; lock (gate) buf = Cmd("select data from scans where id=$p0", id).ExecuteScalar() as byte[];
        if (buf == null) return null; using var z = new BrotliStream(new MemoryStream(buf), CompressionMode.Decompress); return JsonSerializer.Deserialize<Snapshot>(z);
    }
    public List<Snapshot> List() { lock (gate) { using var r = Cmd("select summary from scans order by started desc,rowid desc").ExecuteReader(); var list = new List<Snapshot>(); while (r.Read()) list.Add(JsonSerializer.Deserialize<Snapshot>(r.GetString(0))!); return list; } }
    public string Health() { lock (gate) return (string)Cmd("pragma quick_check(1)").ExecuteScalar()!; }
}
