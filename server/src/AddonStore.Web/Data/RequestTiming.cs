using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AddonStore.Web.Data;

/// <summary>
/// S2.0.2: where does a request spend its time? Database commands of the current request are counted and
/// timed (including reading their rows, which on the data share is the expensive part); every response
/// carries "Server-Timing: db;dur=...;desc=\"n queries\", app;dur=..." and a request slower than
/// Storage:SlowRequestMs (default 2000) is logged as a warning with its path, the database share of the time
/// and the slowest command (SQL text only, never parameter values).
/// </summary>
public sealed class RequestTiming
{
    private static readonly AsyncLocal<RequestTiming?> CurrentSlot = new();
    public static RequestTiming? Current => CurrentSlot.Value;

    private long _ticks;
    private int _count;
    private long _slowTicks;
    private string? _slowSql;
    private readonly object _lock = new();

    public int Count => _count;
    public double DbMs => TimeSpan.FromTicks(Interlocked.Read(ref _ticks)).TotalMilliseconds;
    public double SlowestMs => TimeSpan.FromTicks(Interlocked.Read(ref _slowTicks)).TotalMilliseconds;
    public string? SlowestSql { get { lock (_lock) return _slowSql; } }

    public static RequestTiming Begin() { var t = new RequestTiming(); CurrentSlot.Value = t; return t; }

    internal void Add(TimeSpan duration, string? sql)
    {
        Interlocked.Increment(ref _count);
        Interlocked.Add(ref _ticks, duration.Ticks);
        lock (_lock)
        {
            if (duration.Ticks <= _slowTicks) return;
            _slowTicks = duration.Ticks;
            _slowSql = sql is null ? null : (sql.Length > 300 ? sql[..300] + "..." : sql).Replace('\n', ' ').Replace('\r', ' ');
        }
    }

    /// <summary>S2.0.4: one slow request as admins see it (path without query string, never user data).</summary>
    public sealed record Slow(DateTime At, string Method, string Path, int Status, long TotalMs, double DbMs, int Queries, double SlowestMs, string? SlowestSql);

    private static readonly System.Collections.Concurrent.ConcurrentQueue<Slow> Recent = new();

    /// <summary>The last (at most 300) requests that took 500 ms or more, newest first.</summary>
    public static List<Slow> RecentSlow() => Recent.Reverse().ToList();

    // S2.8.10: what the process did meanwhile, so a slow request with few database commands can be told apart:
    // CPU of the whole process since the last slow request, memory, garbage collections, thread pool, catalog renewals
    private static readonly object StateLock = new();
    private static DateTime _lastAt = DateTime.UtcNow;
    private static TimeSpan _lastCpu = Process.GetCurrentProcess().TotalProcessorTime;
    private static int _lastGen2 = GC.CollectionCount(2);

