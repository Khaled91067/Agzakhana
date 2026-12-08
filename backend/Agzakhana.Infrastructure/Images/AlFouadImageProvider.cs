using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Infrastructure.Images;

public sealed class AlFouadImageProvider : ScraperDrugImageProviderBase
{
    public AlFouadImageProvider(AlFouadPharmacyScraper scraper) : base(scraper) { }

    public override string SourceName => "AlFouad";
    public override int Priority => 3;
}
