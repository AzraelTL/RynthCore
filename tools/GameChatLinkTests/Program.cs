using System.Text.RegularExpressions;
using RynthCore.Engine.UI.Data;

namespace GameChatLinkTests;

/// <summary>
/// Coordinate links in the game's own chat (GameChatLinks): the markup written for a line, the
/// lines left as they came, and the click read back.
/// </summary>
internal static class Program
{
    private static int _checks, _failed;

    // What the game's tag parser takes apart: <Tell:IIDString:id:name>text<\Tell>.
    private static readonly Regex Tag = new(@"<Tell:IIDString:(\d+):([^>]*)>(.*?)<\\Tell>");

    private static int Main()
    {
        string id = GameChatLinks.LinkId.ToString();

        // The line this was built for (the client's own /corpse answer, 2026-12-26).
        Same("corpse line",
            GameChatLinks.Rewrite("The last time you died outside, your corpse was located at (86.3S, 78.0W)."),
            "The last time you died outside, your corpse was located at (<Tell:IIDString:" + id + @":86.3S, 78.0W>86.3S, 78.0W<\Tell>).");

        // The server's death line, with its newline kept.
        Same("death line keeps its newline",
            GameChatLinks.Rewrite("Your corpse is located at (12.3N, 45.6W).\n"),
            "Your corpse is located at (<Tell:IIDString:" + id + @":12.3N, 45.6W>12.3N, 45.6W<\Tell>)." + "\n");

        // The text shown stays as it was typed; the name part is the tidy form the click reads.
        Same("shown text as typed, name tidy",
            GameChatLinks.Rewrite("meet at 82.3n,34.2e ok"),
            "meet at <Tell:IIDString:" + id + @":82.3N, 34.2E>82.3n,34.2e<\Tell> ok");

        // Two pairs in one line, in order.
        string? two = GameChatLinks.Rewrite("from 42.1N, 33.6E to 21.5S, 1.8W");
        Check("two pairs: two links", two != null && Tag.Matches(two).Count == 2);
        Check("two pairs: in order", two != null && Tag.Matches(two)[0].Groups[2].Value == "42.1N, 33.6E" && Tag.Matches(two)[1].Groups[2].Value == "21.5S, 1.8W");

        // A player's own name link stays; coordinates after it get theirs.
        string said = @"<Tell:IIDString:1342670765:Bob>Bob<\Tell> says, ""come to 10.5N, 20.5E""";
        string? saidLinked = GameChatLinks.Rewrite(said);
        Check("player link kept", saidLinked != null && saidLinked.StartsWith(@"<Tell:IIDString:1342670765:Bob>Bob<\Tell> says, ", StringComparison.Ordinal));
        Check("coordinates after a player link are linked", saidLinked != null && Tag.Matches(saidLinked).Count == 2 && Tag.Matches(saidLinked)[1].Groups[1].Value == id);

        // Nothing is put inside markup that is already there.
        Null("inside a tag's own data", GameChatLinks.Rewrite(@"<Tell:IIDString:0:10.5N, 20.5E>somebody<\Tell> says hi"));
        Null("inside a link's shown text", GameChatLinks.Rewrite(@"<Tell:IIDString:0:Bob>10.5N, 20.5E<\Tell> says hi"));
        Null("already one of ours", GameChatLinks.Rewrite("at (<Tell:IIDString:" + id + @":86.3S, 78.0W>86.3S, 78.0W<\Tell>)."));

        // Lines left as they came.
        Null("no coordinates", GameChatLinks.Rewrite("You say, \"hello there\""));
        Null("ordinary chat is not coordinates", GameChatLinks.Rewrite("give me 5 s, 2 e"));
        Null("null", GameChatLinks.Rewrite(null));
        Null("empty", GameChatLinks.Rewrite(""));
        Null("a very long line", GameChatLinks.Rewrite(new string('x', 2100) + " 42.1N, 33.6E"));

        // The rewritten line reads the same once the markup is taken out.
        string plain = "Loot at 5.5N, 6.5E and 7.5S, 8.5W!";
        string? relinked = GameChatLinks.Rewrite(plain);
        Check("markup removed gives the line back", relinked != null && Tag.Replace(relinked, "$3") == plain);

        // The click: our id and the name part read back as the coordinates.
        Check("click reads back", GameChatLinks.TryReadClick(GameChatLinks.LinkId, "86.3S, 78.0W", out ChatCoord c)
                                  && Math.Abs(c.Ns - -86.3) < 1e-9 && Math.Abs(c.Ew - -78.0) < 1e-9 && c.Text == "86.3S, 78.0W");
        Check("round trip through the markup", two != null
            && GameChatLinks.TryReadClick(uint.Parse(Tag.Matches(two)[1].Groups[1].Value), Tag.Matches(two)[1].Groups[2].Value, out ChatCoord c2)
            && Math.Abs(c2.Ns - -21.5) < 1e-9 && Math.Abs(c2.Ew - -1.8) < 1e-9);
        Check("a player's link is not ours", !GameChatLinks.TryReadClick(1342670765, "86.3S, 78.0W", out _));
        Check("id 0 is not ours", !GameChatLinks.TryReadClick(0, "86.3S, 78.0W", out _));
        Check("our id with a name that is no coordinate", !GameChatLinks.TryReadClick(GameChatLinks.LinkId, "Bob", out _));
        Check("our id with no name", !GameChatLinks.TryReadClick(GameChatLinks.LinkId, null, out _));

        // The id can't be a player's (0x50000000 up) and isn't GoArrow's.
        Check("id below any player's", GameChatLinks.LinkId < 0x50000000);
        Check("id is not GoArrow's", GameChatLinks.LinkId != 110011);

        Console.WriteLine(_failed == 0 ? $"PASS ({_checks} checks)" : $"FAIL ({_failed} of {_checks} checks)");
        return _failed == 0 ? 0 : 1;
    }

    private static void Same(string name, string? got, string want)
    {
        _checks++;
        if (got == want) return;
        _failed++;
        Console.WriteLine($"FAIL {name}\n  want: {want}\n  got:  {got ?? "(null)"}");
    }

    private static void Null(string name, string? got)
    {
        _checks++;
        if (got == null) return;
        _failed++;
        Console.WriteLine($"FAIL {name}: expected no change, got: {got}");
    }

    private static void Check(string name, bool ok)
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"FAIL {name}");
    }
}
