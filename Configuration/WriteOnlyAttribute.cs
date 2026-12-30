using System;

namespace Jellyfin.Plugin.ScrunchSync.Configuration;

/// <summary>
/// Marks a service key the settings page may set or clear but never read back: the page gets
/// an empty value and whether one is set. A save that sends it empty keeps the stored key.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class WriteOnlyAttribute : Attribute
{
}
