// ============================================================================
//  RynthCore.Engine - UI/Data/VitalsPanelLayout.cs
//
//  The Vitals panel's choices and its arithmetic, with no drawing in it (so it
//  is tested offline: tools/VitalsPanelTests). The panel is Health, Stamina and
//  Mana as three bars that fill whatever size the window is dragged to:
//    Row      three bars side by side, each filling left to right
//    Columns  three upright bars side by side, each filling bottom to top
//    Stacked  three bars one above the other
//  The text on a bar is its label, its numbers and its percent; what doesn't
//  fit is left out (label first, then percent) and the rest shrinks to fit.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RynthCore.Engine.UI.Data;

internal enum VitalsArrangement { Row, Columns, Stacked }

internal enum VitalsNumbers { None, Current, CurrentMax }

internal readonly record struct VitalsRect(float X, float Y, float W, float H);

/// <summary>Which of a bar's texts are drawn, how much smaller than asked, and where (X: Row / Stacked; Y: Columns).</summary>
internal readonly record struct VitalsTextPlan(bool Label, bool Value, bool Percent, float Scale, float LabelAt, float ValueAt, float PercentAt);

internal sealed class VitalsPanelOptions
{
    public const int MinBackdrop = 0, MaxBackdrop = 100;

    public VitalsArrangement Arrangement = VitalsArrangement.Row;
    public VitalsNumbers Numbers = VitalsNumbers.CurrentMax;
    public bool Percent = true, Labels = true;
    /// <summary>How solid the panel behind the bars is, 0 (none) to 100.</summary>
    public int Backdrop = 55;
    /// <summary>Locked: clicks go through to the game; hold Ctrl to move, resize or open the menu.</summary>
    public bool Locked;

    public void Read(IEnumerable<string> lines)
    {
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim(), val = line[(eq + 1)..].Trim();
            switch (key)
            {
                case "arrangement":
                    if (Enum.TryParse(val, true, out VitalsArrangement a) && Enum.IsDefined(a)) Arrangement = a;
                    break;
                case "numbers":
                    if (Enum.TryParse(val, true, out VitalsNumbers n) && Enum.IsDefined(n)) Numbers = n;
                    break;
                case "percent": Percent = val == "1"; break;
                case "labels": Labels = val == "1"; break;
                case "locked": Locked = val == "1"; break;
                case "backdrop":
                    if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b))
                        Backdrop = Math.Clamp(b, MinBackdrop, MaxBackdrop);
                    break;
            }
        }
    }

    public string Write()
    {
        var sb = new StringBuilder("# RynthCore Vitals panel - auto-generated, hand-edits OK.\n");
        sb.Append("arrangement=").Append(Arrangement).Append('\n');
        sb.Append("numbers=").Append(Numbers).Append('\n');
        sb.Append("percent=").Append(Percent ? '1' : '0').Append('\n');
        sb.Append("labels=").Append(Labels ? '1' : '0').Append('\n');
        sb.Append("backdrop=").Append(Backdrop.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("locked=").Append(Locked ? '1' : '0').Append('\n');
        return sb.ToString();
    }
}

internal static class VitalsPanelLayout
{
    /// <summary>The three bars inside a w x h panel, in order Health, Stamina, Mana. Never negative sizes.</summary>
    public static void Bars(float w, float h, VitalsArrangement arrangement, float pad, float gap, Span<VitalsRect> bars)
    {
        float iw = MathF.Max(0f, w - 2f * pad), ih = MathF.Max(0f, h - 2f * pad);
        bool sideBySide = arrangement != VitalsArrangement.Stacked;
        float along = sideBySide ? iw : ih;
        if (gap * 2f > along * 0.5f) gap = along * 0.25f;   // tiny panel: the bars keep at least half the room
        float each = MathF.Max(0f, (along - 2f * gap) / 3f);
        for (int i = 0; i < 3 && i < bars.Length; i++)
        {
            float at = pad + i * (each + gap);
            bars[i] = sideBySide ? new VitalsRect(at, pad, each, ih) : new VitalsRect(pad, at, iw, each);
        }
    }

    /// <summary>
    /// The panel's size while an edge is dragged: the size it had when the drag began, plus how far
    /// the mouse has gone along that edge's axis (the right edge changes the width, the bottom edge
    /// the height), kept between <paramref name="min"/> and <paramref name="max"/> on each axis.
    /// </summary>
    public static (float W, float H) Resized(float startW, float startH, float dx, float dy, bool rightEdge, bool bottomEdge,
        float minW, float minH, float maxW, float maxH)
    {
        float w = rightEdge ? startW + dx : startW, h = bottomEdge ? startH + dy : startH;
        return (Math.Clamp(w, minW, MathF.Max(minW, maxW)), Math.Clamp(h, minH, MathF.Max(minH, maxH)));
    }

    /// <summary>How full a bar is, 0 to 1 (a current above the max still reads full; no max reads empty).</summary>
    public static float Fraction(uint current, uint max) =>
        max == 0 ? 0f : Math.Clamp((float)current / max, 0f, 1f);

