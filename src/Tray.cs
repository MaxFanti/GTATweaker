using GTAOptimazer.Services;
using WinForms = System.Windows.Forms;

namespace GTAOptimazer;

/// <summary>Значок у часов: подсказка с показаниями, меню и всплывающие предупреждения.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon icon;
    private readonly WinForms.ToolStripMenuItem alertsItem, closeToTrayItem;
    private readonly AppSettings settings;
    internal Panels.SelfAutostart Autostart { get; } = new();

    public event Action ShowRequested;
    public event Action ExitRequested;
    public event Action SettingsChanged;
    public event Action CloseModeChanged;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilter(uint message, uint flag);

    /// <summary>
    /// Программа работает с правами администратора, а Проводник — без них, и Windows не пропускает от него к программе
    /// сообщение «панель задач создана заново» (TaskbarCreated). При автозапуске программа стартует сразу после входа —
    /// если панель задач в этот момент ещё не готова, значок не добавлялся, а сообщение о готовности не доходило:
    /// программа работала, но значка у часов не было (п. 46, 07.12.2026). Разрешаем это одно сообщение — значок
    /// добавляется заново, когда панель задач появится (и после перезапуска Проводника).
    /// </summary>
    static TrayIcon()
    {
        try { ChangeWindowMessageFilter(RegisterWindowMessage("TaskbarCreated"), 1 /* MSGFLT_ADD */); } catch { }
    }

    public TrayIcon(AppSettings settings)
    {
        this.settings = settings;

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add(L.T("Открыть GTATweaker"), null, (_, _) => ShowRequested?.Invoke());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        alertsItem = new WinForms.ToolStripMenuItem(L.T("Показывать предупреждения")) { CheckOnClick = true, Checked = settings.AlertsEnabled };
        // «Мало памяти для игры» — отдельно от остальных предупреждений: у кого памяти впритык всегда, оно только мешает.
        var lowRamItem = new WinForms.ToolStripMenuItem(L.T("Предупреждать о нехватке памяти")) { CheckOnClick = true, Checked = settings.GetBool(AppSettings.LowRamAlertKey, true), Enabled = settings.AlertsEnabled };
        lowRamItem.ToolTipText = L.T("Подсказка при запуске игры, если свободно меньше 2 ГБ памяти.");
        lowRamItem.CheckedChanged += (_, _) => { settings.SetBool(AppSettings.LowRamAlertKey, lowRamItem.Checked); settings.Save(); };
        alertsItem.CheckedChanged += (_, _) => { settings.AlertsEnabled = alertsItem.Checked; settings.Save(); lowRamItem.Enabled = alertsItem.Checked; };
        closeToTrayItem = new WinForms.ToolStripMenuItem(L.T("При закрытии сворачивать к часам")) { CheckOnClick = true, Checked = settings.CloseToTray };
        closeToTrayItem.CheckedChanged += (_, _) => { settings.CloseToTray = closeToTrayItem.Checked; settings.Save(); CloseModeChanged?.Invoke(); };
        var fpsItem = new WinForms.ToolStripMenuItem(L.T("Измерять FPS в играх")) { CheckOnClick = true, Checked = settings.RecordFps };
        fpsItem.ToolTipText = L.T("Включает замеры частоты кадров и пинга в играх. В осторожном режиме эти замеры недоступны.");
        fpsItem.Click += (_, _) => { settings.RecordFps = fpsItem.Checked; settings.Save(); SettingsChanged?.Invoke(); };
        menu.Opening += (_, _) => fpsItem.Checked = settings.RecordFps;
        // «Не гасить экран» (как PowerToys Awake): Windows не выключает экран и не усыпляет компьютер, пока отмечено.
        // Ноутбук: от батареи просьба снимается (KeepAwake) — об этом прямо в пункте меню.
        bool laptop = Services.LaptopCheck.Applies;
        var awakeItem = new WinForms.ToolStripMenuItem(laptop ? L.T("Не гасить экран (на батарее не действует)") : L.T("Не гасить экран")) { CheckOnClick = true, Checked = settings.GetBool(KeepAwake.Key) };
        awakeItem.ToolTipText = laptop ? L.T("Экран не погаснет и компьютер не уснёт по таймеру, пока отмечено и подключена зарядка. От батареи экран гаснет как обычно. Схема питания не меняется.")
                                       : L.T("Экран не погаснет и компьютер не уснёт по таймеру, пока отмечено. Схема питания не меняется.");
        awakeItem.CheckedChanged += (_, _) => { settings.SetBool(KeepAwake.Key, awakeItem.Checked); settings.Save(); KeepAwake.Set(awakeItem.Checked); };
        if (awakeItem.Checked) KeepAwake.Set(true);
        // Если окно рисуется с ошибками (пропадают переключатели, плитки) — рисовать его без видеокарты. Сразу и после перезапуска.
        var softwareItem = new WinForms.ToolStripMenuItem(L.T("Рисовать окно без видеокарты")) { CheckOnClick = true, Checked = settings.GetBool(AppSettings.SoftwareRenderKey) };
        softwareItem.ToolTipText = L.T("Включите, если в окне программы пропадают переключатели или картинки после наведения мыши: так окно рисует процессор, а не драйвер видеокарты.");
        softwareItem.CheckedChanged += (_, _) =>
        {
            settings.SetBool(AppSettings.SoftwareRenderKey, softwareItem.Checked);
            settings.Save();
            SoftwareRender.Apply(softwareItem.Checked);
        };
        menu.Items.Add(alertsItem);
        menu.Items.Add(lowRamItem);
        menu.Items.Add(fpsItem);
        menu.Items.Add(closeToTrayItem);
        const string startupLabel = "Запускать вместе с Windows";
        var autoItem = new WinForms.ToolStripMenuItem(startupLabel) { Enabled = false };
        Autostart.Changed += () =>
        {
            if (autoItem.IsDisposed) return;
            autoItem.Enabled = !Autostart.Busy;
            autoItem.Checked = Autostart.On;
            autoItem.Text = Autostart.Blocked != null ? startupLabel + "…" : startupLabel;
            autoItem.ToolTipText = Autostart.Hint ?? "GTATweaker запустится с правами администратора и свернётся в трей.";
        };
        menu.Opening += (_, _) => Autostart.Refresh();
        autoItem.Click += (_, _) =>
        {
            if (Autostart.Blocked is { } problem)
                WinForms.MessageBox.Show(problem, "Автозапуск GTATweaker", WinForms.MessageBoxButtons.OK, WinForms.MessageBoxIcon.Information);
            else Autostart.Switch(err => Notify("Не удалось изменить автозапуск", err, true));
        };
        menu.Items.Add(autoItem);
        menu.Items.Add(awakeItem);
        menu.Items.Add(softwareItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(L.T("Выход"), null, (_, _) => ExitRequested?.Invoke());

        icon = new WinForms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = L.T("GTATweaker"),
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) ShowRequested?.Invoke(); };
        icon.BalloonTipClicked += (_, _) =>
        {
            var action = clickAction; clickAction = null;
            OpenNotification(ShowRequested, action);
        };
        icon.BalloonTipClosed += (_, _) => clickAction = null;
    }

    private Action clickAction;

    internal static void OpenNotification(Action show, Action action)
    {
        show?.Invoke();
        action?.Invoke();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
            if (resource != null)
                using (resource.Stream)
                    return new System.Drawing.Icon(resource.Stream, WinForms.SystemInformation.SmallIconSize);
        }
        catch { }
        return System.Drawing.SystemIcons.Application;
    }

    /// <summary>Подсказка при наведении (Windows ограничивает её длину).</summary>
    public void SetTooltip(string text)
    {
        lastTip = text ??= "";
        if (alert != null) text = alert + "\n" + text;
        if (text.Length > 120) text = text[..120];
        if (icon.Text != text) icon.Text = text;
    }

    private string alert, lastTip = "";
    private System.Drawing.Icon normalIcon, alertIcon;

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr handle);

    /// <summary>
    /// Значок с красной точкой и строка сверху подсказки — пока телефон управляет мышью (InputNotice). text = null — обычный значок.
    /// </summary>
    public void SetAlert(bool on, string text)
    {
        alert = on ? text : null;
        normalIcon ??= icon.Icon;
        if (on && alertIcon == null)
        {
            try
            {
                using var bmp = normalIcon.ToBitmap();
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    int d = Math.Max(6, bmp.Width / 2);
                    using var brush = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(0xE2, 0x58, 0x3B));
                    g.FillEllipse(brush, bmp.Width - d, 0, d - 1, d - 1);
                }
                IntPtr h = bmp.GetHicon();
                using (var tmp = System.Drawing.Icon.FromHandle(h)) alertIcon = (System.Drawing.Icon)tmp.Clone();
                DestroyIcon(h);
            }
            catch { alertIcon = null; }
        }
        try { icon.Icon = on && alertIcon != null ? alertIcon : normalIcon; } catch { }
        SetTooltip(lastTip);
    }

    /// <summary>Всплывающее уведомление; onClick — что сделать по нажатию на него (по умолчанию открыть окно).</summary>
    public void Notify(string title, string text, bool warning = false, Action onClick = null)
    {
        clickAction = onClick;
        if (text.Length > 250) text = text[..249] + "…";     // предел Windows для текста уведомления
        try { icon.ShowBalloonTip(8000, title, text, warning ? WinForms.ToolTipIcon.Warning : WinForms.ToolTipIcon.None); } catch { }
    }

    /// <summary>
    /// Подсказка от значка у часов. Нажатие открывает окно. false — Windows её не приняла.
    /// </summary>
    public bool Balloon(string title, string text)
    {
        clickAction = null;
        if (text.Length > 250) text = text[..249] + "…";
        try { icon.ShowBalloonTip(8000, title, text, WinForms.ToolTipIcon.None); return true; } catch { return false; }
    }

    /// <summary>
    /// Добавить значок у часов заново (после автозапуска): если первая попытка пришлась на ещё не готовую панель задач,
    /// Windows её молча отбросила. Повторное добавление существующего значка ничего не ломает.
    /// </summary>
    public void Readd()
    {
        try { icon.Visible = false; icon.Visible = true; } catch { }
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.ContextMenuStrip?.Dispose();
        icon.Dispose();
        alertIcon?.Dispose();
    }
}

