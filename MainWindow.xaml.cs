using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZapretGui;

public partial class MainWindow : Window
{
    private readonly AppConfig _config;
    private readonly ZapretRunner _runner = new();
    private readonly TrayManager _tray;

    private bool _loadingUi = true;
    private bool _exiting;
    private bool _cleanedUp;
    private bool _busy;

    // редактор списков
    private string? _currentListPath;
    private string? _previousListName;
    private bool _listDirty;
    private bool _listUsesLf;
    private bool _settingListText;
    private bool _revertingList;

    public bool StartHidden => _config.StartMinimized;

    public MainWindow()
    {
        InitializeComponent();

        _config = ConfigService.Load();
        bool rootOk = AppPaths.Init(_config.ZapretRoot);
        _tray = new TrayManager();
        _tray.OpenRequested += ShowFromTray;
        _tray.ToggleRequested += () => _ = ToggleAsync();
        _tray.ExitRequested += ExitApplication;

        _runner.LogMessage += msg => Dispatcher.BeginInvoke(new Action(() => AppendLog(msg)));
        _runner.StateChanged += (state, detail) =>
            Dispatcher.BeginInvoke(new Action(() => ApplyState(state, detail)));

        Application.Current.SessionEnding += (_, _) =>
        {
            _exiting = true;
            Cleanup();
        };

        RootPathBox.Text = AppPaths.Root;
        AutoStartCheck.IsChecked = _config.AutoStartBypass;
        MinimizedCheck.IsChecked = _config.StartMinimized;

        LoadPresets();
        LoadExtraSettings();
        LoadLists();
        ApplyState(RunnerState.Stopped, null);
        AppendLog("Zapret GUI запущен. Папка: " + AppPaths.Root);
        if (!rootOk)
            AppendLog($"Сохранённая папка «{_config.ZapretRoot}» недоступна, используется папка программы.");

        _loadingUi = false;

        if (_config.AutoStartBypass)
        {
            Dispatcher.BeginInvoke(new Action(() => _ = ToggleAsync()), DispatcherPriority.Background);
        }
    }

    // ======================================================================
    //  Окно / трей / выход
    // ======================================================================

