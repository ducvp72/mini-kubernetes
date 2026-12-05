namespace OrderService.Infrastructure.Persistence;

/// <summary>
/// Lightweight, zero-dependency .env file loader for local development.
/// Real OS environment variables (K8s Secrets, Docker Compose, inline CLI overrides)
/// always take precedence over values in .env.
/// </summary>
public static class DotEnvFileReader
{
    public static string? LoadIfPresent(string? startDirectory = null)
    {
        var envFilePath = FindDotEnvPath(startDirectory ?? Directory.GetCurrentDirectory());
        if (envFilePath is null)
        {
            return null;
        }

        LoadFile(envFilePath);
        return envFilePath;
    }

    public static void LoadFile(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
        {
            return;
        }

        foreach (var (key, value) in Parse(File.ReadLines(filePath)))
        {
            // Never overwrite an explicitly provided OS / container / K8s Secret env var.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    public static IReadOnlyDictionary<string, string> Parse(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith("export ", StringComparison.Ordinal))
            {
                trimmed = trimmed["export ".Length..].TrimStart();
            }

            // Split on the first '=' only so connection strings containing '=' stay intact.
            var separatorIndex = trimmed.IndexOf('=');
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = trimmed[..separatorIndex].Trim();
            if (key.Length == 0)
            {
                continue;
            }

            var value = trimmed[(separatorIndex + 1)..].Trim();
            if (value.Length >= 2 &&
                ((value[0] == '"' && value[^1] == '"') ||
                 (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            result[key] = value;
        }

        return result;
    }

    private static string? FindDotEnvPath(string startDirectory)
    {
        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, ".env");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            // Stop walking once we reach the repository root.
            if (Directory.Exists(Path.Combine(current.FullName, ".git")) ||
                File.Exists(Path.Combine(current.FullName, ".git")))
            {
                break;
            }

            current = current.Parent;
        }

        return null;
    }
}
