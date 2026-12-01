using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using UnityEngine;

namespace Reel;

// Who is an admin for instant replay: players with one of Roles in users.json, read through TavernLib's Roles by
// reflection (so Reel builds without TavernLib; without it nobody is). Each game is told when its player turns up
// (again for a minute, as it may not be listening yet) and whenever that changes.
internal static class Admins
{
    private const float TellFor = 60f, Every = 5f;
    private static MelonPreferences_Entry<string> _roles;
    private static MethodInfo _getRoles;
    private static bool _looked;
    private static float _next;
    private static readonly Dictionary<int, (bool admin, float since)> Told = new();
    // Who has instant replay on, as their games last said.
    private static readonly HashSet<int> ReplayOn = new();

    public static void Init() =>
        _roles = MelonPreferences.CreateCategory("Reel").CreateEntry("Roles", "owner, moderator", "Roles",
            "Roles in users.json that may turn on instant replay.");

    public static bool IsOn(Player p) => p?.UserInfo != null && ReplayOn.Contains(p.UserInfo.Identifier);

    public static void SetReplay(Player p, bool on)
    {
        if (p?.UserInfo == null) return;
        if (on) ReplayOn.Add(p.UserInfo.Identifier);
        else ReplayOn.Remove(p.UserInfo.Identifier);
    }

    public static void Tick()
    {
        if (Time.realtimeSinceStartup < _next) return;
        _next = Time.realtimeSinceStartup + Every;
        float now = Time.realtimeSinceStartup;
        var here = new HashSet<int>();
        foreach (var p in Player.AllPlayers)
        {
            if (p is not Player player || player.UserInfo == null || player.PlayerController == null) continue;
            int id = player.UserInfo.Identifier;
            here.Add(id);
            bool admin = Allowed(player);
            bool same = Told.TryGetValue(id, out var was) && was.admin == admin;
            if (same && now - was.since > TellFor) continue;
            if (!same) Told[id] = (admin, now);
            Wire.SendTo(player, new Shot { Kind = (uint)ShotKind.Admin, Seconds = admin ? 1f : 0f });
        }
        foreach (var id in Told.Keys.ToList()) if (!here.Contains(id)) Told.Remove(id);
        ReplayOn.RemoveWhere(id => !here.Contains(id));
    }

    private static bool Allowed(Player player)
    {
        if (!_looked)
        {
            _looked = true;
            _getRoles = AccessTools.TypeByName("TavernLib.ModdingApi.Roles")?.GetMethod("GetRoles", new[] { typeof(string) });
            if (_getRoles == null) Core.Log.Warning("TavernLib's Roles not found: nobody can turn on instant replay.");
        }
        var name = player.UserInfo?.Username;
        if (_getRoles == null || string.IsNullOrEmpty(name)) return false;
        try
        {
            var roles = (_getRoles.Invoke(null, new object[] { name }) as IEnumerable<string>) ?? Enumerable.Empty<string>();
            var wanted = (_roles.Value ?? "").Split(',').Select(r => r.Trim()).Where(r => r.Length > 0);
            return roles.Any(r => wanted.Any(w => string.Equals(w, r, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e)
        {
            Core.Log.Warning($"Reading {name}'s roles failed: {e.InnerException?.Message ?? e.Message}");
            return false;
        }
    }
}
