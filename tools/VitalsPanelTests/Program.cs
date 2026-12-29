using RynthCore.Engine.UI.Data;

int checks = 0, failed = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL: " + what); } }
bool Near(float a, float b) => MathF.Abs(a - b) < 0.01f;

// ── Bars ──
Span<VitalsRect> b = stackalloc VitalsRect[3];
VitalsPanelLayout.Bars(540, 44, VitalsArrangement.Row, 4, 4, b);
Check(Near(b[0].X, 4) && Near(b[0].Y, 4) && Near(b[0].H, 36), "row: first bar starts at the padding, full height");
Check(Near(b[0].W, b[1].W) && Near(b[1].W, b[2].W), "row: equal widths");
Check(Near(b[1].X, b[0].X + b[0].W + 4) && Near(b[2].X, b[1].X + b[1].W + 4), "row: one gap between bars");
Check(Near(b[2].X + b[2].W, 536), "row: last bar ends at the padding");
VitalsPanelLayout.Bars(120, 300, VitalsArrangement.Columns, 4, 4, b);
Check(Near(b[0].H, 292) && Near(b[2].X + b[2].W, 116) && b[0].W < b[0].H, "columns: upright bars side by side");
VitalsPanelLayout.Bars(300, 120, VitalsArrangement.Stacked, 4, 4, b);
Check(Near(b[0].W, 292) && Near(b[1].Y, b[0].Y + b[0].H + 4) && Near(b[2].Y + b[2].H, 116), "stacked: one above the other");
var rng = new Random(7);
foreach (VitalsArrangement a in Enum.GetValues<VitalsArrangement>())
    for (int i = 0; i < 4000; i++)
    {
        float w = (float)(rng.NextDouble() * 3000), h = (float)(rng.NextDouble() * 2000), pad = (float)(rng.NextDouble() * 12), gap = (float)(rng.NextDouble() * 12);
        VitalsPanelLayout.Bars(w, h, a, pad, gap, b);
        bool ok = true;
        for (int k = 0; k < 3; k++)
        {
            ok &= b[k].W >= 0 && b[k].H >= 0 && float.IsFinite(b[k].X + b[k].Y + b[k].W + b[k].H);
            ok &= b[k].X + b[k].W <= MathF.Max(w, pad) + 0.01f && b[k].Y + b[k].H <= MathF.Max(h, pad) + 0.01f;
            if (k > 0) ok &= a == VitalsArrangement.Stacked ? b[k].Y >= b[k - 1].Y + b[k - 1].H - 0.01f : b[k].X >= b[k - 1].X + b[k - 1].W - 0.01f;
        }
        if (!ok) { Check(false, $"bars inside and in order: {a} {w}x{h} pad {pad} gap {gap}"); break; }
    }
checks++;

// ── Dragging an edge ──
Check(VitalsPanelLayout.Resized(540, 44, 100, 30, true, false, 72, 18, 3000, 2000) == (640f, 44f), "right edge: width only");
Check(VitalsPanelLayout.Resized(540, 44, 100, 30, false, true, 72, 18, 3000, 2000) == (540f, 74f), "bottom edge: height only");
Check(VitalsPanelLayout.Resized(540, 44, -900, -900, true, false, 72, 18, 3000, 2000) == (72f, 44f), "never under the minimum");
Check(VitalsPanelLayout.Resized(540, 44, 9000, 9000, false, true, 72, 18, 3000, 2000) == (540f, 2000f), "never past the screen");
Check(VitalsPanelLayout.Resized(540, 44, 10, 10, true, false, 72, 18, 50, 10) == (72f, 18f), "a maximum under the minimum: the minimum wins");

// ── Values ──
Check(VitalsPanelLayout.Fraction(50, 200) == 0.25f, "fraction");
Check(VitalsPanelLayout.Fraction(5, 0) == 0f, "no max reads empty");
Check(VitalsPanelLayout.Fraction(300, 200) == 1f, "over the max reads full");
Check(VitalsPanelLayout.ValueText(182, 250, VitalsNumbers.CurrentMax) == "182 / 250", "current / max");
Check(VitalsPanelLayout.ValueText(182, 250, VitalsNumbers.Current) == "182", "current");
Check(VitalsPanelLayout.ValueText(182, 250, VitalsNumbers.None) == "", "numbers off");
Check(VitalsPanelLayout.PercentText(182, 250) == "73%", "percent rounds");
Check(VitalsPanelLayout.PercentText(0, 0) == "0%", "percent with no max");
Check(VitalsPanelLayout.TextPx(new VitalsRect(0, 0, 400, 40), false, 7, 72) == 24.8f, "level text follows the bar's height");
Check(VitalsPanelLayout.TextPx(new VitalsRect(0, 0, 400, 400), false, 7, 72) == 72f, "text size is capped");
Check(VitalsPanelLayout.TextPx(new VitalsRect(0, 0, 40, 400), true, 7, 72) == 12f, "upright text follows the bar's width");

