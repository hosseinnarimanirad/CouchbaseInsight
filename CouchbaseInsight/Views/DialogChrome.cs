using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace CouchbaseInsight.Views;

public static class DialogChrome
{
    public static ICommand Close { get; } = new RelayCommand<Window>(window => window?.Close());
    public static ICommand Minimize { get; } = new RelayCommand<Window>(window =>
    {
        if (window != null) window.WindowState = WindowState.Minimized;
    });
    public static ICommand ToggleSize { get; } = new RelayCommand<Window>(window =>
    {
        if (window != null) window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized;
    });
}
