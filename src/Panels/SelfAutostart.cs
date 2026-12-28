using System.Windows;
using System.Windows.Controls;
using GTAOptimazer.Services;

namespace GTAOptimazer.Panels;

/// <summary>
/// Общая модель карточки и меню у часов. Изменять задачу можно только после чтения её состояния.
/// Все обращения к планировщику идут в фоне, одновременно выполняется только одно.
/// </summary>
internal sealed class SelfAutostart
{
    private const string Tag = "self-autostart";
    private readonly System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private Installer.AutostartInfo state;
    private string error;
    private readonly Func<Installer.AutostartInfo> read;
    private readonly Func<bool, bool, string> set;
    private readonly Func<bool> confirmCopy;

    public SelfAutostart() : this(Installer.AutostartState, Installer.SetAutostart, ConfirmCopy) { }
    internal SelfAutostart(Func<Installer.AutostartInfo> read, Func<bool, bool, string> set, Func<bool> confirmCopy) =>
        (this.read, this.set, this.confirmCopy) = (read, set, confirmCopy);

    public event Action Changed;
    public bool Busy { get; private set; }
    public bool On => state?.On == true;
    public string Blocked => state == null ? "Проверяю автозапуск…" :
        state.Error != "" ? state.Error : On || state.CanCopy ? null : state.Blocked;
    public string Hint => error ?? Blocked ?? Problem(state);

    public void Refresh() => Update(null);

    private static bool ConfirmCopy()
    {
        string text = $"Создать защищённую копию GTATweaker и включить её запуск при входе в Windows?\n\n{Installer.StartupCopyPath}\n\n" +
            "GTATweaker проверит подпись выпуска через GitHub. Исходный EXE останется на месте. Для дальнейших запусков и обновлений используйте копию в Program Files.";
        return MessageBox.Show(text, "Автозапуск GTATweaker", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    public void Switch(Action<string> onError = null)
    {
        if (Busy || Blocked != null) return;
        bool copy = !On && state.CanCopy;
        if (copy && !confirmCopy())
        {
            Changed?.Invoke();
            return;
        }
        Update(!On, onError, copy);
    }

    private void Update(bool? want, Action<string> onError = null, bool copy = false)
    {
        if (Busy) return;
        Busy = true;
        error = null;
        Changed?.Invoke();
        _ = Task.Run(() =>
        {
            string message = null;
            Installer.AutostartInfo result;
            try
            {
                if (want.HasValue) message = set(want.Value, copy);
                result = read();
                if (want.HasValue && message == null && (result.Error != "" || want.Value != result.On))
                    message = result.Error != "" ? result.Error : "Планировщик Windows не подтвердил изменение.";
            }
            catch (Exception ex) { result = new() { Error = ex.Message }; message = ex.Message; }
            if (ui.HasShutdownStarted) return;
            ui.BeginInvoke(() =>
            {
                state = result;
                Busy = false;
                error = message;
                Changed?.Invoke();
                if (message != null) onError?.Invoke(message);
            });
        });
    }

    /// <summary>Карточка в начале раздела «Автозагрузка».</summary>
    public void Attach(Panel body)
    {
        if (body.Children.OfType<FrameworkElement>().Any(c => Tag.Equals(c.Tag))) return;
        var toggle = Bits.Toggle(L.T("GTATweaker вместе с Windows"), false);
        toggle.IsEnabled = false;
        var card = Bits.Card("", L.T("GTATweaker вместе с Windows"), L.T("Проверяю…"), toggle);
        card.ShowIcon = false;
        card.Tag = Tag;
        body.Children.Insert(0, card);
        void Render()
        {
            toggle.IsChecked = On;
            toggle.IsEnabled = !Busy && Blocked == null;
            card.Text = Busy ? "Проверяю автозапуск…" : Hint ??
                "При входе в Windows приложение запустится с правами администратора и свернётся в трей.";
        }
        Changed += Render;
        // Программная смена IsChecked при синхронизации не должна менять задачу.
        toggle.Click += (_, _) => Switch();
        Render();
    }

    /// <summary>
    /// Почему автозапуск может не сработать (п. 46): задача запускает другую копию или удалённый файл, выключена,
    /// прошлый запуск не удался, программа запущена прямо из архива. null — всё в порядке.
    /// </summary>
    internal static string Problem(Installer.AutostartInfo a)
    {
        if (a.UsesProtectedCopy && a.On)
            return $"При входе запустится защищённая копия «{a.Command}». Обновляйте программу из этой папки.";
        if (!a.On && a.CanCopy)
            return $"Для автозапуска с правами администратора включите переключатель и подтвердите создание копии в «{Installer.DefaultDir}».";
        if (a.On && a.Blocked != null)
            return "Для этой копии автозапуск уже включён. Рекомендуем отключить его. " + a.Blocked;
        if (a.Exists && !a.PointsHere && a.Command != "")
            return a.CommandMissing
                ? L.F("Сейчас при входе запускается файл, которого уже нет: {0}. Включите переключатель — будет запускаться эта копия.", a.Command)
                : L.F("Сейчас при входе запускается другая копия: {0}. Включите переключатель — будет запускаться эта.", a.Command);
        if (a.Exists && a.PointsHere && !a.Enabled)
            return L.T("Задача автозапуска выключена в планировщике Windows. Включите переключатель — программа создаст её заново.");
        if (a.On && a.LastFailed && a.LastResult is int code)
            return L.F("Прошлый запуск при входе не удался: {0}.", Installer.ResultText(code));
        if (a.On && a.LastRun != DateTime.MinValue)
            return L.F("Последний запуск при входе: {0}. Окно при этом не открывается — значок программы у часов (иногда под стрелкой ^).", RunAt(a.LastRun));
        return null;
    }

    /// <summary>Когда был последний запуск при входе: по-русски «07.12 09:15», по-английски «Dec 7, 9:15 AM» (не «07.12» — его прочли бы как 12 июля).</summary>
    internal static string RunAt(DateTime t) => t.ToString(L.En ? "MMM d, h:mm tt" : "dd.MM HH:mm", L.Culture);
}
