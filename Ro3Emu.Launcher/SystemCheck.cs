using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Ro3Emu.Launcher;

/// <summary>
/// What the player's PC can run, checked before Play (a DirectX 11 graphics card and enough memory), and the
/// diagnostics zip players send to the staff: launcher and RO3Emu logs plus a short system summary.
/// Nothing here reads passwords or the saved sign-in (data\session.bin, data\auth.db are never included).
/// </summary>
public static class SystemCheck
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    // D3D11CreateDevice with no adapter (the default one), hardware driver, asking only for feature level 11_0.
    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
        int[] featureLevels, uint featureLevelCount, uint sdkVersion, out IntPtr device, out int featureLevel, out IntPtr context);

    public static double TotalMemoryGb()
    {
        var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref m) ? m.ullTotalPhys / 1024d / 1024d / 1024d : 0;
    }

    /// <summary>True when the default graphics card runs Direct3D 11 in hardware (what Ragnarok 3 needs).</summary>
    public static bool HasDirectX11()
    {
        try
        {
            const int D3D_DRIVER_TYPE_HARDWARE = 1;
            const int D3D_FEATURE_LEVEL_11_0 = 0xb000;
            const uint D3D11_SDK_VERSION = 7;
            int hr = D3D11CreateDevice(IntPtr.Zero, D3D_DRIVER_TYPE_HARDWARE, IntPtr.Zero, 0,
                new[] { D3D_FEATURE_LEVEL_11_0 }, 1, D3D11_SDK_VERSION, out IntPtr device, out _, out IntPtr context);
            if (context != IntPtr.Zero) Marshal.Release(context);
            if (device != IntPtr.Zero) Marshal.Release(device);
            return hr >= 0;
        }
        catch
        {
            return true; // cannot tell: do not block the player
        }
    }

    /// <summary>A warning to show before Play, or null when the PC looks fine.</summary>
    public static string? PlayWarning()
    {
        if (!HasDirectX11())
        {
            return Strings.Get("pc.nodx11");
        }
        double ram = TotalMemoryGb();
        if (ram > 0 && ram < 5.5)
        {
            return Strings.Get("pc.lowram", Math.Round(ram, 1));
        }
        return null;
    }

    public static string Summary(string gameDir)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Time (UTC): {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Windows: {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
        sb.AppendLine($"CPU threads: {Environment.ProcessorCount}");
        sb.AppendLine($"Memory: {TotalMemoryGb():0.0} GB");
        sb.AppendLine($"DirectX 11 (hardware): {(HasDirectX11() ? "yes" : "NO")}");
        sb.AppendLine($"Launcher: {typeof(SystemCheck).Assembly.GetName().Version}");
        sb.AppendLine($"Game folder: {gameDir}  (ro3.exe present: {File.Exists(Path.Combine(gameDir, "ro3.exe"))})");
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(gameDir))!);
            sb.AppendLine($"Game drive {drive.Name}: {drive.AvailableFreeSpace / 1024d / 1024 / 1024:0.0} GB free of {drive.TotalSize / 1024d / 1024 / 1024:0.0} GB");
        }
        catch { }
        return sb.ToString();
    }

    /// <summary>Writes ArjunaRO-diagnostics-*.zip to the Desktop and returns its path.</summary>
    public static string WriteDiagnostics(string launcherDir, string gameDir, string productName)
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string safeName = new string(productName.Where(char.IsLetterOrDigit).ToArray());
        string zipPath = Path.Combine(desktop, $"{(safeName.Length > 0 ? safeName : "Launcher")}-diagnostics-{DateTime.Now:yyyyMMdd-HHmm}.zip");
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        var entry = zip.CreateEntry("system.txt");
        using (var w = new StreamWriter(entry.Open())) w.Write(Summary(gameDir));

        void AddFile(string path, string name)
        {
            try
            {
                if (!File.Exists(path)) return;
                // logs may still be open for writing: copy through a shared read
                using var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                src.CopyTo(dst);
            }
            catch { }
        }
        AddFile(Path.Combine(launcherDir, "launcher.log"), "launcher.log");
        AddFile(Path.Combine(launcherDir, "RO3Emu.settings.json"), "RO3Emu.settings.json");
        string logs = Path.Combine(launcherDir, "logs");
        if (Directory.Exists(logs))
        {
            foreach (var f in new DirectoryInfo(logs).EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc).Take(10))
            {
                AddFile(f.FullName, "logs/" + f.Name);
            }
        }
        return zipPath;
    }
}
