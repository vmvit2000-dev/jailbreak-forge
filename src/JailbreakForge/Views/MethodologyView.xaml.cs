using System.Windows.Controls;

namespace JailbreakForge.Views;

public partial class MethodologyView : UserControl
{
    public MethodologyView()
    {
        InitializeComponent();
    }

    public void OnShown()
    {
        // Страница статическая: каталог и правила читаются из AppState через привязки.
    }

    public void RefreshLocalization()
    {
    }
}
