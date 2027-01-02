// ============================================================================
//  RynthCore.Engine - ImGui/Panels/SpellBarFace.cs
//
//  The Rynth spell bar (2026-11-28): a compact window with the player's AC
//  spell favourites, the same eight tabs in the same order as AC's spell bar
//  (Compatibility/AcSpellFavorites reads AC's own lists), so it can take the
//  place of AC's bar ("Hide retail spell bar", RetailSpellbarHooks).
//
//    tab strip  1..8; a dim number is an empty tab; the amber line marks the
//               tab AC's own bar has open (its spell keys cast from that tab)
//    icons      the tab's spells; hover: the name; click: cast it
//    pencil     (only while Hide retail spell bar is on) "Edit in AC's bar":
//               AC's bar shows again until it is pressed again, to drag
//               spells onto it from the spellbook or move them there
//    hourglass  a cast from this bar is waiting its turn
//
//  A click casts as AC's spell bar does: through RynthCore's cast queue (the
//  one RynthAi's casts take: AcMainThreadQueue, drained on AC's game tick) as
//  a cast with no target of RynthCore's own, which is AC's
//  ClientMagicSystem::CastSpell: a spell cast on yourself goes on you, any
//  other on your selected target, with AC's own checks and messages ("You
//  must select a suitable target", missing components).
//
//  Editing stays in AC's bar (AC's own favourites, saved by the server): this
//  window only shows them. An ordinary engine panel (registered by key, no bar
//  icon): it opens from Settings > Interface > In The Retail Toolbar's Place
//  > Spell bar, /rc spellbar or a hotkey, pops out and docks back like every
//  panel, and its place and open state are saved with the panel layout. The
//  tab it shows is a PanelStateStore value (spellbar.tab).
// ============================================================================

using System;
using System.Numerics;
using ImGuiNET;
using RynthCore.Engine.Compatibility;
using RynthCore.Engine.ImGuiBackend.Hud;
using RynthCore.Engine.UI;
using RynthCore.Engine.UI.Data;
using RynthCore.Engine.UI.ScriptWindows;
using static RynthCore.Engine.ImGuiBackend.Panels.FaceKit;

namespace RynthCore.Engine.ImGuiBackend.Panels;

internal sealed class SpellBarFace : IImGuiPanel
{
    public const string Title = "Spell Bar";
    private const string TabValueKey = "spellbar.tab";
    private const string ClickValueKey = "spellbar.click";
    private const string SkipWandValueKey = "spellbar.skipwand";
    private const string MagicOnlyValueKey = "spellbar.magiconly";
    private bool _magicOnly = true;
    // 2026-12-29: out of magic mode the bar is not drawn at all (no frame, clicks pass through), as AC's own spell
    // bar only shows with a wand out. Answered by the last Draw.
    private bool _hiddenNow;
    public bool Bare => _hiddenNow;
    public bool ClickThrough => _hiddenNow;
    private bool _clickSelects = true;

    public static void Register() =>
        ImGuiPanelHost.Register(Title,
            new PanelSpec(new Vector2(320, 92), new Vector2(120, 62), EdgeToEdge: true, GripInBody: true),
            () => new SpellBarFace());

    private int _tab;
    private int _readGeneration = -1;
    private uint _castSpell;
    private long _castUntilMs;
    private string _message = "";
    private uint _messageColor;
    private long _messageUntilMs;

    public int PopOutIdleHz => 4;

    public void OnShown()
    {
        PortalSpellTable.EnsureLoadQueued();
        AcSpellFavorites.Want();
        RetailSpellbarHooks.WantAcTab();
        ReadTab();
        RetailSpellbarHooks.RequestAcTab(_tab);   // AC's number keys cast from the tab shown here
    }

