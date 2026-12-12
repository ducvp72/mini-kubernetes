using Microsoft.OpenApi.Models;

namespace MiniK8s.OpenApi.Extensions;

public static class SwaggerExtensions
{
    public const string DocumentName = "v1";
    public const string RoutePrefix = "swagger";

    public static IServiceCollection AddApiSwagger(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(static options =>
        {
            options.SwaggerDoc(DocumentName, new OpenApiInfo
            {
                Title = "Mini-Kubernetes Open API",
                Version = DocumentName,
                Description = "REST API gateway for order ingestion, lookup, and health probes."
            });
        });

        return services;
    }

    public static WebApplication UseApiSwagger(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var enabled = app.Configuration.GetValue("Swagger:Enabled", defaultValue: true);
        if (!enabled)
        {
            return app;
        }

        app.UseSwagger();
        app.UseSwaggerUI(static options =>
        {
            options.SwaggerEndpoint($"/swagger/{DocumentName}/swagger.json", $"Mini-Kubernetes Open API {DocumentName}");
            options.RoutePrefix = RoutePrefix;
        });

        return app;
    }
}
