// ============================================================================
//  RynthCore.Engine - UI/Data/GameChatLinks.cs
//  Map coordinates in the GAME's own chat box as clickable links (GoArrow's
//  chat links: Digero 2006, Virindi 2011, MIT).
//
//  AC draws <Tell:IIDString:id:name>text<\Tell> in a chat line as a link, and a
//  click on it starts a /tell to "name" (that is how a player's name in chat is
//  clickable). Rewrite wraps each coordinate pair in that markup with our own
//  id in place of a player's, and the coordinates as the name:
//
//      ... your corpse was located at (86.3S, 78.0W).
//      ... your corpse was located at (<Tell:IIDString:427001:86.3S, 78.0W>86.3S, 78.0W<\Tell>).
//
//  Compatibility/TextTagClickHooks.cs sees the click before the game's chat
//  does, recognises the id, and points RynthNav's arrow there instead of
//  starting a tell. Only the copy handed to the game's AddTextToScroll is
//  rewritten: plugins and RynthCore's own chat window get the line as it came.
//
//  No engine dependencies besides ChatCoords: tools/GameChatLinkTests compiles
//  this file.
// ============================================================================

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace RynthCore.Engine.UI.Data;

internal static class GameChatLinks
{
    /// <summary>
    /// The id in our links. A player's id is 0x50000000 and up and the game writes 0 for names it
    /// has no id for, so no real name link carries this; GoArrow under Decal uses 110011.
    /// </summary>
    public const uint LinkId = 427001;

    private const string TagOpen = "<Tell:IIDString:";
    private const string TagClose = "<\\Tell>";

    // AddTextToScroll's own lines are short; a longer one (a data reply) is left alone.
    private const int MaxLineChars = 2000;

    /// <summary>
    /// <paramref name="text"/> with every coordinate pair wrapped in link markup, or null when
    /// there is nothing to change (no coordinates, or they sit inside markup already).
    /// </summary>
    public static string? Rewrite(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLineChars || !ChatCoords.MayHaveCoords(text)) return null;
        List<ChatCoord> coords = ChatCoords.Find(text);
        if (coords.Count == 0) return null;

        StringBuilder? sb = null;
        int at = 0;
        foreach (ChatCoord c in coords)
        {
            if (c.Start < at || InsideMarkup(text, c.Start)) continue;
            sb ??= new StringBuilder(text.Length + coords.Count * 56);
            sb.Append(text, at, c.Start - at);
            sb.Append(TagOpen).Append(LinkId.ToString(CultureInfo.InvariantCulture)).Append(':').Append(c.Text).Append('>');
            sb.Append(text, c.Start, c.Length);
            sb.Append(TagClose);
            at = c.Start + c.Length;
        }
        if (sb == null) return null;
        sb.Append(text, at, text.Length - at);
        return sb.ToString();
    }

    /// <summary>
    /// True when <paramref name="index"/> is inside a tag ("&lt;...&gt;") or between a Tell tag and
    /// its end: a link is never put inside another one, nor into a tag's own data.
    /// </summary>
    private static bool InsideMarkup(string text, int index)
    {
        int lt = text.LastIndexOf('<', index);
        if (lt >= 0 && text.IndexOf('>', lt, index - lt) < 0) return true;   // "<..." not closed before us
        int open = text.LastIndexOf("<Tell:", index, StringComparison.Ordinal);
        if (open < 0) return false;
        int close = text.IndexOf(TagClose, open, StringComparison.Ordinal);
        return close < 0 || close > index;
    }

    /// <summary>
    /// The coordinates of a clicked link: true when <paramref name="id"/> is ours and
    /// <paramref name="name"/> (the tag's name part) holds a coordinate pair.
    /// </summary>
    public static bool TryReadClick(uint id, string? name, out ChatCoord coord)
    {
        coord = default;
        if (id != LinkId || string.IsNullOrEmpty(name)) return false;
        List<ChatCoord> found = ChatCoords.Find(name);
        if (found.Count == 0) return false;
        coord = found[0];
        return true;
    }
}
