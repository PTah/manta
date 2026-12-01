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
                MessageBox.Show(ex.ToString(), "Manta Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static void Install(string dir, bool silent)
    {
        Directory.CreateDirectory(dir);
        var zipPath = ExtractPayloadZip();
        try
        {
            ZipFile.ExtractToDirectory(zipPath, dir, overwriteFiles: true);
            File.WriteAllText(Path.Combine(dir, "installed.flag"), "installed\n");
            try { File.Delete(Path.Combine(dir, "portable.flag")); } catch { /* ignore */ }

            var exe = Path.Combine(dir, "Manta.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("После установки не найден Manta.exe", exe);

            CreateShortcut(exe);
            WriteUninstallRegistry(dir, exe);

            // update-config рядом с данными installed-edition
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
        // WScript.Shell COM — без лишних NuGet.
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
        // копируем setup рядом для uninstall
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
