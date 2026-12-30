using System;
using System.Security.Cryptography;
using System.Text;
using Jellyfin.Plugin.ScrunchSync.Configuration;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// The Send to and Remote keys. The server keeps one random secret; each
/// signed-in user gets their own key derived from it, so the app's devices
/// signed in as that user can find and trust each other. The user id alone is
/// public on a Jellyfin server, so it is never enough; and one user's key does
/// not reveal another's.
/// </summary>
public static class CompanionRemoteKeys
{
    private static readonly object Gate = new();

    /// <summary>
    /// Creates the server secret if there is none yet.
    /// </summary>
    /// <param name="config">Plugin configuration.</param>
    /// <returns>True when a new secret was created and the configuration needs saving.</returns>
    public static bool EnsureSecret(PluginConfiguration config)
    {
        lock (Gate)
        {
            if (IsValidSecret(config.CompanionRemoteSecret))
            {
                return false;
            }

            config.CompanionRemoteSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            return true;
        }
    }

    /// <summary>
    /// Replaces the server secret with a new random one, so every person's key changes. Devices
    /// get their new key at their next sync; until then, Send to and Remote between them stop.
    /// </summary>
    /// <param name="config">Plugin configuration (save it afterwards).</param>
    public static void ResetSecret(PluginConfiguration config)
    {
        lock (Gate)
        {
            config.CompanionRemoteSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        }
    }

    /// <summary>
    /// The key for one user: HMAC-SHA256 of the user id under the server secret.
    /// </summary>
    /// <param name="secret">The server secret, base64.</param>
    /// <param name="userId">The signed-in user.</param>
    /// <returns>The key, base64; empty when there is no valid secret.</returns>
    public static string KeyFor(string secret, Guid userId)
    {
        if (!IsValidSecret(secret) || userId == Guid.Empty)
        {
            return string.Empty;
        }

        using var hmac = new HMACSHA256(Convert.FromBase64String(secret));
        var mac = hmac.ComputeHash(Encoding.UTF8.GetBytes("scrunchee-companion-remote-v1|" + userId.ToString("N")));
        return Convert.ToBase64String(mac);
    }

    private static bool IsValidSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        try
        {
            return Convert.FromBase64String(secret).Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
