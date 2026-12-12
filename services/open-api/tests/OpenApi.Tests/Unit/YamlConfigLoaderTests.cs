using MiniK8s.OpenApi.Configuration;
using MiniK8s.OpenApi.Logging;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class YamlConfigLoaderTests
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"open-api-config-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [TestCase(null, null, "local", "http://localhost:5001", 1000)]
    [TestCase("local", null, "local", "http://localhost:5001", 1000)]
    [TestCase("STAGING", null, "staging", "http://order-service.mini-k8s-staging.svc.cluster.local:5001", 2000)]
    [TestCase("Production", null, "production", "http://order-service.mini-k8s-prod.svc.cluster.local:5001", 5000)]
    [TestCase(null, "Development", "local", "http://localhost:5001", 1000)]
    [TestCase(null, "Staging", "staging", "http://order-service.mini-k8s-staging.svc.cluster.local:5001", 2000)]
    public void Load_BundledEnvironmentConfigs_ResolvesAndValidates(
        string? appEnv,
        string? aspNetEnv,
        string expectedEnv,
        string expectedAddress,
        int expectedPermitLimit)
    {
        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.AppEnvVar] = appEnv,
            [YamlConfigLoader.AspNetCoreEnvironmentEnvVar] = aspNetEnv
        };

        var result = YamlConfigLoader.Load(
            AppContext.BaseDirectory,
            key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Errors));
        Assert.That(result.EnvironmentName, Is.EqualTo(expectedEnv));
        Assert.That(result.Config, Is.Not.Null);
        Assert.That(result.Config!.OrderService!.Address, Is.EqualTo(expectedAddress));
        Assert.That(result.Config.RateLimiting!.PermitLimit, Is.EqualTo(expectedPermitLimit));
    }

    [Test]
    public void Load_ConfigPathOverride_TakesPrecedenceOverAppEnv()
    {
        var customPath = Path.Combine(_tempDir, "mounted-config.yml");
        File.WriteAllText(customPath, """
            server:
              port: 9090
            orderService:
              address: "https://orders.internal:5001"
              timeoutSeconds: 10
              maxRetryAttempts: 3
              initialBackoffMs: 100
              maxBackoffMs: 1000
            rateLimiting:
              permitLimit: 250
              windowSeconds: 5
              queueLimit: 10
            """);

        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.ConfigPathEnvVar] = customPath,
            [YamlConfigLoader.AppEnvVar] = "production"
        };

        var result = YamlConfigLoader.Load(_tempDir, key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Errors));
        Assert.That(result.ResolvedPath, Is.EqualTo(customPath));
        Assert.That(result.Config!.Server!.Port, Is.EqualTo(9090));
        Assert.That(result.Config.OrderService!.Address, Is.EqualTo("https://orders.internal:5001"));
        Assert.That(result.Config.RateLimiting!.PermitLimit, Is.EqualTo(250));
    }

    [Test]
    public void Load_EnvironmentVariableOverrides_OverrideYamlValuesAndMapToConfigurationDictionary()
    {
        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.AppEnvVar] = "local",
            ["OrderService__Address"] = "http://order-service:5001",
            ["OrderService__TimeoutSeconds"] = "12",
            ["RateLimiting__PermitLimit"] = "3500",
            ["RateLimiting__WindowSeconds"] = "2",
            ["RateLimiting__QueueLimit"] = "25",
            ["Server__Port"] = "8085"
        };

        var result = YamlConfigLoader.Load(
            AppContext.BaseDirectory,
            key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.Errors));
        var dict = result.Config!.ToConfigurationDictionary();

        Assert.That(dict["OrderService:Address"], Is.EqualTo("http://order-service:5001"));
        Assert.That(dict["OrderService:TimeoutSeconds"], Is.EqualTo("12"));
        Assert.That(dict["RateLimiting:PermitLimit"], Is.EqualTo("3500"));
        Assert.That(dict["RateLimiting:WindowSeconds"], Is.EqualTo("2"));
        Assert.That(dict["RateLimiting:QueueLimit"], Is.EqualTo("25"));
        Assert.That(result.Config.Server!.Port, Is.EqualTo(8085));
    }

    [Test]
    public void Load_MissingConfigFile_FailsGracefullyWithResolvedPath()
    {
        var missingPath = Path.Combine(_tempDir, "does-not-exist.yml");
        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.ConfigPathEnvVar] = missingPath
        };

        var result = YamlConfigLoader.Load(_tempDir, key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Config, Is.Null);
        Assert.That(result.Errors, Has.Count.EqualTo(1));
        Assert.That(result.Errors[0], Does.Contain(missingPath));
    }

    [Test]
    public void Load_MalformedYaml_FailsGracefullyWithoutThrowing()
    {
        var badYamlPath = Path.Combine(_tempDir, "bad.yml");
        File.WriteAllText(badYamlPath, "orderService:\n  address: [unclosed");

        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.ConfigPathEnvVar] = badYamlPath
        };

        var result = YamlConfigLoader.Load(_tempDir, key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Config, Is.Null);
        Assert.That(result.Errors, Has.Count.EqualTo(1));
        Assert.That(result.Errors[0], Does.Contain("Malformed YAML"));
    }

    [Test]
    public void Load_InvalidAndMissingFields_CollectsAllValidationErrors()
    {
        var invalidPath = Path.Combine(_tempDir, "invalid.yml");
        File.WriteAllText(invalidPath, """
            server:
              port: 70000
            orderService:
              address: "ftp://invalid-scheme"
              timeoutSeconds: 0
              maxRetryAttempts: 2
              initialBackoffMs: 500
              maxBackoffMs: 100
            rateLimiting:
              permitLimit: 0
              windowSeconds: -1
              queueLimit: -5
            """);

        var env = new Dictionary<string, string?>
        {
            [YamlConfigLoader.ConfigPathEnvVar] = invalidPath,
            ["OrderService__MaxRetryAttempts"] = "not-an-int"
        };

        var result = YamlConfigLoader.Load(_tempDir, key => env.GetValueOrDefault(key));

        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Errors, Has.Some.Contains("server.port"));
        Assert.That(result.Errors, Has.Some.Contains("orderService.address"));
        Assert.That(result.Errors, Has.Some.Contains("orderService.timeoutSeconds"));
        Assert.That(result.Errors, Has.Some.Contains("orderService.maxBackoffMs"));
        Assert.That(result.Errors, Has.Some.Contains("rateLimiting.permitLimit"));
        Assert.That(result.Errors, Has.Some.Contains("rateLimiting.windowSeconds"));
        Assert.That(result.Errors, Has.Some.Contains("rateLimiting.queueLimit"));
        Assert.That(result.Errors, Has.Some.Contains("OrderService__MaxRetryAttempts"));
    }

    [Test]
    public void StartupLogMessages_EmitAtExpectedLevels()
    {
        var loggerMock = new Mock<ILogger>();
        loggerMock.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);

        loggerMock.Object.LogConfigurationLoaded("local", "/app/config/local/config.yml");
        loggerMock.Object.LogConfigurationLoadFailed("/app/config/missing/config.yml", "file not found");

        loggerMock.Verify(l => l.IsEnabled(LogLevel.Information), Times.Once);
        loggerMock.Verify(l => l.IsEnabled(LogLevel.Critical), Times.Once);
    }
}
