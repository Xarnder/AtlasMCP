using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MacStorageAtlas.Core.Items;
using ModelContextProtocol.Client;

namespace MacStorageAtlas.App.Services;

internal sealed class CodexClient : IAsyncDisposable
{
    private McpClient? _client;
    private readonly SemaphoreSlim _gate = new(1);
    public static string ItemId(string path) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32];

    public async Task<JsonElement> CallAsync(string name, object arguments, CancellationToken cancellation)
    {
        await _gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            _client ??= await McpClient.CreateAsync(new StdioClientTransport(new()
            {
                Name = "Atlas",
                Command = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".local", "bin", "atlas-mcp")
            }), cancellationToken: cancellation).ConfigureAwait(false);
            var result = await _client.CallToolAsync(name,
                JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(arguments)),
                cancellationToken: cancellation).ConfigureAwait(false);
            if (result.IsError == true || result.StructuredContent is not { } payload)
                throw new InvalidOperationException("Atlas could not validate the request. Check access, rescan the files and try again.");
            return payload.Clone();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<(string Scan, string Ticket, string Prompt)> PrepareAsync(DiskItem[] files, CancellationToken ct)
    {
        if (files.Length is < 1 or > 20 || files.Any(f => f.IsDirectory))
            throw new InvalidOperationException("Choose 1–20 individual files.");
        var roots = files.Select(f => Path.GetDirectoryName(f.Path)!).Distinct().ToArray();
        if (roots.Length > 12 || roots.Any(p => roots.Any(q => p != q && p.StartsWith(q.TrimEnd('/') + "/", StringComparison.Ordinal))))
            throw new InvalidOperationException("Choose files from up to 12 non-overlapping parent folders per prompt.");
        var job = await CallAsync("start_scan", new { roots, depth = 1, history = true, hidden = true, packages = false }, ct);
        var scan = job.GetProperty("job_id").GetString()!;
        while (true)
        {
            var progress = await CallAsync("get_scan_status", new { scan_id = scan }, ct);
            var state = progress.GetProperty("state").GetString();
            if (state is "completed" or "partial") break;
            if (state != "running") throw new InvalidOperationException("Metadata scan stopped. Check folder access.");
            await Task.Delay(200, ct);
        }
        foreach (var file in files)
        {
            var item = await CallAsync("inspect_path", new {scan_id=scan,item_id=ItemId(file.Path)},ct);
            if (file.Metadata.ModifiedTimeUtc is { } modified && modified.ToUnixTimeSeconds()!=item.GetProperty("modified").GetInt64())
                throw new InvalidOperationException("A selected file changed. Rescan before copying the prompt.");
        }
        var selection = await CallAsync("create_analysis_selection",
            new { scan_id = scan, item_ids = files.Select(f => ItemId(f.Path)).ToArray() }, ct);
        return (scan, selection.GetProperty("selection_id").GetString()!, selection.GetProperty("prompt").GetString()!);
    }

    public async ValueTask DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
    }
}
