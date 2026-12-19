using System.IO;
using System.Text.Json;

namespace ColorGrade.App.Services;

public sealed class SavedEditorEntry
{
    public string Name { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
}

public sealed class AppSettings
{
    public string ThemeToneId { get; set; } = "obsidian";
    public string CustomBaseHex { get; set; } = "#0C1120";
    public string ButtonAccentId { get; set; } = "aurora";
    public string CustomButtonStartHex { get; set; } = "#38BDF8";
    public string CustomButtonEndHex { get; set; } = "#8B5CF6";
    public string? LastExternalEditorPath { get; set; }
    public List<SavedEditorEntry> CustomExternalEditors { get; set; } = new();
}

public static class AppSettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string SettingsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ColorGrade",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(SettingsFilePath);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch
        {
            // Ignore transient persistence failures so UI remains responsive.
        }
    }
}
