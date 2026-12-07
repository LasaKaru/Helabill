using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.Core.Services;

/// <summary>Business profiles: first-run creation, switching and default tax rates.</summary>
public sealed class BusinessService
{
    public const string CurrentBusinessKey = "CurrentBusinessId";

    private readonly BusinessRepository _businesses;
    private readonly TaxRateRepository _taxRates;
    private readonly SettingsRepository _settings;

    public BusinessService(BusinessRepository businesses, TaxRateRepository taxRates, SettingsRepository settings)
    {
        _businesses = businesses;
        _taxRates = taxRates;
        _settings = settings;
    }

    public IReadOnlyList<BusinessProfile> GetAll() => _businesses.GetAll();

    /// <summary>Returns the last used business, creating a starter profile on first run.</summary>
    public BusinessProfile GetOrCreateCurrent()
    {
        var all = _businesses.GetAll();
        if (all.Count == 0)
            return Create(new BusinessProfile());

        if (long.TryParse(_settings.Get(CurrentBusinessKey), out var id) && all.FirstOrDefault(b => b.Id == id) is { } current)
            return current;
        return all[0];
    }

    public BusinessProfile Create(BusinessProfile profile)
    {
        _businesses.Insert(profile);
        _taxRates.Save(new TaxRate { BusinessId = profile.Id, Name = "VAT", Rate = 18m, IsDefault = false });
        _taxRates.Save(new TaxRate { BusinessId = profile.Id, Name = "SSCL", Rate = 2.5m });
        SetCurrent(profile.Id);
        return profile;
    }

    public void SetCurrent(long id) => _settings.Set(CurrentBusinessKey, id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public void Save(BusinessProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.Name)) throw new ValidationException("The business name cannot be empty.");
        if (profile.NextInvoiceNumber < 1 || profile.NextEstimateNumber < 1) throw new ValidationException("Next numbers must be 1 or more.");
        _businesses.Update(profile);
    }

    public BusinessProfile? Get(long id) => _businesses.Get(id);

    public void Delete(long id)
    {
        if (_businesses.GetAll().Count <= 1) throw new ValidationException("You need at least one business profile.");
        _businesses.Delete(id);
    }
}
