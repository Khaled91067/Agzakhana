namespace Agzakhana.Application.Interfaces;

public interface IPharmacyBranchLocator
{
    /// <summary>
    /// Returns the nearest physical branch distance (in km) keyed by <c>Pharmacy.ScraperKey</c>
    /// (case-insensitive). Returns an empty dictionary on timeout, network failure, or no matches.
    /// </summary>
    Task<IReadOnlyDictionary<string, double>> GetNearestBranchDistancesAsync(
        double latitude,
        double longitude,
        CancellationToken ct = default);
}
