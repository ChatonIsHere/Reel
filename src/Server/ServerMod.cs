using System;
using System.Linq;
using System.Reflection;
using Alta.Console;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(Reel.ServerMod), "Reel", Reel.Core.Version, "ChatonIsHere", "https://github.com/ChatonIsHere/Reel")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace Reel;

// The server build: console commands that tell a player's Reel client to film (a bot set up as a camera, or yourself),
// and the log of what each client recorded. It films nothing itself.
public class ServerMod : MelonMod
{
    public static bool IsServer { get; } =
        Environment.GetCommandLineArgs().Any(a => string.Equals(a, "/start_server", StringComparison.OrdinalIgnoreCase));

    public override void OnInitializeMelon()
    {
        Core.Init(LoggerInstance);
        if (!IsServer)
        {
            LoggerInstance.Warning("This is Reel's server build, in a client: it does nothing here. Install Reel.Client.");
            return;
        }
        Admins.Init();
        Wire.Start();
        Wire.FromClient += (player, m) =>
        {
            if (m.Kind == (uint)ShotKind.ReplayState) Admins.SetReplay(player, m.Seconds > 0f);
            else LoggerInstance.Msg($"{player.UserInfo?.Username}: {m.Text}");
        };
        CommandService.CommandCollection.Collect(Assembly.GetExecutingAssembly());
        LoggerInstance.Msg($"Reel {Core.Version} (server).");
    }

    public override void OnUpdate()
    {
        if (IsServer) Core.Guard("reel admins", Admins.Tick);
    }
}

[Module("reel", "Reel: film from cameras on a player's game (theirs needs Reel), to frames and MP4")]
public static class Commands
{
    [ServerOnly]
    [Command("shoot", "Film for a while from a camera at x y z looking at tx ty tz, on this player's game (they only need to be within sight of it).")]
    private static string Shoot(Player player, string name, float seconds, float x, float y, float z, float tx, float ty, float tz, float fov = 55f, string label = "")
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Fixed, Name = name, Seconds = seconds, Fov = fov, At = new Vector3(x, y, z), Look = new Vector3(tx, ty, tz), Text = label });
        return $"Filming {name} for {seconds} s from a fixed camera, on {player.UserInfo.Username}'s game.";
    }

    [ServerOnly]
    [Command("follow", "Film for a while from a camera following a player: distance back, height up, and orbit degrees a second round them (0 stays behind them).")]
    private static string Follow(Player player, string name, float seconds, Player subject, float distance = 4f, float height = 1.8f, float orbit = 0f, float fov = 55f, string label = "")
    {
        var body = subject.PlayerController;
        if (body?.Entity == null) return $"{subject.UserInfo.Username} has no body.";
        Send(player, new Shot { Kind = (uint)ShotKind.Follow, Name = name, Seconds = seconds, Fov = fov, Target = body.Entity.Identifier, Distance = distance, Height = height, Orbit = orbit, Text = label });
        return $"Filming {name} for {seconds} s following {subject.UserInfo.Username}, on {player.UserInfo.Username}'s game.";
    }

    [ServerOnly]
    [Command("eye", "Film a player's own view for a while.")]
    private static string Eye(Player player, string name, float seconds, float fov = 70f, string label = "")
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Eye, Name = name, Seconds = seconds, Fov = fov, Text = label });
        return $"Filming {player.UserInfo.Username}'s view as {name} for {seconds} s.";
    }

    [ServerOnly]
    [Command("still", "Take one picture from a camera at x y z looking at tx ty tz, on this player's game.")]
    private static string Still(Player player, string name, float x, float y, float z, float tx, float ty, float tz, float fov = 55f)
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Still, Name = name, Fov = fov, At = new Vector3(x, y, z), Look = new Vector3(tx, ty, tz) });
        return $"Taking {name} on {player.UserInfo.Username}'s game.";
    }

    [ServerOnly]
    [Command("caption", "Words along the bottom of what a player is filming, from now, for a few seconds (in quotes if more than one word).")]
    private static string Caption(Player player, string text, float seconds = 3f)
    {
        Wire.SendTo(player, new Shot { Kind = (uint)ShotKind.Caption, Text = text, Seconds = seconds });
        return $"Captioned {player.UserInfo.Username}'s take.";
    }

    [ServerOnly]
    [Command("card", "A title card (and a line under it) in a player's session, between takes.")]
    private static string Card(Player player, string title, string subtitle = "", float seconds = 3f)
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Card, Name = "card", Text = title, Sub = subtitle, Seconds = seconds });
        return $"Card \"{title}\" added to {player.UserInfo.Username}'s session.";
    }

    [ServerOnly]
    [Command("compile", "Join a player's session (every take and card since the last compile) into one video, with an intro card, and start a new session.")]
    private static string Compile(Player player, string name, string title = "", string subtitle = "")
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Compile, Name = name, Text = title, Sub = subtitle });
        return $"Compiling {player.UserInfo.Username}'s session as {name}.";
    }

    [ServerOnly]
    [Command("stop", "Stop a player's recording now (the video is made from what was filmed).")]
    private static string Stop(Player player)
    {
        Send(player, new Shot { Kind = (uint)ShotKind.Stop });
        return $"Stopped {player.UserInfo.Username}'s recording.";
    }

    [ServerOnly]
    [Command("clip", "Save a player's instant replay (the last seconds of their view) as a video on their game. An admin turns replay on in Reel's tablet app.")]
    private static string Clip(Player player)
    {
        if (!Admins.IsOn(player)) return $"Instant replay is off on {player.UserInfo.Username}'s game (an admin turns it on in Reel's tablet app).";
        Wire.SendTo(player, new Shot { Kind = (uint)ShotKind.Clip });
        return $"Saving {player.UserInfo.Username}'s instant replay.";
    }

    [ServerOnly]
    [Command("where", "Where a player's feet and head are, and which way they look (for placing cameras).")]
    private static string Where(Player player)
    {
        var pc = player.PlayerController;
        if (pc == null) return $"{player.UserInfo.Username} has no body.";
        var f = pc.PlayerFeetPosition;
        var h = pc.Head != null ? pc.Head : pc.transform;
        var look = h.forward;
        return $"{player.UserInfo.Username}: feet {f.x:F1} {f.y:F1} {f.z:F1}, head {h.position.x:F1} {h.position.y:F1} {h.position.z:F1}, looking {look.x:F2} {look.y:F2} {look.z:F2}.";
    }

    private static void Send(Player player, Shot shot)
    {
        shot.Name = Clean(shot.Name);
        Wire.SendTo(player, shot);
    }

    // A take's name becomes a folder name: letters, digits, - and _ only.
    private static string Clean(string name)
    {
        var s = new string((name ?? "").Where(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '_').ToArray());
        return s.Length == 0 ? "take" : s.Length > 40 ? s.Substring(0, 40) : s;
    }
}
