using RynthCore.Engine.UI.Data;

int checks = 0, failed = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failed++; Console.WriteLine("FAIL: " + what); } }

uint holt = 0xA9B40019;
Check(!ObjectTeleports.IsTeleport(holt, 84, 7, 0, holt, 87, 7, 0), "a step is not a teleport");
Check(!ObjectTeleports.IsTeleport(holt, 190, 10, 0, 0xAAB40001, 2, 10, 0) && ObjectTeleports.Metres(holt, 190, 10, 0, 0xAAB40001, 2, 10, 0) < 5, "into the next landblock on foot is not a teleport");
Check(!ObjectTeleports.IsTeleport(0x01AB0105, 10, 10, 0, 0x01AC0107, 12, 10, 0), "between the neighbouring landblocks of one dungeon is not a teleport");
Check(!ObjectTeleports.IsTeleport(holt, 0, 0, 0, 0xAAB40001, 100, 0, 0), "292 m is still travel");
Check(ObjectTeleports.IsTeleport(holt, 0, 0, 0, 0xAAB40001, 110, 0, 0), "302 m is a teleport");
Check(ObjectTeleports.IsTeleport(holt, 84, 7, 0, 0x7D640013, 10, 10, 0), "across the map");
Check(ObjectTeleports.IsTeleport(holt, 84, 7, 0, 0x016C0100, 10, 10, 0) && ObjectTeleports.IsTeleport(0x016C0100, 10, 10, 0, holt, 84, 7, 0), "into a dungeon, and out of one");
Check(!ObjectTeleports.IsTeleport(0, 0, 0, 0, holt, 84, 7, 0) && !ObjectTeleports.IsTeleport(holt, 84, 7, 0, 0, 0, 0, 0), "no position on either side: nothing to tell");
Check(!ObjectTeleports.IsTeleport(holt, 84, 7, 0, 0x7D640013, float.NaN, 10, 0) && !ObjectTeleports.IsTeleport(holt, 84, 7, 0, 0x7D640013, 10, float.PositiveInfinity, 0), "a broken number is not a place");
Check(ObjectTeleports.IsPlayerId(0x50000001) && ObjectTeleports.IsPlayerId(0x5FFFFFFF) && !ObjectTeleports.IsPlayerId(0x80000123) && !ObjectTeleports.IsPlayerId(0x7A9B4001) && !ObjectTeleports.IsPlayerId(0), "player ids only");
Check(ObjectTeleports.MinMessageBytes == 28, "opcode, object, flags, cell and three floats");

Console.WriteLine(failed == 0 ? $"PASS ({checks} checks)" : $"FAILED {failed} of {checks}");
return failed == 0 ? 0 : 1;