    private void Window_SourceInitialized(object? sender, EventArgs e) => NativeMethods.ApplyDarkTitleBar(this);

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_exiting) return;
        e.Cancel = true; // крестик — только скрыть в трей
        Hide();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplication()
    {
        _exiting = true;
        Cleanup();
        Application.Current.Shutdown();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;

        try { ConfigService.Save(_config); } catch { /* ignore */ }
        try { _runner.Dispose(); } catch { /* ignore */ }
        try { _tray.Dispose(); } catch { /* ignore */ }
    }

    // ======================================================================
    //  Состояние / запуск / остановка
    // ======================================================================

    private void ApplyState(RunnerState state, string? detail)
    {
        if (_cleanedUp) return;

        switch (state)
        {
            case RunnerState.Running:
                StatusDot.Fill = (Brush)FindResource("GreenBrush");
                StatusText.Text = "Активен";
                StatusDetail.Text = "Пресет: " + (detail ?? "—");
                ToggleButton.Content = "Остановить";
                ToggleButton.Style = (Style)FindResource("StopButton");
                break;

            case RunnerState.Error:
                StatusDot.Fill = (Brush)FindResource("RedBrush");
                StatusText.Text = "Ошибка";
                StatusDetail.Text = detail ?? "Неизвестная ошибка";
                ToggleButton.Content = "Запустить";
                ToggleButton.Style = (Style)FindResource("StartButton");
                _tray.Notify("Zapret GUI", detail ?? "Ошибка запуска");
                break;

            default:
                StatusDot.Fill = (Brush)FindResource("GrayBrush");
                StatusText.Text = "Остановлен";
                StatusDetail.Text = "Обход выключен";
                ToggleButton.Content = "Запустить";
                ToggleButton.Style = (Style)FindResource("StartButton");
                break;
        }

        _tray.SetState(state, state == RunnerState.Running ? detail : null);
    }

    private void ToggleButton_Click(object sender, RoutedEventArgs e) => _ = ToggleAsync();

    private async Task ToggleAsync()
    {
        if (_busy) return;
        _busy = true;
        ToggleButton.IsEnabled = false;
        try
        {
            if (_runner.IsRunning)
            {
                await Task.Run(() => _runner.Stop());
            }
            else
            {
                string? path = GetSelectedPresetPath();
                if (path == null)
                {
                    ApplyState(RunnerState.Error, "Не выбран пресет. Положите .bat файлы рядом с программой.");
                    return;
                }
                await Task.Run(() => _runner.Start(path));
            }
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка: " + ex.Message);
            ApplyState(RunnerState.Error, ex.Message);
        }
        finally
        {
            _busy = false;
            ToggleButton.IsEnabled = true;
        }
    }

    private async Task RestartIfRunningAsync()
    {
        if (_busy || !_runner.IsRunning) return;

        string? path = GetSelectedPresetPath();
        if (path == null) return;

        _busy = true;
        ToggleButton.IsEnabled = false;
        try
        {
            AppendLog("Перезапуск обхода…");
            await Task.Run(() =>
            {
                _runner.Stop();
                _runner.Start(path);
            });
        }
        catch (Exception ex)
        {
            AppendLog("Ошибка перезапуска: " + ex.Message);
            ApplyState(RunnerState.Error, ex.Message);
        }
        finally
        {
            _busy = false;
            ToggleButton.IsEnabled = true;
        }
    }

    // ======================================================================
    //  Пресеты и дополнительные настройки
    // ======================================================================

    private async void BrowseRoot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку zapret (где лежат bin и lists)",
            InitialDirectory = AppPaths.Root
        };
        if (dlg.ShowDialog(this) != true) return;

        string dir = dlg.FolderName;
        if (!AppPaths.IsValidRoot(dir))
        {
            MessageBox.Show(this,
                "В выбранной папке нет bin\\winws2.exe или bin\\winws.exe.\nВыберите корневую папку zapret.",
                "Папка zapret", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_listDirty &&
            MessageBox.Show(this, "Несохранённые изменения в списке будут потеряны. Продолжить?",
                "Папка zapret", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        // старый winws работает со старыми путями — останавливаем
        if (_runner.IsRunning)
            await Task.Run(() => _runner.Stop());

        AppPaths.SetRoot(dir);
        _config.ZapretRoot = AppPaths.Root;
        _config.LastPreset = null;
        ConfigService.Save(_config);

        RootPathBox.Text = AppPaths.Root;
        AppendLog("Выбрана папка zapret: " + AppPaths.Root);

        LoadPresets();
        LoadExtraSettings();
        LoadLists();
    }

    private string? GetSelectedPresetPath() => (PresetCombo.SelectedItem as PresetInfo)?.FilePath;

    private void LoadPresets()
    {
        bool wasLoading = _loadingUi;
        _loadingUi = true;
        try
        {
            var presets = PresetParser.Scan();
            PresetCombo.ItemsSource = presets;

            var selected = presets.FirstOrDefault(p =>
                               string.Equals(p.Name, _config.LastPreset, StringComparison.OrdinalIgnoreCase))
                           ?? presets.FirstOrDefault();
            PresetCombo.SelectedItem = selected;

            if (presets.Count == 0)
                AppendLog("В папке не найдено ни одного .bat пресета с запуском winws.");
            else
                AppendLog($"Найдено пресетов: {presets.Count}.");
        }
        finally
        {
            _loadingUi = wasLoading;
        }
    }

    private void RefreshPresets_Click(object sender, RoutedEventArgs e) => LoadPresets();

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        if (PresetCombo.SelectedItem is PresetInfo p)
        {
            _config.LastPreset = p.Name;
            ConfigService.Save(_config);
            _ = RestartIfRunningAsync();
        }
    }

    private void LoadExtraSettings()
    {
        bool wasLoading = _loadingUi;
        _loadingUi = true;
        try
        {
            SelectByTag(YoutubeCombo, ZapretSettings.ReadYoutubeMode());
            SelectByTag(GameCombo, ZapretSettings.ReadGameFilter().Mode);
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось прочитать настройки: " + ex.Message);
        }
        finally
        {
            _loadingUi = wasLoading;
        }
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private void YoutubeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || YoutubeCombo.SelectedItem is not ComboBoxItem { Tag: string mode }) return;
        try
        {
            ZapretSettings.WriteYoutubeMode(mode);
            AppendLog("YouTube WS: " + mode);
            _ = RestartIfRunningAsync();
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось сохранить настройку YouTube WS: " + ex.Message);
        }
    }

    private void GameCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi || GameCombo.SelectedItem is not ComboBoxItem { Tag: string mode }) return;
        try
        {
            ZapretSettings.WriteGameFilterMode(mode);
            AppendLog("Игровой фильтр: " + mode);
            _ = RestartIfRunningAsync();
        }
        catch (Exception ex)
        {
            AppendLog("Не удалось сохранить игровой фильтр: " + ex.Message);
        }
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        _config.AutoStartBypass = AutoStartCheck.IsChecked == true;
        _config.StartMinimized = MinimizedCheck.IsChecked == true;
        ConfigService.Save(_config);
    }

    // ======================================================================
    //  Редактор списков
    // ======================================================================

    private void LoadLists(string? keepName = null)
    {
        List<string> names = Directory.Exists(AppPaths.Lists)
            ? Directory.GetFiles(AppPaths.Lists, "*.txt")
                .Select(f => Path.GetFileName(f))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList()
            : new List<string>();

        _revertingList = true;
        try
        {
            ListCombo.ItemsSource = names;
            string? pick = names.FirstOrDefault(n => string.Equals(n, keepName, StringComparison.OrdinalIgnoreCase))
                           ?? names.FirstOrDefault(n => string.Equals(n, "list-general.txt", StringComparison.OrdinalIgnoreCase))
                           ?? names.FirstOrDefault();
            ListCombo.SelectedItem = pick;
        }
        finally
        {
            _revertingList = false;
        }

        LoadListFile(ListCombo.SelectedItem as string);
    }

    private void LoadListFile(string? name)
    {
        _settingListText = true;
        try
        {
            if (string.IsNullOrEmpty(name))
            {
                _currentListPath = null;
                ListEditor.Text = "";
                ListEditor.IsEnabled = false;
                ListHint.Text = "Файлы списков (*.txt) не найдены в папке lists.";
                return;
            }

            _currentListPath = Path.Combine(AppPaths.Lists, name);
            _previousListName = name;
            ListEditor.IsEnabled = true;

            var info = new FileInfo(_currentListPath);
            if (info.Exists && info.Length > 5 * 1024 * 1024)
            {
                ListEditor.Text = "";
                ListEditor.IsEnabled = false;
                ListHint.Text = $"Файл слишком большой ({info.Length / 1024 / 1024} МБ) — редактируйте его во внешнем редакторе.";
                return;
            }

            string text = info.Exists ? File.ReadAllText(_currentListPath, new UTF8Encoding(false)) : "";
            _listUsesLf = !text.Contains('\r') && text.Contains('\n');
            ListEditor.Text = text;
            ListEditor.CaretIndex = 0;
            ListHint.Text = "Один домен на строку, строки с # — комментарии. После сохранения обход перезапустится.";
        }
        catch (Exception ex)
        {
            ListHint.Text = "Ошибка чтения файла: " + ex.Message;
        }
        finally
        {
            _settingListText = false;
            _listDirty = false;
        }
    }

    private void ListCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_revertingList || _loadingUi) return;

        string? newName = ListCombo.SelectedItem as string;

        if (_listDirty && _currentListPath != null)
        {
            var answer = MessageBox.Show(this,
                $"Сохранить изменения в «{Path.GetFileName(_currentListPath)}»?",
                "Списки", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            bool cancel = answer == MessageBoxResult.Cancel;
            if (answer == MessageBoxResult.Yes && !WriteCurrentList()) cancel = true;

            if (cancel)
            {
                _revertingList = true;
                ListCombo.SelectedItem = _previousListName;
                _revertingList = false;
                return;
            }
            if (answer == MessageBoxResult.Yes) _ = RestartIfRunningAsync();
        }

        LoadListFile(newName);
    }

    private void ListEditor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingListText || _loadingUi) return;
        _listDirty = true;
        ListHint.Text = "Есть несохранённые изменения.";
    }

    private void RefreshLists_Click(object sender, RoutedEventArgs e)
    {
        if (_listDirty && MessageBox.Show(this, "Несохранённые изменения будут потеряны. Продолжить?",
                "Списки", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        LoadLists(ListCombo.SelectedItem as string);
    }

    private void ReloadList_Click(object sender, RoutedEventArgs e) => LoadListFile(ListCombo.SelectedItem as string);

    private void SaveList_Click(object sender, RoutedEventArgs e)
    {
        if (WriteCurrentList())
            _ = RestartIfRunningAsync();
    }

    private bool WriteCurrentList()
    {
        if (_currentListPath == null) return false;

        try
        {
            string text = ListEditor.Text;
            if (_listUsesLf) text = text.Replace("\r\n", "\n");
            if (text.Length > 0 && !text.EndsWith('\n'))
                text += _listUsesLf ? "\n" : "\r\n";

            File.WriteAllText(_currentListPath, text, new UTF8Encoding(false)); // UTF-8 без BOM
            _listDirty = false;

            string fileName = Path.GetFileName(_currentListPath);
            AppendLog($"Список «{fileName}» сохранён.");

            bool hasEntries = text.Split('\n').Any(l => l.Trim().Length > 0 && !l.TrimStart().StartsWith('#'));
            if (!hasEntries && fileName.EndsWith("-user.txt", StringComparison.OrdinalIgnoreCase))
            {
                ListHint.Text = "Сохранено, но файл без записей — service.bat советует не оставлять его пустым.";
                AppendLog($"Внимание: «{fileName}» не содержит ни одного домена/адреса.");
            }
            else
            {
                ListHint.Text = _runner.IsRunning ? "Сохранено. Обход перезапускается…" : "Сохранено.";
            }
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось сохранить файл:\n" + ex.Message, "Списки",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    // ======================================================================
    //  Лог
    // ======================================================================

    private void AppendLog(string message)
    {
        const int MaxChars = 300_000;
        const int KeepChars = 150_000;

        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");

        if (LogBox.Text.Length > MaxChars)
        {
            string text = LogBox.Text;
            int cut = text.IndexOf('\n', text.Length - KeepChars);
            LogBox.Text = cut >= 0 ? text[(cut + 1)..] : text[^KeepChars..];
        }
        LogBox.ScrollToEnd();
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (LogBox.Text.Length > 0) Clipboard.SetText(LogBox.Text);
        }
        catch
        {
            // буфер обмена может быть занят другим приложением
        }
    }
}
