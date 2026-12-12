using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace MiniK8s.OpenApi.Configuration;

public sealed class ConfigLoadResult
{
    private ConfigLoadResult(
        bool isSuccess,
        string resolvedPath,
        string environmentName,
        OpenApiConfig? config,
        IReadOnlyList<string> errors)
    {
        IsSuccess = isSuccess;
        ResolvedPath = resolvedPath;
        EnvironmentName = environmentName;
        Config = config;
        Errors = errors;
    }

    public bool IsSuccess { get; }
    public string ResolvedPath { get; }
    public string EnvironmentName { get; }
    public OpenApiConfig? Config { get; }
    public IReadOnlyList<string> Errors { get; }

    public static ConfigLoadResult Success(string resolvedPath, string environmentName, OpenApiConfig config) =>
        new(true, resolvedPath, environmentName, config, []);

    public static ConfigLoadResult Failure(string resolvedPath, string environmentName, IReadOnlyList<string> errors) =>
        new(false, resolvedPath, environmentName, null, errors);
}

// Pattern: Fail-Fast Configuration Loader — resolves environment-specific YAML, applies env overrides, and validates all fields before Kestrel starts.
public static class YamlConfigLoader
{
    public const string ConfigPathEnvVar = "CONFIG_PATH";
    public const string AppEnvVar = "APP_ENV";
    public const string AspNetCoreEnvironmentEnvVar = "ASPNETCORE_ENVIRONMENT";
    public const string AspNetCoreUrlsEnvVar = "ASPNETCORE_URLS";

    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public static (string ResolvedPath, string EnvironmentName) ResolveConfigPath(
        string baseDirectory,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);