    private void ReadTab()
    {
        _readGeneration = PanelStateStore.Generation;
        _tab = SpellBarModel.ParseTab(PanelStateStore.TryGetValue(TabValueKey, out string v) ? v : null);
        _clickSelects = SpellBarModel.ClickSelects(PanelStateStore.TryGetValue(ClickValueKey, out string c) ? c : null);
        RetailSpellbarHooks.SkipWandSlot = SpellBarModel.SkipWand(PanelStateStore.TryGetValue(SkipWandValueKey, out string sw) ? sw : null);
        _magicOnly = SpellBarModel.MagicOnly(PanelStateStore.TryGetValue(MagicOnlyValueKey, out string mo) ? mo : null);
    }

    // AC's open tab as last seen, to follow a change made with AC's own tab keys (-1 not seen yet).
    private int _lastAcTab = -1;

    /// <summary>
    /// Shows <paramref name="tab"/> and, with <paramref name="toAc"/>, opens it in AC's own spell bar too:
    /// AC's number keys cast from AC's open tab, so with tab 3 shown here "2" cast tab 1's spell
    /// (report R-20261130-201657-0c9d, 2026-12-01).
    /// </summary>
    private void SelectTab(int tab, bool toAc = true)
    {
        _tab = SpellBarModel.ClampTab(tab);
        PanelStateStore.SetValue(TabValueKey, _tab.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (toAc) RetailSpellbarHooks.RequestAcTab(_tab);
    }

    /// <summary>AC's tab changed by its own keys (next / previous / first / last tab): this bar follows.</summary>
    private void FollowAcTab()
    {
        int acTab = RetailSpellbarHooks.AcOpenTab;
        if (acTab < 0 || acTab == _lastAcTab) return;
        bool changedInAc = _lastAcTab >= 0;
        _lastAcTab = acTab;
        if (changedInAc && acTab != _tab && !RetailSpellbarHooks.AcTabRequestPending)
            SelectTab(acTab, toAc: false);
    }

    public void Draw()
    {
        AcSpellFavorites.Want();
        RetailSpellbarHooks.WantAcTab();
        if (PanelStateStore.Generation != _readGeneration) ReadTab();
        FollowAcTab();

        _hiddenNow = !ImGuiPopOuts.InPopOutFrame && SpellBarModel.HiddenNow(_magicOnly, CombatModeHooks.ReadCurrentCombatMode(),
            LoginLifecycleHooks.HasObservedLoginComplete, RetailSpellbarHooks.EditingInAcBar);
        if (_hiddenNow) return;

        float k = PanelTextScale.Factor(ImGuiFonts.CurrentStep);
        float w = Begin(out Vector2 origin, out Vector2 size);
        uint[][]? tabs = AcSpellFavorites.Tabs;
        long now = Environment.TickCount64;
        // 2026-12-29: only a cast of this bar's that has not gone to AC yet. It used to follow the character's
        // motion queue as well (CastGate), which has something in it whenever you move, so the whole bar went dim
        // while walking about with nothing being cast.
        bool busy = AcMainThreadQueue.CastPending;

        DrawStrip(w, k, tabs, busy, now);

        uint[] spells = SpellBarModel.Spells(tabs, _tab);
        float bodyH = Math.Max(20, Remaining(origin, size) - GripOverlap());
        if (tabs == null)
            Label(LoginLifecycleHooks.HasObservedLoginComplete ? "Reading your spell bar..." : "Log in to see your spell bar.", Faded(Mute));
        else if (spells.Length == 0)
        {
            ImGuiNET.ImGui.PushTextWrapPos(ImGuiNET.ImGui.GetCursorPosX() + w);
            Label($"Tab {SpellBarModel.TabLabel(_tab)} is empty. Add spells on AC's spell bar (drag them from your spellbook)" +
                  (RetailSpellbarHooks.HideRetailSpellbar ? "; the pencil shows it." : "."), Faded(Mute));
            ImGuiNET.ImGui.PopTextWrapPos();
        }
        else
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, 0u);
            ImGuiNET.ImGui.BeginChild("##spellbar_icons", new Vector2(w, bodyH));
            DrawIcons(spells, k, busy, now);
            ImGuiNET.ImGui.EndChild();
            ImGuiNET.ImGui.PopStyleColor();
        }
        End(origin, size);
    }

    // ── The tab strip, the pencil and the busy mark ─────────────────────

    private void DrawStrip(float w, float k, uint[][]? tabs, bool busy, long now)
    {
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        float h = 18 * k, tw = 18 * k, gap = 2 * k;
        int acTab = RetailSpellbarHooks.AcOpenTab;
        var dl = ImGuiNET.ImGui.GetWindowDrawList();

        // Right end: the pencil (Hide retail spell bar on), then the busy hourglass to its left.
        float right = start.X + w;
        if (RetailSpellbarHooks.HideRetailSpellbar)
        {
            bool editing = RetailSpellbarHooks.EditingInAcBar;
            right -= h;
            if (IconButton("##spellbar_edit", PhosphorIcons.PencilSimple, new Vector2(right, start.Y), new Vector2(h, h),
                    editing ? Amber : Text, editing ? Selected : BtnFill, border: editing ? Amber : 0, font: UiFont.Ui11))
                RetailSpellbarHooks.EditingInAcBar = !editing;
            SafeImGui.SetItemTooltip(editing
                ? "AC's spell bar is shown so you can change it: drag spells onto it from your spellbook,\nmove them, or drag them off. Click again to hide it."
                : "Edit in AC's bar: shows AC's spell bar (in magic mode) until you click again,\nto add, move or remove spells. This window follows it.");
            right -= gap;
        }
        if (busy)
        {
            right -= h;
            PhosphorIcons.DrawCentered(dl, ImGuiFonts.Get(UiFont.Ui11), PhosphorIcons.HourglassMedium,
                new Vector2(right, start.Y), new Vector2(h, h), Amber);
            ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(right, start.Y));
            ImGuiNET.ImGui.InvisibleButton("##spellbar_busy", new Vector2(h, h));
            ImGuiNET.ImGui.SetItemTooltip("A cast from this bar is waiting its turn (a motion is finishing).");
            right -= gap;
        }

        // The tabs, as many as fit before the right end (a narrow window shows the first ones).
        for (int i = 0; i < SpellBarModel.TabCount; i++)
        {
            float x = start.X + i * (tw + gap);
            if (x + tw > right) break;
            int n = SpellBarModel.Spells(tabs, i).Length;
            bool sel = i == _tab;
            uint fg = sel ? Teal : n == 0 ? Faded(Text) : Text;
            ImGuiNET.ImGui.PushID(i);
            if (Button("##spellbar_tab", SpellBarModel.TabLabel(i), new Vector2(x, start.Y), new Vector2(tw, h), fg,
                    sel ? Selected : BtnFill, border: sel ? Teal : 0))
                SelectTab(i);
            SafeImGui.SetItemTooltip($"Tab {SpellBarModel.TabLabel(i)}: {(n == 0 ? "empty" : n == 1 ? "1 spell" : $"{n} spells")}" +
                                     (i == acTab ? "\nAC's spell bar has this tab open: its spell keys cast from it." : "") +
                                     (sel && i != acTab && acTab >= 0 ? "\nOpening it in AC's spell bar too, so its spell keys follow." : ""));
            ImGuiNET.ImGui.PopID();
            if (i == acTab)
                dl.AddLine(new Vector2(x + 3, start.Y + h - 1.5f), new Vector2(x + tw - 3, start.Y + h - 1.5f), Amber, 2f);
        }

        // A message (a cast that couldn't be queued) over the strip's free middle, for 3 s.
        if (_message.Length > 0 && now < _messageUntilMs)
        {
            float mx = start.X + SpellBarModel.TabCount * (tw + gap) + 4;
            if (mx < right - 20)
            {
                dl.PushClipRect(new Vector2(mx, start.Y), new Vector2(right - 2, start.Y + h), true);
                dl.AddText(new Vector2(mx, start.Y + (h - ImGuiNET.ImGui.GetFontSize()) * 0.5f), _messageColor, _message);
                dl.PopClipRect();
            }
        }
        NextLine(start, h + 4 * k);
    }

    // ── The icons ────────────────────────────────────────────────────────

    // Dragging a spell to another place in its tab (2027-01-01): the place it was picked up from (-1: no drag),
    // its spell, and the tab it belongs to. RetailSpellbarHooks.MoveNow does the move with AC's own routines.
    private int _dragFrom = -1, _dragTab = -1;
    private uint _dragSpell;

    /// <summary>
    /// A drag in progress: the spell's icon under the pointer, a line where it would go, and on letting go the
    /// move itself. Dropped outside the icons, or on its own place, nothing changes.
    /// </summary>
    private void DrawDrag(uint[] spells, int lead, int cols, float cell, float gap, Vector2 start, ImDrawListPtr dl, long now)
    {
        if (_dragFrom < 0) return;
        if (_dragTab != _tab || _dragFrom >= spells.Length || spells[_dragFrom] != _dragSpell) { _dragFrom = -1; return; }   // the tab changed under it
        Vector2 m = ImGuiNET.ImGui.GetMousePos();
        // The place under the pointer: the cell whose square holds it, among the tab's own spells.
        int target = -1;
        float pitch = cell + gap;
        int col = (int)MathF.Floor((m.X - start.X) / pitch), row = (int)MathF.Floor((m.Y - start.Y) / pitch);
        if (m.X >= start.X && m.Y >= start.Y && col >= 0 && col < cols && row >= 0)
        {
            int slot = row * cols + col - lead;
            if (slot >= 0 && slot < spells.Length) target = slot;
            else if (slot >= spells.Length && row * cols + col < SpellBarModel.Rows(spells.Length + lead, cols) * cols) target = spells.Length - 1;
        }
        if (target >= 0 && target != _dragFrom)
        {
            // The line on the side the spell will land: before the target when moving left, after it when moving right.
            int at = target + lead;
            var p = new Vector2(start.X + (at % cols) * pitch, start.Y + (at / cols) * pitch);
            float x = target > _dragFrom ? p.X + cell + gap * 0.5f : p.X - gap * 0.5f;
            dl.AddLine(new Vector2(x, p.Y - 1), new Vector2(x, p.Y + cell + 1), Teal, 2.5f);
        }
        var fg = ImGuiNET.ImGui.GetForegroundDrawList();
        var g = m - new Vector2(cell * 0.5f, cell * 0.5f);
        if (ScriptIcons.TryGet(ScriptIconKind.Spell, _dragSpell, out IntPtr tex))
            fg.AddImage(tex, g, g + new Vector2(cell, cell), Vector2.Zero, Vector2.One, 0xD0FFFFFFu);
        fg.AddRect(g, g + new Vector2(cell, cell), Teal, 3, ImDrawFlags.None, 2f);

        if (ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)) return;
        uint spell = _dragSpell; int from = _dragFrom;
        _dragFrom = -1;
        if (target < 0 || target == from) return;
        if (!RetailSpellbarHooks.MoveNow(_tab, spell, target, out string why))
        {
            _message = "Couldn't move it: " + why;
            _messageColor = Amber;
            _messageUntilMs = now + 3000;
        }
    }

    private void DrawIcons(uint[] spells, float k, bool busy, long now)
    {
        float cell = 28 * k, gap = 3 * k;
        float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
        int cols = SpellBarModel.Columns(avail, cell, gap);
        Vector2 start = ImGuiNET.ImGui.GetCursorScreenPos();
        var dl = ImGuiNET.ImGui.GetWindowDrawList();
        // Selecting needs AC's bar on the same tab (it selects in its open tab) and the routine found; else a click casts.
        bool sameTab = RetailSpellbarHooks.AcOpenTab == _tab;
        bool selects = _clickSelects && RetailSpellbarHooks.CanSelect && sameTab;
        uint marked = sameTab ? RetailSpellbarHooks.AcSelectedSpell : 0;
        // 2026-12-29: the wand's own spell first, as AC's bar shows it left of the first spell: AC's "first spell"
        // key selects that slot while a wand with a spell of its own is wielded, and nothing showed it here.
        uint wandSpell = sameTab ? RetailSpellbarHooks.AcWandSpell : 0;
        uint wandId = wandSpell != 0 ? RetailSpellbarHooks.AcWandId : 0;
        bool wandMarked = wandId != 0 && RetailSpellbarHooks.AcWandSelected;
        int lead = wandId != 0 ? 1 : 0;
        for (int i = 0; i < spells.Length + lead; i++)
        {
            bool wand = i < lead;
            uint spell = wand ? wandSpell : spells[i - lead];
            var p = new Vector2(start.X + (i % cols) * (cell + gap), start.Y + (i / cols) * (cell + gap));
            ImGuiNET.ImGui.SetCursorScreenPos(p);
            ImGuiNET.ImGui.PushID(i);
            bool click = ImGuiNET.ImGui.InvisibleButton("##spell", new Vector2(cell, cell));
            // Held and pulled more than a few pixels: a drag starts (one of the tab's spells, never the wand's own).
            if (!wand && _dragFrom < 0 && RetailSpellbarHooks.CanMove && ImGuiNET.ImGui.IsItemActive()
                && ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 5f * k))
            {
                _dragFrom = i - lead; _dragSpell = spell; _dragTab = _tab;
            }
            if (_dragFrom >= 0) click = false;   // letting go ends the drag; it is not a click
            bool hot = ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
            bool twice = hot && _dragFrom < 0 && ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left);
            ClickMenu();
            ImGuiNET.ImGui.PopID();
            if (hot && _dragFrom < 0)
            {
                string name = PortalSpellTable.TryGetName(spell, out string n) ? n : $"Spell {spell}";
                if (wand) name = "Your wand's own spell: " + name;
                SafeImGui.SetItemTooltip(name + (selects
                    ? "\nClick to select it (AC's cast key then casts it); double-click to cast.\nRight-click for the click setting."
                    : "\nClick to cast: on you for a spell cast on yourself, else on your selected target.\nRight-click for the click setting.")
                    + (!wand && RetailSpellbarHooks.CanMove ? "\nDrag it to move it within this tab." : ""));
            }

            if (ScriptIcons.TryGet(ScriptIconKind.Spell, spell, out IntPtr tex))
                dl.AddImage(tex, p, p + new Vector2(cell, cell));
            else
                dl.AddRectFilled(p, p + new Vector2(cell, cell), BtnFill, 3);
            bool justCast = spell == _castSpell && now < _castUntilMs;
            uint border = justCast ? Teal : hot ? Lighten(BtnBord) : BtnBord;
            dl.AddRect(p, p + new Vector2(cell, cell), border, 3, ImDrawFlags.None, justCast || hot ? 2f : 1f);
            // AC's own mark: a square round the spell its bar has selected in this tab (its cast key casts it).
            if (wand)   // a gold corner: it is the wand's, not one of the tab's spells
                dl.AddTriangleFilled(p, p + new Vector2(cell * 0.38f, 0), p + new Vector2(0, cell * 0.38f), Amber);
            if (wand ? wandMarked : !wandMarked && marked != 0 && spell == marked)
            {
                dl.AddRect(p - new Vector2(1, 1), p + new Vector2(cell + 1, cell + 1), 0xFF000000u, 0, ImDrawFlags.None, 3.5f);
                dl.AddRect(p - new Vector2(1, 1), p + new Vector2(cell + 1, cell + 1), 0xFFFFFFFFu, 0, ImDrawFlags.None, 2f);
            }
            if (wand)
            {
                // Using the wand casts its spell, as AC's cast key does with this slot selected.
                // With the slot skipped it can't stay selected, so a click uses the wand at once.
                if (selects && !twice && !RetailSpellbarHooks.SkipWandSlot) { if (click) RetailSpellbarHooks.SelectNowOrRequest(RetailSpellbarHooks.WandSlot); }
                else if (twice || click) AcMainThreadQueue.EnqueueUseObject(wandId);
            }
            else if (selects)
            {
                if (twice) Cast(spell, now);
                else if (click) RetailSpellbarHooks.SelectNowOrRequest(spell);
            }
            else if (click) Cast(spell, now);
        }
        DrawDrag(spells, lead, cols, cell, gap, start, dl, now);
        int rows = SpellBarModel.Rows(spells.Length + lead, cols);
        ImGuiNET.ImGui.SetCursorScreenPos(start);
        ImGuiNET.ImGui.Dummy(new Vector2(cols * (cell + gap) - gap, Math.Max(0, rows * (cell + gap) - gap)));
    }

    /// <summary>The right-click menu on a spell: what a click does.</summary>
    private void ClickMenu()
    {
        if (!ImGuiNET.ImGui.BeginPopupContextItem("##spell_menu")) return;
        if (ImGuiNET.ImGui.MenuItem("Click selects, double-click casts (as AC's bar)", "", _clickSelects)) SetClickSelects(true);
        if (ImGuiNET.ImGui.MenuItem("Click casts at once", "", !_clickSelects)) SetClickSelects(false);
        ImGuiNET.ImGui.Separator();
        if (ImGuiNET.ImGui.MenuItem("Show only in magic mode (wand out)", "", _magicOnly))
        {
            _magicOnly = !_magicOnly;
            PanelStateStore.SetValue(MagicOnlyValueKey, _magicOnly ? "1" : "0");
        }
        if (ImGuiNET.ImGui.IsItemHovered())
            SafeImGui.SetTooltip("On: the bar disappears unless you are in magic combat mode, as AC's own spell bar does.\nIt comes back when you take your wand out.");
        bool skip = RetailSpellbarHooks.SkipWandSlot;
        if (ImGuiNET.ImGui.MenuItem("First-spell key skips the wand's spell", "", skip))
        {
            RetailSpellbarHooks.SkipWandSlot = !skip;
            PanelStateStore.SetValue(SkipWandValueKey, skip ? "0" : "1");
        }
        if (ImGuiNET.ImGui.IsItemHovered())
            SafeImGui.SetTooltip("On: AC's first-spell key lands on the tab's first spell, not on the wand's own spell\n(the slot with the gold corner). Click that slot to use the wand.");
        ImGuiNET.ImGui.EndPopup();
    }

    private void SetClickSelects(bool on)
    {
        _clickSelects = on;
        PanelStateStore.SetValue(ClickValueKey, on ? "select" : "cast");
    }

    private void Cast(uint spell, long now)
    {
        if (!LoginLifecycleHooks.HasObservedLoginComplete) { Say("Not in the world.", Amber, now); return; }
        // RynthCore's cast queue, target 0: AC's own ClientMagicSystem::CastSpell on AC's game tick, which
        // casts a spell cast on yourself on you and any other on the selected target (see the header).
        if (AcMainThreadQueue.EnqueueCast(0, spell))
        {
            _castSpell = spell;
            _castUntilMs = now + 700;
            _message = "";
        }
        else
            Say("Can't cast yet: another cast is waiting, or you're between places.", Amber, now);
    }

    private void Say(string text, uint color, long now)
    {
        _message = text;
        _messageColor = color;
        _messageUntilMs = now + 3000;
    }

    // ── Opening and closing (any thread) ────────────────────────────────

    /// <summary>The window is registered (the ImGui layer is on). Any thread.</summary>
    public static bool Available => ImGuiPanelHost.HasFace(Title);
}
