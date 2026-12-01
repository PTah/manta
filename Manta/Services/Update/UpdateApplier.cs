using System.Diagnostics;

namespace Manta.Services.Update;

/// <summary>Самоподмена exe по образцу NotCursor: тот же бинарь с --apply-update.</summary>
public static class UpdateApplier
{
    public const string ApplyFlag = "--apply-update";

    public static bool TryHandle(string[] args)
    {
        if (!args.Contains(ApplyFlag, StringComparer.OrdinalIgnoreCase))
            return false;

        var waitPid = GetInt(args, "--wait-pid");
        var neu = GetString(args, "--new");
        var target = GetString(args, "--target");
        var logPath = GetString(args, "--log") ?? Path.Combine(Path.GetTempPath(), "manta-apply.log");

        Environment.Exit(Apply(waitPid, neu, target, logPath));
        return true;
    }

    public static void SpawnSwap(string stageDir, string newExe, string targetExe)
    {
        var logPath = Path.Combine(stageDir, "apply.log");
        var psi = new ProcessStartInfo
        {
            FileName = newExe,
            WorkingDirectory = stageDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(ApplyFlag);
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add("--new");
        psi.ArgumentList.Add(newExe);
        psi.ArgumentList.Add("--target");
        psi.ArgumentList.Add(targetExe);
        psi.ArgumentList.Add("--log");
        psi.ArgumentList.Add(logPath);

        var helper = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить helper обновления.");
        AppLog.Info($"Spawned update helper pid={helper.Id}, log={logPath}");

        // Дать helper время стартовать, затем выходим.
        Thread.Sleep(800);
        System.Windows.Application.Current?.Shutdown();
        Environment.Exit(0);
    }

    private static int Apply(int waitPid, string? newExe, string? target, string logPath)
    {
        void Note(string msg)
        {
            try
            {
                File.AppendAllText(logPath, $"{DateTime.Now:o} {msg}{Environment.NewLine}");
            }
            catch { /* ignore */ }
        }

        Note($"apply start waitPid={waitPid} new={newExe} target={target}");
        if (string.IsNullOrWhiteSpace(newExe) || string.IsNullOrWhiteSpace(target))
        {
            Note("missing --new/--target");
            return 2;
        }

        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (waitPid > 0 && DateTime.UtcNow < deadline)
        {
            if (!IsAlive(waitPid))
                break;
            Thread.Sleep(150);
        }

        if (waitPid > 0 && IsAlive(waitPid))
        {
            Note("old process still alive, terminating");
            try
            {
                Process.GetProcessById(waitPid).Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                Note("kill failed: " + ex.Message);
            }
        }

        Thread.Sleep(800);
        var old = target + ".old";
        try { if (File.Exists(old)) File.Delete(old); } catch { /* ignore */ }

        try
        {
            if (File.Exists(target))
                File.Move(target, old);
        }
        catch (Exception ex)
        {
            Note("move to .old failed: " + ex.Message);
        }

        var replaced = false;
        try
        {
            File.Copy(newExe, target, overwrite: true);
            replaced = true;
            Note("exe replaced");
        }
        catch (Exception ex)
        {
            Note("copy new exe failed: " + ex.Message);
        }

        if (!replaced)
        {
            try
            {
                if (File.Exists(old))
                    File.Move(old, target);
                Note("restored previous exe");
            }
            catch { /* ignore */ }
        }
        else
        {
            try { File.Delete(old); } catch { /* ignore */ }
        }

        if (!File.Exists(target))
        {
            Note("FATAL: target missing after swap");
            return 1;
        }

        for (var i = 0; i < 3; i++)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = target,
                    WorkingDirectory = Path.GetDirectoryName(target)!,
                    UseShellExecute = true
                });
                Note($"relaunched attempt={i + 1}");
                break;
            }
            catch (Exception ex)
            {
                Note("relaunch failed: " + ex.Message);
                Thread.Sleep(1000);
            }
        }

        Thread.Sleep(1500);
        return 0;
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            var p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetString(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static int GetInt(string[] args, string name)
    {
        var s = GetString(args, name);
        return int.TryParse(s, out var n) ? n : 0;
    }
}
