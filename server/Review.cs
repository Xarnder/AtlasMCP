using System.Diagnostics;
using Microsoft.Extensions.Hosting;
record Row(string id, string path, string stamp, string keep, string retained, long logical, long modified, int cache = 0);
record Plan(string id, string scan, long expires, Row[] rows, string[] excluded);
class Session(Plan plan)
{
    public readonly Plan plan = plan;
    public volatile string state = "pending";
    public volatile bool cancelled; public volatile bool foreground; public volatile string stage = "starting";
}
class Review(Engine engine, IHostApplicationLifetime lifetime)
{
    readonly ConcurrentDictionary<string, Plan> plans = new();
    readonly ConcurrentDictionary<string, Session> sessions = new();
    static string Dirty => Store + "/invalidated";
    public bool Stale(Snapshot s) => File.Exists(Dirty) && new DateTimeOffset(File.GetLastWriteTimeUtc(Dirty)).ToUnixTimeSeconds() >= s.started;
    public object Preview(Snapshot s, string[] ids)
    {
        if (ids.Length is 0 or > 100 || ids.Any(i => i == null || i.Length != 32 || !i.All(Uri.IsHexDigit))) throw Error("Use 1–100 exact indexed IDs.");
        if (Stale(s) || s.ended == 0 || s.state is "failed" or "cancelled") throw Error("New scan required.");
        var copies = engine.Copies(s); var rows = new List<Row>(); var excluded = new List<string>();
        var exact = new HashSet<string>();
        foreach (var input in ids.Distinct())
        {
            var item = s.items.FirstOrDefault(x => x.id == input) ?? throw Error("Unknown item.");
            if (item.folder)
            {
                foreach (var child in s.items.Where(x => !x.folder && x.path.StartsWith(item.path.TrimEnd('/') + "/", StringComparison.Ordinal)))
                {
                    exact.Add(child.id); if (exact.Count > 100) throw Error("Narrow the group to 100 files or fewer.");
                }
            }
            else exact.Add(input);
        }
        if (exact.Count > 100) throw Error("Narrow the group to 100 files or fewer.");
        foreach (var id in exact)
        {
            var e = s.items.FirstOrDefault(x => x.id == id);
            if (e == null) throw Error("Unknown item.");
            var kind = Cache(e.path);
            if (kind != 0)
            {
                if (e.stamp == null || e.stamp != Stamp(e.path) || e.shared || s.items.Count(x => !x.folder && x.logical == e.logical) != 1)
                    excluded.Add(id + " — changed, shared or potential duplicate cache");
                else rows.Add(new(id, e.path, e.stamp, "", "", e.logical, e.modified, kind));
                continue;
            }
            var keep = copies.GetValueOrDefault(id);
            if (keep == null || Cache(keep.path) != 0 || keep.stamp == null || e.stamp == null || e.stamp != Stamp(e.path) || keep.stamp != Stamp(keep.path) || e.identity == keep.identity)
            {
                excluded.Add(id + " — protected, changed or missing verified retained copy"); continue;
            }
            rows.Add(new(id, e.path, e.stamp, keep.path, keep.stamp, e.logical, e.modified));
        }
        foreach (var p in plans.Values.Where(x => x.expires <= Now)) plans.TryRemove(p.id, out _);
        if (plans.Count >= 32) throw Error("Wait for outstanding previews to expire.");
        var plan = new Plan(Id(), s.id, Now + 600, rows.ToArray(), excluded.ToArray());
        if (rows.Count > 0) plans[plan.id] = plan;
        return new { plan_id = rows.Count > 0 ? plan.id : null, plan.expires, excluded, count = rows.Count, logical = rows.Sum(e => e.logical), estimated_upper_bound = s.items.Where(x => !x.shared && rows.Any(r => r.id == x.id)).Sum(x => x.allocated) };
    }
    public object Start(string id)
    {
        if (!plans.TryRemove(id, out var p) || p.expires <= Now || Stale(engine.Get(p.scan))) throw Error("Invalid, reused or expired plan.");
        foreach (var entry in sessions.Where(x => x.Value.plan.expires < Now - 600)) sessions.TryRemove(entry.Key, out _); var job = Id(); var session = sessions[job] = new(p);
        _ = Task.Run(async () =>
        {
            try
            {
                using var gate = new FileStream(Store + "/review.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                using var child = new Process { StartInfo = new(Helper) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true } };
                child.Start();
                try
                {
                    await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { job, p.expires, p.rows, p.excluded }));
                    while (!child.HasExited)
                    {
                        if (session.cancelled || lifetime.ApplicationStopping.IsCancellationRequested || Now >= p.expires)
                        {
                            session.stage = session.cancelled ? "client_cancel" : "disconnected_or_expired"; session.state = Now >= p.expires ? "expired" : "cancelled"; child.StandardInput.Close(); break;
                        }
                        var line = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        if (line == null) break;
                        if (line == "check")
                        {
                            if (session.cancelled || lifetime.ApplicationStopping.IsCancellationRequested || Now >= p.expires) break;
                            File.WriteAllText(Dirty, job); engine.evidence.Clear(); session.state = "moving"; await child.StandardInput.WriteLineAsync(job);
                        }
                        else if (line is "selection_view" or "files_checked" or "window_closed" or "cancel_button" or "checking_selection" or "final_view" or "final_click" or "disconnected" or "back") session.stage = line;
                        else if (line == "foreground") session.foreground = true;
                        else if (line == "reviewing") { session.state = line; session.stage = "selection_view"; }
                        else if (line is "completed" or "partial" or "failed" or "cancelled" or "expired") { session.state = line; break; }
                    }
                }
                finally { child.StandardInput.Close(); if (!child.WaitForExit(3000)) child.Kill(); }
                if (session.state is "pending" or "reviewing" or "moving") session.state = "failed";
            }
            catch { session.state = "failed"; }
        });
        return new { job_id = job };
    }
    public object Cancel(string id) { if (sessions.TryGetValue(id, out var s)) s.cancelled = true; return Status(id, "redacted"); }
    public object Status(string id, string view)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw Error("Invalid job.");
        var s = sessions.GetValueOrDefault(id); var file = Store + "/" + id + ".jsonl";
        if (s == null && !File.Exists(file)) throw Error("Unknown job.");
        var records = new Dictionary<string, (string status, long bytes)>();
        if (s != null) foreach (var e in s.plan.rows) records[e.id] = ("untouched", e.logical);
        if (File.Exists(file)) foreach (var line in File.ReadLines(file))
        {
            try { using var d = JsonDocument.Parse(line); var r = d.RootElement; records[r.GetProperty("id").GetString()!] = (r.GetProperty("status").GetString()!, r.GetProperty("bytes").GetInt64()); } catch (JsonException) { }
        }
        int Count(string k) => records.Values.Count(x => x.status == k);
        var moved = Count("moved"); var state = s?.state ?? "interrupted";
        if (moved > 0 && state is "failed" or "cancelled" or "expired" or "interrupted") state = "partial";
        return new { state, foreground_at_launch = s?.foreground, last_event = s?.stage, moved, skipped = Count("skipped"), failed = Count("failed"), uncertain = Count("uncertain"), untouched = Count("untouched"), bytes_moved = records.Values.Where(x => x.status == "moved").Sum(x => x.bytes), outcomes = view == "aggregate" ? null : records.Select(x => new { id = x.Key, x.Value.status, x.Value.bytes, reason = x.Value.status switch { "skipped" => "Safety, connection or Bin check failed", "failed" => "Native Bin operation failed", "uncertain" => "No confirmed native receipt", "untouched" => "No attempted move", _ => "Foundation receipt recorded" } }), note = "Bin moves do not imply freed space. Check Finder Bin and use Put Back if available. Never retry uncertain moves." };
    }
}
