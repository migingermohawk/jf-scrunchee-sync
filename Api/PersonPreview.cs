using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jellyfin.Extensions.Json;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// "Preview as this person" (SYNC-22): what one person's app gets from <c>/keys</c> at its next
/// sync, each value marked as the server default or set for them. Built by the same code as
/// <c>/keys</c>; keys and secrets show only whether they are set.
/// </summary>
internal static class PersonPreview
{
    /// <summary>The <c>/keys</c> fields shown only as set or not set.</summary>
    internal static readonly string[] SecretFields =
    {
        nameof(UserKeysResponse.CompanionRemoteKey),
        nameof(UserKeysResponse.ScrobApiKey),
        nameof(UserKeysResponse.TraktClientSecret),
    };

    /// <summary>
    /// Builds the preview.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <param name="userId">The person.</param>
    /// <param name="isAdmin">Whether they are a Jellyfin administrator.</param>
    /// <returns>One entry per <c>/keys</c> field, in its order.</returns>
    public static List<PreviewValue> For(PluginConfiguration config, Guid userId, bool isAdmin)
    {
        var theirs = KeysController.BuildKeys(config, userId, isAdmin);
        var server = KeysController.BuildKeys(WithoutPerson(config, userId), userId, isAdmin);
        var values = new List<PreviewValue>();
        foreach (var property in typeof(UserKeysResponse).GetProperties().OrderBy(p => p.MetadataToken))
        {
            var value = JsonSerializer.SerializeToNode(property.GetValue(theirs), property.PropertyType, JsonDefaults.Options);
            var isSecret = SecretFields.Contains(property.Name, StringComparer.Ordinal);
            values.Add(new PreviewValue
            {
                Name = property.Name,
                Value = isSecret ? JsonValue.Create(!string.IsNullOrEmpty(property.GetValue(theirs) as string)) : value,
                IsSecret = isSecret,
                Source = JsonNode.DeepEquals(value, JsonSerializer.SerializeToNode(property.GetValue(server), property.PropertyType, JsonDefaults.Options))
                    ? PreviewValue.ServerDefault
                    : PreviewValue.SetForThem,
            });
        }

        return values;
    }

    /// <summary>
    /// A copy of the configuration without anything set for this one person: every per-person
    /// entry with their user id, and their place in every list of people.
    /// </summary>
    /// <param name="config">Plugin configuration (not changed).</param>
    /// <param name="userId">The person.</param>
    /// <returns>The copy.</returns>
    internal static PluginConfiguration WithoutPerson(PluginConfiguration config, Guid userId)
    {
        var copy = JsonSerializer.Deserialize<PluginConfiguration>(JsonSerializer.Serialize(config, JsonDefaults.Options), JsonDefaults.Options)!;
        GonePeople.Remove(copy, new HashSet<Guid> { userId });
        return copy;
    }
}

/// <summary>
/// One value a person's app receives.
/// </summary>
public class PreviewValue
{
    /// <summary>The value is the server's: nothing is set for this person.</summary>
    public const string ServerDefault = "server";

    /// <summary>The value comes from something set for this person.</summary>
    public const string SetForThem = "person";

    /// <summary>
    /// Gets or sets the <c>/keys</c> field's name.
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the value as the app receives it; for a key or secret, only whether it is
    /// set (true or false). An empty text for a choice means the person chooses in the app.
    /// </summary>
    public JsonNode? Value { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this is a key or secret, shown only as set or not.
    /// </summary>
    public bool IsSecret { get; set; }

    /// <summary>
    /// Gets or sets where the value comes from: <see cref="ServerDefault"/> or <see cref="SetForThem"/>.
    /// </summary>
    public string Source { get; set; } = ServerDefault;
}
