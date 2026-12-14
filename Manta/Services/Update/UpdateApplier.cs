using System.Diagnostics;

namespace Manta.Services.Update;

/// <summary>Самоподмена каталога приложения (как NotCursor): helper --apply-update.</summary>
public static class UpdateApplier
{
    public const string ApplyFlag = "--apply-update";

    public static bool TryHandle(string[] args)
    {
        if (!args.Contains(ApplyFlag, StringComparer.OrdinalIgnoreCase))
            return false;

        var waitPid = GetInt(args, "--wait-pid");
        var newDir = GetString(args, "--new-dir");
        var targetDir = GetString(args, "--target-dir");
        var relaunch = GetString(args, "--relaunch");
        var logPath = GetString(args, "--log") ?? Path.Combine(Path.GetTempPath(), "manta-apply.log");

        Environment.Exit(Apply(waitPid, newDir, targetDir, relaunch, logPath));
        return true;
    }

    public static void SpawnSwap(string stageDir, string unpackedDir, string targetExe)
    {
        var targetDir = Path.GetDirectoryName(targetExe)
                        ?? throw new InvalidOperationException("Нет каталога цели.");
        var helperExe = Directory.EnumerateFiles(unpackedDir, "Manta.exe", SearchOption.TopDirectoryOnly).FirstOrDefault()
                        ?? Directory.EnumerateFiles(unpackedDir, "Manta.exe", SearchOption.AllDirectories).FirstOrDefault()
                        ?? throw new FileNotFoundException("Manta.exe в обновлении не найден.");

        var logPath = Path.Combine(stageDir, "apply.log");
        var psi = new ProcessStartInfo
        {
            FileName = helperExe,
            WorkingDirectory = stageDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add(ApplyFlag);
        psi.ArgumentList.Add("--wait-pid");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add("--new-dir");
        psi.ArgumentList.Add(unpackedDir);
        psi.ArgumentList.Add("--target-dir");
        psi.ArgumentList.Add(targetDir);
        psi.ArgumentList.Add("--relaunch");
        psi.ArgumentList.Add(Path.Combine(targetDir, "Manta.exe"));
        psi.ArgumentList.Add("--log");
        psi.ArgumentList.Add(logPath);

        var helper = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить helper обновления.");
        AppLog.Info($"Spawned update helper pid={helper.Id}, log={logPath}");
        Thread.Sleep(400);

        // Environment.Exit ниже обрывает Closing — сохранить геометрию окна заранее.
        try
        {
            var app = System.Windows.Application.Current;
            void PersistAndShutdown()
            {
                try
                {
                    if (app?.MainWindow is global::Manta.MainWindow mw)
                        mw.PersistUiState();
                }
                catch (Exception ex)
                {
                    AppLog.Warn("Persist before update exit: " + ex.Message);
                }

                try { app?.Shutdown(); }
                catch (Exception ex) { AppLog.Warn($"Shutdown after update: {ex.Message}"); }
            }

            if (app?.Dispatcher is { } dispatcher)
            {
                if (dispatcher.CheckAccess())
                    PersistAndShutdown();
                else
                    dispatcher.Invoke(PersistAndShutdown);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Shutdown after update: {ex.Message}");
        }

        Environment.Exit(0);
    }

    private static int Apply(int waitPid, string? newDir, string? targetDir, string? relaunch, string logPath)
    {
        void Note(string msg)
        {
            try { File.AppendAllText(logPath, $"{RuDate.NowDateTimeMs()} {msg}{Environment.NewLine}"); }
            catch { /* ignore */ }
        }

        Note($"apply start waitPid={waitPid} newDir={newDir} targetDir={targetDir}");
        if (string.IsNullOrWhiteSpace(newDir) || string.IsNullOrWhiteSpace(targetDir))
        {
            Note("missing --new-dir/--target-dir");
            return 2;
        }

        var deadline = DateTime.UtcNow.AddSeconds(45);
        while (waitPid > 0 && DateTime.UtcNow < deadline)
        {
            if (!IsAlive(waitPid)) break;
            Thread.Sleep(150);
        }

        if (waitPid > 0 && IsAlive(waitPid))
        {
            Note("old process still alive, terminating");
            try { Process.GetProcessById(waitPid).Kill(entireProcessTree: true); }
            catch (Exception ex) { Note("kill failed: " + ex.Message); }
        }

        Thread.Sleep(800);

        try
        {
            SyncDirectory(newDir, targetDir, Note);
            Note("directory synced");
        }
        catch (Exception ex)
        {
            Note("sync failed: " + ex.Message);
            return 1;
        }

        relaunch ??= Path.Combine(targetDir, "Manta.exe");
        if (!File.Exists(relaunch))
        {
            Note("FATAL: relaunch target missing");
            return 1;
        }

        for (var i = 0; i < 3; i++)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = relaunch,
                    WorkingDirectory = targetDir,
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

    private static void SyncDirectory(string sourceRoot, string targetRoot, Action<string> note)
    {
        Directory.CreateDirectory(targetRoot);
        var sourceFiles = Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories);
        foreach (var src in sourceFiles)
        {
            var rel = Path.GetRelativePath(sourceRoot, src);
            // Не затираем пользовательские данные portable.
            if (rel.StartsWith("data" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                rel.Equals("data", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dst = Path.Combine(targetRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            var tmp = dst + ".new";
            File.Copy(src, tmp, overwrite: true);
            if (File.Exists(dst))
            {
                var old = dst + ".old";
                try { if (File.Exists(old)) File.Delete(old); } catch { /* ignore */ }
                try
                {
                    File.Move(dst, old, overwrite: true);
                }
                catch (Exception ex)
                {
                    note($"move old failed {rel}: {ex.Message}");
                }
            }

            File.Move(tmp, dst, overwrite: true);
            try { File.Delete(dst + ".old"); } catch { /* ignore */ }
        }
    }

    private static bool IsAlive(int pid)
    {
        try { return !Process.GetProcessById(pid).HasExited; }
        catch { return false; }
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