/// <summary>
/// Предупреждения: перегрев видеокарты, нехватка памяти, мало места на системном диске.
/// Срабатывают, только если состояние держится несколько замеров подряд, и не чаще раза в 10 минут каждое.
/// </summary>
public sealed class Alerts
{
    private readonly TrayIcon tray;
    private readonly AppSettings settings;
    private int hot, lowRam, diskTicks;
    private DateTime lastHot = DateTime.MinValue, lastRam = DateTime.MinValue, lastDisk = DateTime.MinValue;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);

    public Alerts(TrayIcon tray, AppSettings settings) { this.tray = tray; this.settings = settings; }

    public void Check(double gpuTemp, double ramAvailGb)
    {
        if (!settings.AlertsEnabled) return;
        var now = DateTime.Now;

        hot = !double.IsNaN(gpuTemp) && gpuTemp >= 85 ? hot + 1 : 0;
        if (hot >= 3 && now - lastHot > Cooldown)
        {
            lastHot = now;
            tray.Notify(L.T("Видеокарта перегревается"), LaptopCheck.Applies
                ? L.F("Сейчас {0:0} °C.", gpuTemp) + " " + LaptopCheck.CoolingTip()
                : L.F("Сейчас {0:0} °C. Проверьте, крутятся ли вентиляторы; не стала ли видеокарта горячее, чем раньше, видно в разделе «Вентиляторы».", gpuTemp), true);
        }

        lowRam = ramAvailGb > 0 && ramAvailGb < 1.0 ? lowRam + 1 : 0;
        if (lowRam >= 4 && now - lastRam > Cooldown)
        {
            lastRam = now;
            tray.Notify(L.T("Заканчивается память"), L.F("Доступно {0:0.0} ГБ. Закройте тяжёлые программы — список на вкладке «Оптимизация».", ramAvailGb), true);
        }

        // Диск проверяется раз в пять минут, предупреждение - не чаще раза в сутки.
        if (++diskTicks % 200 == 1 && now - lastDisk > TimeSpan.FromHours(24))
        {
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                long free = drive.AvailableFreeSpace;
                if (DiskSpace.Level(free, drive.TotalSize, isSystem: true) == Severity.Bad)
                {
                    lastDisk = now;
                    tray.Notify(L.T("Мало места на системном диске"), L.F("Свободно {0}. Вкладка «Очистка» покажет, что можно удалить.", Fmt.Size(free)), true);
                }
            }
            catch { }
        }
    }
}
