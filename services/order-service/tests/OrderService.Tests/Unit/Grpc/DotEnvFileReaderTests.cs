using NUnit.Framework;
using OrderService.Infrastructure.Persistence;

namespace OrderService.Tests.Unit.Grpc;

[TestFixture]
[Category("Unit")]
public sealed class DotEnvFileReaderTests
{
    [Test]
    public void Parse_HandlesConnectionStringsWithEqualsSignsQuotesCommentsAndExportPrefix()
    {
        var lines = new[]
        {
            "# Comment line",
            "",
            "APP_ENV=local",
            "export ConnectionStrings__OrderDb=\"Server=tcp:demo.database.windows.net,1433;Initial Catalog=mini_k8s_staging;User ID=sqladmin;Password=P@ss=123;Encrypt=True;\"",
            "SINGLE_QUOTED='hello=world'",
            "INVALID_LINE_WITHOUT_EQUALS"
        };

        var parsed = DotEnvFileReader.Parse(lines);

        Assert.Multiple(() =>
        {
            Assert.That(parsed["APP_ENV"], Is.EqualTo("local"));
            Assert.That(
                parsed["ConnectionStrings__OrderDb"],
                Is.EqualTo("Server=tcp:demo.database.windows.net,1433;Initial Catalog=mini_k8s_staging;User ID=sqladmin;Password=P@ss=123;Encrypt=True;"));
            Assert.That(parsed["SINGLE_QUOTED"], Is.EqualTo("hello=world"));
            Assert.That(parsed.ContainsKey("INVALID_LINE_WITHOUT_EQUALS"), Is.False);
        });
    }

    [Test]
    public void LoadFile_DoesNotOverwriteExistingProcessEnvironmentVariables()
    {
        var tempFile = Path.GetTempFileName();
        var existingKey = $"MINIK8S_TEST_EXISTING_{Guid.NewGuid():N}";
        var newKey = $"MINIK8S_TEST_NEW_{Guid.NewGuid():N}";

        try
        {
            Environment.SetEnvironmentVariable(existingKey, "from-os-env");
            File.WriteAllLines(tempFile,
            [
                $"{existingKey}=from-dotenv",
                $"{newKey}=loaded-from-dotenv"
            ]);

            DotEnvFileReader.LoadFile(tempFile);

            Assert.Multiple(() =>
            {
                Assert.That(Environment.GetEnvironmentVariable(existingKey), Is.EqualTo("from-os-env"));
                Assert.That(Environment.GetEnvironmentVariable(newKey), Is.EqualTo("loaded-from-dotenv"));
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable(existingKey, null);
            Environment.SetEnvironmentVariable(newKey, null);
            File.Delete(tempFile);
        }
    }
}
