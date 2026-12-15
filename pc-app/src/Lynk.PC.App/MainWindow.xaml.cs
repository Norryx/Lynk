using System.ComponentModel;
using System.Windows;

namespace Lynk.PC.App;

public partial class MainWindow : Window
{
    private readonly Func<bool> _isExiting;

    public MainWindow(MainViewModel viewModel, Func<bool> isExiting)
    {
        InitializeComponent();
        DataContext = viewModel;
        _isExiting = isExiting;
    }

    /// <summary>Closing the window hides it to the tray; the app exits only through the tray menu.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting())
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }
}
