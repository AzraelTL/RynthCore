// ============================================================================
//  RynthCore.Engine - Compatibility/RetailSpellbarHooks.cs
//
//  "Hide retail spell bar" (2026-11-28, a player: "hide the AC spell bar and
//  replace it with something more sleek"): hides AC's spellcasting bar - its
//  eight favourite-spell tabs, the spell slots, the cast button and the
//  endowment icon - while AC shows it, so the Rynth spell bar
//  (ImGui/Panels/SpellBarFace) can take its place. Same shape as
//  RetailToolbarHooks: find the element, then EndSceneHook calls TickHide
//  every frame, which calls the base UIElement::SetVisible on it.
//
//  What the bar is (Ghidra symbols + disassembly of the 4,841,472-byte client):
//    gmSpellcastingUI (element class 0x10000015) is a panel of the floaty
//    combat panel window, gmFloatyCombatPanelUI (class 0x10000054, 0x654 bytes,
//    the window AcPanels lists as the "spellcasting" container), which also
//    holds the melee / missile combat panel (gmCombatUI). Its panel table is at
//    +0x5FC ({element, notice id, keep}, 12 bytes), the count at +0x604, the
//    current panel at +0x608. Only the window is hidden, and only while its
//    current panel is the spellcasting one (SpellbarHidePolicy): the combat
//    panel in the same window, and every other AC window, never change.
//    "Hide retail toolbar" covers none of it: the toolbar is another window
//    (gmFloatyToolbarUI); what it does hide is the spells dragged onto its
//    shortcut slots and the combat-mode button.
//
//  The window, never the spellcasting panel inside it: hiding a panel tells
//  its container (element message 0x18, gmPanelUI::ListenToElementMessage
//  0x004BD300), which then closes it with a panel notice. The window is a top
//  level floaty, so hiding it tells only the UI root. The base SetVisible is
//  called directly, as for the toolbar's floaty window: the window's own
//  override also saves its open state to the player's options.
//
//  Casting is untouched: AC's spell keys arrive as notices from
//  ClientCombatSystem::HandleMagicAction (0x0056B420: cast the current spell,
//  next / previous tab and spell, first / last, the 12 quick-cast keys), and
//  gmSpellcastingUI's RecvNotice_* handlers run whether its window shows or
//  not (they cast through gmSpellcastingUI::Cast -> ClientMagicSystem::
//  CastSpell). RynthAi casts through its own path (CombatActionHooks), which
//  never reads AC's bar.
//
//  Found without hooks: the UI manager's element registry is searched for the
//  window by class (as AcPanels finds its containers), every 2 s until found,
//  then every 20 s; each frame checks it is still readable and still has the
//  vtable it had (RetailVitalsHooks' freed-object check). The spellcasting
//  panel is the table entry that is, or holds, a gmSpellcastingUI.
//
//  The setting: retail_ui.txt beside the toolbar and the vitals
//  ("HideRetailSpellbar=1"), followed from other clients every 2 s, off by
//  default. "Edit in AC's bar" (the Rynth spell bar's pencil) shows AC's bar
//  for this session until pressed again, to drag spells onto it. What this
//  process hid is kept in its environment across hot reloads (as the
//  toolbar's), so a new generation with the option off shows it again.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.Compatibility;

internal static unsafe class RetailSpellbarHooks
{
    private const int UIElementSetVisibleFallbackVa = 0x00462390;

    // UIElement::SetVisible(bool): the pattern the toolbar, vitals, chat and radar resolve.
    private static readonly byte?[] UIElementSetVisiblePattern =
    [
        0x51, 0x53, 0x56, 0x57,
        0x8B, 0x3D, null, null, null, null,   // mov edi, ds:[imm32]
        0x8B, 0xF1,
        0xE8, null, null, null, null,         // call rel32
        0x8B, 0x9E, 0xA4, 0x00, 0x00, 0x00,
        0x88, 0x44, 0x24, 0x0F
    ];

    // Opening a tab the way AC's own first / next / last tab keys do (2026-12-01, report
    // R-20261130-201657-0c9d: with tab 3 shown on the Rynth bar, "2" cast tab 1's spell; AC's spell
    // keys cast from AC's own open tab). gmSpellcastingUI::RecvNotice_NextSpellTab (0x004C7FD0):
    // ecx = its tab group (gmSpellcastingUI + 0x5FC), UIElement_Panel::OpenTab(tab button id), then
    // gmSpellcastingUI::UpdateEndowmentIcon and ::UpdateCastButtonTooltip on the spellcasting UI.
    private const int OpenTabFallbackVa = 0x0046C110, EndowmentFallbackVa = 0x004C6D10, CastTooltipFallbackVa = 0x004C7620;
    private static readonly byte?[] OpenTabPattern =
    [
        0x53, 0x57, 0x8B, 0x7C, 0x24, 0x0C, 0x33, 0xD2, 0x8B, 0xC7,
        0xF7, 0xB1, 0x5C, 0x06, 0x00, 0x00,   // div dword [ecx+0x65C]
        0x8B, 0x81, 0x54, 0x06, 0x00, 0x00    // mov eax, [ecx+0x654]
    ];
    private static readonly byte?[] EndowmentPattern =
    [
        0x81, 0xEC, 0x30, 0x01, 0x00, 0x00, 0x55, 0x56, 0x8B, 0xF1,
        0x8B, 0x86, 0x08, 0x06, 0x00, 0x00, 0x33, 0xED, 0x3B, 0xC5
    ];
    private static readonly byte?[] CastTooltipPattern =
    [
        0x81, 0xEC, 0xA8, 0x00, 0x00, 0x00, 0x56, 0x8B, 0xF1,
        0xE8, null, null, null, null,
        0x85, 0xC0, 0x89, 0x44, 0x24, 0x14, 0x0F, 0x84, null, null, null, null,
        0x8B, 0x96, 0x8C, 0x06, 0x00, 0x00
    ];
    private static IntPtr _openTab, _updateEndowment, _updateCastTooltip;