    internal static string ProcessState()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            var now = DateTime.UtcNow;
            var cpu = p.TotalProcessorTime;
            int gen2 = GC.CollectionCount(2);
            double cpuPct; int gen2Delta; double since;
            lock (StateLock)
            {
                since = Math.Max(0.001, (now - _lastAt).TotalSeconds);
                cpuPct = (cpu - _lastCpu).TotalSeconds / since / Environment.ProcessorCount * 100;
                gen2Delta = gen2 - _lastGen2;
                _lastAt = now; _lastCpu = cpu; _lastGen2 = gen2;
            }
            var gc = GC.GetGCMemoryInfo();
            ThreadPool.GetAvailableThreads(out var freeWorkers, out _);
            ThreadPool.GetMaxThreads(out var maxWorkers, out _);
            return $"cpu {cpuPct:0}% of {Environment.ProcessorCount} core(s) over {since:0}s, working set {p.WorkingSet64 / 1048576} MB, " +
                   $"heap {GC.GetTotalMemory(false) / 1048576} MB of {gc.TotalAvailableMemoryBytes / 1048576} MB available, " +
                   $"gen2 GCs {gen2Delta}, pause {gc.PauseTimePercentage:0.#}%, threads {ThreadPool.ThreadCount} busy {maxWorkers - freeWorkers} " +
                   $"queued {ThreadPool.PendingWorkItemCount}, catalog renewals 5 min {Services.CatalogUi.RecentInvalidations(TimeSpan.FromMinutes(5))}";
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return "process state unavailable";
        }
    }

    /// <summary>The middleware: header on every response, a warning for slow requests.</summary>
    public static async Task Middleware(HttpContext ctx, Func<Task> next, ILogger log, int slowMs)
    {
        var t = Begin();
        var sw = Stopwatch.StartNew();
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers["Server-Timing"] =
                $"db;dur={t.DbMs:0};desc=\"{t.Count} queries\", app;dur={sw.Elapsed.TotalMilliseconds:0}";
            return Task.CompletedTask;
        });
        try { await next(); }
        finally
        {
            sw.Stop();
            if (sw.ElapsedMilliseconds >= 500)
            {
                Recent.Enqueue(new Slow(DateTime.UtcNow, ctx.Request.Method, ctx.Request.Path.Value ?? "", ctx.Response.StatusCode,
                                        sw.ElapsedMilliseconds, Math.Round(t.DbMs), t.Count, Math.Round(t.SlowestMs), t.SlowestSql));
                while (Recent.Count > 300) Recent.TryDequeue(out _);
            }
            if (sw.ElapsedMilliseconds >= slowMs)
                log.LogWarning("Slow request {Method} {Path} -> {Status}: {TotalMs} ms, database {DbMs:0} ms in {Count} commands, slowest {SlowMs:0} ms: {Sql} | {Process}",
                    ctx.Request.Method, ctx.Request.Path.Value, ctx.Response.StatusCode, sw.ElapsedMilliseconds, t.DbMs, t.Count, t.SlowestMs, t.SlowestSql ?? "-",
                    ProcessState());
        }
    }
}

/// <summary>S2.0.2: feeds <see cref="RequestTiming"/> (a reader counts until it is disposed, so row reading is included).</summary>
public sealed class RequestTimingInterceptor : DbCommandInterceptor
{
    // EF calls this for synchronous and asynchronous readers alike (there is no async variant)
    public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
    { RequestTiming.Current?.Add(eventData.Duration, command.CommandText); return result; }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    { RequestTiming.Current?.Add(eventData.Duration, command.CommandText); return ValueTask.FromResult(result); }

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData eventData, int result)
    { RequestTiming.Current?.Add(eventData.Duration, command.CommandText); return result; }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    { RequestTiming.Current?.Add(eventData.Duration, command.CommandText); return ValueTask.FromResult(result); }

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData eventData, object? result)
    { RequestTiming.Current?.Add(eventData.Duration, command.CommandText); return result; }
}

/// <summary>
/// S2.0.2: list pages load versions without their large review columns. S2.0.6: the light rows of ALL versions are
/// kept in process memory (a few hundred rows): on the data share every uncached page read costs about 50 ms, and
/// SQLite's page cache did not survive pauses, so every list page read the version table again (7 to 22 s). A write
/// to packages or versions (AppDbContext.SaveChanges, CatalogUi.Invalidate) starts a new generation and the next
/// caller loads afresh; without writes the rows are refreshed in the background after ten minutes (download counters
/// change without a generation, so they may lag that long). Callers always get their own copies.
/// </summary>
public static class LightVersions
{
    private static readonly Func<PackageVersion, PackageVersion> Copy = PackageVersion.Light.Compile();
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromMinutes(10);
    private static readonly object Gate = new();
    private static IServiceScopeFactory? _scopes;
    private static (long Gen, DateTime At, List<PackageVersion> Rows)? _cache;
    private static Task<List<PackageVersion>>? _loading;
    private static long _loadingGen = -1;

    /// <summary>Called once at start-up: loads run in a scope of their own, not in a request's context.</summary>
    public static void Init(IServiceScopeFactory scopes) => _scopes = scopes;

