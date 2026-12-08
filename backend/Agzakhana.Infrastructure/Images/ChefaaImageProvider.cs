using Agzakhana.Infrastructure.Scraping;

namespace Agzakhana.Infrastructure.Images;

public sealed class ChefaaImageProvider : ScraperDrugImageProviderBase
{
    public ChefaaImageProvider(ChefaaScraper scraper) : base(scraper) { }

    public override string SourceName => "Chefaa";
    public override int Priority => 1;
}
