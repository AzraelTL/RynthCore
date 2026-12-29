// ============================================================================
//  RynthCore.Engine - UI/Data/ObjectTeleports.cs
//
//  Where another object teleported to (2026-12-29). When a player teleports (a
//  recall spell or gem, /lifestone and the other recall commands, a portal, a
//  death) the server sends everyone who can see them that player's NEW position
//  in an UpdatePosition (0xF748) just before it hides them. The game then drops
//  the object out of view, so nothing a plugin can read still says where they
//  went; the engine reads it off the message as it arrives and tells plugins:
//
//    export void RynthPluginOnObjectTeleport(uint objectId, uint cell, float x, float y, float z)
//
//  (optional, Cdecl; the plugin's own thread, like the other object events).
//  A teleport is a position further from where the client had the object than
//  anything walks between two updates. This file is the arithmetic only
//  (tools/ObjectTeleportTests).
// ============================================================================

using System;

namespace RynthCore.Engine.UI.Data;

internal static class ObjectTeleports
{
    /// <summary>A move at least this long, in metres, between two position updates is a teleport.</summary>
    public const float MinJump = 300f;

    /// <summary>The smallest UpdatePosition that holds a cell and an origin: opcode, object, flags, cell, x, y, z.</summary>
    public const int MinMessageBytes = 28;

    /// <summary>A player character's object id (the server gives players 0x50000000 to 0x5FFFFFFF).</summary>
    public static bool IsPlayerId(uint objectId) => (objectId & 0xF0000000u) == 0x50000000u;

    /// <summary>
    /// Metres between two positions anywhere in the world, indoors or out: a landblock is 192 m square and its
    /// number is its place on the map, so the neighbouring blocks of one big dungeon measure as neighbours.
    /// </summary>
    public static float Metres(uint cellA, float ax, float ay, float az, uint cellB, float bx, float by, float bz)
    {
        double gx = ((int)((cellA >> 24) & 0xFF) - (int)((cellB >> 24) & 0xFF)) * 192.0 + (ax - bx);
        double gy = ((int)((cellA >> 16) & 0xFF) - (int)((cellB >> 16) & 0xFF)) * 192.0 + (ay - by);
        double gz = az - bz;
        return (float)Math.Sqrt(gx * gx + gy * gy + gz * gz);
    }

    /// <summary>The object was at the first position and the server now says the second: a teleport, not travel.</summary>
    public static bool IsTeleport(uint fromCell, float fx, float fy, float fz, uint toCell, float tx, float ty, float tz)
    {
        if (fromCell == 0 || toCell == 0) return false;
        if (!float.IsFinite(tx) || !float.IsFinite(ty) || !float.IsFinite(tz)) return false;
        return Metres(fromCell, fx, fy, fz, toCell, tx, ty, tz) >= MinJump;
    }
}
