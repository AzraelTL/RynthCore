// ============================================================================
//  RynthCore.Engine - ImGui/Panels/VitalsPanelSettings.cs
//
//  The Vitals panel's choices on disk (%LOCALAPPDATA%\RynthCore\
//  vitals_panel_settings.txt). Read once at start-up (not on AC's thread) and
//  written in the background a moment after a change, like the World Map's.
// ============================================================================

using System;
using System.IO;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal static class VitalsPanelSettings
{
    public static readonly VitalsPanelOptions Options = new();

    private static readonly object Sync = new();
    private static bool _loaded;
    private static long _dirtyAtMs;   // 0: nothing to write

    private static string FilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "vitals_panel_settings.txt");

    public static void Load()
    {
        lock (Sync)
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (File.Exists(FilePath)) Options.Read(File.ReadAllLines(FilePath));
            }
            catch { /* best-effort: the defaults are in place */ }
        }
    }

    public static void MarkDirty() => _dirtyAtMs = Math.Max(1, Environment.TickCount64);

    /// <summary>Writes a changed file once the changes have settled (AC thread, each frame the panel draws).</summary>
    public static void FlushIfDue()
    {
        long at = _dirtyAtMs;
        if (at == 0 || Environment.TickCount64 - at < 1000) return;
        _dirtyAtMs = 0;
        string text = Options.Write();
        UiBackgroundWriter.Enqueue("vitals panel settings", () =>
        {
            lock (Sync)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(FilePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    AtomicFile.WriteAllText(FilePath, text);
                }
                catch { /* non-fatal */ }
            }
        });
    }
}
