// ============================================================================
//  RynthCore.Engine - ImGui/Panels/VitalsFace.cs
//
//  The Vitals panel: Health, Stamina and Mana as three bars that fill the
//  window, whatever size it is dragged to (2026-12-28). Side by side (level or
//  upright) or stacked; label, numbers and percent on each bar, sized to the
//  bar. No frame: drag anywhere to move; the corner, the right edge or the
//  bottom edge to resize (or Width / Height in the menu); right-click for the
//  choices. Locked, clicks go through to the game and Ctrl brings the
//  panel back for as long as it is held. It pops out like any panel.
//
//  Data: PlayerVitalsHooks.TryGetSnapshot (the buffed values AC's own vital
//  bars show), read each frame. The arithmetic is UI/Data/VitalsPanelLayout
//  (offline-tested); the choices are VitalsPanelSettings.
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class VitalsFace : IImGuiPanel
{
    public const string Title = "Vitals";

    public static void Register()
    {
        VitalsPanelSettings.Load();   // file read here, not on AC's thread
        ImGuiPanelHost.Register(Title,
            new PanelSpec(new Vector2(540, 44), MinLogical, PanelChrome.None, Background: 0, Rounding: 6,
                EdgeToEdge: true, OpenCentered: true),
            () => new VitalsFace());
    }

    private static readonly uint HealthCol = RynthTheme.Argb(0xFFE04A4A), StaminaCol = RynthTheme.Argb(0xFFE0A93A),
        ManaCol = RynthTheme.Argb(0xFF3F8FE8), TrackCol = RynthTheme.Argb(0xFF10161D), EdgeCol = RynthTheme.Argb(0xFF05080B),
        TextCol = RynthTheme.Argb(0xFFFFFFFF), ShadowCol = RynthTheme.Argb(0xE6000000);
    private static readonly string[] Labels = { "Health", "Stamina", "Mana" };
    private static readonly uint[] Fill = { HealthCol, StaminaCol, ManaCol };

    private const string MenuId = "##vitals_menu";
    private const string LockTip = "Locked: clicks go through the panel to the game.\nHold Ctrl to move it, resize it or open this menu.";

    private static readonly Vector2 MinLogical = new(72, 18);

    private bool _menuOpen, _dragging;
    // An edge being dragged (0 none, 1 right, 2 bottom): the size and mouse when it began.
    private int _edge;
    private Vector2 _edgeStartSize, _edgeStartMouse, _windowSize;

    /// <summary>Locked and docked: the game gets the mouse, until Ctrl is held (or while the menu or a drag is on).</summary>
    public bool ClickThrough =>
        VitalsPanelSettings.Options.Locked && !_menuOpen && !_dragging && !ImGuiNET.ImGui.GetIO().KeyCtrl;

    /// <summary>Your vitals move fast in a fight: popped out, keep them fresh.</summary>
    public int PopOutIdleHz => 30;

    public void OnHidden() => VitalsPanelSettings.FlushIfDue();

    public void Draw()
    {
        VitalsPanelOptions o = VitalsPanelSettings.Options;
        VitalsPanelSettings.FlushIfDue();

        float s = MathF.Max(1f, EngineFrameController.FontScale);
        Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
        Vector2 size = ImGuiNET.ImGui.GetContentRegionAvail();
        if (size.X < 4f || size.Y < 4f) return;
        _windowSize = ImGuiNET.ImGui.GetWindowSize();
        ImDrawListPtr dl = ImGuiNET.ImGui.GetWindowDrawList();

        // ── Edges: the right edge drags the width, the bottom edge the height (docked; popped out the
        //    window's own edges do). They stop short of the corner, which is the host's grip (both ways).
        //    Before the surface, so they win the mouse over it. ──
        int edgeHot = 0;
        bool docked = !ImGuiPopOuts.InPopOutFrame;
        if (docked)
        {
            float strip = MathF.Max(6f, 6f * s), corner = 18f * s;
            if (size.Y - corner >= 4f)
                edgeHot |= Edge(1, "##vitals_right", origin + new Vector2(size.X - strip, 0), new Vector2(strip, size.Y - corner), origin);
            if (size.X - corner >= 4f)
                edgeHot |= Edge(2, "##vitals_bottom", origin + new Vector2(0, size.Y - strip), new Vector2(size.X - corner, strip), origin);
            if (_edge != 0 && !ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)) _edge = 0;
        }
        else _edge = 0;

        // ── Surface: drag moves the panel, right-click opens the menu ──
        ImGuiNET.ImGui.SetCursorScreenPos(origin);
        ImGuiNET.ImGui.InvisibleButton("##vitals_surface", size);
        bool hovered = ImGuiNET.ImGui.IsItemHovered() || edgeHot != 0;
        _dragging = ImGuiNET.ImGui.IsItemActive() || _edge != 0;
        ImGuiPanelHost.DragWindowWithLastItem();
        Menu(o, docked);

        // ── Backdrop ──
        float round = MathF.Min(6f * s, MathF.Min(size.X, size.Y) * 0.25f);
        if (o.Backdrop > 0)
            dl.AddRectFilled(origin, origin + size,
                RynthTheme.WithAlpha(RynthTheme.Background, (uint)Math.Clamp(o.Backdrop * 255 / 100, 0, 255)), round);
        if (hovered && !ImGuiPopOuts.InPopOutFrame)
            dl.AddRect(origin, origin + size, RynthTheme.WithAlpha(RynthTheme.Accent, 0xA0), round);
        // The edge under the mouse (or being dragged): a bright line, so it reads as a handle.
        float line = MathF.Max(2f, 2f * s);
        if ((edgeHot & 1) != 0)
            dl.AddRectFilled(origin + new Vector2(size.X - line, 0), origin + size, RynthTheme.Accent);
        if ((edgeHot & 2) != 0)
            dl.AddRectFilled(origin + new Vector2(0, size.Y - line), origin + size, RynthTheme.Accent);

        // ── Bars ──
        bool have = PlayerVitalsHooks.TryGetSnapshot(out PlayerVitalsSnapshot v);
        Span<uint> cur = stackalloc uint[3] { v.Health, v.Stamina, v.Mana };
        Span<uint> max = stackalloc uint[3] { v.MaxHealth, v.MaxStamina, v.MaxMana };
        Span<VitalsRect> bars = stackalloc VitalsRect[3];
        float pad = MathF.Min(4f * s, MathF.Min(size.X, size.Y) * 0.12f);
        VitalsPanelLayout.Bars(size.X, size.Y, o.Arrangement, pad, MathF.Max(2f, 4f * s), bars);
        bool upright = o.Arrangement == VitalsArrangement.Columns;
        for (int i = 0; i < 3; i++)
        {
            VitalsRect b = bars[i];
            if (b.W < 1f || b.H < 1f) continue;
            Vector2 min = origin + new Vector2(b.X, b.Y), bmax = min + new Vector2(b.W, b.H);
            float r = MathF.Min(4f * s, MathF.Min(b.W, b.H) * 0.3f);
            dl.AddRectFilled(min, bmax, RynthTheme.WithAlpha(TrackCol, 0xD8), r);
            float f = have ? VitalsPanelLayout.Fraction(cur[i], max[i]) : 0f;
            if (f > 0f)
            {
                // The full rounded bar, cut to the filled part: the round corners stay true at any fill.
                Vector2 cMin = upright ? new Vector2(min.X, bmax.Y - b.H * f) : min;
                Vector2 cMax = upright ? bmax : new Vector2(min.X + b.W * f, bmax.Y);
                dl.PushClipRect(cMin, cMax, true);
                dl.AddRectFilled(min, bmax, Fill[i], r);
                dl.PopClipRect();
            }
            dl.AddRect(min, bmax, EdgeCol, r);
            if (have) BarText(dl, o, b, min, i, cur[i], max[i], upright, s);
        }
    }

    private static void BarText(ImDrawListPtr dl, VitalsPanelOptions o, VitalsRect b, Vector2 min, int i,
        uint cur, uint max, bool upright, float s)
    {
        string label = o.Labels ? Labels[i] : "";
        string value = VitalsPanelLayout.ValueText(cur, max, o.Numbers);
        string percent = o.Percent ? VitalsPanelLayout.PercentText(cur, max) : "";
        if (label.Length == 0 && value.Length == 0 && percent.Length == 0) return;

        float px = VitalsPanelLayout.TextPx(b, upright, 7f * s, 72f * s);
        ImFontPtr font = ImGuiFonts.Sharp(px, bold: true);
        float W(string t) => t.Length == 0 ? 0f : font.CalcTextSizeA(px, float.MaxValue, 0f, t).X;
        float inset = MathF.Max(2f, px * 0.35f), space = px * 0.6f;
        float lw = W(label), vw = W(value), pw = W(percent);

        dl.PushClipRect(min, min + new Vector2(b.W, b.H), true);
        if (upright)
        {
            VitalsTextPlan p = VitalsPanelLayout.PlanUpright(b.W, b.H, MathF.Max(2f, b.W * 0.08f), px, px * 0.15f, lw, vw, pw);
            float size = px * p.Scale;
            if (size >= 5f)
            {
                if (p.Label) Put(dl, font, size, new Vector2(min.X + (b.W - lw * p.Scale) * 0.5f, min.Y + p.LabelAt), label);
                if (p.Value) Put(dl, font, size, new Vector2(min.X + (b.W - vw * p.Scale) * 0.5f, min.Y + p.ValueAt), value);
                if (p.Percent) Put(dl, font, size, new Vector2(min.X + (b.W - pw * p.Scale) * 0.5f, min.Y + p.PercentAt), percent);
            }
        }
        else
        {
            VitalsTextPlan p = VitalsPanelLayout.PlanLevel(b.W, inset, space, lw, vw, pw);
            float size = px * p.Scale;
            if (size >= 5f)
            {
                float y = min.Y + (b.H - size) * 0.5f;
                if (p.Label) Put(dl, font, size, new Vector2(min.X + p.LabelAt, y), label);
                if (p.Value) Put(dl, font, size, new Vector2(min.X + p.ValueAt, y), value);
                if (p.Percent) Put(dl, font, size, new Vector2(min.X + p.PercentAt, y), percent);
            }
        }
        dl.PopClipRect();
    }

    /// <summary>White text over a dark copy of itself, so it reads on a full bar and on an empty one.</summary>
    private static void Put(ImDrawListPtr dl, ImFontPtr font, float size, Vector2 pos, string text)
    {
        pos = new Vector2(MathF.Round(pos.X), MathF.Round(pos.Y));
        float d = MathF.Max(1f, MathF.Round(size / 14f));
        dl.AddText(font, size, pos + new Vector2(d, d), ShadowCol, text);
        dl.AddText(font, size, pos, TextCol, text);
    }

    /// <summary>One resize edge: its hit strip, the cursor, and the drag. Returns its bit while hovered or dragged.</summary>
    private int Edge(int which, string id, Vector2 pos, Vector2 strip, Vector2 windowPos)
    {
        ImGuiNET.ImGui.SetCursorScreenPos(pos);
        ImGuiNET.ImGui.InvisibleButton(id, strip);
        bool active = ImGuiNET.ImGui.IsItemActive();
        if (ImGuiNET.ImGui.IsItemActivated())
        {
            _edge = which;
            _edgeStartSize = ImGuiNET.ImGui.GetWindowSize();
            _edgeStartMouse = ImGuiNET.ImGui.GetMousePos();
        }
        bool hot = ImGuiNET.ImGui.IsItemHovered() || (active && _edge == which);
        if (!hot) return 0;
        ImGuiNET.ImGui.SetMouseCursor(which == 1 ? ImGuiMouseCursor.ResizeEW : ImGuiMouseCursor.ResizeNS);
        if (active && _edge == which)
        {
            float scale = ImGuiPanelHost.PlacementScale();
            Vector2 d = ImGuiNET.ImGui.GetMousePos() - _edgeStartMouse, display = ImGuiNET.ImGui.GetIO().DisplaySize;
            (float w, float h) = VitalsPanelLayout.Resized(_edgeStartSize.X, _edgeStartSize.Y, d.X, d.Y, which == 1, which == 2,
                MinLogical.X * scale, MinLogical.Y * scale,
                display.X > 1 ? display.X - windowPos.X : float.MaxValue, display.Y > 1 ? display.Y - windowPos.Y : float.MaxValue);
            Vector2 now = ImGuiNET.ImGui.GetWindowSize();
            if (MathF.Abs(w - now.X) >= 0.5f || MathF.Abs(h - now.Y) >= 0.5f)
                ImGuiPanelHost.RequestSize(Title, new Vector2(w, h) / scale);
        }
        return which;
    }

    private void Menu(VitalsPanelOptions o, bool docked)
    {
        _menuOpen = false;
        if (!ImGuiNET.ImGui.BeginPopupContextItem(MenuId)) return;
        _menuOpen = true;
        bool changed = false;

        changed |= Pick("Side by side", ref o.Arrangement, VitalsArrangement.Row);
        changed |= Pick("Side by side, upright", ref o.Arrangement, VitalsArrangement.Columns);
        changed |= Pick("Stacked", ref o.Arrangement, VitalsArrangement.Stacked);
        ImGuiNET.ImGui.Separator();
        changed |= Pick("Numbers: current / max", ref o.Numbers, VitalsNumbers.CurrentMax);
        changed |= Pick("Numbers: current", ref o.Numbers, VitalsNumbers.Current);
        changed |= Pick("Numbers: off", ref o.Numbers, VitalsNumbers.None);
        ImGuiNET.ImGui.Separator();
        if (ImGuiNET.ImGui.MenuItem("Percent", "", o.Percent)) { o.Percent = !o.Percent; changed = true; }
        if (ImGuiNET.ImGui.MenuItem("Labels", "", o.Labels)) { o.Labels = !o.Labels; changed = true; }
        ImGuiNET.ImGui.SetNextItemWidth(140f * MathF.Max(1f, EngineFrameController.FontScale));
        int backdrop = o.Backdrop;
        if (ImGuiNET.ImGui.SliderInt("Backdrop", ref backdrop, VitalsPanelOptions.MinBackdrop, VitalsPanelOptions.MaxBackdrop, "%d%%"))
        {
            o.Backdrop = Math.Clamp(backdrop, VitalsPanelOptions.MinBackdrop, VitalsPanelOptions.MaxBackdrop);
            changed = true;
        }
        if (docked) SizeSliders();
        ImGuiNET.ImGui.Separator();
        if (ImGuiNET.ImGui.MenuItem("Lock (clicks go through)", "", o.Locked)) { o.Locked = !o.Locked; changed = true; }
        ImGuiNET.ImGui.SetItemTooltip(LockTip);
        if (PanelRouter.CanPopOut && ImGuiNET.ImGui.MenuItem(ImGuiPopOuts.InPopOutFrame ? "Dock back" : "Pop out"))
            ImGuiPanelHost.TogglePopOut(Title);
        if (ImGuiNET.ImGui.MenuItem("Close")) ImGuiPanelHost.Close(Title);
        ImGuiNET.ImGui.EndPopup();

        if (changed) VitalsPanelSettings.MarkDirty();
    }

    /// <summary>Width and Height in the menu: the sure way to size it (the edges and the corner drag too).</summary>
    private void SizeSliders()
    {
        // The menu is its own window: the panel's size is what Draw saw this frame.
        Vector2 px = _windowSize;
        if (px.X < 1f || px.Y < 1f) return;
        float scale = ImGuiPanelHost.PlacementScale(), ui = MathF.Max(1f, EngineFrameController.FontScale);
        Vector2 display = ImGuiNET.ImGui.GetIO().DisplaySize;
        int w = (int)MathF.Round(px.X / scale), h = (int)MathF.Round(px.Y / scale);
        int maxW = Math.Max((int)MinLogical.X + 1, (int)(display.X / scale)), maxH = Math.Max((int)MinLogical.Y + 1, (int)(display.Y / scale));
        bool changed = false;
        ImGuiNET.ImGui.SetNextItemWidth(140f * ui);
        changed |= ImGuiNET.ImGui.SliderInt("Width", ref w, (int)MinLogical.X, maxW);
        ImGuiNET.ImGui.SetNextItemWidth(140f * ui);
        changed |= ImGuiNET.ImGui.SliderInt("Height", ref h, (int)MinLogical.Y, maxH);
        if (changed)
            ImGuiPanelHost.RequestSize(Title, new Vector2(Math.Clamp(w, (int)MinLogical.X, maxW), Math.Clamp(h, (int)MinLogical.Y, maxH)));
    }

    private static bool Pick<T>(string label, ref T field, T value) where T : struct, Enum
    {
        bool on = field.Equals(value);
        if (!ImGuiNET.ImGui.MenuItem(label, "", on) || on) return false;
        field = value;
        return true;
    }
}
