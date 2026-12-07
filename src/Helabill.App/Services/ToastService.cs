using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Helabill.App.Services;

public enum ToastKind
{
    Success,
    Info,
    Warning,
    Error,
}

public sealed partial class Toast : ObservableObject
{
    public required string Message { get; init; }
    public ToastKind Kind { get; init; }
    public string? ActionText { get; init; }
    public IRelayCommand? ActionCommand { get; init; }
    public IRelayCommand? DismissCommand { get; set; }
    public bool HasAction => ActionText is not null;

    [ObservableProperty]
    private bool _isClosing;

    public string Glyph => Kind switch
    {
        ToastKind.Success => "",
        ToastKind.Warning => "",
        ToastKind.Error => "",
        _ => "",
    };
}

/// <summary>Snackbar-style notifications with optional action (e.g. Undo). Auto-dismiss after a few seconds.</summary>
public sealed class ToastService
{
    public ObservableCollection<Toast> Toasts { get; } = new();

    public void Success(string message) => Show(message, ToastKind.Success);
    public void Info(string message) => Show(message, ToastKind.Info);
    public void Warning(string message) => Show(message, ToastKind.Warning);
    public void Error(string message) => Show(message, ToastKind.Error, duration: TimeSpan.FromSeconds(7));

    /// <summary>Shows a toast with an Undo button. The undo action runs at most once.</summary>
    public void WithUndo(string message, Action undo, ToastKind kind = ToastKind.Info) =>
        Show(message, kind, "Undo", undo, TimeSpan.FromSeconds(7));

    public void Show(string message, ToastKind kind, string? actionText = null, Action? action = null, TimeSpan? duration = null)
    {
        Toast? toast = null;
        var actionCommand = action is null ? null : new RelayCommand(() =>
        {
            action();
            Dismiss(toast!);
        });
        toast = new Toast { Message = message, Kind = kind, ActionText = actionText, ActionCommand = actionCommand };
        toast.DismissCommand = new RelayCommand(() => Dismiss(toast));

        Toasts.Add(toast);
        while (Toasts.Count > 3) Toasts.RemoveAt(0);

        var timer = new DispatcherTimer { Interval = duration ?? TimeSpan.FromSeconds(actionText is null ? 3.5 : 7) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Dismiss(toast);
        };
        timer.Start();
    }

    private void Dismiss(Toast toast)
    {
        if (toast.IsClosing || !Toasts.Contains(toast)) return;
        toast.IsClosing = true; // view plays the exit animation
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Toasts.Remove(toast);
        };
        timer.Start();
    }
}
