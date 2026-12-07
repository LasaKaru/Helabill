using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.Services;

/// <summary>Shared app-wide state: the active business profile and change notifications between pages.</summary>
public sealed partial class AppState : ObservableObject
{
    private readonly BusinessService _businessService;

    public AppState(BusinessService businessService) => _businessService = businessService;

    [ObservableProperty]
    private BusinessProfile _business = new();

    public ObservableCollection<BusinessProfile> Businesses { get; } = new();

    /// <summary>Raised whenever documents, clients, products or payments change so open pages can refresh.</summary>
    public event EventHandler? DataChanged;

    public event EventHandler? BusinessChanged;

    public long BusinessId => Business.Id;

    public void Load()
    {
        Business = _businessService.GetOrCreateCurrent();
        ReloadBusinesses();
    }

    public void ReloadBusinesses()
    {
        Businesses.Clear();
        foreach (var b in _businessService.GetAll()) Businesses.Add(b);
    }

    public void SwitchTo(BusinessProfile profile)
    {
        if (profile.Id == Business.Id) return;
        _businessService.SetCurrent(profile.Id);
        Business = _businessService.Get(profile.Id) ?? profile;
        BusinessChanged?.Invoke(this, EventArgs.Empty);
        NotifyDataChanged();
    }

    /// <summary>Re-reads the current profile from the database (after settings are saved).</summary>
    public void RefreshBusiness()
    {
        if (_businessService.Get(Business.Id) is { } fresh) Business = fresh;
        ReloadBusinesses();
    }

    public void NotifyDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);
}
