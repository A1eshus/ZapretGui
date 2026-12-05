using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ZapretGui;

public enum RunnerState
{
    Stopped,
    Running,
    Error
}

/// <summary>Запуск/остановка winws напрямую, без консольного окна. События приходят из произвольных потоков.</summary>
internal sealed class ZapretRunner : IDisposable
{
    private readonly object _lock = new();
    private readonly JobObject? _job;
    private Process? _proc;

    public event Action<string>? LogMessage;
    public event Action<RunnerState, string?>? StateChanged;

    public string? CurrentPreset { get; private set; }

    public ZapretRunner()
    {
        try { _job = new JobObject(); }
        catch (Exception ex) { Log("Job Object недоступен: " + ex.Message); }
    }

    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                try { return _proc != null && !_proc.HasExited; }
                catch { return false; }
            }
        }
    }

    public bool Start(string presetPath)
    {
        lock (_lock)
        {
            if (IsRunning) return true;

            try
            {
                string presetName = Path.GetFileNameWithoutExtension(presetPath);
                Log($"Запуск пресета «{presetName}»…");

                ZapretSettings.EnsureUserLists();
                var cmd = PresetParser.Parse(presetPath, ZapretSettings.BuildVariables());

                KillStrayProcesses();

                var psi = new ProcessStartInfo
                {
                    FileName = cmd.ExePath,
                    Arguments = cmd.Arguments,
                    WorkingDirectory = AppPaths.Bin,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                Log("Команда: " + cmd.ExePath + " " + cmd.Arguments);

                var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
                p.OutputDataReceived += (_, e) => { if (e.Data != null) Log(e.Data); };
                p.ErrorDataReceived += (_, e) => { if (e.Data != null) Log("[stderr] " + e.Data); };
                p.Exited += OnProcessExited;

                _proc = p; // до Start(), чтобы OnProcessExited гарантированно увидел текущий процесс
                try
                {
                    p.Start();
                }
                catch
                {
                    _proc = null;
                    throw;
                }

                try { _job?.Add(p); }
                catch (Exception ex) { Log("Не удалось привязать процесс к Job Object: " + ex.Message); }

                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                CurrentPreset = presetName;
                Log($"Процесс запущен (PID {p.Id}).");
                StateChanged?.Invoke(RunnerState.Running, presetName);
                return true;
            }
            catch (Exception ex)
            {
                Log("ОШИБКА запуска: " + ex.Message);
                StateChanged?.Invoke(RunnerState.Error, ex.Message);
                return false;
            }
        }
    }

    public void Stop()
    {
        Process? p;
        lock (_lock)
        {
            p = _proc;
            _proc = null; // после этого OnProcessExited не считает завершение «аварийным»
        }

        if (p == null)
        {
            StateChanged?.Invoke(RunnerState.Stopped, null);
            return;
        }

        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(3000);
            }
            Log("Процесс остановлен.");
        }
        catch (Exception ex)
        {
            Log("Ошибка при остановке: " + ex.Message);
        }

        StateChanged?.Invoke(RunnerState.Stopped, null);
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        if (sender is not Process p) return;

        int code = -1;
        try { code = p.ExitCode; } catch { /* ignore */ }

        bool unexpected;
        lock (_lock)
        {
            unexpected = ReferenceEquals(_proc, p);
            if (unexpected) _proc = null;
        }

        if (unexpected)
        {
            Log($"Процесс неожиданно завершился (код {code}).");
            StateChanged?.Invoke(RunnerState.Error, $"Процесс завершился самостоятельно (код {code}). Подробности — на вкладке «Лог».");
        }
    }

    /// <summary>Убивает «чужие» winws/winws2 (запущенные из .bat или службой) — иначе будет конфликт WinDivert.</summary>
    private void KillStrayProcesses()
    {
        foreach (var name in new[] { "winws2", "winws" })
        {
            foreach (var stray in Process.GetProcessesByName(name))
            {
                try
                {
                    Log($"Найден запущенный {name}.exe (PID {stray.Id}) — завершаю.");
                    stray.Kill(entireProcessTree: true);
                    stray.WaitForExit(2000);
                }
                catch (Exception ex)
                {
                    Log($"Не удалось завершить {name}.exe: {ex.Message}");
                }
                finally
                {
                    stray.Dispose();
                }
            }
        }
    }

    private void Log(string message) => LogMessage?.Invoke(message);

    public void Dispose()
    {
        try { Stop(); } catch { /* ignore */ }
        _job?.Dispose(); // KILL_ON_JOB_CLOSE — страховка
    }
}
