using CommunityToolkit.Mvvm.ComponentModel;

namespace Helabill.App.ViewModels;

public enum NavSection
{
    Dashboard,
    Invoices,
    Estimates,
    Clients,
    Products,
    Reports,
    Settings,
}

public enum PageTransition
{
    /// <summary>Subtle fade with a slight upward slide (default page change).</summary>
    FadeSlide,
    /// <summary>Scale-up "expand" used when opening an editor.</summary>
    Expand,
}

public abstract class ViewModelBase : ObservableObject
{
}

public abstract partial class PageViewModel : ViewModelBase
{
    public abstract string Title { get; }
    public abstract NavSection Section { get; }
    public virtual PageTransition Transition => PageTransition.FadeSlide;

    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Called after the page is created and before it is shown.</summary>
    public virtual Task OnNavigatedToAsync(object? parameter) => Task.CompletedTask;

    /// <summary>Return false to cancel navigation away (e.g. unsaved changes the user wants to keep editing).</summary>
    public virtual Task<bool> CanNavigateAwayAsync() => Task.FromResult(true);

    /// <summary>Called when the page is removed from view.</summary>
    public virtual void OnNavigatedFrom() { }
}

/// <summary>Base for modal dialogs shown in the in-window overlay.</summary>
public abstract partial class DialogViewModel : ViewModelBase
{
    private readonly TaskCompletionSource<bool> _completion = new();

    public abstract string Title { get; }
    public virtual double Width => 480;
    public Task<bool> Completion => _completion.Task;

    public void Close(bool result)
    {
        _completion.TrySetResult(result);
    }

    /// <summary>Override to validate before closing with OK. Return false to keep the dialog open.</summary>
    public virtual bool Validate() => true;
}
