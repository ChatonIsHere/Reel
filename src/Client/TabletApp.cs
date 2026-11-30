using TabletUILib;
using UnityEngine;

namespace Reel;

// The tablet app (TabletUILib, optional): record or photograph your own view, place a camera where you stand and
// film from it, or have a camera circle you.
internal static class TabletApp
{
    private static Vector3? _placedAt;
    private static Vector3 _placedLook;

    public static void Add() => TabletUI.AddApp("Reel", "REEL", Home);

    private static Page Home()
    {
        var page = new Page("REEL", Recorder.Recording ? "Recording..." : Recorder.State);
        if (Recorder.Recording) page.Button("Stop", "and make the video", () => Act(Recorder.Finish));
        page.Button("Record my view", $"{ReelConfig.Seconds.Value:F0} s", () => Act(() => Recorder.Start(new Shot { Kind = (uint)ShotKind.Eye, Name = "view", Fov = 70f })))
            .Button("Picture of my view", "PNG, twice the recording size", () => Act(() =>
            {
                var head = Head();
                if (head != null) Recorder.Start(new Shot { Kind = (uint)ShotKind.Still, Name = "picture", Fov = 70f, At = head.position, Look = head.position + head.forward });
            }))
            .Button("Place a camera here", _placedAt == null ? "where your head is, looking where you look" : "move it here", () => Act(() =>
            {
                var head = Head();
                if (head == null) return;
                _placedAt = head.position;
                _placedLook = head.position + head.forward;
            }));
        if (_placedAt is { } at)
            page.Button("Record from the camera", $"{ReelConfig.Seconds.Value:F0} s", () => Act(() => Recorder.Start(new Shot { Kind = (uint)ShotKind.Fixed, Name = "camera", Fov = 55f, At = at, Look = _placedLook })));
        page.Button("Circle me", $"a camera going round you, {ReelConfig.Seconds.Value:F0} s", () => Act(() =>
        {
            var body = PlayerController.Current;
            if (body?.Entity != null)
                Recorder.Start(new Shot { Kind = (uint)ShotKind.Follow, Name = "orbit", Fov = 55f, Target = body.Entity.Identifier, Distance = 3f, Height = 1.7f, Orbit = 30f });
        }));
        if (Recorder.SessionCount > 0)
            page.Button("Make one video", $"from this session's {Recorder.SessionCount} take(s)", () => Act(() => Recorder.Compile("reel", "", "")));
        return page
            .Slider("Seconds", ReelConfig.Seconds, 3f, 120f, 1f)
            .Slider("Frames a second", ReelConfig.Fps, 10f, 60f, 5f)
            .Text("Saved to", ReelConfig.Root);
    }

    private static Transform Head() =>
        PlayerController.Current != null && PlayerController.Current.Head != null ? PlayerController.Current.Head
        : Camera.main != null ? Camera.main.transform : null;

    private static void Act(System.Action action)
    {
        Core.Guard("reel tablet", action);
        if (TabletUI.IsOpen) TabletUI.Refresh();
    }
}
