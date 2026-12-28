using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class MainWindow
{
    private readonly CancellationTokenSource updateLifetime = new();
    private CancellationTokenSource download;
    private UpdateInfo available;
    private UpdateFile downloaded;
    private bool checkingUpdates;

    private void InitUpdateMenu()
    {
        VersionNumber.Text = "v" + AppUpdates.CurrentVersion;
        InstalledVersion.Text = "Установлена версия " + AppUpdates.CurrentVersion;
        RefreshUpdateMenu();
    }

    private void StopUpdates()
    {
        updateLifetime.Cancel();
        downloaded?.Dispose();
        updateLifetime.Dispose();
    }

    private void RefreshUpdateMenu()
    {
        bool loading = download != null;
        bool ready = downloaded != null;
        CheckUpdate.IsEnabled = !checkingUpdates && !loading && !ready;
        CheckUpdateLabel.Text = checkingUpdates ? "Проверяем…" : "Проверить обновления";
        UpdateOffer.Visibility = available == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateProgress.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        VersionHint.Text = loading ? "Загрузка обновления…" : ready ? "Обновление готово" :
            available != null ? "Доступна " + available.Version : "Проверить обновления";
        VersionHint.Foreground = (Brush)FindResource(available == null ? "Ink3" : "Accent");
        AutomationProperties.SetName(VersionButton, $"GTATweaker {AppUpdates.CurrentVersion}. {VersionHint.Text}");
        if (available == null) return;
        UpdateHeading.Text = ready ? $"Версия {available.Version} готова" : $"Доступна версия {available.Version}";
        DownloadUpdate.IsEnabled = !checkingUpdates;
        DownloadUpdate.Content = loading ? "Отменить загрузку" : ready ? "Установить и перезапустить"
            : $"Скачать обновление · {Math.Ceiling(available.Size / 1048576d):0} МБ";
    }

    private void UpdateStatus(string message = "", string color = "Ink2")
    {
        UpdateMessage.Text = message;
        UpdateMessage.Foreground = (Brush)FindResource(color);
        UpdateMessage.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void VersionButton_Click(object sender, RoutedEventArgs e)
    {
        if (UpdateMenu.Visibility == Visibility.Visible) { CloseUpdateMenu(); return; }
        UpdateMenu.Visibility = Visibility.Visible;
        if (available != null) DownloadUpdate.Focus();
        else if (CheckUpdate.IsEnabled) CheckUpdate.Focus();
    }

    private void CloseUpdateMenu()
    {
        if (UpdateMenu.IsKeyboardFocusWithin) VersionButton.Focus();
        UpdateMenu.Visibility = Visibility.Collapsed;
    }

    private void UpdateLater_Click(object sender, RoutedEventArgs e) => CloseUpdateMenu();
    private void OtherVersions_Click(object sender, RoutedEventArgs e) => OpenRelease(AppUpdates.ReleasesUrl);
    private void ReleaseNotes_Click(object sender, RoutedEventArgs e) => OpenRelease(available.Url);

    private void OpenRelease(string url)
    {
        try { GameLibrary.OpenAsUser(url); }
        catch { UpdateStatus("Не удалось открыть GitHub в браузере.", "Bad"); }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync(startup: false);

    private async Task CheckUpdatesAsync(bool startup)
    {
        if (checkingUpdates || download != null || downloaded != null || closed) return;
        checkingUpdates = true;
        RefreshUpdateMenu();
        UpdateStatus();
        try
        {
            var next = await AppUpdates.CheckAsync(updateLifetime.Token);
            if (closed) return;
            ShowUpdateResult(next, startup);
        }
        catch (Exception ex) { if (!closed) UpdateStatus(UpdateError(ex), "Bad"); }
        finally
        {
            checkingUpdates = false;
            if (!closed) RefreshUpdateMenu();
        }
    }

    private void ShowUpdateResult(UpdateInfo next, bool startup)
    {
        available = next;
        if (next == null)
            UpdateStatus("Установлена последняя версия.", "Good");
        else if (startup)
        {
            // Не запрашиваем фокус и не разворачиваем окно поверх игры при автозапуске.
            UpdateMenu.Visibility = Visibility.Visible;
            if (startingHidden || Hidden)
                tray?.Notify("Доступна версия " + next.Version, "Откройте GTATweaker, чтобы скачать обновление.",
                    onClick: () => UpdateMenu.Visibility = Visibility.Visible);
        }
    }

    private static string UpdateError(Exception ex) => ex switch
    {
        InvalidDataException or InvalidOperationException => ex.Message,
        OperationCanceledException => "Время ожидания истекло. Повторите попытку.",
        HttpRequestException => "Не удалось связаться с GitHub. Проверьте подключение к интернету.",
        UnauthorizedAccessException or IOException => "Не удалось записать файл. Проверьте свободное место и доступ к папке программы.",
        _ => "Не удалось обновить GTATweaker. Попробуйте позже или откройте «Другие версии»."
    };

    private async void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (download != null) { download.Cancel(); return; }
        if (checkingUpdates || available == null || closed) return;
        if (downloaded != null)
        {
            if (panelHost?.BlockedByGame("Установка обновления перезапустит GTATweaker и прервёт замер. Закройте игру и повторите установку.") is { } blocked)
            {
                UpdateStatus(blocked, "Warn");
                return;
            }
            if (GraphicsEditor.Pending != 0)
            {
                UpdateStatus("Перед перезапуском примените или сбросьте изменения графики.", "Warn");
                return;
            }
            if (busy > 0)
            {
                UpdateStatus("Дождитесь завершения текущих операций.", "Warn");
                return;
            }
            // С этого момента файл принадлежит App.OnExit и не удаляется при закрытии окна.
            var pending = downloaded;
            downloaded = null;
            App.Restart(pending);
            return;
        }

        using var session = CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        download = session;
        UpdateStatus("Проверяем подпись выпуска…");
        UpdateProgress.Value = 0;
        RefreshUpdateMenu();
        var progress = new Progress<int>(value =>
        {
            if (closed || download != session) return;
            UpdateProgress.Value = value;
            UpdateHeading.Text = $"Загрузка · {value}%";
            UpdateStatus(value == 100 ? "Проверяем файл…" : "");
        });
        try
        {
            var file = await UpdateFile.DownloadAsync(available, progress, session.Token);
            if (closed || session.IsCancellationRequested)
            {
                file.Dispose();
                if (!closed) UpdateStatus("Загрузка отменена.");
                return;
            }
            downloaded = file;
            UpdateStatus("Подпись и SHA-256 проверены. Обновление заменит текущий EXE и сохранит его имя.", "Good");
        }
        catch (Exception ex)
        {
            if (!closed)
            {
                if (session.IsCancellationRequested) UpdateStatus("Загрузка отменена.");
                else UpdateStatus(UpdateError(ex), "Bad");
            }
        }
        finally
        {
            download = null;
            if (!closed) RefreshUpdateMenu();
        }
    }
}
