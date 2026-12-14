using Agzakhana.Application;
using Agzakhana.Api.ExceptionHandlers;
using Agzakhana.Infrastructure;
using Agzakhana.Infrastructure.Persistence;
using Agzakhana.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

namespace Agzakhana
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Add services to the container.
            builder.Services.AddApplication();
            builder.Services.AddInfrastructure(builder.Configuration);

            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AllowAngularClient", policy =>
                {
                    policy.WithOrigins(
                            "http://localhost:4200",
                            "https://localhost:4200",
                            "http://127.0.0.1:4200")
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                });
            });

            builder.Services.AddProblemDetails();
            builder.Services.AddExceptionHandler<UpstreamExceptionHandler>();
            builder.Services.AddControllers();
            // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
            builder.Services.AddOpenApi();

            var app = builder.Build();

            // Apply pending migrations and seed initial data on startup.
            using (var scope = app.Services.CreateScope())
            {
                var services = scope.ServiceProvider;
                var logger = services.GetRequiredService<ILogger<Program>>();
                var dbContext = services.GetRequiredService<AppDbContext>();
                var seeder = services.GetRequiredService<DrugDatabaseSeeder>();
                var symptomSeeder = services.GetRequiredService<SymptomDatabaseSeeder>();

                await dbContext.Database.MigrateAsync();

                var jsonPath = ResolveDrugsJsonPath(app.Environment.ContentRootPath);
                if (jsonPath is null)
                {
                    logger.LogWarning(
                        "Could not locate 'egyptian-drugs.json' in '{BaseDir}' or solution root '{SolutionRoot}'. Drug seeding will be skipped.",
                        AppContext.BaseDirectory,
                        Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "..")));
                }

                await seeder.SeedAsync(jsonPath);
                await symptomSeeder.SeedAsync();
            }

            // Configure the HTTP request pipeline.
            app.UseExceptionHandler();
            app.UseStatusCodePages();

            if (app.Environment.IsDevelopment())
            {
                app.MapOpenApi();
                app.MapScalarApiReference();
            }

            app.UseCors("AllowAngularClient");

            if (!app.Environment.IsDevelopment())
            {
                app.UseHttpsRedirection();
            }

            app.UseAuthorization();

            app.MapControllers();

            await app.RunAsync();
        }

        private static string? ResolveDrugsJsonPath(string contentRootPath)
        {
            var outputDirPath = Path.Combine(AppContext.BaseDirectory, "egyptian-drugs.json");
            if (File.Exists(outputDirPath))
            {
                return outputDirPath;
            }

            var solutionRootPath = Path.GetFullPath(Path.Combine(contentRootPath, "..", "egyptian-drugs.json"));
            if (File.Exists(solutionRootPath))
            {
                return solutionRootPath;
            }

            return null;
        }
    }
}
