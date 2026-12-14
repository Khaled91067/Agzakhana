using Agzakhana.Application.Interfaces;
using Agzakhana.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Agzakhana.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton<AvailabilityRequestCoalescer>();
        services.AddScoped<IDrugService, DrugService>();
        services.AddScoped<ISymptomService, SymptomService>();
        services.AddScoped<IAvailabilityService, AvailabilityService>();
        services.AddScoped<IOrderOptimizerService, OrderOptimizerService>();

        return services;
    }
}
