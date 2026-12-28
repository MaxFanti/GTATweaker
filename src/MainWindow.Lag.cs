namespace GTAOptimazer;

public partial class MainWindow
{
    private void SetRecordFps(bool enabled)
    {
        if (settings.RecordFps != enabled)
        {
            settings.RecordFps = enabled;
            settings.Save();
        }
        ApplyFpsSetting();
    }
}
