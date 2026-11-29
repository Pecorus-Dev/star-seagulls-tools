using System.Diagnostics;

namespace StarSeagulls.Publisher;

public static class GitEnvironment
{
    // Windows/.NET 8 drops empty environment values when creating a process. Preserve every inherited
    // per-command Git setting (including sandbox restrictions) as -c arguments, without printing values.
    // No shared/global Git configuration is changed.
    public static void PreserveArguments(ProcessStartInfo info)
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("GIT_CONFIG_COUNT"), out var count)) return;
        if (count < 0 || count > 1000) throw new PublisherException("Configuration Git héritée invalide.");
        for (var i = 0; i < count; i++)
        {
            var key = Environment.GetEnvironmentVariable($"GIT_CONFIG_KEY_{i}") ?? throw new PublisherException("Clé de configuration Git héritée absente.");
            var value = Environment.GetEnvironmentVariable($"GIT_CONFIG_VALUE_{i}") ?? "";
            info.ArgumentList.Add("-c"); info.ArgumentList.Add(key + "=" + value);
            info.Environment.Remove($"GIT_CONFIG_KEY_{i}"); info.Environment.Remove($"GIT_CONFIG_VALUE_{i}");
        }
        info.Environment.Remove("GIT_CONFIG_COUNT");
    }
}