    // The selected spell (2026-12-29: the square AC's bar draws round it; its "cast the current spell" key casts
    // it, next / previous spell move it). gmSpellcastingUI keeps one SpellCastSubMenu per tab, 0x1C bytes each from
    // + 0x628, indexed as the tabs are (GetOpenSubMenuIndex 0x004C6500): + 0x0C the selected spell's id, + 0x18 set
    // while the wand's own spell is the one selected instead (gmSpellcastingUI::Cast 0x004C6C40 reads both).
    // SpellCastSubMenu::SetSelected(spell id) (0x004C66F0) is what AC's own keys select with.
    private const int SubMenuOffset = 0x628, SubMenuStride = 0x1C, SubMenuSelectedOffset = 0x0C, SubMenuEndowmentOffset = 0x18;
    private const int SetSelectedFallbackVa = 0x004C66F0;
    // The wand's own spell (AC's "endowment" icon, left of the first spell): gmSpellcastingUI + 0x620 the wielded
    // caster's id and + 0x624 its spell, both 0 without one (UpdateEndowmentIcon 0x004C6D10 keeps them). AC's
    // "first spell" key selects that slot while there is one (RecvNotice_FirstSpellSelection 0x004C8390: the
    // sub menu's + 0x18 set, no spell selected), and its cast key then uses the wand.
    private const int WandIdOffset = 0x620, WandSpellOffset = 0x624;
    /// <summary>What <see cref="RequestSelect"/> takes for the wand's own slot.</summary>
    public const uint WandSlot = uint.MaxValue;
    private static readonly byte?[] SetSelectedPattern =
    [
        0x56, 0x8B, 0xF1, 0x8B, 0x46, 0x04,
        0x8B, 0x88, 0x10, 0x06, 0x00, 0x00,   // mov ecx, [eax+0x610]
        0x57, 0x33, 0xFF, 0x85, 0xC9, 0x7E, null, 0x55,
        0x8B, 0x6C, 0x24, 0x10
    ];
    private static IntPtr _setSelected;

    // Moving a spell within a tab (2027-01-01: dragging on the Rynth spell bar), with AC's own routines on the
    // tab's SpellCastSubMenu, exactly what AC's bar runs when a spell is dragged on it:
    //   SpellCastSubMenu::RemoveFavorite(spell)        0x004C7000, ret 4: PlayerModule::RemoveSpellFavorite(spell, tab)
    //                                                  (0x005D5A60) and the server (Event_RemoveSpellFavorite 0x006A26B0)
    //   SpellCastSubMenu::AddFavorite(spell, index)    0x004C70B0, ret 8: PlayerModule::AddSpellFavorite(spell, index,
    //                                                  tab) (0x005D5460) and the server (Event_AddSpellFavorite 0x006A1D90)
    //   SpellCastSubMenu::UpdateFromPlayerModule()     0x004C7160: the tab's icons again from the list
    // The first two share their opening; each pattern carries its own tail (the pushes before the PlayerModule call).
    private const int RemoveFavoriteFallbackVa = 0x004C7000, AddFavoriteFallbackVa = 0x004C70B0, UpdateFromModuleFallbackVa = 0x004C7160;
    private static readonly byte?[] FavoriteOpening =
    [
        0x83, 0xEC, 0x14, 0x53, 0x55, 0x56, 0x57, 0x8D, 0x44, 0x24, 0x10, 0x50, 0x8B, 0xD9, 0x8D, 0x4C, 0x24, 0x18, 0x68,
        null, null, null, null, 0x33
    ];
    private static readonly byte?[] RemoveFavoriteTail =
    [
        0x8B, 0x74, 0x24, 0x1C, 0x3B, 0xF7, 0x74, 0x29, 0x3B, 0xEF, 0x7C, 0x1E, 0x8B, 0x4B, 0x14, 0x8B, 0x7C, 0x24, 0x28,
        0x51, 0x57, 0x8D, 0x4E, 0x04
    ];
    private static readonly byte?[] AddFavoriteTail =
    [
        0x8B, 0x74, 0x24, 0x1C, 0x3B, 0xF7, 0x74, 0x2F, 0x3B, 0xEF, 0x7C, 0x24, 0x8B, 0x4B, 0x14, 0x8B, 0x7C, 0x24, 0x2C,
        0x8B, 0x6C, 0x24, 0x28, 0x51, 0x57, 0x55, 0x8D, 0x4E, 0x04
    ];
    private static readonly byte?[] UpdateFromModulePattern =
    [
        0x81, 0xEC, 0x48, 0x01, 0x00, 0x00, 0x53, 0x55, 0x8B, 0xD9, 0x8B, 0x4B, 0x04, 0x56, 0x33, 0xED, 0x57,
        0x89, 0x5C, 0x24, 0x18, 0x89, 0x6B, 0x10
    ];
    private const int FavoriteTailOffset = 0x6A;
    private static IntPtr _removeFavorite, _addFavorite, _updateFromModule;

    /// <summary>The opening, a gap of any bytes, then the tail at <see cref="FavoriteTailOffset"/>.</summary>
    private static byte?[] FavoritePattern(byte?[] tail)
    {
        var p = new byte?[FavoriteTailOffset + tail.Length];
        Array.Copy(FavoriteOpening, p, FavoriteOpening.Length);
        Array.Copy(tail, 0, p, FavoriteTailOffset, tail.Length);
        return p;
    }

    /// <summary>The three routines were found: a spell can be moved within its tab.</summary>
    public static bool CanMove => _removeFavorite != IntPtr.Zero && _addFavorite != IntPtr.Zero && _updateFromModule != IntPtr.Zero;

