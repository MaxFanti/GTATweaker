using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows;
using System.Windows.Threading;
using GTAOptimazer.Services;

namespace GTAOptimazer;

public partial class App : Application
{
    // У автономного EXE нет установочного архива. Старые параметры установки и удаления
    // для него недоступны, даже если пользователь переименовал файл в GTATweaker-Setup.
    internal static bool IsSetupArgument(string arg) =>
        arg?.ToLowerInvariant() is "--setup" or "--uninstall" or "--setup-test" or "--uninstall-test";

    internal static bool NeedsTestData(string arg) => arg is "--panel-probe-server" or "--window-shots"
        or "--render-panel" or "--blueprint-anim" or "--render-styles" or "--style-perf"
        or "--render-charts" or "--render-blueprints";

    protected override void OnStartup(StartupEventArgs e)
    {
        bool packagedInstaller = typeof(App).Assembly.GetManifestResourceInfo("GTATweaker.app.zip") != null;
        if (!packagedInstaller && e.Args.Any(IsSetupArgument))
        {
            if (!e.Args.Contains("--quiet", StringComparer.OrdinalIgnoreCase))
                MessageBox.Show("GTATweaker работает без установки. Запустите EXE без параметров. Для удаления закройте приложение через меню в трее и удалите EXE.",
                    "GTATweaker", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(2);
            return;
        }
        var setup = packagedInstaller ? Services.SetupRequest.Parse(e.Args, Environment.ProcessPath) : null;
        bool selfTest = e.Args.Any(a => a is "--selftest" or "--feature-test");
        // EXE запрашивает права через манифест. При прямом запуске DLL не открываем
        // рабочее окно с неполным доступом. Проверки сборки выполняются отдельно через SDK.
        bool admin = Services.Shell.IsAdmin();
        bool check = e.Args is ["--feature-test", _, _] ||
            e.Args is ["--window-shots", _, ..] && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA"));
        if (!admin && !check)
        {
            MessageBox.Show("Для работы нужны права администратора. Запустите GTATweaker.exe и подтвердите запрос Windows.",
                "GTATweaker", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(740);
            return;
        }

        // Служебные переменные GTAOPTIMAZER_* (папка данных, переносной режим, подставные данные) у программы с правами
        // администратора — только заданные для этого процесса, а не постоянные переменные пользователя (HKCU\Environment):
        // их может записать любая программа без прав, и автозапуск с правами взял бы данные из её папки.
        DropUserOverrides();
        // Запуск прототипа сервера или отрисовки — только с явно заданной папкой для тестов.
        // Маркер portable.txt и автоматическая папка самопроверки не дают такого разрешения.
        if (e.Args.Any(NeedsTestData) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA")))
        {
            Shutdown(2);
            return;
        }
        // Проба панели (--panel-probe-server при GTAOPTIMAZER_PROBE=1): журнал и данные — в своей папке рядом с файлом пробы,
        // не в настоящей папке программы. До всего, что пишет журнал.
        Panels.PanelHarness.IsolateProbeData(e.Args);
        bool normal = e.Args.All(a => !a.StartsWith("--", StringComparison.Ordinal)
            || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        // Текущая папка — своя, а не та, из которой запустили: короткие имена программ и библиотек из чужой папки не возьмутся.
        try { if (normal) Environment.CurrentDirectory = AppContext.BaseDirectory; } catch { }
        // Переносная версия (portable.txt рядом с программой): история и настройки — в папке Data рядом с ней.
        // Проверкам и снимкам эта папка не принадлежит.
        if (setup == null && normal) Services.Portable.Apply(Environment.ProcessPath);
        // Любая необработанная ошибка пишется в журнал; окно с ней — не чаще раза в 10 минут, программа продолжает работать.
        DispatcherUnhandledException += OnUiException;
        // Ошибка в фоновом потоке завершает процесс: успеть вернуть вентиляторы драйверу и «игровые» настройки системе.
        AppDomain.CurrentDomain.UnhandledException += OnFatalException;
        // Забытая ошибка задачи процесс не завершает — только в журнал, чтобы не терялась молча.
        TaskScheduler.UnobservedTaskException += (_, ev) =>
        {
            Log.Error("необработанная ошибка в фоновой задаче", ev.Exception?.GetBaseException());
            ev.SetObserved();
        };
        // Выход из Windows: остановить игровые замеры, вернуть «игровые» настройки и вентиляторы видеокарты —
        // до того, как процесс завершат.
        SessionEnding += (_, _) =>
        {
            try { (MainWindow as GTAOptimazer.MainWindow)?.FlushForShutdown(resume: true); }
            catch (Exception ex) { Log.Error("выход из Windows", ex); }
            try { FanControl.Shutdown(); } catch { }
        };
        base.OnStartup(e);

        // Служебные проверки используют отдельную папку данных.
        // Самопроверка пишет подставные ошибки («проверка») и подставные телефоны: без своей папки данных они попадали
        // в настоящий журнал человека. Если папка проверки не задана — временная своя.
        if (selfTest && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GTAOPTIMAZER_DATA")))
        {
            string box = Directory.CreateTempSubdirectory("GTATweaker-selftest-").FullName;
            Environment.SetEnvironmentVariable("GTAOPTIMAZER_DATA", box);
        }
        try { L.Init("ru"); } catch (Exception ex) { Log.Error("язык интерфейса", ex); }
        LabelCase.Remember();
        LabelCase.Register();
        L.HookWindows();
        // Окна без видеокарты: если драйвер рисует их с ошибками (пункт в меню у часов). До первого окна.
        try { if (!selfTest && Services.AppSettings.SoftwareRenderSetting()) System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; }
        catch (Exception ex) { Log.Error("отрисовка без видеокарты", ex); }
        // Тема: до первого окна, чтобы все стили и чертежи взяли её цвета.
        try { Theme.Init("dark"); Theme.Apply(Resources); }
        catch (Exception ex) { Log.Error("тема оформления", ex); }

        // Установка и удаление: тот же файл программы. Имя «GTAOptimazer-Setup…» или --setup — установщик, --uninstall — удаление.
        // Решается до всего остального и без «одного экземпляра»: установщик должен уметь закрыть работающую программу.
        if (setup != null) { Setup.SetupWindow.Run(this, setup); return; }

        // Служебный режим: отрисовка чертежей в PNG для проверки (без окна программы).
        if (Blueprint.RenderHarness.TryRun(e.Args)) { Shutdown(); return; }

        // Служебные режимы: снимок одного раздела вкладки «Система» и самопроверка одной службы.
        if (Panels.PanelHarness.TryRun(e.Args)) { Shutdown(); return; }
        // Служебный режим: снимки окна программы с подставными данными.
        if (Panels.WindowShots.TryRun(e.Args, this)) return;

        // Служебный режим: проверка безопасного удаления в песочнице, без окна.
        int i = Array.IndexOf(e.Args, "--selftest");
        if (i >= 0)
        {
            string report = i + 1 < e.Args.Length ? e.Args[i + 1] : Path.Combine(Path.GetTempPath(), "GTAOptimazer-selftest.txt");
            Shutdown(Services.SelfTest.Run(report));
            return;
        }

        // Ошибка в служебном параметре не должна приводить к запуску обычного окна и фоновых задач.
        if (!normal) { Shutdown(2); return; }
        bool minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        // Один экземпляр: если программа уже работает (например, свёрнута к часам), повторный запуск просто показывает её окно.
        const string suffix = "Admin";
        bool first = OpenSingle("GTAOptimazer.Single." + suffix, admin);
        if (!first)
        {
            if (!minimized)
            {
                using var signal = OpenSignal("GTAOptimazer.Show." + suffix, admin);
                signal?.Set();
            }
            Shutdown();
            return;
        }

        // Открываем событие до создания окна: повторный запуск во время загрузки тоже попадёт в очередь.
        var showSignal = OpenSignal("GTAOptimazer.Show." + suffix, admin);
        MainWindow window;
        try
        {
            window = new MainWindow();
            if (minimized) window.StartHidden(); else window.Show();
        }
        catch (Exception ex)
        {
            Log.Error("не удалось открыть главное окно", ex);
            MessageBox.Show("Не удалось запустить GTATweaker.\n\n" + ex.GetBaseException().Message,
                "GTATweaker", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        // Только после успешного запуска окна можно убрать временный файл предыдущей версии.
        _ = Task.Run(UpdateFile.FinishAfterStartupAsync);
        if (showSignal != null)
        {
            new Thread(() =>
            {
                while (true)
                {
                    showSignal.WaitOne();
                    if (Dispatcher.HasShutdownStarted) return;
                    Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(window.ShowFromTray));
                }
            }) { IsBackground = true }.Start();
        }

        // Установщик и удаление просят работающую программу выйти (обновление файла, удаление папки).
        var exitSignal = OpenSignal("GTAOptimazer.Exit." + suffix, admin);
        if (exitSignal != null)
        {
            new Thread(() =>
            {
                exitSignal.WaitOne();
                Dispatcher.BeginInvoke(new Action(() => { (MainWindow as GTAOptimazer.MainWindow)?.PrepareExit(); Shutdown(); }));
            }) { IsBackground = true }.Start();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // После удаления: запущенный файл удаляется уже после выхода.
        Services.Installer.RunPendingCleanup();
        base.OnExit(e);
        if (!restart) return;
        // Однофайловая сборка может читать библиотеки из исходного EXE до завершения работы
        // окна и служб. Только теперь, после всех обработчиков выхода, можно заменить его.
        string path = Environment.ProcessPath!;
        FileStream verified = null;
        try
        {
            bool viaExplorer = pendingUpdate != null && Installer.UserCanReplace(path) != null;
            var start = viaExplorer
                ? new System.Diagnostics.ProcessStartInfo(Shell.Explorer, "\"" + path + "\"")
                : new System.Diagnostics.ProcessStartInfo(path);
            start.UseShellExecute = false;
            verified = pendingUpdate?.Install();
            // Освобождаем «один экземпляр» только после замены.
            try { single?.ReleaseMutex(); } catch { }
            try { single?.Dispose(); single = null; } catch { }
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("перезапуск программы", ex);
            if (pendingUpdate != null)
                MessageBox.Show(verified != null ? "Обновление установлено. Откройте GTATweaker вручную."
                    : "Не удалось обновить GTATweaker.\n\n" + ex.Message, "GTATweaker", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            verified?.Dispose();
            pendingUpdate?.Dispose();
        }
    }

    private static bool restart;
    private static UpdateFile pendingUpdate;

    /// <summary>Перезапустить программу (после смены языка): идущая сессия сохраняется, временные изменения возвращаются, как при выходе.</summary>
    internal static void Restart(UpdateFile update = null)
    {
        pendingUpdate = update;
        restart = true;
        try { (Current.MainWindow as GTAOptimazer.MainWindow)?.PrepareExit(); } catch (Exception ex) { Log.Error("перезапуск: подготовка к выходу", ex); }
        Current.Shutdown();
    }

    private static Mutex single;

    /// <summary>
    /// Программа с правами: переменные GTAOPTIMAZER_*, значение которых пришло из постоянных переменных пользователя, убираются
    /// из окружения процесса (до переносного режима и до первого обращения к папкам данных).
    /// </summary>
    private static void DropUserOverrides()
    {
        try
        {
            if (!Services.Shell.IsAdmin()) return;
            var dropped = new List<string>();
            foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User))
            {
                if (v.Key is not string name || !name.StartsWith("GTAOPTIMAZER_", StringComparison.OrdinalIgnoreCase)) continue;
                if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } now && now == v.Value as string)
                {
                    Environment.SetEnvironmentVariable(name, null);
                    dropped.Add(name);
                }
            }
            if (dropped.Count > 0) Log.Info("постоянные переменные пользователя не действуют на программу с правами: " + string.Join(", ", dropped));
        }
        catch (Exception ex) { Log.Error("служебные переменные окружения", ex); }
    }

    // ------------------------------------------------------------------ один экземпляр
    // Имена «GTAOptimazer.*.Admin» общие для всего сеанса: программа без прав могла бы создать их заранее и тем самым
    // не дать программе запуститься (мьютекс «уже занят») или закрыть её (событие выхода). Поэтому объекты создаются
    // с доступом только для администраторов и системы, а уже существующий проверяется: чей он.

    private static SecurityIdentifier Admins => new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static SecurityIdentifier SystemSid => new(WellKnownSidType.LocalSystemSid, null);

    /// <summary>Владелец объекта — администраторы или система (так создаёт объект программа, запущенная с правами).</summary>
    private static bool OwnedByAdmins(ObjectSecurity sec)
    {
        try
        {
            var owner = sec.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            return owner != null && (owner == Admins || owner == SystemSid);
        }
        catch { return false; }
    }

    /// <summary>
    /// Мьютекс «один экземпляр». true — эта копия первая (или чужой объект с тем же именем не в счёт).
    /// Отказ в доступе или чужой владелец пишется в журнал, а программа запускается, а не закрывается молча.
    /// </summary>
    private static bool OpenSingle(string name, bool admin)
    {
        try
        {
            if (!admin)
            {
                single = new Mutex(true, name, out bool created);
                return created;
            }
            var sec = new MutexSecurity();
            foreach (var sid in new[] { Admins, SystemSid })
                sec.AddAccessRule(new MutexAccessRule(sid, MutexRights.FullControl, AccessControlType.Allow));
            single = MutexAcl.Create(true, name, out bool createdNew, sec);
            if (createdNew) return true;
            if (OwnedByAdmins(single.GetAccessControl())) return false;     // настоящая работающая копия
            Log.Error($"объект «{name}» создан не администратором — не считаю его работающей копией программы");
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Error($"объект «{name}» занят без доступа для администраторов — запускаюсь без проверки второго экземпляра", ex);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("проверка второго экземпляра", ex);
            return true;
        }
    }

    /// <summary>
    /// Событие «показать окно» / «выйти» с доступом только для администраторов и системы. null — слушать нельзя:
    /// объект с этим именем создал кто-то без прав (тогда он мог бы закрывать программу) или он недоступен.
    /// </summary>
    private static EventWaitHandle OpenSignal(string name, bool admin)
    {
        try
        {
            if (!admin) return new EventWaitHandle(false, EventResetMode.AutoReset, name);
            var sec = new EventWaitHandleSecurity();
            foreach (var sid in new[] { Admins, SystemSid })
                sec.AddAccessRule(new EventWaitHandleAccessRule(sid, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            var ev = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, name, out bool createdNew, sec);
            if (createdNew || OwnedByAdmins(ev.GetAccessControl())) return ev;
            Log.Error($"событие «{name}» создано не администратором — не слушаю его");
            ev.Dispose();
            return null;
        }
        catch (Exception ex)
        {
            Log.Error($"событие «{name}» недоступно", ex);
            return null;
        }
    }

    // ------------------------------------------------------------------ ошибки
    private static DateTime lastErrorBox = DateTime.MinValue;

    private static void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("необработанная ошибка в окне", e.Exception);
        e.Handled = true;
        // Ошибка на каждом такте таймера (раз в 1,5 с) завалила бы экран окнами — показываем не чаще раза в 10 минут.
        if ((DateTime.UtcNow - lastErrorBox).TotalMinutes < 10) return;
        lastErrorBox = DateTime.UtcNow;
        MessageBox.Show(L.T("Что-то пошло не так, но программа продолжает работать. Если ошибка повторяется, перезапустите её.") + "\n\n" + e.Exception.Message, L.T("GTATweaker"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Процесс сейчас завершится: записать причину и вернуть системе то, что программа меняла.</summary>
    private static void OnFatalException(object sender, UnhandledExceptionEventArgs e)
    {
        try { Log.Error("программа завершается из-за ошибки", e.ExceptionObject as Exception); } catch { }
        try { FanControl.Shutdown(); } catch { }
        try { DpcLatency.StopActive(); } catch { }        // сеанс трассировки ядра («Задержки драйверов») не оставлять работать
        try { GameHooks.RaiseEnded(wait: true); } catch { }
    }
}
