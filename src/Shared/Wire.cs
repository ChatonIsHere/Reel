using System;
using System.Collections.Generic;
using Alta.Networking;
using Alta.Networking.Scripts.Player;
using Alta.Serialization;
using UnityEngine;

namespace Reel;

internal enum ShotKind : uint
{
    // Server to client.
    Stop = 0,    // stop recording now (and make the video)
    Fixed = 1,   // a camera at At looking at Look
    Follow = 2,  // a camera following Target (an entity: a player's body), Distance back and Height up, turning Orbit degrees a second
    Eye = 3,     // the player's own view
    Still = 4,   // one picture from a camera at At looking at Look
    Caption = 5, // Text along the bottom of the take being filmed, for Seconds from now
    Card = 6,    // a title card (Text, and Sub under it) for Seconds, added to the session
    Compile = 7, // join the session's takes and cards into one video, with an intro card (Text, Sub)
    Admin = 8,   // whether this player is an admin here (Seconds 1 or 0): only admins can turn instant replay on
    Clip = 9,    // save the instant replay's last seconds
    // Client to server.
    Note = 10,   // a line for the server log (recording started, video saved, couldn't)
    ReplayState = 11, // instant replay is now on (Seconds 1) or off (0) on this player's game
}

internal struct Shot
{
    public uint Kind;
    public string Name;
    public float Seconds, Fov;
    public Vector3 At, Look;
    public uint Target;
    public float Distance, Height, Orbit;
    public string Text, Sub;  // a take's label, a caption, or a card's title and the line under it
}

// Messages on each player's own Player entity. 107 isn't used by the game on Player (Mjolnir has 104, Heimdall 105,
// Runeworks 106). Clients only send Notes and their replay state, about themselves.
internal static class Wire
{
    public const EntityMessageType Type = (EntityMessageType)107;

    private static readonly Dictionary<Player, MethodSyncStruct<Shot>> Syncs = new();

    public static event Action<Shot> Received;
    public static event Action<Player, Shot> FromClient;

    public static void Start()
    {
        Player.OnPlayerAdded += Added;
        Player.OnPlayerRemoved += p => { if (p != null) Syncs.Remove(p); };
    }

    private static void Added(Player player) => Core.Guard("reel wire add", () =>
    {
        if (player == null) return;
        Syncs[player] = new MethodSyncStruct<Shot>(player, Type, (sender, stream, m) => Handle(player, sender, stream, m));
    });

    public static void SendTo(Player player, Shot m)
    {
        if (player == null || !Syncs.TryGetValue(player, out var sync)) return;
        Core.Guard("reel wire send", () => sync.SendToPlayer(player, m));
    }

    public static void SendToServer(Player local, Shot m)
    {
        if (local == null || !Syncs.TryGetValue(local, out var sync)) return;
        Core.Guard("reel wire send", () => sync.SendToChunks(m));
    }

    private static void Handle(Player owner, IPlayer sender, Stream stream, Shot m)
    {
        m.Name ??= "";
        m.Text ??= "";
        m.Sub ??= "";
        stream.SerializeUnsignedInt(ref m.Kind);
        stream.SerializeString(ref m.Name, Stream.StringEncoding.UTF8);
        stream.SerializeFloat(ref m.Seconds);
        stream.SerializeFloat(ref m.Fov);
        stream.SerializeVector3(ref m.At);
        stream.SerializeVector3(ref m.Look);
        stream.SerializeUnsignedInt(ref m.Target);
        stream.SerializeFloat(ref m.Distance);
        stream.SerializeFloat(ref m.Height);
        stream.SerializeFloat(ref m.Orbit);
        stream.SerializeString(ref m.Text, Stream.StringEncoding.UTF8);
        stream.SerializeString(ref m.Sub, Stream.StringEncoding.UTF8);
        if (!stream.IsReading) return;
        if (NetworkSceneManager.IsServer)
        {
            // Only Notes and replay states, only from the player whose entity it is.
            if (m.Kind is not ((uint)ShotKind.Note or (uint)ShotKind.ReplayState) || !ReferenceEquals(sender, owner))
            {
                StreamAuthorityHelper.LogUnauthorizedMessage(sender);
                return;
            }
            var from = FromClient;
            if (from != null) Core.Guard("reel note", () => from(owner, m));
            return;
        }
        if (m.Kind is (uint)ShotKind.Note or (uint)ShotKind.ReplayState) return;
        var received = Received;
        if (received != null) Core.Guard("reel receive", () => received(m));
    }
}