// ── Level bar text ──
VitalsTextPlan p = VitalsPanelLayout.PlanLevel(400, 8, 10, 60, 90, 40);
Check(p.Label && p.Value && p.Percent && p.Scale == 1f, "all three fit");
Check(Near(p.LabelAt, 8) && Near(p.PercentAt, 352) && Near(p.ValueAt, 155), "label left, numbers centred, percent right");
p = VitalsPanelLayout.PlanLevel(230, 8, 10, 60, 90, 40);
Check(p.Label && p.Value && p.Percent && p.ValueAt >= 8 + 60 + 10 - 0.01f && p.ValueAt + 90 <= p.PercentAt - 10 + 0.01f, "tight: numbers keep clear of both neighbours");
p = VitalsPanelLayout.PlanLevel(180, 8, 10, 60, 90, 40);
Check(!p.Label && p.Value && p.Percent && p.Scale == 1f, "too tight: the label goes first");
p = VitalsPanelLayout.PlanLevel(120, 8, 10, 60, 90, 40);
Check(!p.Label && p.Value && !p.Percent && p.Scale == 1f && Near(p.ValueAt, 15), "tighter: then the percent; numbers alone are centred");
p = VitalsPanelLayout.PlanLevel(61, 8, 10, 60, 90, 40);
Check(p.Value && Near(p.Scale, 0.5f) && Near(p.ValueAt, 8), "tighter still: the numbers shrink to the room");
p = VitalsPanelLayout.PlanLevel(300, 8, 10, 60, 0, 40);
Check(p.Label && !p.Value && p.Percent && Near(p.LabelAt, 8) && Near(p.PercentAt, 252), "numbers off: label left, percent right");
p = VitalsPanelLayout.PlanLevel(300, 8, 10, 0, 0, 40);
Check(p.Percent && Near(p.PercentAt, 130), "percent alone is centred");
p = VitalsPanelLayout.PlanLevel(300, 8, 10, 60, 0, 0);
Check(p.Label && Near(p.LabelAt, 120), "label alone is centred");
p = VitalsPanelLayout.PlanLevel(300, 8, 10, 0, 0, 0);
Check(!p.Label && !p.Value && !p.Percent, "nothing wanted: nothing drawn");
p = VitalsPanelLayout.PlanLevel(10, 8, 10, 60, 90, 40);
Check(!p.Label && !p.Value && !p.Percent, "no room at all: nothing drawn");
for (int i = 0; i < 20000; i++)
{
    float w = (float)(rng.NextDouble() * 900), inset = (float)(rng.NextDouble() * 20), sp = (float)(rng.NextDouble() * 30);
    float lw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 200), vw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 300), pw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 120);
    p = VitalsPanelLayout.PlanLevel(w, inset, sp, lw, vw, pw);
    bool ok = p.Scale > 0 && p.Scale <= 1f && float.IsFinite(p.LabelAt + p.ValueAt + p.PercentAt);
    float e = 0.05f;
    if (p.Label) ok &= lw > 0 && p.LabelAt >= inset - e && p.LabelAt + lw * p.Scale <= w - inset + e;
    if (p.Value) ok &= vw > 0 && p.ValueAt >= inset - e && p.ValueAt + vw * p.Scale <= w - inset + e;
    if (p.Percent) ok &= pw > 0 && p.PercentAt >= inset - e && p.PercentAt + pw * p.Scale <= w - inset + e;
    if (p.Label && p.Value) ok &= p.LabelAt + lw * p.Scale <= p.ValueAt + e;
    if (p.Value && p.Percent) ok &= p.ValueAt + vw * p.Scale <= p.PercentAt + e;
    if (p.Label && p.Percent) ok &= p.LabelAt + lw * p.Scale <= p.PercentAt + e;
    if (vw > 0 && w - 2 * inset > 0) ok &= p.Value;   // numbers are never the ones dropped
    if (!ok) { Check(false, $"level text inside the bar, no overlap: w {w} inset {inset} sp {sp} l {lw} v {vw} p {pw} -> {p}"); break; }
}
checks++;

