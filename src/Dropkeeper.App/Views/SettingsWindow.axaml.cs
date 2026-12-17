using Avalonia.Controls;
using Avalonia.Interactivity;
using Dropkeeper.App.ViewModels;

namespace Dropkeeper.App.Views;

/// <summary>Closes after a successful save or on "Cancelar" (nothing is saved then).</summary>
public partial class SettingsWindow : Window
{
    private SettingsViewModel? _vm;

    public SettingsWindow() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.Saved -= Close;
        _vm = DataContext as SettingsViewModel;
        if (_vm is not null) _vm.Saved += Close;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
