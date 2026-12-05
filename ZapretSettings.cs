using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ZapretGui;

/// <summary>
/// Воспроизводит логику service.bat: load_game_filter, load_youtube_ws, load_user_lists.
/// Настройки хранятся в тех же файлах (utils\game_filter.enabled, utils\youtube_ws.enabled),
/// поэтому GUI и service.bat полностью совместимы.
/// </summary>
internal static class ZapretSettings
{
    private const string DefaultRange = "1024-65535";
    private static readonly Regex RangeRegex = new(@"^\d{1,5}(-\d{1,5})?$", RegexOptions.Compiled);
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static string GameFile => Path.Combine(AppPaths.Utils, "game_filter.enabled");
    private static string YoutubeFile => Path.Combine(AppPaths.Utils, "youtube_ws.enabled");

    // ---------- Game filter ----------

    public sealed record GameFilter(string Mode, string TcpRange, string UdpRange);

    public static GameFilter ReadGameFilter()
    {
        string mode = "disabled", tcpRange = DefaultRange, udpRange = DefaultRange;

        if (File.Exists(GameFile))
        {
            foreach (var raw in File.ReadAllLines(GameFile))
            {
                var line = raw.Trim();
                if (line.Length == 0) continue;

                int idx = line.IndexOf('=');
                string key = (idx < 0 ? line : line[..idx]).Trim().ToLowerInvariant();
                string value = idx < 0 ? "" : line[(idx + 1)..].Trim();

                switch (key)
                {
                    case "mode": mode = value.ToLowerInvariant(); break;
                    case "all": mode = "all"; break;
                    case "tcp":
                        if (value.Length == 0) mode = "tcp";
                        else if (RangeRegex.IsMatch(value)) tcpRange = value;
                        break;
                    case "udp":
                        if (value.Length == 0) mode = "udp";
                        else if (RangeRegex.IsMatch(value)) udpRange = value;
                        break;
                }
            }
        }

        if (mode is not ("all" or "tcp" or "udp")) mode = "disabled";
        return new GameFilter(mode, tcpRange, udpRange);
    }

    public static void WriteGameFilterMode(string mode)
    {
        var current = ReadGameFilter();
        Directory.CreateDirectory(AppPaths.Utils);
        File.WriteAllText(GameFile,
            $"mode={mode}\r\ntcp={current.TcpRange}\r\nudp={current.UdpRange}\r\n", Utf8NoBom);
    }

    // ---------- YouTube WS ----------

    public static string ReadYoutubeMode()
    {
        string mode = "ws-disorder"; // значение по умолчанию, если файла нет
        if (File.Exists(YoutubeFile))
        {
            foreach (var raw in File.ReadAllLines(YoutubeFile))
            {
                var m = Regex.Match(raw.Trim(), @"^mode=([a-z][a-z0-9-]*)$", RegexOptions.IgnoreCase);
                if (m.Success) mode = m.Groups[1].Value.ToLowerInvariant();
            }
        }
        return mode;
    }

    public static void WriteYoutubeMode(string mode)
    {
        Directory.CreateDirectory(AppPaths.Utils);
        File.WriteAllText(YoutubeFile, $"mode={mode}\r\n", Utf8NoBom);
    }

    // ---------- Пользовательские списки ----------

    /// <summary>service.bat создаёт эти файлы при запуске; без них winws2 не стартует.</summary>
    public static void EnsureUserLists()
    {
        Directory.CreateDirectory(AppPaths.Lists);

        CreateIfMissing("ipset-exclude-user.txt", "203.0.113.113/32\r\n");
        CreateIfMissing("list-general-user.txt", "# Never leave this file empty\r\ndomain.example.abc\r\n");
        CreateIfMissing("list-exclude-user.txt", "domain.example.abc\r\n");
    }

    private static void CreateIfMissing(string name, string content)
    {
        var path = Path.Combine(AppPaths.Lists, name);
        if (!File.Exists(path))
            File.WriteAllText(path, content, Utf8NoBom);
    }

    // ---------- Переменные для раскрытия в .bat ----------

    public static Dictionary<string, string> BuildVariables()
    {
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["BIN"] = AppPaths.Bin,
            ["LISTS"] = AppPaths.Lists,
            ["LUA"] = AppPaths.Lua,
            ["GameFilter"] = "12",
            ["GameFilterTCP"] = "12",
            ["GameFilterUDP"] = "12",
            ["YoutubeWSOptions"] = "",
            ["YoutubeWSProfile"] = "",
        };

        // Game filter
        var gf = ReadGameFilter();
        switch (gf.Mode)
        {
            case "all":
                vars["GameFilter"] = gf.TcpRange;
                vars["GameFilterTCP"] = gf.TcpRange;
                vars["GameFilterUDP"] = gf.UdpRange;
                break;
            case "tcp":
                vars["GameFilter"] = gf.TcpRange;
                vars["GameFilterTCP"] = gf.TcpRange;
                break;
            case "udp":
                vars["GameFilter"] = gf.UdpRange;
                vars["GameFilterUDP"] = gf.UdpRange;
                break;
        }

        // YouTube WS
        string mode = ReadYoutubeMode();
        string? actions = null;
        string extra = "";
        switch (mode)
        {
            case "ws-fake":
                actions = "--lua-desync=fake:blob=gz:tcp_seq=-10000:tcp_ack=-66000:ip_id=zero:repeats=5 " +
                          "--lua-desync=multidisorder:pos=1,midsld:ip_id=zero";
                extra = "--blob=gz:0x00000000";
                break;
            case "ws-disorder":
                actions = "--lua-desync=multidisorder:pos=1,midsld-1:ip_id=zero";
                break;
            case "ws-disorder2":
                actions = "--lua-desync=multidisorder:pos=1,sld+2,midsld+2,endhost-3:ip_id=zero";
                break;
        }

        if (actions != null)
        {
            string lua = AppPaths.Lua;
            string options = "--wf-tcp-empty=1 --ipcache-hostname=1 " +
                             $"--lua-init=@\"{lua}wssize-compensate.lua\" " +
                             $"--lua-init=@\"{lua}wssize-retry.lua\"";
            if (extra.Length > 0) options += " " + extra;

            vars["YoutubeWSOptions"] = options;
            vars["YoutubeWSProfile"] =
                "--name=GooglevideoWS --filter-tcp=443 --hostlist-domains=googlevideo.com --payload=all " +
                "--in-range=-s1 --lua-desync=wssize_first_retry --lua-desync=wssize_compensate --in-range=x " +
                $"--lua-desync=wssize:wsize=1:scale=1 --payload=tls_client_hello {actions} --new";
        }

        return vars;
    }
}
