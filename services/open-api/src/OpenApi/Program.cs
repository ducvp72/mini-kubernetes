using MiniK8s.OpenApi.Configuration;
using MiniK8s.OpenApi.Extensions;
using MiniK8s.OpenApi.Logging;

var configResult = YamlConfigLoader.Load(
    baseDirectory: AppContext.BaseDirectory,
    getEnvironmentVariable: Environment.GetEnvironmentVariable);

if (!configResult.IsSuccess || configResult.Config is null)
{
    using var bootstrapLoggerFactory = LoggerFactory.Create(static logging =>
    {
        logging.AddSimpleConsole(static options =>
        {
            options.SingleLine = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
            options.UseUtcTimestamp = true;
        });
    });

    var startupLogger = bootstrapLoggerFactory.CreateLogger("MiniK8s.OpenApi.Startup");
    startupLogger.LogConfigurationLoadFailed(
        configResult.ResolvedPath,
        string.Join("; ", configResult.Errors));

    Environment.ExitCode = 1;
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddInMemoryCollection(configResult.Config.ToConfigurationDictionary());

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(YamlConfigLoader.AspNetCoreUrlsEnvVar)) &&
    configResult.Config.Server?.Port is int port)
{
    builder.WebHost.UseUrls($"http://+:{port}");
}

builder.Host.UseDefaultServiceProvider(static options =>
{
    options.ValidateScopes = true;
    options.ValidateOnBuild = true;
});

builder.Services
    .AddGlobalServices(builder.Configuration)
    .AddApplicationServices()
    .AddOrderGrpcClient()
    .AddApiRateLimiting()
    .AddApiSwagger();

var app = builder.Build();

app.Logger.LogConfigurationLoaded(configResult.EnvironmentName, configResult.ResolvedPath);

app.UseApiMiddleware();
app.MapApiEndpoints();

app.Run();

public partial class Program;