    /// <summary>
    /// Moves <paramref name="spell"/> to place <paramref name="toIndex"/> (0-based) of <paramref name="tab"/>, as
    /// dragging it on AC's own bar does: AC's lists, the server and AC's bar all change. AC's main thread, in the
    /// world, with AC's spell bar found; false (and nothing done) otherwise. <paramref name="why"/> says why not.
    /// </summary>
    public static bool MoveNow(int tab, uint spell, int toIndex, out string why)
    {
        why = "";
        if (!CanMove) { why = "this client's spell bar routines weren't found"; return false; }
        if (spell == 0 || tab < 0 || tab >= SpellBarModel.TabCount) { why = "no such spell or tab"; return false; }
        if (!_ready || _logoffInProgress || !MainThreadGuard.IsOnMainThread()) { why = "AC's spell bar isn't ready"; return false; }
        uint[]? now = AcSpellFavorites.Tabs is { } tabs && tab < tabs.Length ? tabs[tab] : null;
        int from = now == null ? -1 : Array.IndexOf(now, spell);
        if (from < 0) { why = "that spell isn't on this tab"; return false; }
        toIndex = Math.Clamp(toIndex, 0, now!.Length - 1);
        if (toIndex == from) return true;
        for (int i = 0; i < Windows.Length; i++)
        {
            ref Window w = ref Windows[i];
            if (w.Instance == IntPtr.Zero || w.Spellcasting == IntPtr.Zero || !StillAlive(w)) continue;
            IntPtr menu = SubMenu(w.Spellcasting, tab);
            if (menu == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(menu, SubMenuStride)) break;
            IntPtr list = Marshal.ReadIntPtr(menu, 4);
            if (list == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(list, 0x614)) break;
            // The sub menu knows its own tab (+0x14): the one AC's routines will change. It must be ours.
            if (Marshal.ReadInt32(menu, 0x14) != tab) { why = "AC's spell bar tabs aren't where expected"; return false; }
            uint selected = unchecked((uint)Marshal.ReadInt32(menu, SubMenuSelectedOffset));
            byte wandFlag = Marshal.ReadByte(menu, SubMenuEndowmentOffset);
            try
            {
                ((delegate* unmanaged[Thiscall]<IntPtr, uint, void>)_removeFavorite)(menu, spell);
                ((delegate* unmanaged[Thiscall]<IntPtr, uint, int, void>)_addFavorite)(menu, spell, toIndex);
                ((delegate* unmanaged[Thiscall]<IntPtr, void>)_updateFromModule)(menu);
                // The selection as it was (the icons were rebuilt): the same spell, or the wand's slot.
                if (_setSelected != IntPtr.Zero && wandFlag == 0 && selected != 0)
                    ((delegate* unmanaged[Thiscall]<IntPtr, uint, void>)_setSelected)(menu, selected);
                RynthLog.Compat($"RetailSpellbarHooks: spell {spell} moved from place {from + 1} to {toIndex + 1} on tab {tab + 1}.");
            }
            catch (Exception ex)
            {
                RynthLog.Compat($"RetailSpellbarHooks: moving spell {spell} on tab {tab + 1} threw {ex.GetType().Name}: {ex.Message}");
                why = "AC's spell bar refused it";
                return false;
            }
            AcSpellFavorites.ReadNow();
            return true;
        }
        why = "AC's spell bar wasn't found";
        return false;
    }

    private const int CombatPanelWindowType = 0x10000054, SpellcastingType = 0x10000015;
    private const int TableOffset = 0x5FC, CountOffset = 0x604, CurrentOffset = 0x608, Stride = 12, MaxPanels = 64;
    private const int RegionFlagsOffset = 0xA4, RegionVisibleBit = 0x2;
    private const int ChildCountOffset = 0x120, ChildHeadOffset = 0x124;
    private const int MgrElements = 0x14, MgrElementCount = 0x1C, MaxRegistered = 200_000;
    // gmSpellcastingUI + 0x5FC: its tab group; that + 0x6D8: the open tab's element id.
    private const int SpellTabGroupOffset = 0x5FC, OpenTabIdOffset = 0x6D8;
    private const int MaxWindows = 2;

    private struct Window
    {
        public IntPtr Instance;
        public IntPtr Vtable;
        public IntPtr SpellEntry;      // the table entry that is (or holds) the gmSpellcastingUI
        public IntPtr Spellcasting;    // the gmSpellcastingUI itself
        public bool HiddenByUs;
    }

    // AC's main thread only (EndScene).
    private static readonly Window[] Windows = new Window[MaxWindows];
    private static IntPtr _setVisible;
    private static bool _ready;
    private static volatile bool _logoffInProgress;
    private static string _status = "Not initialized.";
    private static long _nextSearchMs;
    private static int _searchLogs, _hideLogs;

    public static bool IsReady => _ready;

    // ── The setting ───────────────────────────────────────────────────────────

    private static readonly object SettingSync = new();
    private static volatile bool _hide;
    private static bool _settingLoaded;
    private static DateTime _settingWriteUtc;
    private static long _nextSettingCheckMs;
    private static volatile bool _editing;

    private static string SettingPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RynthCore", "retail_ui.txt");
    private const string HideKey = "HideRetailSpellbar";

    /// <summary>
    /// The "Hide retail spell bar" option, for the whole PC (retail_ui.txt "HideRetailSpellbar=1"). Set from
    /// Settings > Interface or /rc ui retailspellbar. Any thread: a flag and the file; TickHide applies it.
    /// </summary>
    public static bool HideRetailSpellbar
    {
        get { EnsureSettingLoaded(); return _hide; }
        set
        {
            EnsureSettingLoaded();
            lock (SettingSync)
            {
                if (_hide == value) return;
                _hide = value;
                SaveSetting();
            }
            if (value) _editing = false;
            RynthLog.Compat($"RetailSpellbarHooks: Hide retail spell bar -> {value} (ready={_ready}, found={CountFound()}).");
        }
    }

    /// <summary>
    /// "Edit in AC's bar": AC's spell bar shows while this is on (this session only), so spells can be dragged
    /// onto it from the spellbook; off again, Hide retail spell bar hides it again. Any thread.
    /// </summary>
    public static bool EditingInAcBar
    {
        get => _editing;
        set
        {
            if (_editing == value) return;
            _editing = value;
            RynthLog.Compat($"RetailSpellbarHooks: edit in AC's bar -> {value}.");
        }
    }

