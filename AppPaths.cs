using System;
using System.IO;

namespace ZapretGui;

internal static class AppPaths
{
    /// <summary>Папка, где лежит сам ZapretGUI.exe (здесь живёт config.json и crash.log).</summary>
    public static string AppDir { get; } = ResolveAppDir();

    /// <summary>Папка zapret (bin, lists, lua, utils, *.bat). По умолчанию совпадает с AppDir.</summary>
    public static string Root { get; private set; } = AppDir;

    public static string Bin => Path.Combine(Root, "bin") + Path.DirectorySeparatorChar;
    public static string Lists => Path.Combine(Root, "lists") + Path.DirectorySeparatorChar;
    public static string Lua => Path.Combine(Root, "lua") + Path.DirectorySeparatorChar;
    public static string Utils => Path.Combine(Root, "utils") + Path.DirectorySeparatorChar;
    public static string ConfigFile => Path.Combine(AppDir, "config.json");

    /// <summary>Папка похожа на zapret, если в ней есть bin\winws2.exe или bin\winws.exe.</summary>
    public static bool IsValidRoot(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
        string bin = Path.Combine(dir, "bin");
        return File.Exists(Path.Combine(bin, "winws2.exe")) || File.Exists(Path.Combine(bin, "winws.exe"));
    }

    /// <summary>
    /// Вызывается один раз при старте. Приоритет: аргумент --root, затем папка из config.json,
    /// затем папка с exe. Возвращает false, если сохранённая папка больше не существует.
    /// </summary>
    public static bool Init(string? savedRoot)
    {
        string? fromArgs = GetRootArg();
        if (fromArgs != null)
        {
            Root = fromArgs;
            return true;
        }

        if (string.IsNullOrWhiteSpace(savedRoot)) return true;

        if (IsValidRoot(savedRoot))
        {
            Root = Path.GetFullPath(savedRoot);
            return true;
        }
        return false; // сохранённая папка пропала — остаёмся в AppDir
    }

    public static void SetRoot(string dir) => Root = Path.GetFullPath(dir);

    private static string? GetRootArg()
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--root", StringComparison.OrdinalIgnoreCase) && Directory.Exists(args[i + 1]))
                return Path.GetFullPath(args[i + 1]);
        }
        return null;
    }

    private static string ResolveAppDir()
    {
        var exe = Environment.ProcessPath;
        var dir = string.IsNullOrEmpty(exe) ? null : Path.GetDirectoryName(exe);
        return dir ?? AppContext.BaseDirectory;
    }
}