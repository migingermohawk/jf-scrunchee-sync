using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Admin-only: the settings page's "Reset Send to &amp; Remote keys" button. For a lost phone, or
/// a device that should no longer have remote control: Jellyfin doesn't know about these keys, so
/// disabling a user or changing a password doesn't stop a device that already has one.
/// </summary>
[ApiController]
[Route("ScrunchSync/v1/admin/remote-keys")]
[Authorize(Policy = Policies.RequiresElevation)]
public class RemoteKeysAdminController : ControllerBase
{
    /// <summary>
    /// Replaces the server secret, so everyone's Send to &amp; Remote key changes. Each device
    /// gets its person's new key at its next sync with the plugin (<c>/ScrunchSync/v1/keys</c>);
    /// a device that can't sign in any more keeps the old key, which nothing accepts now.
    /// </summary>
    /// <returns>No content.</returns>
    [HttpPost("reset")]
    public IActionResult Reset()
    {
        Plugin.Instance!.ChangeConfiguration(config =>
        {
            CompanionRemoteKeys.ResetSecret(config);
            return true;
        });
        return NoContent();
    }
}
