using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

public partial class SettingsView : UserControl
{
    private bool _syncingPassword;

    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SettingsViewModel old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is SettingsViewModel vm)
            {
                vm.PropertyChanged += OnVmChanged;
                SyncPassword(vm);
            }
        };
        Loaded += (_, _) => { if (Vm is { } vm) SyncPassword(vm); };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private SettingsViewModel? Vm => DataContext as SettingsViewModel;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && Vm is { } vm)
        {
            if (Keyboard.FocusedElement is TextBox tb) tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            vm.SaveCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SmtpPassword) && sender is SettingsViewModel vm) SyncPassword(vm);
    }

    // PasswordBox.Password is not bindable (by design), so it is mirrored here.
    private void SyncPassword(SettingsViewModel vm)
    {
        if (SmtpPasswordBox.Password == vm.SmtpPassword) return;
        _syncingPassword = true;
        SmtpPasswordBox.Password = vm.SmtpPassword;
        _syncingPassword = false;
    }

    private void SmtpPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (!_syncingPassword && Vm is { } vm) vm.SmtpPassword = SmtpPasswordBox.Password;
    }

    private void RefreshNumberPreview() => Vm?.UpdateNumberPreviewCommand.Execute(null);

    private void Numbering_Changed(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(RefreshNumberPreview, System.Windows.Threading.DispatcherPriority.Background);
}
