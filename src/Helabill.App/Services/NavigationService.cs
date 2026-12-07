using CommunityToolkit.Mvvm.ComponentModel;
using Helabill.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Helabill.App.Services;

/// <summary>Page navigation with a back stack. Pages are resolved from DI (transient) on every visit.</summary>
public sealed partial class NavigationService : ObservableObject
{
    private readonly IServiceProvider _services;
    private readonly Stack<(Type Type, object? Parameter)> _history = new();
    private (Type Type, object? Parameter)? _currentEntry;

    public NavigationService(IServiceProvider services) => _services = services;

    [ObservableProperty]
    private PageViewModel? _current;

    public bool CanGoBack => _history.Count > 0;

    public event EventHandler? Navigated;

    public Task<bool> NavigateAsync<T>(object? parameter = null, bool clearHistory = false) where T : PageViewModel =>
        NavigateAsync(typeof(T), parameter, clearHistory);

    public async Task<bool> NavigateAsync(Type pageType, object? parameter = null, bool clearHistory = false, bool isBack = false)
    {
        if (Current is not null && !await Current.CanNavigateAwayAsync())
            return false;

        var page = (PageViewModel)_services.GetRequiredService(pageType);
        page.IsLoading = true;

        Current?.OnNavigatedFrom();
        if (clearHistory) _history.Clear();
        else if (!isBack && _currentEntry is { } entry) _history.Push(entry);

        _currentEntry = (pageType, parameter);
        Current = page;
        OnPropertyChanged(nameof(CanGoBack));
        Navigated?.Invoke(this, EventArgs.Empty);

        try
        {
            await page.OnNavigatedToAsync(parameter);
        }
        finally
        {
            page.IsLoading = false;
        }
        return true;
    }

    public async Task GoBackAsync()
    {
        if (_history.Count == 0)
        {
            await NavigateAsync<DashboardViewModel>(clearHistory: true);
            return;
        }
        var (type, parameter) = _history.Peek();
        if (await NavigateAsync(type, parameter, isBack: true))
            _history.Pop();
        OnPropertyChanged(nameof(CanGoBack));
    }

    /// <summary>Reloads the current page in place (e.g. after switching business).</summary>
    public Task ReloadAsync()
    {
        if (_currentEntry is not { } entry) return Task.CompletedTask;
        _history.Clear();
        return NavigateAsync(entry.Type, entry.Parameter, clearHistory: true);
    }
}
