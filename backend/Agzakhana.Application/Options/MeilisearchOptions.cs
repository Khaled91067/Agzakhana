namespace Agzakhana.Application.Options;

public sealed class MeilisearchOptions
{
    public const string SectionName = "Meilisearch";

    public string Url { get; set; } = "http://localhost:7700";
    public string MasterKey { get; set; } = string.Empty;
    public string IndexName { get; set; } = "drugs";
    public string SymptomsIndexName { get; set; } = "symptoms";
    public bool Enabled { get; set; } = true;
}
