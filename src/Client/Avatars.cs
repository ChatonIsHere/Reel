using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Reel;

// Other players' bodies only pose while the game's own camera sees them: their Animators skip unseen bodies, and
// Reel's camera renders by hand, so it doesn't count. Anyone behind the filming player came out in a T-pose. While
// Reel films, their Animators always animate and their skin always updates; afterwards they go back as they were.
internal static class Avatars
{
    private const float Every = 2f;
    private static readonly Dictionary<Animator, AnimatorCullingMode> Animators = new();
    private static readonly Dictionary<SkinnedMeshRenderer, bool> Skins = new();
    private static float _next;

    public static void Tick(bool filming)
    {
        if (!filming)
        {
            Restore();
            return;
        }
        // New players and new bodies (after a death) are picked up every couple of seconds.
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + Every;
        var me = PlayerController.Current;
        foreach (var pc in Player.AllPlayers.OfType<Player>().Select(p => p.PlayerController).Where(pc => pc != null && pc != me))
        {
            foreach (var a in pc.GetComponentsInChildren<Animator>(true))
                if (!Animators.ContainsKey(a))
                {
                    Animators[a] = a.cullingMode;
                    a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            foreach (var s in pc.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (!Skins.ContainsKey(s))
                {
                    Skins[s] = s.updateWhenOffscreen;
                    s.updateWhenOffscreen = true;
                }
        }
    }

    private static void Restore()
    {
        _next = 0f;
        if (Animators.Count == 0 && Skins.Count == 0) return;
        foreach (var kv in Animators) if (kv.Key != null) kv.Key.cullingMode = kv.Value;
        foreach (var kv in Skins) if (kv.Key != null) kv.Key.updateWhenOffscreen = kv.Value;
        Animators.Clear();
        Skins.Clear();
    }
}
