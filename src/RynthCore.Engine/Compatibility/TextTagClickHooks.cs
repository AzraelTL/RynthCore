// ============================================================================
//  RynthCore.Engine - Compatibility/TextTagClickHooks.cs
//  A click on a <Tell:IIDString:id:name> link in the game's chat box.
//
//  TextTag_IIDString::HandleClick (0x00478C40) calls
//  ECM_UI::SendNotice_TextTag_IIDStringClick(tag, id, name) (0x00693710, cdecl,
//  its only caller), which hands the click to every notice handler; the chat
//  UI's handler starts a /tell to the name. The detour sits on SendNotice: a
//  click whose id is GameChatLinks.LinkId is one of the coordinate links the
//  engine drew (UI/Data/GameChatLinks.cs), so it points RynthNav's arrow there
//  (Ctrl+click walks there) and the game never hears of it. Every other click
//  goes on to the game untouched.
//
//  Found by pattern, never a guessed address: the fallback VA is only used if
//  the bytes there look like a function. Not installed = no links are drawn
//  (ChatCallbackHooks asks IsInstalled first), so a link can never start a tell
//  to "86.3S, 78.0W".
// ============================================================================

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RynthCore.Engine.Hooking;
using RynthCore.Engine.ImGuiBackend;
using RynthCore.Engine.UI.Data;

namespace RynthCore.Engine.Compatibility;

internal static class TextTagClickHooks
{
    private const int SendNoticeIidStringClickVa = 0x00693710;

    // call <rel32>; mov edx,[eax]; push 0x000186B2 (the notice's id); mov ecx,eax; call [edx+10h].
    // Verified unique in the retail client's .text and lands at 0x00693710 (2026-12-26).
    private static readonly byte?[] SendNoticeIidStringClickPattern =
    [
        0xE8, null, null, null, null, 0x8B, 0x10, 0x68, 0xB2, 0x86, 0x01, 0x00, 0x8B, 0xC8, 0xFF, 0x52, 0x10
    ];

    private const int VkControl = 0x11;
    private const int MaxNameChars = 256;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    private static IntPtr _targetAddress;
    private static IntPtr _originalPtr;
    private static string _statusMessage = "Not probed yet.";
    private static int _clickLogCount;

    public static bool IsInstalled { get; private set; }
    public static string StatusMessage => _statusMessage;

    public static void Initialize()
    {
        if (IsInstalled)
            return;

        if (!AcClientModule.TryReadTextSection(out AcClientTextSection textSection))
        {
            _statusMessage = "acclient.exe not available.";
            return;
        }

        HookResolver.ResolveResult resolved = HookResolver.Resolve(
            textSection, "TextTagClick.SendNotice_TextTag_IIDStringClick", SendNoticeIidStringClickPattern, SendNoticeIidStringClickVa);
        // By pattern only: a link drawn over a wrong hook would start a tell on every click.
        if (!resolved.Success || resolved.Source != HookResolver.ResolveSource.PatternScan)
        {
            _statusMessage = $"ECM_UI::SendNotice_TextTag_IIDStringClick not found by pattern (VA 0x{SendNoticeIidStringClickVa:X8}).";
            RynthLog.Compat($"Compat: chat link click hook not installed - {_statusMessage} Coordinates in the game's chat stay plain text.");
            return;
        }

        try
        {
            unsafe
            {
                _targetAddress = resolved.Address;
                delegate* unmanaged[Cdecl]<uint, uint, IntPtr, byte> pDetour = &SendNoticeDetour;
                MinHook.Hook(_targetAddress, (IntPtr)pDetour, out _originalPtr);
            }
            IsInstalled = _originalPtr != IntPtr.Zero;
            _statusMessage = IsInstalled
                ? $"Hooked ECM_UI::SendNotice_TextTag_IIDStringClick @ 0x{_targetAddress.ToInt32():X8}."
                : "hook returned no trampoline.";
            RynthLog.Info($"Compat: chat link click hook - {_statusMessage}");
        }
        catch (Exception ex)
        {
            _statusMessage = ex.Message;
            RynthLog.Compat($"Compat: chat link click hook failed - {ex.Message}");
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static unsafe byte SendNoticeDetour(uint tag, uint id, IntPtr name)
    {
        var pOriginal = (delegate* unmanaged[Cdecl]<uint, uint, IntPtr, byte>)_originalPtr;
        try
        {
            if (id == GameChatLinks.LinkId && GameChatLinks.TryReadClick(id, ReadName(name), out ChatCoord coord))
            {
                OnCoordClicked(coord);
                return 1;   // what the game's own SendNotice returns; nothing else hears this click
            }
        }
        catch (Exception ex)
        {
            try { RynthLog.Compat($"Compat: chat link click - {ex.GetType().Name}: {ex.Message}"); } catch { }
            // One of ours that we could not act on: still not a tell to a pair of coordinates.
            if (id == GameChatLinks.LinkId) return 1;
        }
        return pOriginal(tag, id, name);
    }

    /// <summary>The PStringBase&lt;wchar_t&gt; the tag hands over: one pointer to its characters, the count (with the NUL) just before them.</summary>
    private static unsafe string? ReadName(IntPtr pString)
    {
        if (pString == IntPtr.Zero) return null;
        IntPtr chars = *(IntPtr*)pString;
        if (chars == IntPtr.Zero) return null;
        int count = *(int*)((byte*)chars - 4) - 1;
        if (count <= 0 || count > MaxNameChars) return null;
        return Marshal.PtrToStringUni(chars, count);
    }

    /// <summary>The same as a click on a coordinate link in RynthCore's chat window (ChatView.ClickLink).</summary>
    private static void OnCoordClicked(ChatCoord c)
    {
        if (System.Threading.Interlocked.Increment(ref _clickLogCount) <= 5)
            RynthLog.Compat($"Compat: chat link clicked (#{_clickLogCount}) - {c.Text}");

        if (!ImGuiPanelHost.HasFace(ImGuiBackend.Panels.RynthNavFace.Title))
        {
            ClientHelperHooks.WriteToChat($"[RynthCore] {c.Text}: RynthNav isn't loaded, so there is no arrow to point.", 1);
            return;
        }
        if (GetKeyState(VkControl) < 0)
        {
            RynthNavCommands.Go(c.Text, c.Ns, c.Ew);
        }
        else
        {
            ArrowTarget.NoteChat(c.Ns, c.Ew);   // the arrow window says "Chat coords"
            RynthNavCommands.Arrow(c.Text, c.Ns, c.Ew);
        }
    }
}