    /// <summary>Copies of the light rows of every version (all statuses).</summary>
    public static async Task<List<PackageVersion>> AllAsync(AppDbContext db)
    {
        var gen = Services.CatalogUi.VersionGeneration;   // S2.8.12: only writes that may touch versions
        Task<List<PackageVersion>> task;
        lock (Gate)
        {
            if (_cache is { } c && c.Gen == gen)
            {
                if (DateTime.UtcNow - c.At > RefreshAfter) StartLoad(gen, db);   // stale: refresh behind the scenes
                return c.Rows.Select(Copy).ToList();
            }
            task = StartLoad(gen, db);
        }
        var rows = await task;
        return rows.Select(Copy).ToList();
    }

    // one load at a time per generation; callers of the same generation wait for the same task
    private static Task<List<PackageVersion>> StartLoad(long gen, AppDbContext db)
    {
        if (_loading is not null && _loadingGen == gen && !_loading.IsCompleted) return _loading;
        _loadingGen = gen;
        _loading = _scopes is null ? LoadWith(db, gen) : Task.Run(() => LoadInScope(gen));
        return _loading;
    }

    private static async Task<List<PackageVersion>> LoadInScope(long gen)
    {
        using var scope = _scopes!.CreateScope();
        return await LoadWith(scope.ServiceProvider.GetRequiredService<AppDbContext>(), gen);
    }

    // S2.8.12: manifest and changelog of a version never change after the upload (SubmissionService writes them once),
    // and they are most of what a light row weighs (about 20 KB a version). They are read once per version and kept
    // here, keyed by id and package hash (a restore may bring other rows under the same id); a reload reads the small
    // columns only. On production reading every manifest again over the data share took 12 to 16 s.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Id, string Sha), (string Changelog, string Manifest)> Texts = new();

    private static async Task<List<PackageVersion>> LoadWith(AppDbContext db, long gen)
    {
        var rows = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.PackageVersions).Select(PackageVersion.Small));
        // this load's own copy of the texts, so a parallel load that drops old entries cannot take them away mid-way
        var local = new Dictionary<(int, string), (string Changelog, string Manifest)>();
        foreach (var r in rows)
            if (Texts.TryGetValue((r.Id, r.Sha256), out var known)) local[(r.Id, r.Sha256)] = known;
        var missing = rows.Where(r => !local.ContainsKey((r.Id, r.Sha256))).Select(r => r.Id).ToList();
        foreach (var chunk in missing.Chunk(400))
        {
            var texts = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
                Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(db.PackageVersions)
                    .Where(v => chunk.Contains(v.Id)).Select(v => new { v.Id, v.Sha256, v.Changelog, v.ManifestJson }));
            foreach (var t in texts) Texts[(t.Id, t.Sha256)] = local[(t.Id, t.Sha256)] = (t.Changelog, t.ManifestJson);
        }
        rows.RemoveAll(r => !local.ContainsKey((r.Id, r.Sha256)));   // deleted between the two reads
        foreach (var r in rows)
        {
            var t = local[(r.Id, r.Sha256)];
            r.Changelog = t.Changelog; r.ManifestJson = t.Manifest;
        }
        lock (Gate)
        {
            // texts of versions that are gone (only by the newest load, which saw every current version)
            if (_cache is null || _cache.Value.Gen <= gen)
                foreach (var k in Texts.Keys) if (!local.ContainsKey(k)) Texts.TryRemove(k, out _);
            // a write during the load started a newer generation: keep the rows only if they are still current
            if (_cache is null || _cache.Value.Gen <= gen) _cache = (gen, DateTime.UtcNow, rows);
        }
        return rows;
    }

    /// <summary>
    /// Fills <c>Versions</c> of the given packages with copies of their light rows. Only for packages loaded with
    /// AsNoTracking and pages that do not save them (the rows are not tracked).
    /// </summary>
    public static async Task AttachAsync(AppDbContext db, IReadOnlyCollection<Package> packages)
    {
        if (packages.Count == 0) return;
        var ids = packages.Select(p => p.Id).ToHashSet();
        var rows = (await AllAsync(db)).Where(v => ids.Contains(v.PackageId)).ToLookup(v => v.PackageId);
        foreach (var p in packages) p.Versions = rows[p.Id].ToList();
    }
}
