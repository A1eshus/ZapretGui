using System.IO;
using System.Text;
using System.Text.Json;

namespace ZapretGui;

public sealed class AppConfig
{
    public string? ZapretRoot { get; set; }
    public string? LastPreset { get; set; }
    public bool AutoStartBypass { get; set; }
    public bool StartMinimized { get; set; }
}

internal static class ConfigService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
            {
                using var fs = File.OpenRead(AppPaths.ConfigFile);
                return JsonSerializer.Deserialize<AppConfig>(fs, Options) ?? new AppConfig();
            }
        }
        catch
        {
            // повреждённый конфиг — начинаем с настроек по умолчанию
        }
        return new AppConfig();
    }

    public static void Save(AppConfig config)
    {
        try
        {
            File.WriteAllText(AppPaths.ConfigFile, JsonSerializer.Serialize(config, Options), new UTF8Encoding(false));
        }
        catch
        {
            // нет прав на запись — не критично
        }
    }
}
