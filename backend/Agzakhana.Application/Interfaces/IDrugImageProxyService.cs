namespace Agzakhana.Application.Interfaces;

public sealed record ProxiedDrugImage(byte[] Bytes, string ContentType);

public interface IDrugImageProxyService
{
    Task<ProxiedDrugImage?> GetDrugImageAsync(int drugId, CancellationToken ct = default);
}
