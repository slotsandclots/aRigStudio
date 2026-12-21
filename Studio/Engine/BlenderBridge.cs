using System.Diagnostics;
using System.Text;

namespace Studio;

public sealed record BlenderProbeResult(bool Available, string? ExecutablePath, string? Version, string Message);

public sealed record BlenderRunResult(int ExitCode, string StdOut, string StdErr, TimeSpan Duration);

// Out-of-process bridge to a separately installed Blender binary (zero GPL Blender source inside aRigStudio).
// Runs Blender headlessly (`--background --factory-startup --python <script> -- <args>`).
// When Blender is not installed, all character features continue working normally and Blender-backed features
// report a clear plain-English message.
public static class BlenderBridge
{
    public const string MissingMessage =
        "Blender is not installed on this computer. Install Blender from blender.org (or set the ARIG_BLENDER environment variable to blender.exe) to use Blender-powered prop and world tools. All character tools still work without Blender.";

    public static string? FindExecutable(string? overridePath = null)
    {
        if (!string.IsNullOrWhiteSpace(overridePath))
            return File.Exists(overridePath) ? Path.GetFullPath(overridePath) : null;

        string? envPath = Environment.GetEnvironmentVariable("ARIG_BLENDER");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return Path.GetFullPath(envPath);

        // 1) Check PATH
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        string[] exeNames = OperatingSystem.IsWindows() ? ["blender.exe", "blender.cmd"] : ["blender"];
        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (string exe in exeNames)
            {
                string candidate = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }

        // 2) Standard OS install locations (newest Blender version first)
        if (OperatingSystem.IsWindows())
        {
            string[] roots =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Blender Foundation"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Blender Foundation"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Blender Foundation")
            ];
            var found = new List<string>();
            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string sub in Directory.GetDirectories(root, "Blender*"))
                {
                    string exe = Path.Combine(sub, "blender.exe");
                    if (File.Exists(exe)) found.Add(exe);
                }
            }
            if (found.Count > 0)
            {
                found.Sort(StringComparer.OrdinalIgnoreCase);
                return Path.GetFullPath(found[^1]);
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            string mac = "/Applications/Blender.app/Contents/MacOS/Blender";
            if (File.Exists(mac)) return mac;
        }
        else
        {
            foreach (string linux in new[] { "/usr/bin/blender", "/usr/local/bin/blender", "/snap/bin/blender" })
                if (File.Exists(linux)) return linux;
        }

        return null;
    }

    public static string FindScript(string scriptName, string? baseDir = null)
    {
        foreach (string root in CharacterRecipe.SearchRoots(baseDir))
        {
            string candidate = Path.Combine(root, "blender", scriptName);
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        throw new FileNotFoundException($"Could not find Blender helper script \"blender/{scriptName}\".");
    }

    public static BlenderProbeResult Probe(string? overridePath = null)
    {
        string? exe = FindExecutable(overridePath);
        if (exe == null)
            return new BlenderProbeResult(false, null, null, MissingMessage);

        try
        {
            var res = RunRaw(exe, ["--version"], 15_000);
            string firstLine = res.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "Blender";
            if (res.ExitCode == 0)
                return new BlenderProbeResult(true, exe, firstLine, $"Found {firstLine} at {exe}");
            return new BlenderProbeResult(false, exe, null, $"Blender at {exe} returned exit code {res.ExitCode}.");
        }
        catch (Exception ex)
        {
            return new BlenderProbeResult(false, exe, null, $"Could not start Blender at {exe}: {ex.Message}");
        }
    }

    public static BlenderRunResult RunScript(
        string scriptPath, IEnumerable<string> scriptArgs,
        int timeoutMs = 120_000, string? overridePath = null)
    {
        string? exe = FindExecutable(overridePath);
        if (exe == null)
            throw new InvalidOperationException(MissingMessage);
        if (!File.Exists(scriptPath))
            throw new FileNotFoundException($"Blender script not found: {scriptPath}");

        var args = new List<string> { "--background", "--factory-startup", "--python-exit-code", "1", "--python", scriptPath, "--" };
        args.AddRange(scriptArgs);
        var result = RunRaw(exe, args, timeoutMs);
        if (result.ExitCode != 0)
        {
            string detail = string.IsNullOrWhiteSpace(result.StdErr) ? result.StdOut : result.StdErr;
            string tail = detail.Length > 800 ? detail[^800..] : detail;
            throw new InvalidOperationException($"Blender failed (exit code {result.ExitCode}): {tail.Trim()}");
        }
        return result;
    }

    static BlenderRunResult RunRaw(string exe, IEnumerable<string> args, int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        var sw = Stopwatch.StartNew();
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Could not launch Blender process ({exe}).");

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) stdout.AppendLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) stderr.AppendLine(e.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"Blender timed out after {timeoutMs / 1000} seconds.");
        }
        proc.WaitForExit();
        sw.Stop();
        return new BlenderRunResult(proc.ExitCode, stdout.ToString(), stderr.ToString(), sw.Elapsed);
    }
}
