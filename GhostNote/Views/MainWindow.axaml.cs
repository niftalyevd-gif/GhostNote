using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace GhostNote.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
