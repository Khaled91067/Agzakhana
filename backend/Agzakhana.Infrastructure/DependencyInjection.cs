using System.Net;
using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Options;
using Agzakhana.Infrastructure.AI;
using Agzakhana.Infrastructure.Images;
using Agzakhana.Infrastructure.Persistence;
using Agzakhana.Infrastructure.Persistence.BrandBackfill;
using Agzakhana.Infrastructure.Persistence.Repositories;
using Agzakhana.Infrastructure.Persistence.Seeding;
using Agzakhana.Infrastructure.Scraping;
using Agzakhana.Infrastructure.Search;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Agzakhana.Infrastructure;

public static class DependencyInjection
{
    public const string DrugImageProxyHttpClientName = "DrugImageProxy";

    private const string BrowserUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' was not found.");

        services.AddDbContext<AppDbContext>(options =>
            options.UseSqlServer(connectionString));

        services.AddMemoryCache();

        services.AddScoped<IDrugRepository, DrugRepository>();
        services.AddScoped<ICategoryRepository, CategoryRepository>();
        services.AddScoped<IAvailabilityRepository, AvailabilityRepository>();
        services.AddScoped<IDrugBrandBackfillService, DrugBrandBackfillService>();
        services.AddScoped<DrugDatabaseSeeder>();

        services.Configure<MeilisearchOptions>(configuration.GetSection(MeilisearchOptions.SectionName));
        services.Configure<ScrapingOptions>(configuration.GetSection(ScrapingOptions.SectionName));
        services.AddSingleton<IDrugSearchEngine, MeilisearchDrugSearchEngine>();

        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));
        services.AddHttpClient(GeminiApiClient.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(90);
        });
        services.AddScoped<GeminiApiClient>();
        services.AddScoped<PrescriptionVisionScanner>();
        services.AddScoped<DrugInteractionCheckerHandler>();
        services.AddScoped<IDrugCategoryClassifierService>(sp => new GeminiDrugCategoryClassifierService(
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<GeminiApiClient>(),
            sp.GetRequiredService<ILogger<GeminiDrugCategoryClassifierService>>()));
        services.AddScoped<IPrescriptionAiService>(sp => new GeminiPrescriptionAiService(
            sp.GetRequiredService<PrescriptionVisionScanner>(),
            sp.GetRequiredService<DrugInteractionCheckerHandler>()));

        // Register all 7 live pharmacy scrapers
        RegisterScraper<SeifPharmacyScraper>(services);
        RegisterScraper<ChefaaScraper>(services);
        RegisterScraper<AlFouadPharmacyScraper>(services);
        RegisterScraper<VezeetaPharmacyScraper>(services);
        RegisterScraper<TayPharmacyScraper>(services);
        RegisterScraper<AlMasryPharmacyScraper>(services);
        RegisterScraper<DelmarAttallaPharmacyScraper>(services);

        // Extensible real-time drug image hydration providers (ordered by Priority)
        services.AddTransient<IDrugImageProvider, ChefaaImageProvider>();
        services.AddTransient<IDrugImageProvider, SeifImageProvider>();
        services.AddTransient<IDrugImageProvider, AlFouadImageProvider>();
        services.AddTransient<IDrugImageProvider, VezeetaImageProvider>();
        services.AddScoped<IDrugImageHydrationService, DrugImageHydrationService>();
        services.AddScoped<IDrugImageProxyService, DrugImageProxyService>();

        // CORS/CORP-safe image proxy HttpClient
        services.AddHttpClient(DrugImageProxyHttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
                client.DefaultRequestHeaders.Accept.ParseAdd("image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true
            });

        return services;
    }

    private static void RegisterScraper<TScraper>(IServiceCollection services)
        where TScraper : class, IPharmacyScraper
    {
        services.AddHttpClient<TScraper>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.UserAgent.ParseAdd(BrowserUserAgent);
                client.DefaultRequestHeaders.Accept.ParseAdd(
                    "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
                client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en-US,en;q=0.9,ar-EG;q=0.8,ar;q=0.7");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true
            });

        services.AddTransient<IPharmacyScraper>(sp => sp.GetRequiredService<TScraper>());
    }
}
