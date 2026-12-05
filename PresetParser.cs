using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ZapretGui;

public sealed class PresetInfo
{
    public PresetInfo(string name, string filePath)
    {
        Name = name;
        FilePath = filePath;
    }

    public string Name { get; }
    public string FilePath { get; }

    public override string ToString() => Name;
}

internal sealed class LaunchCommand
{
    public LaunchCommand(string exePath, string arguments)
    {
        ExePath = exePath;
        Arguments = arguments;
    }

    public string ExePath { get; }
    public string Arguments { get; }
}

internal static class PresetParser
{
    // winws.exe (zapret1) или winws2.exe (zapret2); необязательная закрывающая кавычка
    private static readonly Regex ExeRegex = new(@"winws2?\.exe""?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex VarRegex = new(@"%([A-Za-z0-9_]+)%", RegexOptions.Compiled);

    private static readonly string[] ExcludedPrefixes = { "service", "check_updates" };

    /// <summary>Ищет в корне .bat файлы, содержащие строку запуска winws. Служебные файлы пропускаются.</summary>
    public static List<PresetInfo> Scan()
    {
        var result = new List<PresetInfo>();
        if (!Directory.Exists(AppPaths.Root)) return result;

        foreach (var file in Directory.GetFiles(AppPaths.Root, "*.bat"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            if (ExcludedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                continue;

            try
            {
                if (File.ReadLines(file, Encoding.UTF8).Any(IsStartLine))
                    result.Add(new PresetInfo(name, file));
            }
            catch
            {
                // файл занят/недоступен — пропускаем
            }
        }

        return result
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsStartLine(string line)
    {
        var t = line.TrimStart();
        return t.StartsWith("start ", StringComparison.OrdinalIgnoreCase) && ExeRegex.IsMatch(t);
    }

    /// <summary>
    /// Разбирает .bat: находит "start ... winws2.exe ...", склеивает строки с переносом "^"
    /// и раскрывает %VAR%. Возвращает путь к exe и строку аргументов.
    /// </summary>
    public static LaunchCommand Parse(string batPath, IReadOnlyDictionary<string, string> vars)
    {
        var lines = File.ReadAllLines(batPath, Encoding.UTF8);
        var sb = new StringBuilder();
        string exeName = "winws2.exe";
        bool capturing = false;
        bool finished = false;

        foreach (var raw in lines)
        {
            string line = raw.Trim();

            if (!capturing)
            {
                if (!line.StartsWith("start ", StringComparison.OrdinalIgnoreCase)) continue;
                var m = ExeRegex.Match(line);
                if (!m.Success) continue;

                exeName = m.Value.TrimEnd('"');
                line = line[(m.Index + m.Length)..].Trim();
                capturing = true;
            }
            else
            {
                if (line.Length == 0) continue; // пустые строки внутри цепочки "^" допустимы
                if (line.StartsWith("::") || line.StartsWith("rem ", StringComparison.OrdinalIgnoreCase)) continue;
            }

            bool continues = line.EndsWith('^');
            if (continues) line = line[..^1].TrimEnd();
            if (line.Length > 0) sb.Append(line).Append(' ');

            if (!continues)
            {
                finished = true;
                break;
            }
        }

        if (!capturing)
            throw new InvalidOperationException($"В файле «{Path.GetFileName(batPath)}» не найдена строка запуска winws.");
        if (!finished && sb.Length == 0)
            throw new InvalidOperationException($"Не удалось прочитать аргументы из «{Path.GetFileName(batPath)}».");

        string args = Expand(sb.ToString(), vars).Trim();

        string exePath = Path.Combine(AppPaths.Bin, exeName);
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"Не найден {exeName} в папке bin.", exePath);

        return new LaunchCommand(exePath, args);
    }

    private static string Expand(string text, IReadOnlyDictionary<string, string> vars)
    {
        // несколько проходов: значения переменных сами могут содержать %VAR%
        for (int i = 0; i < 4; i++)
        {
            string next = VarRegex.Replace(text, m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : "");
            if (next == text) break;
            text = next;
        }
        return text;
    }
}
