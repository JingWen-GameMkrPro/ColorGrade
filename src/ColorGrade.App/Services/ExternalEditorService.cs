using System.Diagnostics;
using System.IO;

namespace ColorGrade.App.Services;

public enum ExternalEditorKind
{
    Detected,
    Custom,
    SystemDefault,
    WindowsOpenWith
}

public sealed record ExternalEditorOption(
    string Name,
    string ExecutablePath,
    ExternalEditorKind Kind,
    string Subtitle,
    bool IsLastUsed = false);

public static class ExternalEditorService
{
    private const string SystemDefaultToken = "__system_default__";
    private const string WindowsOpenWithToken = "__windows_open_with__";

    public static List<ExternalEditorOption> DetectAvailableEditors(AppSettings settings)
    {
        var results = new List<ExternalEditorOption>();
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAddCandidate(string name, string? path, ExternalEditorKind kind)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
            var full = Path.GetFullPath(path);
            if (!seenPaths.Add(full)) return;
            bool isLast = string.Equals(settings.LastExternalEditorPath, full, StringComparison.OrdinalIgnoreCase);
            results.Add(new ExternalEditorOption(name, full, kind, full, isLast));
        }

        // 1. User-added custom editors first
        foreach (var saved in settings.CustomExternalEditors)
        {
            var displayName = string.IsNullOrWhiteSpace(saved.Name)
                ? Path.GetFileNameWithoutExtension(saved.ExecutablePath)
                : saved.Name;
            TryAddCandidate(displayName, saved.ExecutablePath, ExternalEditorKind.Custom);
        }

        // 2. Well-known Windows developer editors
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);

        TryAddCandidate("Visual Studio Code", Path.Combine(localAppData, @"Programs\Microsoft VS Code\Code.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Visual Studio Code", Path.Combine(programFiles, @"Microsoft VS Code\Code.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Visual Studio Code", FindOnPath("code.cmd"), ExternalEditorKind.Detected);

        TryAddCandidate("Cursor", Path.Combine(localAppData, @"Programs\cursor\Cursor.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Cursor", FindOnPath("cursor.cmd"), ExternalEditorKind.Detected);

        TryAddCandidate("Antigravity", Path.Combine(localAppData, @"Programs\Antigravity\Antigravity.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Antigravity", FindOnPath("antigravity.cmd"), ExternalEditorKind.Detected);

        // Visual Studio 2022 editions
        foreach (var edition in new[] { "Community", "Professional", "Enterprise", "Preview" })
        {
            TryAddCandidate(
                $"Visual Studio 2022 ({edition})",
                Path.Combine(programFiles, $@"Microsoft Visual Studio\2022\{edition}\Common7\IDE\devenv.exe"),
                ExternalEditorKind.Detected);
        }

        TryAddCandidate("Notepad++", Path.Combine(programFiles, @"Notepad++\notepad++.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Notepad++", Path.Combine(programFilesX86, @"Notepad++\notepad++.exe"), ExternalEditorKind.Detected);

        TryAddCandidate("Sublime Text", Path.Combine(programFiles, @"Sublime Text\sublime_text.exe"), ExternalEditorKind.Detected);
        TryAddCandidate("Sublime Text", Path.Combine(programFiles, @"Sublime Text 3\sublime_text.exe"), ExternalEditorKind.Detected);

        TryAddCandidate("Windows 記事本 (Notepad)", Path.Combine(systemDir, "notepad.exe"), ExternalEditorKind.Detected);

        // 3. Built-in OS fallback options
        results.Add(new ExternalEditorOption(
            "系統預設關聯程式",
            SystemDefaultToken,
            ExternalEditorKind.SystemDefault,
            "使用 Windows 目前針對 .hlsl 設定的預設程式開啟",
            string.Equals(settings.LastExternalEditorPath, SystemDefaultToken, StringComparison.OrdinalIgnoreCase)));

        results.Add(new ExternalEditorOption(
            "Windows「選擇其他應用程式」對話框...",
            WindowsOpenWithToken,
            ExternalEditorKind.WindowsOpenWith,
            "開啟系統原生的「開啟方式」視窗自行挑選",
            false));

        // Promote last-used editor to the top for convenience.
        return results
            .OrderByDescending(o => o.IsLastUsed)
            .ToList();
    }

    public static void LaunchEditor(string filePath, ExternalEditorOption editor, AppSettings settings)
    {
        if (editor.Kind != ExternalEditorKind.WindowsOpenWith)
        {
            settings.LastExternalEditorPath = editor.ExecutablePath;
        }

        if (editor.Kind == ExternalEditorKind.Custom &&
            !settings.CustomExternalEditors.Any(e =>
                string.Equals(e.ExecutablePath, editor.ExecutablePath, StringComparison.OrdinalIgnoreCase)))
        {
            settings.CustomExternalEditors.Add(new SavedEditorEntry
            {
                Name = editor.Name,
                ExecutablePath = editor.ExecutablePath
            });
        }

        AppSettingsService.Save(settings);

        switch (editor.Kind)
        {
            case ExternalEditorKind.SystemDefault:
                Process.Start(new ProcessStartInfo
                {
                    FileName = filePath,
                    UseShellExecute = true
                });
                break;

            case ExternalEditorKind.WindowsOpenWith:
                Process.Start(new ProcessStartInfo
                {
                    FileName = "rundll32.exe",
                    Arguments = $"shell32.dll,OpenAs_RunDLL \"{filePath}\"",
                    UseShellExecute = false
                });
                break;

            default:
                var ext = Path.GetExtension(editor.ExecutablePath);
                if (ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
                    ext.Equals(".bat", StringComparison.OrdinalIgnoreCase))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c \"\"{editor.ExecutablePath}\" \"{filePath}\"\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                }
                else
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = editor.ExecutablePath,
                        Arguments = $"\"{filePath}\"",
                        UseShellExecute = false
                    });
                }
                break;
        }
    }

    private static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv)) return null;

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore invalid PATH entries.
            }
        }
        return null;
    }
}
