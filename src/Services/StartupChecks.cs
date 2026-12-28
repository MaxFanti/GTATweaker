using System.Text;

namespace GTAOptimazer.Services;

/// <summary>Проверки автономного выпуска. Не меняют настройки Windows и не обращаются к планировщику или сети.</summary>
internal static class StartupChecks
{
    public static string SelfTest()
    {
        var report = new StringBuilder();
        void Check(string name, bool ok) => report.AppendLine((ok ? "OK    " : "FAIL  ") + name);

        Check("Нет задачи при первом входе в раздел (FileNotFoundException и COM 0x80070002)",
            Installer.FindStartupTask(() => throw new FileNotFoundException()) == null &&
            Installer.FindStartupTask(() => throw new System.Runtime.InteropServices.COMException("нет задачи", unchecked((int)0x80070002))) == null);
        bool denied = false;
        try { Installer.FindStartupTask(() => throw new UnauthorizedAccessException()); }
        catch (UnauthorizedAccessException) { denied = true; }
        object existing = new();
        Check("Ошибка доступа не означает, что задача отсутствует", denied && Installer.FindStartupTask(() => existing) == existing);
        var copy = new Installer.AutostartInfo { Exists = true, CanCopy = true, UsesProtectedCopy = true, Command = Installer.StartupCopyPath };
        Check("Защищённая копия видна из исходной папки", copy.On && Panels.SelfAutostart.Problem(copy).Contains(copy.Command));
        copy.CommandMissing = true;
        Check("При удалении защищённой копии запуск считается выключенным", !copy.On);

        string dir = Directory.CreateTempSubdirectory("GTATweaker & проверка ").FullName;
        string standard = Path.Combine(dir, "GTATweaker.exe");
        string versioned = Path.Combine(dir, "GTATweaker-1.0.0-rc2.exe");
        try
        {
            byte[] data = [1, 2, 3];
            string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(data));
            using var input = new MemoryStream(data);
            bool Rejected(string digest, Action<FileInfo> protect)
            {
                try { Installer.CopyStartupFile(input, standard, digest, protect); }
                catch (IOException) { return !Directory.EnumerateFiles(dir, "*.part").Any(); }
                return false;
            }
            Check("Неверная сумма или сбой при защите файла не оставляет частичной копии",
                Rejected("wrong", _ => { }) && Rejected(hash, _ => throw new IOException()) && !File.Exists(standard));
            Installer.CopyStartupFile(input, standard, hash, _ => { });
            Check("Копия проверяется и не заменяет существующий файл",
                File.ReadAllBytes(standard).SequenceEqual(data) && Rejected(hash, _ => { }) && File.ReadAllBytes(standard).SequenceEqual(data));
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
