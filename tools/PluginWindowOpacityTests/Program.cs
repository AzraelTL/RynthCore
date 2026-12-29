using RynthCore.Engine.UI.Data;

int checks = 0, failed = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL: " + what); } }

Check(PluginWindowOpacity.Get("JawnRadar") == 1f, "a window nobody asked about is fully solid");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "40|JawnRadar") && MathF.Abs(PluginWindowOpacity.Get("JawnRadar") - 0.4f) < 0.0001f, "40 percent");
Check(PluginWindowOpacity.Alpha("JawnRadar", 0xF2) == 97 && PluginWindowOpacity.Alpha("Other", 0xF2) == 0xF2, "the alpha scales for that window only");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "0|JawnRadar") && PluginWindowOpacity.Alpha("JawnRadar", 0xF2) == 0, "0: no background");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "250|JawnRadar") && PluginWindowOpacity.Get("JawnRadar") == 1f, "over 100 is 100");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "-5|JawnRadar") && PluginWindowOpacity.Get("JawnRadar") == 0f, "under 0 is 0");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "62.5|A | B") && MathF.Abs(PluginWindowOpacity.Get("A | B") - 0.625f) < 0.0001f, "a title may hold a bar; fractions are fine");
Check(PluginWindowOpacity.HandlePluginCommand("opacity", "100|JawnRadar") && PluginWindowOpacity.Get("JawnRadar") == 1f, "100 puts it back");
foreach (string? bad in new[] { null, "", "40", "|JawnRadar", "40|", "x|JawnRadar", "NaN|JawnRadar" })
    Check(!PluginWindowOpacity.HandlePluginCommand("opacity", bad), "refused: " + (bad ?? "null"));
Check(!PluginWindowOpacity.HandlePluginCommand("colour", "40|JawnRadar") && !PluginWindowOpacity.HandlePluginCommand(null, "40|JawnRadar"), "another action is refused");

Console.WriteLine(failed == 0 ? $"PASS ({checks} checks)" : $"FAILED {failed} of {checks}");
return failed == 0 ? 0 : 1;
