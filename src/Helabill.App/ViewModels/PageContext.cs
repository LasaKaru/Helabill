using Helabill.App.Services;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

/// <summary>Bundle of services every page needs, to keep constructors short.</summary>
public sealed class PageContext
{
    public PageContext(AppState state, NavigationService navigation, DialogService dialogs, ToastService toasts,
        FileDialogService files, ShellService shell, DocumentService documents)
    {
        State = state;
        Navigation = navigation;
        Dialogs = dialogs;
        Toasts = toasts;
        Files = files;
        Shell = shell;
        Documents = documents;
    }

    public AppState State { get; }
    public NavigationService Navigation { get; }
    public DialogService Dialogs { get; }
    public ToastService Toasts { get; }
    public FileDialogService Files { get; }
    public ShellService Shell { get; }
    public DocumentService Documents { get; }

    /// <summary>Runs an action, turning validation and unexpected errors into friendly toasts.</summary>
    public bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (ValidationException ex)
        {
            Toasts.Warning(ex.Message);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Toasts.Error("Something went wrong: " + ex.Message);
        }
        return false;
    }

    public async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return true;
        }
        catch (ValidationException ex)
        {
            Toasts.Warning(ex.Message);
        }
        catch (Exception ex)
        {
            App.Log(ex);
            Toasts.Error("Something went wrong: " + ex.Message);
        }
        return false;
    }
}
