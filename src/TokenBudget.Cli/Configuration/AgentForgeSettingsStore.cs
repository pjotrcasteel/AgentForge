using System.Text.Json;
using System.Text.Json.Serialization;

namespace TokenBudget.Cli.Configuration;

/// <summary>Persists non-secret ABI preferences in the user's application-data directory.</summary>
internal sealed class AgentForgeSettingsStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; } = Path.GetFullPath(path);

    public static AgentForgeSettingsStore ForCurrentUser()
    {
        return Resolve(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetEnvironmentVariable("ABI_CONFIG_PATH"), Environment.GetEnvironmentVariable("AGENTFORGE_CONFIG_PATH"));
    }

    internal static AgentForgeSettingsStore Resolve(string appData, string? custom, string? legacyOverride)
    {
        if (string.IsNullOrWhiteSpace(custom))
        {
            custom = legacyOverride;
        }

        if (!string.IsNullOrWhiteSpace(custom))
        {
            return new AgentForgeSettingsStore(custom);
        }

        if (string.IsNullOrWhiteSpace(appData))
        {
            throw new InvalidOperationException("Unable to resolve user application data; set ABI_CONFIG_PATH.");
        }

        string current = Path.Combine(appData, "ABI", "settings.json");
        string legacy = Path.Combine(appData, "AgentForge", "settings.json");
        // Preserve the existing account label, budget timestamp and consent rather than silently resetting them.
        return new AgentForgeSettingsStore(!File.Exists(current) && File.Exists(legacy) ? legacy : current);
    }

    public async Task<AgentForgeSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath))
        {
            return AgentForgeSettings.Default;
        }

        if (new FileInfo(FilePath).Length > 64 * 1024)
        {
            throw new InvalidDataException("ABI settings exceed the 64 KiB safety limit.");
        }

        string content = await File.ReadAllTextAsync(FilePath, cancellationToken);
        AgentForgeSettings value = JsonSerializer.Deserialize<AgentForgeSettings>(content, JsonOptions) ??
            throw new InvalidDataException("ABI settings are empty or invalid.");
        value.Validate();
        return value;
    }

    public async Task SaveAsync(AgentForgeSettings value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(value, JsonOptions) + Environment.NewLine,
            cancellationToken);
    }
}
