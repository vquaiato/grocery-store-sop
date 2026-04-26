namespace Api.Services.Infrastructure;

internal static class PathNormalization
{
    public static string NormalizeConfiguredPath(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return configuredPath;
        }

        // Treat backslashes from config as directory separators even on Unix.
        // Without normalization, macOS/Linux will treat '\' as a literal filename character.
        return configuredPath.Replace('\\', '/');
    }
}

