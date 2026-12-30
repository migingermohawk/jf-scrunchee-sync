using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Extensions.Json;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The settings as the settings page reads and saves them through
/// <see cref="SettingsAdminController"/>: the whole <see cref="PluginConfiguration"/> except what
/// the plugin writes itself (<see cref="ServerOwnedAttribute"/>), with the service keys
/// (<see cref="WriteOnlyAttribute"/>, and each person's Scrob key) empty and a
/// <c>SecretsSet</c> object saying which are set. A save applies only the settings it names
/// and leaves everything else as the server has it; an empty key keeps the stored one, and
/// <c>ClearSecrets</c> lists the keys to remove.
/// </summary>
internal static class AdminSettings
{
    /// <summary>The name of the read-only object that says which keys are set.</summary>
    public const string SecretsSetName = "SecretsSet";

    /// <summary>The name of the save's list of keys to remove.</summary>
    public const string ClearSecretsName = "ClearSecrets";

    /// <summary>The <see cref="SecretsSetName"/> entry listing the people with a Scrob key.</summary>
    public const string ScrobKeysName = "ScrobApiKeys";

    private static readonly PropertyInfo[] Settings = typeof(PluginConfiguration)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanRead && p.CanWrite && p.GetIndexParameters().Length == 0)
        .ToArray();

    private static readonly PropertyInfo[] ServerOwned = Settings
        .Where(p => p.GetCustomAttribute<ServerOwnedAttribute>() != null)
        .ToArray();

    private static readonly PropertyInfo[] WriteOnly = Settings
        .Where(p => p.GetCustomAttribute<WriteOnlyAttribute>() != null)
        .ToArray();

    private static readonly Dictionary<string, PropertyInfo> PageOwned = Settings
        .Except(ServerOwned)
        .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the names of the settings the plugin writes itself.
    /// </summary>
    public static IEnumerable<string> ServerOwnedNames => ServerOwned.Select(p => p.Name);

    /// <summary>
    /// Gets the names of the service keys the page can set but not read.
    /// </summary>
    public static IEnumerable<string> WriteOnlyNames => WriteOnly.Select(p => p.Name);

    /// <summary>
    /// The settings for the page as JSON: <see cref="ForPage"/>, plus <c>SecretsSet</c>
    /// (<c>{"TmdbApiKey": true, ..., "ScrobApiKeys": [user ids]}</c>).
    /// </summary>
    /// <param name="current">The live configuration (not changed).</param>
    /// <returns>The JSON object.</returns>
    public static JsonObject ForPageJson(PluginConfiguration current)
    {
        var json = JsonSerializer.SerializeToNode(ForPage(current), JsonDefaults.Options)!.AsObject();
        var set = new JsonObject();
        foreach (var property in WriteOnly)
        {
            set[property.Name] = !string.IsNullOrEmpty((string?)property.GetValue(current));
        }

        set[ScrobKeysName] = JsonSerializer.SerializeToNode(
            current.UserScrobKeys.Where(k => !string.IsNullOrEmpty(k.ScrobApiKey)).Select(k => k.UserId).ToList(),
            JsonDefaults.Options);
        json[SecretsSetName] = set;
        return json;
    }

    /// <summary>
    /// A copy of the settings for the page, without the ones the plugin writes itself and with
    /// every service key empty.
    /// </summary>
    /// <param name="current">The live configuration (not changed).</param>
    /// <returns>The copy.</returns>
    public static PluginConfiguration ForPage(PluginConfiguration current)
    {
        var copy = Clone(current);
        var blank = new PluginConfiguration();
        foreach (var property in ServerOwned.Concat(WriteOnly))
        {
            property.SetValue(copy, property.GetValue(blank));
        }

        foreach (var entry in copy.UserScrobKeys)
        {
            entry.ScrobApiKey = string.Empty;
        }

        return copy;
    }

    /// <summary>
    /// The configuration after a save from the page: <paramref name="current"/> with every
    /// setting <paramref name="body"/> names applied, except the ones the plugin writes itself.
    /// A setting the body leaves out, or sends as null, keeps its current value; names that
    /// aren't settings are ignored.
    /// </summary>
    /// <param name="current">The live configuration (not changed).</param>
    /// <param name="body">The page's JSON object, in the shape <see cref="ForPage"/> gives.</param>
    /// <returns>The new configuration, or null when the body isn't a settings object.</returns>
    public static PluginConfiguration? Apply(PluginConfiguration current, JsonElement body) =>
        Apply(current, body, out _);

    /// <summary>
    /// As <see cref="Apply(PluginConfiguration, JsonElement)"/>, and also checks the settings the
    /// body names (<see cref="SettingsCheck"/>): with a problem, nothing is applied.
    /// </summary>
    /// <param name="current">The live configuration (not changed).</param>
    /// <param name="body">The page's JSON object.</param>
    /// <param name="problems">What's wrong; empty when the save may go ahead.</param>
    /// <returns>The new configuration, or null when the body isn't a settings object or has a problem.</returns>
    public static PluginConfiguration? Apply(PluginConfiguration current, JsonElement body, out List<SettingProblem> problems)
    {
        problems = new List<SettingProblem>();
        if (body.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        PluginConfiguration? incoming;
        try
        {
            incoming = body.Deserialize<PluginConfiguration>(JsonDefaults.Options);
        }
        catch (JsonException)
        {
            return null;
        }

        if (incoming == null)
        {
            return null;
        }

        var next = Clone(current);
        foreach (var field in body.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Null || !PageOwned.TryGetValue(field.Name, out var property))
            {
                continue;
            }

            var value = property.GetValue(incoming);
            if (WriteOnly.Contains(property) && string.IsNullOrEmpty((string?)value))
            {
                // "Set (leave blank to keep)".
                continue;
            }

            property.SetValue(next, value);
        }

        KeepScrobKeys(current, next);
        var named = body.EnumerateObject()
            .Where(f => f.Value.ValueKind != JsonValueKind.Null && PageOwned.ContainsKey(f.Name))
            .Select(f => PageOwned[f.Name].Name)
            .ToHashSet(StringComparer.Ordinal);
        problems = SettingsCheck.Problems(next, named);
        if (problems.Count > 0)
        {
            return null;
        }

        if (body.TryGetProperty(ClearSecretsName, out var clear) && clear.ValueKind == JsonValueKind.Array)
        {
            foreach (var name in clear.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()))
            {
                WriteOnly.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.SetValue(next, string.Empty);
            }
        }

        return next;
    }

    /// <summary>
    /// A person's Scrob key the page sent empty keeps the stored one; a person the page
    /// removed loses theirs with the row.
    /// </summary>
    private static void KeepScrobKeys(PluginConfiguration current, PluginConfiguration next)
    {
        foreach (var entry in next.UserScrobKeys.Where(e => string.IsNullOrEmpty(e.ScrobApiKey)))
        {
            entry.ScrobApiKey = current.UserScrobKeys.FirstOrDefault(k => k.UserId == entry.UserId)?.ScrobApiKey ?? string.Empty;
        }
    }

    /// <summary>
    /// Puts the server's own value of every setting the plugin writes itself into
    /// <paramref name="into"/>.
    /// </summary>
    /// <param name="from">Where the server's values are.</param>
    /// <param name="into">The configuration about to be saved.</param>
    public static void KeepServerOwned(PluginConfiguration from, PluginConfiguration into)
    {
        foreach (var property in ServerOwned)
        {
            property.SetValue(into, property.GetValue(from));
        }
    }

    private static PluginConfiguration Clone(PluginConfiguration config) =>
        JsonSerializer.Deserialize<PluginConfiguration>(JsonSerializer.Serialize(config, JsonDefaults.Options), JsonDefaults.Options)!;
}
