using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Infrastructure.Images;

public sealed class VezeetaImageProvider : ScraperDrugImageProviderBase
{
    public VezeetaImageProvider(VezeetaPharmacyScraper scraper) : base(scraper) { }

    public override string SourceName => "Vezeeta";
    public override int Priority => 4;
}
