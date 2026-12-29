// ============================================================================
//  RynthCore.Engine - UI/Data/PluginWindowOpacity.cs
//
//  How see-through a plugin's hosted window is (2026-12-29). The engine paints a
//  plugin window's background, so the plugin can't fade it itself; it asks:
//
//    SendPluginCommand("RynthCore.Windows", "opacity", "<percent>|<window title>")
//
//  percent is 0 to 100 (100 = the usual panel background, 0 = none at all; text
//  and controls are never faded). It is a reserved name, like "RynthCore.Chat":
//  an engine without it finds no such plugin and answers 0, so a plugin can call
//  it on any engine and tell whether it took. Nothing is saved here: the plugin
//  keeps its own setting and sends it when it loads and when it changes.
// ============================================================================

using System;
using System.Collections.Concurrent;
using System.Globalization;

namespace RynthCore.Engine.UI.Data;

internal static class PluginWindowOpacity
{
    public const string CommandTarget = "RynthCore.Windows";
    public const string OpacityAction = "opacity";

    private static readonly ConcurrentDictionary<string, float> ByTitle = new(StringComparer.Ordinal);

    /// <summary>"opacity" with "percent|title": true when taken. Anything else is refused (false).</summary>
    public static bool HandlePluginCommand(string? action, string? value)
    {
        if (action != OpacityAction || string.IsNullOrEmpty(value)) return false;
        int bar = value.IndexOf('|');
        if (bar <= 0 || bar == value.Length - 1) return false;
        if (!float.TryParse(value.AsSpan(0, bar), NumberStyles.Float, CultureInfo.InvariantCulture, out float percent) || !float.IsFinite(percent))
            return false;
        string title = value[(bar + 1)..];
        float opacity = Math.Clamp(percent, 0f, 100f) / 100f;
        if (opacity >= 0.999f) ByTitle.TryRemove(title, out _);
        else ByTitle[title] = opacity;
        return true;
    }

    /// <summary>The window's background opacity, 0 to 1; 1 when its plugin never asked.</summary>
    public static float Get(string title) => ByTitle.TryGetValue(title, out float o) ? o : 1f;

    /// <summary>An alpha (0 to 255) scaled by the window's opacity.</summary>
    public static uint Alpha(string title, uint fullAlpha) =>
        (uint)Math.Clamp((int)MathF.Round(fullAlpha * Get(title)), 0, 255);
}