    public static string ValueText(uint current, uint max, VitalsNumbers numbers) => numbers switch
    {
        VitalsNumbers.Current => current.ToString(CultureInfo.InvariantCulture),
        VitalsNumbers.CurrentMax => current.ToString(CultureInfo.InvariantCulture) + " / " + max.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    public static string PercentText(uint current, uint max) =>
        ((int)MathF.Round(Fraction(current, max) * 100f)).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>The text height asked for on a bar this big (before any shrink to fit), in pixels.</summary>
    public static float TextPx(VitalsRect bar, bool upright, float min, float max) =>
        Math.Clamp(upright ? bar.W * 0.30f : bar.H * 0.62f, min, MathF.Max(min, max));

    /// <summary>
    /// A level bar's texts: label at the left, numbers in the middle, percent at the right. A width
    /// of 0 means that text isn't wanted. Too wide together: the label goes first, then the percent
    /// (when there are numbers); what is left shrinks to the room. Positions are from the bar's left.
    /// </summary>
    public static VitalsTextPlan PlanLevel(float barW, float inset, float space, float labelW, float valueW, float percentW)
    {
        bool label = labelW > 0f, value = valueW > 0f, percent = percentW > 0f;
        float room = MathF.Max(0f, barW - 2f * inset);
        float Total() => (label ? labelW : 0f) + (value ? valueW : 0f) + (percent ? percentW : 0f)
            + space * MathF.Max(0, (label ? 1 : 0) + (value ? 1 : 0) + (percent ? 1 : 0) - 1);
        if (Total() > room && label && (value || percent)) label = false;
        if (Total() > room && percent && value) percent = false;
        float total = Total();
        if (total <= 0f || room <= 0f) return new VitalsTextPlan(false, false, false, 1f, 0f, 0f, 0f);
        float scale = MathF.Min(1f, room / total);
        float lw = labelW * scale, vw = valueW * scale, pw = percentW * scale, sp = space * scale;
        int count = (label ? 1 : 0) + (value ? 1 : 0) + (percent ? 1 : 0);
        float labelAt = inset, percentAt = barW - inset - pw, valueAt = (barW - vw) * 0.5f;
        if (count == 1)
        {
            // Alone: in the middle, whichever it is.
            labelAt = (barW - lw) * 0.5f;
            percentAt = (barW - pw) * 0.5f;
        }
        else if (value)
        {
            float lo = label ? inset + lw + sp : inset;
            float hi = percent ? percentAt - sp - vw : barW - inset - vw;
            valueAt = hi < lo ? lo : Math.Clamp(valueAt, lo, hi);
        }
        return new VitalsTextPlan(label, value, percent, scale, labelAt, valueAt, percentAt);
    }

    /// <summary>
    /// An upright bar's texts, one per line (label, numbers, percent), centred as a block. Each
    /// width is the text's at full size (0: not wanted). All lines share one shrink so the widest
    /// fits; lines that don't fit the height go, label first, then percent. Positions are each
    /// line's top, from the bar's top.
    /// </summary>
    public static VitalsTextPlan PlanUpright(float barW, float barH, float inset, float lineH, float lineGap,
        float labelW, float valueW, float percentW)
    {
        bool label = labelW > 0f, value = valueW > 0f, percent = percentW > 0f;
        float roomW = MathF.Max(0f, barW - 2f * inset), roomH = MathF.Max(0f, barH - 2f * inset);
        if (roomW <= 0f || roomH <= 0f || lineH <= 0f) return new VitalsTextPlan(false, false, false, 1f, 0f, 0f, 0f);
        float scale = 1f, block = 0f;
        for (int pass = 0; pass < 3; pass++)
        {
            int count = (label ? 1 : 0) + (value ? 1 : 0) + (percent ? 1 : 0);
            if (count == 0) return new VitalsTextPlan(false, false, false, 1f, 0f, 0f, 0f);
            float widest = MathF.Max(label ? labelW : 0f, MathF.Max(value ? valueW : 0f, percent ? percentW : 0f));
            scale = MathF.Min(1f, roomW / widest);
            block = count * lineH * scale + (count - 1) * lineGap * scale;
            if (block <= roomH || count == 1) break;
            if (label) label = false;
            else if (percent && value) percent = false;
        }
        if (block > roomH) scale *= roomH / block;   // one line, still too tall: smaller yet
        int n = (label ? 1 : 0) + (value ? 1 : 0) + (percent ? 1 : 0);
        float step = (lineH + lineGap) * scale;
        float y = (barH - (n * lineH * scale + (n - 1) * lineGap * scale)) * 0.5f;
        float labelAt = y; if (label) y += step;
        float valueAt = y; if (value) y += step;
        float percentAt = y;
        return new VitalsTextPlan(label, value, percent, scale, labelAt, valueAt, percentAt);
    }
}
