using Microsoft.UI.Xaml;

namespace Binder;

public sealed partial class MainWindow : Window
{
    private readonly string? startFolder;

    public MainWindow(string? startFolder)
    {
        this.startFolder = startFolder;
        InitializeComponent();
    }
}