    public static void EnsureSettingLoaded()
    {
        if (_settingLoaded) return;
        lock (SettingSync)
        {
            if (_settingLoaded) return;
            _settingLoaded = true;
            _hide = ReadSetting(out _settingWriteUtc);
        }
    }

    private static bool ReadSetting(out DateTime writeUtc)
    {
        writeUtc = DateTime.MinValue;
        bool hide = false;
        try
        {
            string path = SettingPath;
            if (!File.Exists(path)) return false;
            writeUtc = File.GetLastWriteTimeUtc(path);
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq <= 0 || !line[..eq].Trim().Equals(HideKey, StringComparison.OrdinalIgnoreCase)) continue;
                if (int.TryParse(line.AsSpan(eq + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                    hide = v != 0;
            }
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"RetailSpellbarHooks: could not read {SettingPath}: {ex.GetType().Name}: {ex.Message}");
        }
        return hide;
    }

    // The file is the PC's: another client's change applies here too (checked every 2 s, main thread).
    private static void FollowSettingFile()
    {
        long now = Environment.TickCount64;
        if (now < _nextSettingCheckMs) return;
        _nextSettingCheckMs = now + 2000;
        try
        {
            string path = SettingPath;
            DateTime w = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            if (w == _settingWriteUtc) return;
            bool hide = ReadSetting(out DateTime read);
            lock (SettingSync)
            {
                _settingWriteUtc = read;
                if (hide == _hide) return;
                _hide = hide;
            }
            RynthLog.Compat($"RetailSpellbarHooks: Hide retail spell bar -> {hide} (changed in another client).");
        }
        catch { }
    }

