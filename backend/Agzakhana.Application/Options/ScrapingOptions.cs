namespace Agzakhana.Application.Options;

public sealed class ScrapingOptions
{
    public const string SectionName = "Scraping";

    public List<string> DisabledScrapers { get; set; } = new();

    public bool IsDisabled(string? scraperKey)
    {
        if (string.IsNullOrWhiteSpace(scraperKey) || DisabledScrapers is null || DisabledScrapers.Count == 0)
        {
            return false;
        }

        var normalized = scraperKey.Trim();
        foreach (var disabled in DisabledScrapers)
        {
            if (!string.IsNullOrWhiteSpace(disabled) &&
                string.Equals(disabled.Trim(), normalized, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
