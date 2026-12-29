class Job(string id, string[] roots, string coverage)
{
    public readonly CancellationTokenSource stop = new();
    public volatile Snapshot data = new(id, roots, coverage, Now, 0, "running", 0, [], "unknown", []);
    public long visited;
}
class Reader : IDuplicateContentReader
{
    public ValueTask<Stream> OpenReadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); var fd = safeopen(path); if (fd < 0) throw new IOException();
        return ValueTask.FromResult<Stream>(new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(fd, true), FileAccess.Read));
    }
}
class Engine(History history)
{
    public readonly ConcurrentDictionary<string, Job> jobs = new();
    public readonly ConcurrentDictionary<string, DuplicateAnalysisResult> evidence = new();
    readonly SemaphoreSlim work = new(1);
    public Snapshot Get(string id) => jobs.TryGetValue(id, out var j) ? j.data : history.Read(id) ?? throw Error("Unknown or pruned scan.");
    public object Start(string[] roots, int depth, string[] exclude, bool hidden, bool packages, bool save)
    {
        if (roots == null || roots.Any(string.IsNullOrWhiteSpace) || roots.Length is < 1 or > 12 || depth is < 0 or > 256 || exclude.Length > 100) throw Error("Use 1–12 local APFS roots, depth 0–256 and up to 100 exclusions.");
        roots = roots.Select(x => Path.IsPathFullyQualified(x) ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(x)) : throw Error("Absolute paths required.")).Distinct().Order().ToArray();
        if (roots.Distinct(StringComparer.OrdinalIgnoreCase).Count() != roots.Length) throw Error("Ambiguous roots."); foreach (var p in roots) if (Sensitive(p) || probe(p, new long[11]) != 2 || localdisk(p) == 0 || roots.Any(r => r != p && p.StartsWith(r.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))) throw Error("Use accessible, distinct local APFS directories without links, protected or overlapping paths.");
        var coverage = JsonSerializer.Serialize(new { depth, exclude, hidden, packages, save });
        lock (jobs)
        {
            foreach (var x in jobs.Values.Where(j => j.data.ended == 0)) if (x.data.coverage == coverage && roots.SequenceEqual(x.data.roots)) return new { job_id = x.data.id, scan_id = x.data.id, reused = true };
            if (!work.Wait(0)) throw Error("Another scan or comparison is active.");
            foreach (var old in jobs.Values.OrderByDescending(j => j.data.started).Skip(1)) { jobs.TryRemove(old.data.id, out _); evidence.TryRemove(old.data.id, out _); }
            var id = Id(); var job = jobs[id] = new(id, roots, coverage);
            _ = Task.Run(async () =>
            {
                var items = new List<Entry>(); var errors = new List<string>(); int gaps = 0, seen = 0; string state = "completed", clones = "unknown";
                try
                {
                    foreach (var root in roots)
                    {
                        var dev = new long[11]; if (probe(root, dev) != 2) throw new IOException();
                        IEnumerable<string> Enumerate(string dir)
                        {
                            if (Path.GetRelativePath(root, dir).Split('/').Length >= depth && dir != root || depth == 0) yield break;
                            var meta = new long[11]; if (probe(dir, meta) != 2 || meta[0] != dev[0]) { gaps++; yield break; }
                            foreach (var p in Directory.EnumerateFileSystemEntries(dir))
                            {
                                job.stop.Token.ThrowIfCancellationRequested();
                                if (++seen > 250000) { if (seen == 250001) { gaps++; errors.Add("Entry cap reached"); } yield break; }
                                job.visited = seen;
                                if ((!hidden && Path.GetFileName(p).StartsWith('.')) || Sensitive(p) || exclude.Any(x => Path.GetFileName(p) == x || p == x)) continue;
                                var kind = probe(p, meta); if (kind == 0 || meta[0] != dev[0]) { gaps++; continue; }
                                if (kind == 3) { gaps++; if (!errors.Contains("Placeholder omitted")) errors.Add("Placeholder omitted"); continue; }
                                yield return p;
                            }
                        }
                        var mac = new MacFileMetadataReader(); var packageLengths = new Dictionary<string, long>(); var streams = new Dictionary<SharedDataIdentity, string>(); var clonesFound = new HashSet<string>();
                        var scanner = new DiskScanner(Enumerate, allocatedMetadataReader: path =>
                        {
                            var m = mac.Read(path); if (m.SharedDataIdentity is { } shared && m.LinkCount == 1) { if (streams.TryGetValue(shared, out var first)) { clonesFound.Add(first); clonesFound.Add(path); } else streams[shared] = path; }
                            if (!packages && path.Contains(".app/", StringComparison.OrdinalIgnoreCase))
                            {
                                var key = path[..(path.IndexOf(".app/", StringComparison.OrdinalIgnoreCase) + 4)];
                                packageLengths[key] = packageLengths.GetValueOrDefault(key) + new FileInfo(path).Length;
                            }
                            return m;
                        }, equivalentPathReader: new MacFirmlinkEquivalentPathProvider().GetEquivalentPaths, cloudAvailabilityReader: mac.ReadCloudAvailability);
                        ScanProgress? progress = null;
                        try { await foreach (var tick in scanner.ScanAsync(root, new() { IncludeHiddenFiles = hidden, TreatPackagesAsDirectories = packages, MeasurementMode = StorageMeasurementMode.SharedAwareAllocated }, job.stop.Token)) progress = tick; }
                        finally
                        {
                            if (progress is { } t)
                            {
                                gaps += t.Errors.Count + t.UnlistedCloudFolders.Count; errors.AddRange(t.Errors.Take(10).Select(e => e.ExceptionType)); clones = t.CloneAccountingCoverage.ToString();
                                long Walk(DiskItem d)
                                {
                                    var a = new long[11]; var k = probe(d.Path, a); if (k != 1 && k != 2) { gaps++; return 0; }
                                    var logical = k == 2 ? d.Children.Sum(Walk) + packageLengths.GetValueOrDefault(d.Path) : a[2];
                                    items.Add(new(Hash(d.Path), d.Path, k == 2, logical, d.SizeBytes, d.CloudAvailability.ToString(), k == 1 ? Stamp(d.Path) : null, $"{a[0]}/{a[1]}", d.SharedSizeBytes > 0 || k == 1 && a[7] > 1 || clonesFound.Contains(d.Path), a[3], k == 1 && a[7] > 1, clonesFound.Contains(d.Path), $"{a[4]}/{a[5]}/{a[6]}")); return logical;
                                }
                                Walk(t.Root);
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { state = "cancelled"; }
                catch (Exception ex) { state = "failed"; errors.Add(ex.GetType().Name); }
                try
                {
                    var s = job.data with { ended = Now, state = state == "completed" && gaps > 0 ? "partial" : state, gaps = gaps, errors = errors.Distinct().Take(10).ToArray(), items = items.ToArray(), clones = clones };
                    if (save) history.Save(s); job.data = s;
                }
                catch { job.data = job.data with { ended = Now, state = "failed", errors = ["History write failed"], items = items.ToArray() }; }
                finally { work.Release(); }
            });
            return new { job_id = id, scan_id = id };
        }
    }
    public async Task<DuplicateAnalysisResult> Compare(Snapshot s, int cursor, CancellationToken ct)
    {
        if (s.ended == 0) throw Error("Wait for scan.");
        if (cursor > 0 && evidence.TryGetValue(s.id, out var cached)) return cached;
        if (!work.Wait(0)) throw Error("Busy.");
        try
        {
            var root = new DiskItem("root", "/", true);
            foreach (var e in s.items.Where(x => !x.folder && x.logical > 0 && x.cloud != "CloudOnly" && x.cloud != "PartlyLocal").GroupBy(x => x.logical).Where(g => g.Count() > 1).SelectMany(g => g))
            {
                ct.ThrowIfCancellationRequested(); var a = new long[11]; if (!System.Text.RegularExpressions.Regex.IsMatch(e.path, @"(?i)(state\.vscdb|\.sqlite|\.db$|-wal$|-shm$|/keychains/|/mail/|/messages/|/safari/|/\.git/|/\.codex/|/application support/|/containers/|/group containers/|\.app/|\.photoslibrary/|/system/|/private/var/|/library/preferences/|/\.config/)") && probe(e.path, a) == 1 && a[2] == e.logical && e.identity == $"{a[0]}/{a[1]}" && a[3] == e.modified && localdisk(e.path) != 0) root.AddChild(new(Path.GetFileName(e.path), e.path, false) { SizeBytes = e.logical });
            }
            var result = await new DuplicateAnalyzer(new MacDuplicateCandidateReader(), new Reader()).AnalyzeAsync(root, cancellationToken: ct);
            evidence.Clear(); return evidence[s.id] = result;
        }
        finally { work.Release(); }
    }
    public Dictionary<string, Entry> Copies(Snapshot s)
    {
        var map = new Dictionary<string, Entry>();
        if (!evidence.TryGetValue(s.id, out var d)) return map;
        var index = s.items.ToDictionary(x => x.path);
        foreach (var g in d.Groups)
        {
            var keep = index[g.Entries.First(x => x.Kind == DuplicateGroupEntryKind.RetainedCopy).Item.Path];
            foreach (var c in g.Entries.Where(x => x.Kind == DuplicateGroupEntryKind.ReclaimableCopy)) map[Hash(c.Item.Path)] = keep;
        }
        return map;
    }
}