    // Caller holds SettingSync. Keeps every other line of the file (the toolbar's, the vitals').
    private static void SaveSetting()
    {
        try
        {
            string path = SettingPath;
            var lines = new List<string>();
            if (File.Exists(path))
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line[..eq].Trim().Equals(HideKey, StringComparison.OrdinalIgnoreCase)) continue;
                    if (line.Trim().Length > 0) lines.Add(line);
                }
            }
            lines.Add($"{HideKey}={(_hide ? 1 : 0)}");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AtomicFile.WriteAllLines(path, lines);
            _settingWriteUtc = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception ex)
        {
            RynthLog.Compat($"RetailSpellbarHooks: could not save {SettingPath}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ── What this process hid, across engine generations ─────────────────────

    private const string HiddenEnv = "RYNTHCORE_RETAIL_SPELLBAR_HIDDEN";
    private static bool _earlierChecked;

    private static List<IntPtr> HiddenBefore()
    {
        var list = new List<IntPtr>();
        string? v = Environment.GetEnvironmentVariable(HiddenEnv);
        if (string.IsNullOrEmpty(v)) return list;
        foreach (string part in v.Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int a) && a != 0) list.Add(new IntPtr(a));
        return list;
    }

    private static void NoteHidden(IntPtr inst, bool hidden)
    {
        List<IntPtr> list = HiddenBefore();
        bool changed = hidden ? !list.Contains(inst) : list.Remove(inst);
        if (!changed) return;
        if (hidden) list.Add(inst);
        Environment.SetEnvironmentVariable(HiddenEnv, list.Count == 0 ? null
            : string.Join(",", list.ConvertAll(p => p.ToInt32().ToString("X8", CultureInfo.InvariantCulture))));
    }

    // ── Install ───────────────────────────────────────────────────────────────

    /// <summary>Resolves UIElement::SetVisible (pattern only). No hooks. Engine init.</summary>
    public static void Initialize()
    {
        EnsureSettingLoaded();
        if (_ready) return;
        if (!AcClientModule.TryReadTextSection(out AcClientTextSection text))
        {
            _status = "acclient.exe not available.";
            return;
        }
        var r = HookResolver.Resolve(text, "RetailSpellbarHooks.UIElement::SetVisible", UIElementSetVisiblePattern, UIElementSetVisibleFallbackVa);
        if (!r.Success || r.Source != HookResolver.ResolveSource.PatternScan)
        {
            _status = $"UIElement::SetVisible not found by pattern ({r.Detail}).";
            RynthLog.Compat("RetailSpellbarHooks: " + _status);
            return;
        }
        _setVisible = r.Address;
        _openTab = ResolveOptional(text, "UIElement_Panel::OpenTab", OpenTabPattern, OpenTabFallbackVa);
        _updateEndowment = ResolveOptional(text, "gmSpellcastingUI::UpdateEndowmentIcon", EndowmentPattern, EndowmentFallbackVa);
        _updateCastTooltip = ResolveOptional(text, "gmSpellcastingUI::UpdateCastButtonTooltip", CastTooltipPattern, CastTooltipFallbackVa);
        _setSelected = ResolveOptional(text, "SpellCastSubMenu::SetSelected", SetSelectedPattern, SetSelectedFallbackVa);
        _removeFavorite = ResolveOptional(text, "SpellCastSubMenu::RemoveFavorite", FavoritePattern(RemoveFavoriteTail), RemoveFavoriteFallbackVa);
        _addFavorite = ResolveOptional(text, "SpellCastSubMenu::AddFavorite", FavoritePattern(AddFavoriteTail), AddFavoriteFallbackVa);
        _updateFromModule = ResolveOptional(text, "SpellCastSubMenu::UpdateFromPlayerModule", UpdateFromModulePattern, UpdateFromModuleFallbackVa);
        _ready = true;
        _status = $"ready (SetVisible @ 0x{r.Address.ToInt32():X8}).";
        RynthLog.Compat($"RetailSpellbarHooks: {_status} Hide retail spell bar={_hide}.");
    }

    /// <summary>A function found by its pattern alone (a fallback address isn't trusted), else zero.</summary>
    private static IntPtr ResolveOptional(AcClientTextSection text, string name, byte?[] pattern, int fallbackVa)
    {
        var r = HookResolver.Resolve(text, "RetailSpellbarHooks." + name, pattern, fallbackVa);
        if (r.Success && r.Source == HookResolver.ResolveSource.PatternScan) return r.Address;
        RynthLog.Compat($"RetailSpellbarHooks: {name} not found by pattern ({r.Detail}); the Rynth spell bar can't open AC's tabs.");
        return IntPtr.Zero;
    }

    // ── Per frame (EndSceneHook, AC's main thread) ────────────────────────────

    // AC's open spell tab (0-based), -1 unknown. Written here, read by the Rynth spell bar.
    private static volatile int _acTab = -1;
    private static long _tabWantedUntilMs;

    /// <summary>AC's open spell bar tab (0-based; its number keys cast from it), or -1 when it isn't known.</summary>
    public static int AcOpenTab => _acTab;

    // The spell selected in AC's open tab (0 none or unknown). Written in TickHide, read by the Rynth spell bar.
    private static volatile uint _acSelected;
    /// <summary>The spell AC's bar has selected in its open tab (its "cast the current spell" key casts it), or 0.</summary>
    public static uint AcSelectedSpell => _acSelected;
    // The wielded caster with a spell of its own, and that spell (0 none); whether its slot is the one selected.
    private static volatile uint _acWandId, _acWandSpell;
    private static volatile bool _acWandSelected;
    /// <summary>The wielded wand that has a spell of its own (AC's bar shows it left of the first spell), or 0.</summary>
    public static uint AcWandId => _acWandId;
    /// <summary>That wand's spell, or 0.</summary>
    public static uint AcWandSpell => _acWandSpell;
    /// <summary>The wand's slot is the one selected in AC's open tab (its cast key uses the wand).</summary>
    public static bool AcWandSelected => _acWandSelected;

    /// <summary>
    /// The Rynth spell bar's "first spell skips the wand's spell" choice: while on, the wand's slot is never left
    /// selected; AC's first-spell key (and next from the last spell, previous from the first) lands on the tab's
    /// first spell instead. Applied each frame the Rynth spell bar is open.
    /// </summary>
    public static volatile bool SkipWandSlot;

    /// <summary>The wand's slot is selected and is to be skipped: select the tab's first spell. AC's main thread.</summary>
    private static void SkipWand(IntPtr spellUi, int tab)
    {
        uint[] spells = SpellBarModel.Spells(AcSpellFavorites.Tabs, tab);
        if (spells.Length == 0 || spells[0] == 0) return;   // an empty tab: the wand's slot is all there is
        SelectInAc(spellUi, tab, spells[0]);
    }

    private static void ReadWand(IntPtr spellUi, int tab, out uint id, out uint spell, out bool selected)
    {
        id = spell = 0; selected = false;
        if (!ClientObjectHooks.IsReadableSpan(spellUi, WandSpellOffset + 4)) return;
        id = unchecked((uint)Marshal.ReadInt32(spellUi, WandIdOffset));
        spell = unchecked((uint)Marshal.ReadInt32(spellUi, WandSpellOffset));
        if (id == 0 || spell == 0) { id = spell = 0; return; }
        IntPtr menu = SubMenu(spellUi, tab);
        selected = menu != IntPtr.Zero && ClientObjectHooks.IsReadableSpan(menu, SubMenuStride) && Marshal.ReadByte(menu, SubMenuEndowmentOffset) != 0;
    }

    /// <summary>The Rynth spell bar can select a spell in AC's bar (the routine was found).</summary>
    public static bool CanSelect => _setSelected != IntPtr.Zero;

    // A spell the Rynth spell bar asked AC's bar to select in its open tab (0 none), and until when to keep trying.
    private static volatile uint _selectSpell;
    private static long _selectUntilMs;

    /// <summary>
    /// A click on the Rynth spell bar: select <paramref name="spell"/> in AC's open tab, as AC's own next / previous
    /// spell keys do, so its cast key casts it. Done on AC's main thread at the next frame (within 2 s). Any thread.
    /// </summary>
    public static void RequestSelect(uint spell)
    {
        if (spell == 0 || _setSelected == IntPtr.Zero) return;
        _selectUntilMs = Environment.TickCount64 + 2000;
        _selectSpell = spell;
        WantAcTab();
    }

    /// <summary>
    /// Selects <paramref name="spell"/> in AC's open tab right now when called on AC's main thread with AC's bar
    /// found (the Rynth spell bar draws there), so the square moves in the same frame as the click; otherwise it is
    /// asked for (<see cref="RequestSelect"/>) and done at the next frame.
    /// </summary>
    public static void SelectNowOrRequest(uint spell)
    {
        if (spell == 0 || _setSelected == IntPtr.Zero) return;
        if (_ready && !_logoffInProgress && _requestTab < 0 && MainThreadGuard.IsOnMainThread())
        {
            for (int i = 0; i < Windows.Length; i++)
            {
                ref Window w = ref Windows[i];
                if (w.Instance == IntPtr.Zero || w.Spellcasting == IntPtr.Zero || !StillAlive(w)) continue;
                int tab = ReadAcTab(w.Spellcasting);
                if (tab < 0) break;
                SelectInAc(w.Spellcasting, tab, spell);
                _acSelected = ReadAcSelected(w.Spellcasting, tab);
                ReadWand(w.Spellcasting, tab, out uint wid, out uint wsp, out bool wsel);
                _acWandId = wid; _acWandSpell = wsp; _acWandSelected = wsel;
                _selectSpell = 0;
                return;
            }
        }
        RequestSelect(spell);
    }

    private static IntPtr SubMenu(IntPtr spellUi, int tab) =>
        tab < 0 || tab >= SpellBarModel.TabCount ? IntPtr.Zero : IntPtr.Add(spellUi, SubMenuOffset + tab * SubMenuStride);

    /// <summary>The spell selected in <paramref name="tab"/> of AC's bar; 0 when none is, or the wand's own spell is.</summary>
    private static uint ReadAcSelected(IntPtr spellUi, int tab)
    {
        IntPtr menu = SubMenu(spellUi, tab);
        if (menu == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(menu, SubMenuStride)) return 0;
        if (Marshal.ReadByte(menu, SubMenuEndowmentOffset) != 0) return 0;
        return unchecked((uint)Marshal.ReadInt32(menu, SubMenuSelectedOffset));
    }

    /// <summary>Selects <paramref name="spell"/> in <paramref name="tab"/> of AC's bar. AC's main thread.</summary>
    private static void SelectInAc(IntPtr spellUi, int tab, uint spell)
    {
        IntPtr menu = SubMenu(spellUi, tab);
        if (_setSelected == IntPtr.Zero || menu == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(menu, SubMenuStride)) return;
        // SetSelected walks the tab's item list (the sub menu's + 4): it must be there.
        IntPtr list = Marshal.ReadIntPtr(menu, 4);
        if (list == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(list, 0x614)) return;
        try
        {
            // The wand's slot, as AC's own first-spell key picks it: the flag, then no spell selected.
            if (spell == WandSlot)
            {
                if (unchecked((uint)Marshal.ReadInt32(spellUi, WandIdOffset)) == 0) return;
                Marshal.WriteByte(menu, SubMenuEndowmentOffset, 1);
                spell = 0;
            }
            ((delegate* unmanaged[Thiscall]<IntPtr, uint, void>)_setSelected)(menu, spell);
            if (_updateEndowment != IntPtr.Zero) ((delegate* unmanaged[Thiscall]<IntPtr, void>)_updateEndowment)(spellUi);
            if (_updateCastTooltip != IntPtr.Zero) ((delegate* unmanaged[Thiscall]<IntPtr, void>)_updateCastTooltip)(spellUi);
        }
        catch (Exception ex)
        {
            if (++_openLogs <= 8) RynthLog.Compat($"RetailSpellbarHooks: selecting spell {spell} in AC's bar threw {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The Rynth spell bar is open: keep finding AC's bar for its open tab. Any thread.</summary>
    public static void WantAcTab() => _tabWantedUntilMs = Environment.TickCount64 + 2000;

    // A tab the Rynth spell bar asked AC's bar to open (0-based, -1 none), and until when to keep trying.
    private static volatile int _requestTab = -1;
    private static long _requestUntilMs;
    private static int _openLogs;

    /// <summary>
    /// The Rynth spell bar picked <paramref name="tab"/> (0-based): open the same tab on AC's own spell bar, so
    /// its number keys cast from it. Done on AC's main thread at the next frame AC's bar is found (within 5 s).
    /// Any thread.
    /// </summary>
    public static void RequestAcTab(int tab)
    {
        if (SpellBarModel.TabButtonId(tab) == 0) return;
        _requestUntilMs = Environment.TickCount64 + 5000;
        _requestTab = tab;
        WantAcTab();
    }

    /// <summary>A tab is asked for and not open in AC's bar yet.</summary>
    public static bool AcTabRequestPending => _requestTab >= 0;

    /// <summary>Opens <paramref name="tab"/> in AC's bar as its own tab keys do. AC's main thread. True when it is open after.</summary>
    private static bool OpenAcTab(IntPtr spellUi, int tab)
    {
        if (_openTab == IntPtr.Zero) return false;
        uint id = SpellBarModel.TabButtonId(tab);
        if (id == 0 || !ClientObjectHooks.IsReadableSpan(spellUi, SpellTabGroupOffset + 4)) return false;
        IntPtr group = Marshal.ReadIntPtr(spellUi, SpellTabGroupOffset);
        if (group == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(group, OpenTabIdOffset + 8)) return false;
        try
        {
            ((delegate* unmanaged[Thiscall]<IntPtr, uint, byte>)_openTab)(group, id);
            if (_updateEndowment != IntPtr.Zero) ((delegate* unmanaged[Thiscall]<IntPtr, void>)_updateEndowment)(spellUi);
            if (_updateCastTooltip != IntPtr.Zero) ((delegate* unmanaged[Thiscall]<IntPtr, void>)_updateCastTooltip)(spellUi);
        }
        catch (Exception ex)
        {
            if (++_openLogs <= 8) RynthLog.Compat($"RetailSpellbarHooks: opening AC's tab {tab + 1} threw {ex.GetType().Name}: {ex.Message}");
            return false;
        }
        return ReadAcTab(spellUi) == tab;
    }

    public static void TickHide()
    {
        if (!_ready || _logoffInProgress) return;
        if (!LoginLifecycleHooks.HasObservedLoginComplete) return;
        if (!MainThreadGuard.IsOnMainThread()) return;

        FollowSettingFile();
        bool want = _hide && !_editing;
        long now = Environment.TickCount64;
        if (_requestTab >= 0 && now > _requestUntilMs)
        {
            if (++_openLogs <= 8) RynthLog.Compat($"RetailSpellbarHooks: couldn't open AC's spell tab {_requestTab + 1} within 5 s (AC's bar not found).");
            _requestTab = -1;
        }
        if (_selectSpell != 0 && now > _selectUntilMs) _selectSpell = 0;
        bool tabWanted = now < _tabWantedUntilMs || _requestTab >= 0 || _selectSpell != 0;
        bool anyHidden = AnyHiddenByUs();
        if (!_earlierChecked && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(HiddenEnv))) _earlierChecked = true;
        bool earlier = !_earlierChecked;
        if (!want && !anyHidden && !tabWanted && !earlier) return;

        if (now >= _nextSearchMs)
        {
            _nextSearchMs = now + (CountFound() == 0 ? 2000 : 20000);
            try { Find(); }
            catch (Exception ex) { if (++_searchLogs <= 8) RynthLog.Compat($"RetailSpellbarHooks: search threw {ex.GetType().Name}: {ex.Message}"); }
        }
        if (earlier && CountFound() > 0)
        {
            _earlierChecked = true;
            AdoptEarlier();
        }

        int tab = -1;
        uint selected = 0, wandId = 0, wandSpell = 0;
        bool wandSelected = false;
        for (int i = 0; i < Windows.Length; i++)
        {
            ref Window w = ref Windows[i];
            if (w.Instance == IntPtr.Zero) continue;
            if (!StillAlive(w))
            {
                RynthLog.Compat($"RetailSpellbarHooks: combat panel window 0x{w.Instance.ToInt32():X8} is gone (freed); dropped.");
                w = default;
                continue;
            }
            if (tab < 0 && w.Spellcasting != IntPtr.Zero)
            {
                tab = ReadAcTab(w.Spellcasting);
                int asked = _requestTab;
                if (asked >= 0 && tab >= 0)
                {
                    if (tab != asked)
                    {
                        bool ok = OpenAcTab(w.Spellcasting, asked);
                        tab = ReadAcTab(w.Spellcasting);
                        if (++_openLogs <= 20)
                            RynthLog.Compat("RetailSpellbarHooks: opened AC's spell tab " + (asked + 1) + " for the Rynth spell bar ("
                                + (ok ? "done" : "AC's open tab is " + (tab + 1)) + ").");
                    }
                    _requestTab = -1;
                }
                if (tab >= 0)
                {
                    uint pick = _selectSpell;
                    if (pick != 0 && _requestTab < 0) { SelectInAc(w.Spellcasting, tab, pick); _selectSpell = 0; }
                    selected = ReadAcSelected(w.Spellcasting, tab);
                    ReadWand(w.Spellcasting, tab, out wandId, out wandSpell, out wandSelected);
                    if (wandSelected && SkipWandSlot)
                    {
                        SkipWand(w.Spellcasting, tab);
                        selected = ReadAcSelected(w.Spellcasting, tab);
                        ReadWand(w.Spellcasting, tab, out wandId, out wandSpell, out wandSelected);
                    }
                }
            }

            IntPtr current = Marshal.ReadIntPtr(w.Instance, CurrentOffset);
            bool currentShown = current != IntPtr.Zero && IsOwnVisible(current);
            bool visible = IsOwnVisible(w.Instance);
            SpellbarStep step = SpellbarHidePolicy.Decide(want, visible, w.SpellEntry != IntPtr.Zero && current == w.SpellEntry,
                currentShown, w.HiddenByUs);
            switch (step)
            {
                case SpellbarStep.Hide:
                    SetVisible(w.Instance, false);
                    if (!w.HiddenByUs && ++_hideLogs <= 8)
                        RynthLog.Compat($"RetailSpellbarHooks: hid AC's spell bar (window 0x{w.Instance.ToInt32():X8}, now visible={IsOwnVisible(w.Instance)}).");
                    w.HiddenByUs = true;
                    NoteHidden(w.Instance, true);
                    break;
                case SpellbarStep.Show:
                    SetVisible(w.Instance, true);
                    RynthLog.Compat($"RetailSpellbarHooks: showed AC's combat panel window 0x{w.Instance.ToInt32():X8} again (visible={IsOwnVisible(w.Instance)}).");
                    w.HiddenByUs = false;
                    NoteHidden(w.Instance, false);
                    break;
                case SpellbarStep.Forget:
                    w.HiddenByUs = false;
                    NoteHidden(w.Instance, false);
                    break;
            }
        }
        _acTab = tab;
        _acSelected = selected;
        _acWandId = wandId; _acWandSpell = wandSpell; _acWandSelected = wandSelected;
    }

    /// <summary>
    /// A new generation: a window an earlier one hid (its address noted in the environment) is this
    /// generation's to show again when the option is off (TickHide's policy then does it).
    /// </summary>
    private static void AdoptEarlier()
    {
        List<IntPtr> before = HiddenBefore();
        if (before.Count == 0) return;
        for (int i = 0; i < Windows.Length; i++)
            if (Windows[i].Instance != IntPtr.Zero && before.Contains(Windows[i].Instance))
                Windows[i].HiddenByUs = true;
        RynthLog.Compat($"RetailSpellbarHooks: {before.Count} window(s) hidden by an earlier generation noted.");
    }

    private static int ReadAcTab(IntPtr spellUi)
    {
        if (!ClientObjectHooks.IsReadableSpan(spellUi, SpellTabGroupOffset + 4)) return -1;
        IntPtr group = Marshal.ReadIntPtr(spellUi, SpellTabGroupOffset);
        if (group == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(group, OpenTabIdOffset + 4)) return -1;
        return SpellBarModel.AcTabFromElementId(unchecked((uint)Marshal.ReadInt32(group, OpenTabIdOffset)));
    }

    private static void SetVisible(IntPtr inst, bool visible)
    {
        try { ((delegate* unmanaged[Thiscall]<IntPtr, int, void>)_setVisible)(inst, visible ? 1 : 0); }
        catch { /* best-effort */ }
    }

    private static bool IsOwnVisible(IntPtr e) =>
        ClientObjectHooks.IsReadableSpan(e, RegionFlagsOffset + 4) && (Marshal.ReadInt32(e, RegionFlagsOffset) & RegionVisibleBit) != 0;

    private static bool StillAlive(in Window w) =>
        w.Instance != IntPtr.Zero && ClientObjectHooks.IsReadableSpan(w.Instance, CurrentOffset + 4)
        && Marshal.ReadIntPtr(w.Instance) == w.Vtable
        && RetailToolbarHooks.TypeOf(w.Instance) == CombatPanelWindowType;

    private static bool AnyHiddenByUs()
    {
        for (int i = 0; i < Windows.Length; i++)
            if (Windows[i].Instance != IntPtr.Zero && Windows[i].HiddenByUs) return true;
        return false;
    }

    private static int CountFound()
    {
        int n = 0;
        for (int i = 0; i < Windows.Length; i++)
            if (Windows[i].Instance != IntPtr.Zero) n++;
        return n;
    }

    // ── Finding the window (memory reads only) ────────────────────────────────

    private static void Find()
    {
        using var probe = MemoryProbe.BeginWalk();
        IntPtr mgr = UiElementHooks.Manager;
        if (mgr == IntPtr.Zero || !ClientObjectHooks.IsReadableSpan(mgr, MgrElementCount + 4)) return;
        int count = Marshal.ReadInt32(mgr, MgrElementCount);
        IntPtr arr = Marshal.ReadIntPtr(mgr, MgrElements);
        if (count <= 0 || count > MaxRegistered || !ClientObjectHooks.IsReadableSpan(arr, count * IntPtr.Size)) return;
        int before = CountFound(), windows = 0;
        for (int i = 0; i < count; i++)
        {
            IntPtr e = Marshal.ReadIntPtr(arr, i * IntPtr.Size);
            if (e == IntPtr.Zero || RetailToolbarHooks.TypeOf(e) != CombatPanelWindowType) continue;
            windows++;
            Adopt(e);
        }
        if (++_searchLogs <= 4 || CountFound() != before)
            RynthLog.Compat($"RetailSpellbarHooks: search: {count} UI element(s), {windows} combat panel window(s), {CountFound()} held" +
                            $"{(CountFound() > 0 && Windows[0].SpellEntry == IntPtr.Zero ? " (no spellcasting panel in it yet)" : "")}.");
    }

    /// <summary>Keeps a combat panel window (once) and finds its spellcasting panel in its table.</summary>
    private static void Adopt(IntPtr window)
    {
        int free = -1;
        for (int i = 0; i < Windows.Length; i++)
        {
            if (Windows[i].Instance == window)
            {
                if (Windows[i].SpellEntry == IntPtr.Zero) FindSpellEntry(ref Windows[i]);
                return;
            }
            if (free < 0 && (Windows[i].Instance == IntPtr.Zero || !StillAlive(Windows[i]))) free = i;
        }
        if (free < 0) return;
        Windows[free] = new Window { Instance = window, Vtable = Marshal.ReadIntPtr(window) };
        FindSpellEntry(ref Windows[free]);
        RynthLog.Compat($"RetailSpellbarHooks: combat panel window 0x{window.ToInt32():X8} (visible={IsOwnVisible(window)}), " +
                        $"spellcasting panel {(Windows[free].SpellEntry == IntPtr.Zero ? "not found" : $"0x{Windows[free].SpellEntry.ToInt32():X8}")}.");
    }

    private static void FindSpellEntry(ref Window w)
    {
        if (!ClientObjectHooks.IsReadableSpan(w.Instance, CurrentOffset + 4)) return;
        int n = Marshal.ReadInt32(w.Instance, CountOffset);
        IntPtr table = Marshal.ReadIntPtr(w.Instance, TableOffset);
        if (n <= 0 || n > MaxPanels || !ClientObjectHooks.IsReadableSpan(table, n * Stride)) return;
        for (int i = 0; i < n; i++)
        {
            IntPtr entry = Marshal.ReadIntPtr(table, i * Stride);
            if (entry == IntPtr.Zero) continue;
            int budget = 400;
            IntPtr spell = FindSpellcasting(entry, 0, ref budget);
            if (spell == IntPtr.Zero) continue;
            w.SpellEntry = entry;
            w.Spellcasting = spell;
            return;
        }
    }

    /// <summary>The gmSpellcastingUI that <paramref name="e"/> is or holds (3 levels down at most), or zero.</summary>
    private static IntPtr FindSpellcasting(IntPtr e, int depth, ref int budget)
    {
        if (--budget <= 0 || !ClientObjectHooks.IsReadableSpan(e, ChildHeadOffset + 4)) return IntPtr.Zero;
        if (RetailToolbarHooks.TypeOf(e) == SpellcastingType) return e;
        if (depth >= 3 || Marshal.ReadInt32(e, ChildCountOffset) <= 0) return IntPtr.Zero;
        IntPtr head = Marshal.ReadIntPtr(e, ChildHeadOffset);
        IntPtr node = head == IntPtr.Zero ? IntPtr.Zero : head - 8;
        for (int k = 0; node != IntPtr.Zero && k < 64 && budget > 0; k++)
        {
            if (!ClientObjectHooks.IsReadableSpan(node, 0x14)) break;
            IntPtr child = Marshal.ReadIntPtr(node, 0x10);
            if (child != IntPtr.Zero)
            {
                IntPtr found = FindSpellcasting(child, depth + 1, ref budget);
                if (found != IntPtr.Zero) return found;
            }
            IntPtr next = Marshal.ReadIntPtr(node, 8);
            node = next == IntPtr.Zero ? IntPtr.Zero : next - 8;
        }
        return IntPtr.Zero;
    }

    // ── Describe, logout ──────────────────────────────────────────────────────

    /// <summary>One line for /rc ui retailspellbar.</summary>
    public static string Describe()
    {
        int hidden = 0, withBar = 0;
        for (int i = 0; i < Windows.Length; i++)
        {
            if (Windows[i].Instance == IntPtr.Zero) continue;
            if (Windows[i].HiddenByUs) hidden++;
            if (Windows[i].SpellEntry != IntPtr.Zero) withBar++;
        }
        string state = !_ready
            ? $"not available ({_status})"
            : CountFound() == 0
                ? "AC's spell bar isn't found yet (it is looked for every 2 s while this is on)"
                : withBar == 0
                    ? "AC's combat panel window is found, but not the spell bar in it yet"
                    : hidden > 0 ? "AC's spell bar is found and hidden now" : "AC's spell bar is found (it hides while AC shows it, in magic mode)";
        string editing = _editing ? " Edit in AC's bar is on: AC's bar shows until you press the pencil again." : "";
        return $"Hide retail spell bar is {(HideRetailSpellbar ? "ON" : "OFF")} - {state}.{editing} AC's spell keys keep working.";
    }

    /// <summary>A logoff was requested (LogoffOriginProbe): drop the window now, before AC frees it.</summary>
    public static void OnLogoffRequested()
    {
        _logoffInProgress = true;
        Array.Clear(Windows);
        _acTab = -1;
        // AC frees the window now; the next login's is a new one, shown or hidden by the option then.
        Environment.SetEnvironmentVariable(HiddenEnv, null);
    }

    /// <summary>The logout completed: the next login builds a new one.</summary>
    public static void ResetCachedInstance()
    {
        Array.Clear(Windows);
        _logoffInProgress = false;
        _nextSearchMs = 0;
        _acTab = -1;
        _editing = false;
    }
}
