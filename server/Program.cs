global using System.Runtime.InteropServices;
global using System.Text.Json;
global using System.ComponentModel;
global using System.Collections.Concurrent;
global using System.Security.Cryptography;
global using MacStorageAtlas.Core.Scanning;
global using MacStorageAtlas.Core.Items;
global using MacStorageAtlas.Core.Insights;
global using MacStorageAtlas.Platform.Mac;
global using ModelContextProtocol.Server;
global using ModelContextProtocol;
global using static Native;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

if (!OperatingSystem.IsMacOS()) return;
umask(63);
Directory.CreateDirectory(Store);
if (new DirectoryInfo(Store).LinkTarget != null) throw new IOException("Unsupported store link");
File.SetUnixFileMode(Store, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
var builder = Host.CreateEmptyApplicationBuilder(null);
builder.Logging.ClearProviders();
builder.Services.AddSingleton<Selections>().AddSingleton<History>().AddSingleton<Engine>().AddSingleton<Review>();
builder.Services.AddMcpServer().WithStdioServerTransport().WithTools<Api>();
await builder.Build().RunAsync();

static class Native
{
    public static string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string Store = Home + "/Library/Application Support/AtlasMCP";
    public static string Helper = AppContext.BaseDirectory + "Atlas Review.app/Contents/MacOS/AtlasReview";
    [DllImport("libc")] public static extern int umask(int mask);
    [DllImport("guard")] public static extern int probe(string path, [Out] long[] data);
    [DllImport("guard")] public static extern int localdisk(string path);
    [DllImport("guard")] public static extern int safeopen(string path);
    [DllImport("guard")] static extern int fingerprint(string path, string home, [Out] byte[] result);
    [DllImport("guard")] static extern int cachekind(string path, string home);
    public static int Cache(string path) => cachekind(path, Home);
    public static string? Stamp(string path)
    {
        if (Path.GetFileName(path).StartsWith('.')) return null; var dir = Path.GetDirectoryName(path);
        if ((Cache(path) == 0 && ((dir != Home + "/Downloads" && dir != Home + "/Atlas Review Test") || !System.Text.RegularExpressions.Regex.IsMatch(Path.GetExtension(path).ToLowerInvariant(), @"^\.(txt|zip|jpg|jpeg|png|mp4|mov|pdf|dmg|tar|gz|webp|wav|mp3)$"))) || Sensitive(path)) return null;
        var buf = new byte[512]; return fingerprint(path, Home, buf) == 1 ? System.Text.Encoding.UTF8.GetString(buf).TrimEnd('\0') : null;
    }
    public static bool Sensitive(string p) => p.Split('/').Any(x => System.Text.RegularExpressions.Regex.IsMatch(x, @"(?i)(password|secret|credential|token|private.key|keychain|wallet|auth\.json|\.env($|\.)|\.ssh|\.gnupg|\.aws|\.kube|\.netrc|\.npmrc|id_rsa|id_ed25519|\.(key|pem|p12|pfx|kdbx)$|^\.trashes?$|^AtlasMCP$|^Cookies$|^Login Data$|^Local State$|^\.gnupg$|^\.docker$|^\.git-credentials$|^\.zsh_history$|^\.bash_history$|^\.configstore$|^\.vault$|^\.azure$|^\.npmrc$|^\.pypirc$|^\.authinfo$|^\.password-store$|^Mobile Documents$|^CloudStorage$|icloud|dropbox|onedrive|google drive|backups.backupdb)", System.Text.RegularExpressions.RegexOptions.Compiled));
    public static string Id() => Guid.NewGuid().ToString("N");
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static string Hash(string p) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(p)))[..32];
    public static McpException Error(string s) => new(s);
    public static string Show(string p, string view) => view == "normal" ? string.Concat(p.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format ? $"\\u{(int)c:x4}" : c.ToString())) : "[private]";
}