// ── Upright bar text ──
p = VitalsPanelLayout.PlanUpright(100, 300, 8, 20, 3, 60, 80, 40);
Check(p.Label && p.Value && p.Percent && p.Scale == 1f, "upright: three lines fit");
Check(Near(p.LabelAt, 117) && Near(p.ValueAt, 140) && Near(p.PercentAt, 163), "upright: the block is centred, a line apart");
p = VitalsPanelLayout.PlanUpright(56, 300, 8, 20, 3, 60, 80, 40);
Check(p.Label && Near(p.Scale, 0.5f), "upright, narrow: all lines shrink to the widest");
p = VitalsPanelLayout.PlanUpright(100, 60, 8, 20, 3, 60, 80, 40);
Check(!p.Label && p.Value && p.Percent, "upright, short: the label goes first");
p = VitalsPanelLayout.PlanUpright(100, 40, 8, 20, 3, 60, 80, 40);
Check(!p.Label && p.Value && !p.Percent && Near(p.ValueAt, 10), "upright, shorter: then the percent");
p = VitalsPanelLayout.PlanUpright(100, 26, 8, 20, 3, 60, 80, 40);
Check(p.Value && Near(p.Scale, 0.5f), "upright, one line too tall: it shrinks");
for (int i = 0; i < 20000; i++)
{
    float w = (float)(rng.NextDouble() * 400), h = (float)(rng.NextDouble() * 900), inset = (float)(rng.NextDouble() * 12), lh = 6 + (float)(rng.NextDouble() * 60), lg = (float)(rng.NextDouble() * 10);
    float lw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 200), vw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 300), pw = rng.Next(3) == 0 ? 0 : (float)(rng.NextDouble() * 120);
    p = VitalsPanelLayout.PlanUpright(w, h, inset, lh, lg, lw, vw, pw);
    bool ok = p.Scale > 0 && p.Scale <= 1f && float.IsFinite(p.LabelAt + p.ValueAt + p.PercentAt);
    float e = 0.05f, last = float.MinValue;
    void Line(bool on, float at, float width)
    {
        if (!on) return;
        ok &= width > 0 && width * p.Scale <= w - 2 * inset + e;
        ok &= at >= inset - e && at + lh * p.Scale <= h - inset + e && at >= last - e;
        last = at + lh * p.Scale;
    }
    Line(p.Label, p.LabelAt, lw); Line(p.Value, p.ValueAt, vw); Line(p.Percent, p.PercentAt, pw);
    if (!ok) { Check(false, $"upright text inside the bar, lines in order: w {w} h {h} inset {inset} lh {lh} l {lw} v {vw} p {pw} -> {p}"); break; }
}
checks++;

// ── Settings round trip ──
var o = new VitalsPanelOptions();
Check(o.Arrangement == VitalsArrangement.Row && o.Numbers == VitalsNumbers.CurrentMax && o.Percent && o.Labels && !o.Locked && o.Backdrop == 55, "defaults");
o.Arrangement = VitalsArrangement.Columns; o.Numbers = VitalsNumbers.Current; o.Percent = false; o.Labels = false; o.Backdrop = 0; o.Locked = true;
var back = new VitalsPanelOptions();
back.Read(o.Write().Split('\n'));
Check(back.Arrangement == VitalsArrangement.Columns && back.Numbers == VitalsNumbers.Current && !back.Percent && !back.Labels && back.Backdrop == 0 && back.Locked, "what is written is read back");
back = new VitalsPanelOptions();
back.Read(new[] { "arrangement=sideways", "numbers=7", "backdrop=900", "junk", "=x", "# note", "percent=0" });
Check(back.Arrangement == VitalsArrangement.Row && back.Numbers == VitalsNumbers.CurrentMax && back.Backdrop == 100 && !back.Percent, "a damaged file keeps the defaults and clamps");
back.Read(new[] { "arrangement=stacked", "backdrop=-5" });
Check(back.Arrangement == VitalsArrangement.Stacked && back.Backdrop == 0, "names read in any case; backdrop clamps low");

Console.WriteLine(failed == 0 ? $"PASS ({checks} checks)" : $"FAILED {failed} of {checks}");
return failed == 0 ? 0 : 1;
