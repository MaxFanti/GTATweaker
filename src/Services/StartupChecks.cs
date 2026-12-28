using System.Text;

namespace GTAOptimazer.Services;

/// <summary>Проверки автономного выпуска. Не меняют настройки Windows и не обращаются к планировщику или сети.</summary>
internal static class StartupChecks
{
    public static string SelfTest()
    {
        var report = new StringBuilder();
        void Check(string name, bool ok) => report.AppendLine((ok ? "OK    " : "FAIL  ") + name);

        string dir = Directory.CreateTempSubdirectory("GTATweaker & проверка ").FullName;
        string standard = Path.Combine(dir, "GTATweaker.exe");
        string versioned = Path.Combine(dir, "GTATweaker-1.0.0-rc2.exe");
        try
        {
            File.WriteAllBytes(standard, []);
            File.WriteAllBytes(versioned, []);
            var target = SetupTarget.Running(versioned);
            string task = Installer.AutostartXml(target, @"ПК\Игрок");
            string command = Installer.TaskCommand(task);
            Check("В задаче сохранено полное имя выпуска и путь с пробелами и символом &", command == versioned);
            Check("Именно запущенная копия включается в автозапуск", Installer.PointsTo(command, versioned)
                && !Installer.PointsTo(standard, versioned) && !Installer.PointsTo(command, standard));
            Check("Задача с номером выпуска распознаётся и при выключении", Installer.IsAutostartTask(task, versioned)
                && Installer.IsAutostartTask(task, standard));
            Check("Обычная сборка и выпуск с номером используют один режим запуска", Installer.IsAutostartTask(
                Installer.AutostartXml(SetupTarget.Running(standard), "Игрок"), versioned));
            Check("Посторонние задачи не изменяются", !Installer.IsAutostartTask(task.Replace("--minimized", "--setup"), versioned)
                && !Installer.IsAutostartTask(task.Replace(Path.GetFileName(versioned), "another.exe"), versioned)
                && !Installer.IsAutostartTask(task.Replace("</Actions>", "<Exec/></Actions>"), versioned));
            Check("Повышенный автозапуск из временной или открытой для записи папки запрещён",
                Installer.AutostartBlock(versioned, null) != null && Installer.AutostartBlock(versioned, dir) != null);
            File.Delete(versioned);
            Check("Отсутствующий EXE не распознаётся как запущенная копия", !Installer.PointsTo(command, versioned)
                && !new Installer.AutostartInfo { Exists = true, PointsHere = true, CommandMissing = true }.On);
        }
        finally
        {
            File.Delete(standard);
            File.Delete(versioned);
            Directory.Delete(dir);
        }

        Check("Аргументы установки и удаления отделены от команд проверки", App.IsSetupArgument("--SETUP")
            && App.IsSetupArgument("--uninstall") && App.IsSetupArgument("--uninstall-test")
            && !App.IsSetupArgument("--feature-test") && !App.IsSetupArgument("--minimized"));
        Check("Отладочные режимы требуют отдельной папки данных", App.NeedsTestData("--panel-probe-server")
            && App.NeedsTestData("--render-panel") && App.NeedsTestData("--window-shots") && !App.NeedsTestData("--feature-test"));
        var trace = new List<string>();
        TrayIcon.OpenNotification(() => trace.Add("окно"), () => trace.Add("раздел"));
        Check("Уведомление открывает окно до перехода в раздел", trace is ["окно", "раздел"]);
        var pages = SystemSections.Build(() => null, () => { });
        Check("Цели уведомлений открываются в текущем каталоге", new[] { VersionCheck.DriverTarget,
            "sys:Память в игре", "sys:Монитор", "sys:Вентиляторы", "sys:Установленные программы",
            "tab:Диагностика", "tab:Оптимизация" }.All(link => MainWindow.CanOpenPage(link, pages)));
        Check("Фоновый опрос батарей устройств отключён", !SystemSections.Services.Contains(nameof(DeviceBattery)));
        var settings = new AppSettings();
        Check("Старый механизм установщика и автопроверка драйверов по умолчанию отключены",
            !VersionCheck.AutoCheck(settings) && !VersionCheck.AutoInstall(settings) && !DriverCheck.Auto(settings));
        settings.SetBool("drivers.auto", true);
        Check("Пользователь может включить проверку драйверов", DriverCheck.Auto(settings));
        return report.ToString();
    }
}
