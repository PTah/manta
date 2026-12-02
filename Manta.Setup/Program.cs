using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Manta.Setup;

internal static class Program
{
    private const string AppName = "Manta";
    private static readonly string DefaultDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Manta");

    [STAThread]
    private static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var silent = args.Any(a => string.Equals(a, "/S", StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(a, "/silent", StringComparison.OrdinalIgnoreCase));
        var uninstall = args.Any(a => string.Equals(a, "/uninstall", StringComparison.OrdinalIgnoreCase));
        var dir = GetArg(args, "/DIR=") ?? DefaultDir;

        try
        {
            if (uninstall)
            {
                Uninstall(dir, silent);
                return 0;
            }

            if (!silent)
            {
                var confirm = MessageBox.Show(
                    $"Установить Manta в:\n{dir}?",
                    "Manta Setup",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes)
                    return 0;
            }

            Install(dir, silent);
            return 0;
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                var text = ex is IOException
                    ? "Не удалось записать файлы — вероятно, Manta запущена.\n" +
                      "Закройте Manta и повторите установку.\n\n" + ex.Message
                    : ex.ToString();
                MessageBox.Show(text, "Manta Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            return 1;
        }
    }

    private static void Install(string dir, bool silent)
    {
        Directory.CreateDirectory(dir);
        StopRunningInstances(dir, silent);

        var zipPath = ExtractPayloadZip();
        try
        {
            ExtractZipWithRetry(zipPath, dir);
            File.WriteAllText(Path.Combine(dir, "installed.flag"), "installed\n");
            try { File.Delete(Path.Combine(dir, "portable.flag")); } catch { /* ignore */ }

            var exe = Path.Combine(dir, "Manta.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("После установки не найден Manta.exe", exe);

            CreateShortcut(exe);
            WriteUninstallRegistry(dir, exe);

            var data = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Manta");
            Directory.CreateDirectory(data);

            if (!silent)
            {
                var launch = MessageBox.Show(
                    $"Manta установлена в:\n{dir}\n\nЗапустить сейчас?",
                    "Manta Setup",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (launch == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
        }
        finally
        {
            try { File.Delete(zipPath); } catch { /* ignore */ }
        }
    }

    private static void StopRunningInstances(string installDir, bool silent)
    {
        var running = FindMantaProcesses(installDir).ToList();
        if (running.Count == 0)
            return;

        if (!silent)
        {
            var ask = MessageBox.Show(
                "Manta сейчас запущена и блокирует файлы установки.\n\nЗакрыть её и продолжить?",
                "Manta Setup",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (ask != DialogResult.Yes)
                throw new IOException("Установка отменена: Manta всё ещё запущена.");
        }

        foreach (var p in running)
        {
            try
            {
                if (!p.HasExited)
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(3000))
                        p.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            }
            finally
            {
                p.Dispose();
            }
        }

        // Дать ОС отпустить хэндлы DLL.
        Thread.Sleep(800);

        // Повторная проверка
        var left = FindMantaProcesses(installDir).ToList();
        foreach (var p in left)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
            p.Dispose();
        }
        if (left.Count > 0)
            Thread.Sleep(500);
    }

    private static IEnumerable<Process> FindMantaProcesses(string installDir)
    {
        var fullInstall = Path.GetFullPath(installDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        foreach (var p in Process.GetProcesses())
        {
            var keep = false;
            try
            {
                // Не трогаем сам Setup.
                if (p.Id == Environment.ProcessId)
                    continue;

                var name = p.ProcessName;
                if (name.Equals("Manta", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("Uninstall Manta", StringComparison.OrdinalIgnoreCase))
                {
                    keep = true;
                }
                else
                {
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch { /* access denied */ }
                    if (!string.IsNullOrEmpty(path))
                    {
                        var full = Path.GetFullPath(path);
                        if (full.StartsWith(fullInstall, StringComparison.OrdinalIgnoreCase))
                            keep = true;
                    }
                }
            }
            catch
            {
                keep = false;
            }

            if (keep)
                yield return p;
            else
                p.Dispose();
        }
    }

    private static void ExtractZipWithRetry(string zipPath, string dir)
    {
        // Распаковка по файлам с повтором — ZipFile.ExtractToDirectory падает на первом locked DLL.
        using var zip = ZipFile.OpenRead(zipPath);
        foreach (var entry in zip.Entries)
        {
            var dest = Path.GetFullPath(Path.Combine(dir, entry.FullName));
            if (!dest.StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Некорректный путь в архиве: " + entry.FullName);

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(dest);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            ExtractEntryWithRetry(entry, dest);
        }
    }

    private static void ExtractEntryWithRetry(ZipArchiveEntry entry, string dest)
    {
        const int attempts = 8;
        for (var i = 1; i <= attempts; i++)
        {
            try
            {
                // Пишем во временный файл, затем заменяем — меньше шансов оставить полубитый DLL.
                var tmp = dest + ".setup-new";
                entry.ExtractToFile(tmp, overwrite: true);
                if (File.Exists(dest))
                {
                    try { File.Delete(dest); }
                    catch (IOException) when (i < attempts)
                    {
                        try { File.Delete(tmp); } catch { /* ignore */ }
                        Thread.Sleep(250 * i);
                        continue;
                    }
                }

                File.Move(tmp, dest, overwrite: true);
                return;
            }
            catch (IOException) when (i < attempts)
            {
                Thread.Sleep(250 * i);
            }
        }

        // Последняя попытка — пусть бросит исходное исключение.
        entry.ExtractToFile(dest, overwrite: true);
    }

    private static void Uninstall(string dir, bool silent)
    {
        if (!silent)
        {
            var ask = MessageBox.Show(
                $"Удалить Manta из\n{dir}?",
                "Manta Setup",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (ask != DialogResult.Yes)
                return;
        }

        StopRunningInstances(dir, silent: true);

        foreach (var lnk in ShortcutPaths())
        {
            try
            {
                if (File.Exists(lnk))
                    File.Delete(lnk);
            }
            catch { /* ignore */ }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", writable: true);
            key?.DeleteSubKeyTree("Manta", throwOnMissingSubKey: false);
        }
        catch { /* ignore */ }

        if (Directory.Exists(dir))
            Directory.Delete(dir, recursive: true);

        if (!silent)
            MessageBox.Show("Manta удалена.", "Manta Setup", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private static string ExtractPayloadZip()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("payload.zip", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("В Setup не встроен payload.zip. Соберите через Publish-MantaRelease.ps1.");

        var tmp = Path.Combine(Path.GetTempPath(), $"manta-setup-{Guid.NewGuid():N}.zip");
        using var src = asm.GetManifestResourceStream(name)
                        ?? throw new InvalidOperationException("Не удалось открыть embedded payload.zip");
        using var dst = File.Create(tmp);
        src.CopyTo(dst);
        return tmp;
    }

    private static IEnumerable<string> ShortcutPaths()
    {
        var programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            "Programs");
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        yield return Path.Combine(programs, "Manta.lnk");
        if (!string.IsNullOrEmpty(desktop))
            yield return Path.Combine(desktop, "Manta.lnk");
    }

    private static void CreateShortcut(string exePath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
                        ?? throw new InvalidOperationException("WScript.Shell недоступен");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            foreach (var lnk in ShortcutPaths())
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
                var shortcut = shell.CreateShortcut(lnk);
                shortcut.TargetPath = exePath;
                shortcut.WorkingDirectory = Path.GetDirectoryName(exePath);
                shortcut.Description = "Manta — RDP/SSH менеджер";
                shortcut.IconLocation = exePath + ",0";
                shortcut.Save();
                Marshal.FinalReleaseComObject(shortcut);
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }

    private static void WriteUninstallRegistry(string dir, string exePath)
    {
        var setup = Environment.ProcessPath ?? Path.Combine(dir, "Manta.Setup.exe");
        var setupCopy = Path.Combine(dir, "Uninstall Manta.exe");
        try { File.Copy(setup, setupCopy, overwrite: true); } catch { setupCopy = setup; }

        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Manta");
        key.SetValue("DisplayName", "Manta");
        key.SetValue("DisplayVersion", typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.0.0");
        key.SetValue("Publisher", "PapaTramp");
        key.SetValue("InstallLocation", dir);
        key.SetValue("DisplayIcon", exePath);
        key.SetValue("UninstallString", $"\"{setupCopy}\" /uninstall");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    private static string? GetArg(string[] args, string prefix) =>
        args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?
            [prefix.Length..]?.Trim('"');
}
