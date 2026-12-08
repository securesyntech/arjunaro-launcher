using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Ro3Emu.Launcher;

/// <summary>
/// Installs or updates the game with RO3Emu.exe ("install" / "update"), which downloads from Genesis' own update
/// servers and checks every file against Genesis' signature. RO3Emu prints no progress when its output is redirected,
/// so progress is estimated from the bytes the process writes to disk: the downloaded packages, then the unpacked files.
/// </summary>
public static class GameInstaller
{
    public sealed record Progress(string Stage, long Done, long Total);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IoCounters counters);

    private static readonly Regex SizeRx = new(@"([\d.,]+)\s*(B|KB|MB|GB|TB)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static long ParseSize(string text)
    {
        Match m = SizeRx.Match(text);
        if (!m.Success) return 0;
        if (!double.TryParse(m.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) return 0;
        double unit = m.Groups[2].Value.ToUpperInvariant() switch
        {
            "KB" => 1024d, "MB" => 1024d * 1024, "GB" => 1024d * 1024 * 1024, "TB" => 1024d * 1024 * 1024 * 1024, _ => 1d
        };
        return (long)(value * unit);
    }

    /// <summary>Total size of the files under <paramref name="dir"/> (0 when it does not exist yet).</summary>
    private static long FolderSize(string dir)
    {
        long sum = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
            foreach (FileInfo f in new DirectoryInfo(dir).EnumerateFiles("*", opts)) sum += f.Length;
        }
        catch { }
        return sum;
    }

    /// <summary>Runs RO3Emu.exe install|update for <paramref name="gameDir"/>. Returns null on success, or an error message.
    /// Cancelling stops RO3Emu; what it downloaded is kept, and the next run continues from there.</summary>
    public static async Task<string?> RunAsync(string ro3emu, string verb, string gameDir, Action<Progress> onProgress,
        Action<string> onLog, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ro3emu,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // RO3Emu waits for a key press at the end when it thinks it owns a console window; with its input
            // redirected (and closed right after start) that wait ends at once instead of hanging the launcher.
            RedirectStandardInput = true,
            WorkingDirectory = Path.GetDirectoryName(ro3emu) ?? gameDir
        };
        foreach (string arg in new[] { verb, gameDir, "--yes" }) psi.ArgumentList.Add(arg);
        bool finished = false;          // RO3Emu said the work is done (see OnLine)
        var finishedAt = new Stopwatch();

        // Parts kept from a paused download count as done: RO3Emu continues them instead of starting again.
        long resumed = 0;
        try
        {
            string downloads = Path.Combine(Path.GetDirectoryName(ro3emu) ?? "", "downloads");
            if (Directory.Exists(downloads))
            {
                foreach (FileInfo f in new DirectoryInfo(downloads).EnumerateFiles()) resumed += f.Length;
            }
        }
        catch { }

        // Stages, as RO3Emu prints them:
        //   "> Asking Genesis' update servers..."  -> contacting (manifest + signature, 20-60 s)
        //   "> Comparing N files with <dir>"       -> verifying  (reads and hashes every file already there)
        //   "> Downloading the game"               -> downloading / assembling (see the progress loop)
        string stage = "contacting";
        long toGet = 0, download = 0;
        var last = new List<string>();
        object gate = new();

        void OnLine(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string t = line.Trim();
            lock (gate)
            {
                if (last.Count >= 6) last.RemoveAt(0);
                last.Add(t);
                // "the game is complete and up to date" / "N files written and checked in ...": the work is done
                if (t.Contains("complete and up to date", StringComparison.OrdinalIgnoreCase)
                    || (t.Contains("files written and checked", StringComparison.OrdinalIgnoreCase)))
                {
                    finished = true;
                    finishedAt.Restart();
                }
                if (t.Contains(" to get (", StringComparison.Ordinal)) toGet = ParseSize(t[t.IndexOf(" to get (", StringComparison.Ordinal)..]);
                else if (t.StartsWith("Download:", StringComparison.OrdinalIgnoreCase)) download = ParseSize(t);
                else if (t.StartsWith(">", StringComparison.Ordinal))
                {
                    string l = t.ToLowerInvariant();
                    stage = l.Contains("asking") ? "contacting"
                        : l.Contains("comparing") ? "verifying"
                        : l.Contains("download") ? "downloading"
                        : (l.Contains("unpack") || l.Contains("extract") || l.Contains("install")) ? "assembling"
                        : stage;
                }
            }
            onLog(t);
        }

        using var process = new Process { StartInfo = psi };
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            return Strings.Get("game.error", ex.Message);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try { process.StandardInput.Close(); } catch { }

        // The game folder's size before RO3Emu starts: what it adds on top is the "installing" part of the work.
        long baseline = FolderSize(gameDir);
        long installed = 0;
        long readAtVerify = -1;
        var folderClock = Stopwatch.StartNew();

        try
        {
            while (!process.HasExited)
            {
                try { await Task.Delay(1000, ct); }
                catch (OperationCanceledException) { break; }
                bool doneButWaiting;
                lock (gate) doneButWaiting = finished && finishedAt.Elapsed > TimeSpan.FromSeconds(8);
                if (doneButWaiting)
                {
                    // RO3Emu reported success but is still waiting (for a key press): stop it and treat it as done.
                    onLog("[launcher] RO3Emu finished but did not exit; closing it.");
                    try { process.Kill(entireProcessTree: true); } catch { }
                    try { await process.WaitForExitAsync(CancellationToken.None); } catch { }
                    return null;
                }
                long written = 0, read = 0;
                try
                {
                    if (GetProcessIoCounters(process.Handle, out IoCounters io))
                    {
                        written = (long)io.WriteTransferCount;
                        read = (long)io.ReadTransferCount;
                    }
                }
                catch { }
                lock (gate)
                {
                    if (stage == "contacting")
                    {
                        onProgress(new Progress("contacting", 0, 0));
                        continue;
                    }
                    if (stage == "verifying")
                    {
                        // Checking the files already there: RO3Emu reads every one of them, so the bytes it has read
                        // against the folder's size is an honest bar (an empty folder is checked in a moment).
                        if (readAtVerify < 0) readAtVerify = read;
                        long checkedBytes = Math.Max(0, read - readAtVerify);
                        onProgress(baseline > 0
                            ? new Progress("verifying", Math.Min(checkedBytes, (long)(baseline * 0.995)), baseline)
                            : new Progress("verifying", 0, 0));
                        continue;
                    }
                    if (download <= 0 && toGet <= 0)
                    {
                        onProgress(new Progress(stage, 0, 0));
                        continue;
                    }
                    // RO3Emu writes every byte twice: into the downloaded package, then unpacked into the game folder.
                    // The folder's growth tells the unpacking apart, so the bar shows two honest phases:
                    //   Downloading      packages bytes / download size
                    //   Installing files folder growth  / size still to get
                    // Walking ~38,000 files costs a little CPU: every 15 s while the download runs, every 3 s once unpacking.
                    bool likelyUnpacking = download <= 0 || resumed + written - installed >= download * 0.99;
                    if (folderClock.ElapsedMilliseconds >= (likelyUnpacking ? 3000 : 15000))
                    {
                        installed = Math.Max(0, FolderSize(gameDir) - baseline);
                        folderClock.Restart();
                    }
                    long downloaded = Math.Min(download, Math.Max(0, resumed + written - installed));
                    bool downloading = download > 0 && downloaded < download * 0.995;
                    if (downloading)
                    {
                        onProgress(new Progress("downloading", downloaded, download));
                    }
                    else
                    {
                        long total = toGet > 0 ? toGet : download;
                        onProgress(new Progress("assembling", Math.Min(installed, (long)(total * 0.995)), total));
                    }
                }
            }

            if (ct.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                try { await process.WaitForExitAsync(CancellationToken.None); } catch { }
                throw new OperationCanceledException(ct);
            }

            await process.WaitForExitAsync(CancellationToken.None);
            if (process.ExitCode == 0) return null;
            string details;
            lock (gate) details = last.Count > 0 ? ": " + string.Join(" | ", last.GetRange(Math.Max(0, last.Count - 3), Math.Min(3, last.Count))) : "";
            return Strings.Get("game.install.exit", process.ExitCode, details);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
            }
        }
    }
}
