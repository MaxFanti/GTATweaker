using Microsoft.Win32;

namespace GTAOptimazer.Services;

internal enum SyncOption { Gsync, WindowsVrr, Windowed }

/// <summary>Каждый выбор меняет ровно один параметр. null возвращает управление системе или драйверу.</summary>
internal static class DisplaySync
{
    private const string Path = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string ValueName = "DirectXUserGlobalSettings";
    private static readonly object Gate = new();

    internal static string ReadWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path);
        return ReadValue(key);
    }

    private static string ReadValue(RegistryKey key)
    {
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value == null) return "";
        if (value is string text && key.GetValueKind(ValueName) == RegistryValueKind.String) return text;
        throw new InvalidDataException("У параметров графики Windows неизвестный формат. Данные не изменены.");
    }

    internal static (bool Ok, string Message) Apply(SyncOption option, int? mode)
    {
        if (option == SyncOption.Gsync) return NvidiaProfiles.SetGsync(mode);
        lock (Gate)
        {
            using var key = Registry.CurrentUser.CreateSubKey(Path, true);
            return ChangeWindows(option, mode, () => ReadValue(key), text =>
            {
                if (text.Length == 0) key.DeleteValue(ValueName, false);
                else key.SetValue(ValueName, text, RegistryValueKind.String);
            });
        }
    }

    internal static (bool Ok, string Message) ChangeWindows(SyncOption option, int? mode, Func<string> read, Action<string> write)
    {
        if (mode is not (null or 0 or 1) || option is not (SyncOption.WindowsVrr or SyncOption.Windowed))
            return (false, "Недопустимый режим графики Windows.");
        bool vrr = option == SyncOption.WindowsVrr;
        string part = vrr ? "VRROptimizeEnable" : "SwapEffectUpgradeEnable";
        string label = vrr ? "Переменная частота Windows" : "Оптимизации для оконных игр";
        string before = read();
        string next = Tweaks.SetPart(before, part, mode?.ToString());
        if (next != before) write(next);
        var current = DisplayCheck.ParseDirectX(read());
        bool? expected = mode.HasValue ? mode == 1 : null;
        if ((vrr ? current.Vrr : current.Windowed) != expected)
            return (false, $"Windows не подтвердила изменение «{label}». Проверьте параметры графики Windows.");
        string state = mode switch { 1 => "Включено", 0 => "Выключено", _ => "По умолчанию" };
        return (true, $"Для параметра «{label}» сохранён режим «{state}». Он действует в совместимых играх.");
    }
}