        var getEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var explicitPath = getEnv(ConfigPathEnvVar);
        var envName = ResolveEnvironmentName(getEnv);

        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var trimmed = explicitPath.Trim();
            var resolved = Path.IsPathRooted(trimmed)
                ? trimmed
                : Path.GetFullPath(Path.Combine(baseDirectory, trimmed));
            return (resolved, envName);
        }

        var defaultPath = Path.Combine(baseDirectory, "config", envName, "config.yml");
        return (defaultPath, envName);
    }

    public static ConfigLoadResult Load(
        string baseDirectory,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        var getEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var (resolvedPath, envName) = ResolveConfigPath(baseDirectory, getEnv);

        if (!File.Exists(resolvedPath))
        {
            return ConfigLoadResult.Failure(
                resolvedPath,
                envName,
                [$"Configuration file not found at '{resolvedPath}'."]);
        }

        OpenApiConfig? config;
        try
        {
            var yamlContent = File.ReadAllText(resolvedPath);
            if (string.IsNullOrWhiteSpace(yamlContent))
            {
                return ConfigLoadResult.Failure(
                    resolvedPath,
                    envName,
                    [$"Configuration file '{resolvedPath}' is empty."]);
            }

            config = Deserializer.Deserialize<OpenApiConfig>(yamlContent);
        }
        catch (YamlException ex)
        {
            return ConfigLoadResult.Failure(
                resolvedPath,
                envName,
                [$"Malformed YAML in '{resolvedPath}': {ex.Message}"]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ConfigLoadResult.Failure(
                resolvedPath,
                envName,
                [$"Unable to read configuration file '{resolvedPath}': {ex.Message}"]);
        }

        if (config is null)
        {
            return ConfigLoadResult.Failure(
                resolvedPath,
                envName,
                [$"Configuration file '{resolvedPath}' did not deserialize into a valid configuration object."]);
        }

        var errors = new List<string>();
        ApplyEnvironmentOverrides(config, getEnv, errors);
        Validate(config, errors);

        return errors.Count == 0
            ? ConfigLoadResult.Success(resolvedPath, envName, config)
            : ConfigLoadResult.Failure(resolvedPath, envName, errors);
    }

    private static string ResolveEnvironmentName(Func<string, string?> getEnv)
    {
        var appEnv = getEnv(AppEnvVar);
        if (!string.IsNullOrWhiteSpace(appEnv))
        {
            return appEnv.Trim().ToLowerInvariant();
        }

        var aspNetEnv = getEnv(AspNetCoreEnvironmentEnvVar);
        if (!string.IsNullOrWhiteSpace(aspNetEnv))
        {
            var normalized = aspNetEnv.Trim().ToLowerInvariant();
            return normalized == "development" ? "local" : normalized;
        }

        return "local";
    }

    private static void ApplyEnvironmentOverrides(
        OpenApiConfig config,
        Func<string, string?> getEnv,
        List<string> errors)
    {
        config.Server ??= new ServerConfig();
        config.OrderService ??= new OrderServiceConfig();
        config.RateLimiting ??= new RateLimitingConfig();
        config.Swagger ??= new SwaggerConfig();
        config.Logging ??= new LoggingConfig();

        ApplyStringOverride(getEnv, "Server__AllowedHosts", value => config.Server.AllowedHosts = value);
        ApplyIntOverride(getEnv, "Server__Port", value => config.Server.Port = value, errors);

        ApplyStringOverride(getEnv, "OrderService__Address", value => config.OrderService.Address = value);
        ApplyIntOverride(getEnv, "OrderService__TimeoutSeconds", value => config.OrderService.TimeoutSeconds = value, errors);
        ApplyIntOverride(getEnv, "OrderService__MaxRetryAttempts", value => config.OrderService.MaxRetryAttempts = value, errors);
        ApplyIntOverride(getEnv, "OrderService__InitialBackoffMs", value => config.OrderService.InitialBackoffMs = value, errors);
        ApplyIntOverride(getEnv, "OrderService__MaxBackoffMs", value => config.OrderService.MaxBackoffMs = value, errors);

        ApplyIntOverride(getEnv, "RateLimiting__PermitLimit", value => config.RateLimiting.PermitLimit = value, errors);
        ApplyIntOverride(getEnv, "RateLimiting__WindowSeconds", value => config.RateLimiting.WindowSeconds = value, errors);
        ApplyIntOverride(getEnv, "RateLimiting__QueueLimit", value => config.RateLimiting.QueueLimit = value, errors);

        ApplyBoolOverride(getEnv, "Swagger__Enabled", value => config.Swagger.Enabled = value, errors);

        ApplyStringOverride(getEnv, "Logging__LogLevel__Default", value => config.Logging.Default = value);
        ApplyStringOverride(getEnv, "Logging__LogLevel__Microsoft.AspNetCore", value => config.Logging.MicrosoftAspNetCore = value);
        ApplyStringOverride(getEnv, "Logging__LogLevel__Grpc", value => config.Logging.Grpc = value);
    }

    private static void ApplyBoolOverride(
        Func<string, string?> getEnv,
        string envVar,
        Action<bool> apply,
        List<string> errors)
    {
        var raw = getEnv(envVar);
        if (raw is null)
        {
            return;
        }

        if (bool.TryParse(raw.Trim(), out var parsed))
        {
            apply(parsed);
        }
        else
        {
            errors.Add($"Environment variable '{envVar}' must be a valid boolean (got '{raw}').");
        }
    }

    private static void ApplyStringOverride(Func<string, string?> getEnv, string envVar, Action<string> apply)
    {
        var raw = getEnv(envVar);
        if (raw is not null)
        {
            apply(raw.Trim());
        }
    }

    private static void ApplyIntOverride(
        Func<string, string?> getEnv,
        string envVar,
        Action<int> apply,
        List<string> errors)
    {
        var raw = getEnv(envVar);
        if (raw is null)
        {
            return;
        }

        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            apply(parsed);
        }
        else
        {
            errors.Add($"Environment variable '{envVar}' must be a valid integer (got '{raw}').");
        }
    }

    private static void Validate(OpenApiConfig config, List<string> errors)
    {
        if (config.Server?.Port is int port && (port < 1 || port > 65535))
        {
            errors.Add($"server.port must be between 1 and 65535 (got {port}).");
        }

        if (config.OrderService is null)
        {
            errors.Add("orderService section is required.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(config.OrderService.Address))
            {
                errors.Add("orderService.address is required.");
            }
            else if (!Uri.TryCreate(config.OrderService.Address, UriKind.Absolute, out var uri) ||
                     (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors.Add($"orderService.address must be a valid HTTP/HTTPS URI (got '{config.OrderService.Address}').");
            }

            if (config.OrderService.TimeoutSeconds < 1 || config.OrderService.TimeoutSeconds > 60)
            {
                errors.Add($"orderService.timeoutSeconds must be between 1 and 60 (got {config.OrderService.TimeoutSeconds}).");
            }

            if (config.OrderService.MaxRetryAttempts < 0 || config.OrderService.MaxRetryAttempts > 5)
            {
                errors.Add($"orderService.maxRetryAttempts must be between 0 and 5 (got {config.OrderService.MaxRetryAttempts}).");
            }

            if (config.OrderService.InitialBackoffMs < 10 || config.OrderService.InitialBackoffMs > 5000)
            {
                errors.Add($"orderService.initialBackoffMs must be between 10 and 5000 (got {config.OrderService.InitialBackoffMs}).");
            }

            if (config.OrderService.MaxBackoffMs < 50 || config.OrderService.MaxBackoffMs > 10000)
            {
                errors.Add($"orderService.maxBackoffMs must be between 50 and 10000 (got {config.OrderService.MaxBackoffMs}).");
            }
            else if (config.OrderService.MaxBackoffMs < config.OrderService.InitialBackoffMs)
            {
                errors.Add(
                    $"orderService.maxBackoffMs ({config.OrderService.MaxBackoffMs}) must be >= orderService.initialBackoffMs ({config.OrderService.InitialBackoffMs}).");
            }
        }

        if (config.RateLimiting is null)
        {
            errors.Add("rateLimiting section is required.");
        }
        else
        {
            if (config.RateLimiting.PermitLimit < 1 || config.RateLimiting.PermitLimit > 1_000_000)
            {
                errors.Add($"rateLimiting.permitLimit must be between 1 and 1000000 (got {config.RateLimiting.PermitLimit}).");
            }

            if (config.RateLimiting.WindowSeconds < 1 || config.RateLimiting.WindowSeconds > 3600)
            {
                errors.Add($"rateLimiting.windowSeconds must be between 1 and 3600 (got {config.RateLimiting.WindowSeconds}).");
            }

            if (config.RateLimiting.QueueLimit < 0 || config.RateLimiting.QueueLimit > 100_000)
            {
                errors.Add($"rateLimiting.queueLimit must be between 0 and 100000 (got {config.RateLimiting.QueueLimit}).");
            }
        }
    }
}
