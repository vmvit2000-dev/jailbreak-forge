namespace JailbreakForge.Models;

/// <summary>Размеры подвижных блоков интерфейса (в DIP). Сохраняются в settings.json.</summary>
public sealed class LayoutSettings
{
    public double SidebarWidth { get; set; } = 228;
    public double GenerateLeftWidth { get; set; } = 316;
    public double GenerateDetailHeight { get; set; } = 218;
    public double RunLeftWidth { get; set; } = 300;
    public double RunDetailHeight { get; set; } = 236;
    public double HarnessLeftWidth { get; set; } = 452;
}
