using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Infrastructure.Images;

public sealed class SeifImageProvider : ScraperDrugImageProviderBase
{
    public SeifImageProvider(SeifPharmacyScraper scraper) : base(scraper) { }

    public override string SourceName => "Seif";
    public override int Priority => 2;
}
