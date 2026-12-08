using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Ro3Emu.Launcher;

/// <summary>
/// Checks "version.json" in the release repository for a newer launcher and installs it.
/// The installer is downloaded only from the repository's own host, checked against the SHA-256 in version.json,
/// and run silently; it closes this launcher, upgrades it in place (same folder, settings kept) and starts it again.
/// </summary>
public sealed class LauncherUpdater
{
    public sealed class Release
    {
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("url")] public string Url { get; set; } = "";
        [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
        [JsonPropertyName("size")] public long Size { get; set; }
        [JsonPropertyName("notes")] public string? Notes { get; set; }
        [JsonPropertyName("mandatory")] public bool Mandatory { get; set; }
    }

    private readonly Uri _repository;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };

    public LauncherUpdater(Uri repository)
    {
        _repository = repository;
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ArjunaRO-Launcher");
    }

    /// <summary>The newer release, or null when this launcher is current or the check failed.</summary>
    public async Task<Release?> CheckAsync(string currentVersion, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        Uri versionUri = new Uri(_repository, "version.json?t=" + DateTime.UtcNow.Ticks);
        string json = await _http.GetStringAsync(versionUri, cts.Token);
        Release? rel = JsonSerializer.Deserialize<Release>(json);
        if (rel == null || !System.Version.TryParse(rel.Version, out var remote) || !System.Version.TryParse(currentVersion, out var local))
        {
            return null;
        }
        if (remote <= local)
        {
            return null;
        }
        if (!IsTrustedUrl(rel.Url, out _) || rel.Sha256.Length != 64)
        {
            return null;
        }
        return rel;
    }

    /// <summary>Only https downloads from the repository's own host are accepted.</summary>
    public bool IsTrustedUrl(string url, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(_repository, url, out var u) || u.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }
        if (!string.Equals(u.Host, _repository.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        uri = u;
        return true;
    }

    /// <summary>Downloads the installer and checks its SHA-256. Returns the local path.</summary>
    public async Task<string> DownloadAsync(Release rel, Action<long, long> progress, CancellationToken ct)
    {
        if (!IsTrustedUrl(rel.Url, out var uri))
        {
            throw new InvalidOperationException("Untrusted update address.");
        }
        string dir = Path.Combine(Path.GetTempPath(), "ArjunaRO-update");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, Path.GetFileName(uri!.AbsolutePath));
        using (var resp = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? rel.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(file);
            byte[] buf = new byte[81920];
            long done = 0;
            int n;
            var sw = Stopwatch.StartNew();
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (sw.ElapsedMilliseconds > 250)
                {
                    progress(done, total);
                    sw.Restart();
                }
            }
            progress(done, total);
        }
        string hash;
        await using (var fs = File.OpenRead(file))
        {
            hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
        }
        if (!string.Equals(hash, rel.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(file); } catch { }
            throw new InvalidOperationException("The downloaded update failed its integrity check.");
        }
        return file;
    }

    /// <summary>Starts the installer silently; it closes this launcher, upgrades it and starts the new one.</summary>
    public static void RunInstaller(string installer)
    {
        Process.Start(new ProcessStartInfo(installer)
        {
            UseShellExecute = true,
            Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /SP-"
        });
    }
}
