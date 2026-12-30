namespace Jellyfin.Plugin.ScrunchSync.Api;

/// <summary>
/// Whether downloading is offered on one kind of device:
/// a person's own setting if they have one, else the server's. "on" and
/// "off" are the only values the app acts on; anything else (including empty)
/// means the plugin says nothing and the app's own switch applies.
/// </summary>
public static class DownloadsPolicy
{
    /// <summary>
    /// Resolves one device kind.
    /// </summary>
    /// <param name="userValue">The person's override, if any.</param>
    /// <param name="serverValue">The server setting.</param>
    /// <returns>"on", "off" or empty.</returns>
    public static string Resolve(string? userValue, string? serverValue) =>
        ChoicePolicy.Resolve(userValue, serverValue, new[] { "on", "off" }, personMayChoose: false);
}
