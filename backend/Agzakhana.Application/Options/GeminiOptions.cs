namespace Agzakhana.Application.Options;

public class GeminiOptions
{
    public const string SectionName = "Gemini";

    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gemini-3.5-flash-lite";
    public string PrimaryModel { get; set; } = "gemini-3.8-flash";
    public string FallbackModel { get; set; } = "gemini-3.1-pro-preview";
    public int ThinkingBudget { get; set; } = 1024;
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
}
