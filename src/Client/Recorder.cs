using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Alta.Networking;
using UnityEngine;

namespace Reel;

// One take at a time from a camera of its own, rendered at the take's frame rate; frames and sound are saved off
// the main thread and Studio makes the MP4. Finished takes and cards form the session that Compile joins.
internal static class Recorder
{
    private sealed class Take
    {
        public Shot Shot;
        public string Dir, Wav;
        public float Start, End, Fps, Angle;
        public int Frames;
        public Transform Subject;
        public PlayerController Body;
        public readonly List<Studio.Caption> Captions = new();
    }

    private static Take _take;
    private static Camera _camera;
    private static RenderTexture _target;
    private static Texture2D _read;
    private static readonly BlockingCollection<Action> Work = new(512);
    private static readonly ConcurrentQueue<string> Notes = new();
    // Finished takes and cards since the last compile, in order (the writer thread adds them).
    private static readonly List<string> Session = new();
    private static Thread _writer;
    private static string[] _soundSearch;

    public static bool Recording => _take != null;
    public static string State { get; private set; } = "Nothing recorded yet.";

    public static int SessionCount
    {
        get
        {
            lock (Session) return Session.Count;
        }
    }

    public static void Handle(Shot shot)
    {
        switch ((ShotKind)shot.Kind)
        {
            case ShotKind.Stop: Finish(); break;
            case ShotKind.Caption: Caption(shot.Text, shot.Seconds); break;
            case ShotKind.Card: Card(shot.Name, shot.Text, shot.Sub, shot.Seconds); break;
            case ShotKind.Compile: Compile(shot.Name, shot.Text, shot.Sub); break;
            case ShotKind.Admin: Replay.SetAdmin(shot.Seconds > 0f); break;
            case ShotKind.Clip: Replay.Save(); break;
            default: Start(shot); break;
        }
    }

    // Starts a take (a picture is taken at once). One already running is finished first.
    public static void Start(Shot shot)
    {
        if (ApplicationManager.IsHeadless)
        {
            Note("can't film: this game isn't drawing anything (headless).");
            return;
        }
        Finish();
        // Where Wwise may put its capture, read here on the main thread for the writer to search later.
        _soundSearch ??= new[] { Application.streamingAssetsPath, Application.persistentDataPath, Application.dataPath };
        var name = string.IsNullOrEmpty(shot.Name) ? "take" : shot.Name;
        var dir = Path.Combine(ReelConfig.Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{name}");
        if (shot.Kind == (uint)ShotKind.Still)
        {
            Prepare(ReelConfig.Width.Value * 2, ReelConfig.Height.Value * 2, shot.Fov);
            if (!Pose(new Take { Shot = shot }, 0f)) return;
            var png = Render().EncodeToPNG();
            var file = dir + ".png";
            Queue(() =>
            {
                File.WriteAllBytes(file, png);
                Notify($"picture saved: {file}");
            });
            return;
        }
        Prepare(ReelConfig.Width.Value, ReelConfig.Height.Value, shot.Fov);
        Directory.CreateDirectory(dir);
        float now = Time.unscaledTime;
        _take = new Take
        {
            Shot = shot, Dir = dir, Start = now, End = now + Mathf.Clamp(shot.Seconds <= 0f ? ReelConfig.Seconds.Value : shot.Seconds, 0.5f, 600f),
            Fps = Mathf.Clamp(ReelConfig.Fps.Value, 1f, 60f),
        };
        _take.Wav = Audio.Start(dir + ".wav") ? dir + ".wav" : null;
        Note($"recording {name} for {_take.End - now:F0} s{(_take.Wav != null ? " with sound" : "")}.");
        State = $"Recording {name}...";
    }

    // Words along the bottom of the take being filmed, from now.
    public static void Caption(string text, float seconds)
    {
        if (_take == null)
        {
            Note("no recording to caption.");
            return;
        }
        _take.Captions.Add(new Studio.Caption { At = Time.unscaledTime - _take.Start, Seconds = seconds > 0f ? seconds : 3f, Text = text });
    }

    // A title card, made in the background and added to the session.
    public static void Card(string name, string title, string sub, float seconds)
    {
        var path = Path.Combine(ReelConfig.Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{(string.IsNullOrEmpty(name) ? "card" : name)}.mp4");
        int w = Even(ReelConfig.Width.Value), h = Even(ReelConfig.Height.Value);
        float fps = Mathf.Clamp(ReelConfig.Fps.Value, 1f, 60f);
        Queue(() =>
        {
            if (Studio.Card(path, title, sub, seconds > 0f ? seconds : 3f, w, h, fps) == null) return;
            lock (Session) Session.Add(path);
            Notify($"card saved: {path}");
        });
    }

    // Joins the session (after any take still being made) into one video, then starts a new session.
    public static void Compile(string name, string title, string sub)
    {
        Finish();
        var path = Path.Combine(ReelConfig.Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{(string.IsNullOrEmpty(name) ? "reel" : name)}.mp4");
        int w = Even(ReelConfig.Width.Value), h = Even(ReelConfig.Height.Value);
        float fps = Mathf.Clamp(ReelConfig.Fps.Value, 1f, 60f);
        Queue(() =>
        {
            List<string> parts;
            lock (Session)
            {
                parts = new List<string>(Session);
                Session.Clear();
            }
            Studio.Compile(parts, path, title, sub, w, h, fps);
        });
    }

    // Every frame, after the game has moved everything.
    public static void Tick()
    {
        while (Notes.TryDequeue(out var line)) Note(line);
        var take = _take;
        if (take == null) return;
        float now = Time.unscaledTime;
        if (now >= take.End)
        {
            Finish();
            return;
        }
        // Frames due by now: when the game is slower than the take, the same picture repeats so the video keeps time.
        int due = Mathf.FloorToInt((now - take.Start) * take.Fps) + 1;
        if (due <= take.Frames) return;
        if (!Pose(take, Time.unscaledDeltaTime))
        {
            Note("the camera lost what it was following: stopped.");
            Finish();
            return;
        }
        var jpg = Render().EncodeToJPG(Mathf.Clamp(ReelConfig.Quality.Value, 1, 100));
        while (take.Frames < due)
        {
            var file = Path.Combine(take.Dir, $"{take.Frames++:D5}.jpg");
            Queue(() => File.WriteAllBytes(file, jpg));
        }
    }

    // Ends the take, and has the finished MP4 made once its frames are written.
    public static void Finish()
    {
        var take = _take;
        _take = null;
        if (take == null) return;
        var wav = Audio.Stop();
        var name = Path.GetFileName(take.Dir);
        int frames = take.Frames;
        float fps = take.Fps;
        string label = take.Shot.Text;
        var captions = take.Captions;
        var search = _soundSearch;
        State = $"Making {name} ({frames} frames)...";
        Queue(() =>
        {
            var mp4 = Studio.Take(take.Dir, fps, frames, label, captions, wav, search);
            if (mp4 == null) return;
            lock (Session) Session.Add(mp4);
        });
    }

    // From any thread: a line for the log and the server (sent from the main thread).
    public static void Notify(string line) => Notes.Enqueue(line);

    // The camera where the take wants it. False when a followed player has gone.
    private static bool Pose(Take take, float dt)
    {
        var s = take.Shot;
        switch ((ShotKind)s.Kind)
        {
            case ShotKind.Eye:
                var eye = PlayerController.Current != null && PlayerController.Current.Head != null ? PlayerController.Current.Head
                    : Camera.main != null ? Camera.main.transform : null;
                if (eye == null) return false;
                _camera.transform.SetPositionAndRotation(eye.position, eye.rotation);
                return true;
            case ShotKind.Follow:
                if (take.Subject == null)
                {
                    var entity = NetworkSceneManager.Current?.GetEntity(s.Target);
                    if (entity == null) return false;
                    take.Body = entity.GetComponentInChildren<PlayerController>();
                    take.Subject = take.Body != null ? take.Body.transform : entity.transform;
                    var facing = take.Body != null && take.Body.Head != null ? take.Body.Head.forward : take.Subject.forward;
                    take.Angle = Mathf.Atan2(-facing.x, -facing.z) * Mathf.Rad2Deg;
                }
                if (take.Subject == null) return false;
                var feet = take.Body != null ? take.Body.PlayerFeetPosition : take.Subject.position;
                if (s.Orbit != 0f) take.Angle += s.Orbit * dt;
                else if (take.Body != null && take.Body.Head != null)
                {
                    var f = take.Body.Head.forward;
                    take.Angle = Mathf.MoveTowardsAngle(take.Angle, Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg, 90f * dt);
                }
                float a = take.Angle * Mathf.Deg2Rad;
                var at = feet + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * Mathf.Max(0.5f, s.Distance) + Vector3.up * s.Height;
                var look = feet + Vector3.up * 1.2f;
                _camera.transform.SetPositionAndRotation(at, Quaternion.LookRotation(look - at, Vector3.up));
                return true;
            default:
                var dir = s.Look - s.At;
                _camera.transform.SetPositionAndRotation(s.At, Quaternion.LookRotation(dir.sqrMagnitude > 1e-6f ? dir : Vector3.forward, Vector3.up));
                return true;
        }
    }

    private static int Even(int v) => Mathf.Clamp(v, 64, 7680) / 2 * 2;

    private static void Prepare(int width, int height, float fov)
    {
        width = Even(width);
        height = Even(height);
        if (_camera == null)
        {
            var go = new GameObject("Reel camera");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.nearClipPlane = 0.03f;
            _camera.farClipPlane = 3000f;
        }
        if (_target == null || _target.width != width || _target.height != height)
        {
            if (_target != null) UnityEngine.Object.Destroy(_target);
            if (_read != null) UnityEngine.Object.Destroy(_read);
            _target = new RenderTexture(width, height, 24) { name = "Reel target" };
            _read = new Texture2D(width, height, TextureFormat.RGB24, false) { name = "Reel read" };
        }
        _camera.targetTexture = _target;
        _camera.fieldOfView = fov > 1f ? fov : 55f;
    }

    // The game draws its own player's head and hat as shadow only, so they don't block the view. The camera shows them
    // while it renders (the body is already drawn by a copy the game keeps for other cameras, so it's left alone).
    private static readonly System.Collections.Generic.List<Renderer> Hidden = new();
    private static PlayerController _hiddenOf;
    private static int _hmdLayer = -2;

    private static void ShowSelf(bool show)
    {
        var pc = PlayerController.Current;
        if (pc == null) return;
        if (_hmdLayer == -2) _hmdLayer = LayerMask.NameToLayer("HiddenFromPlayerHMD");
        if (show)
        {
            if (_hiddenOf != pc)
            {
                _hiddenOf = pc;
                Hidden.Clear();
            }
            if (Hidden.Count == 0)
                foreach (var r in pc.GetComponentsInChildren<Renderer>(true))
                    if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly && !HasCopy(r)) Hidden.Add(r);
            foreach (var r in Hidden) if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
        else
            foreach (var r in Hidden) if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
    }

    private static bool HasCopy(Renderer r)
    {
        foreach (Transform child in r.transform)
            if (child.gameObject.layer == _hmdLayer) return true;
        return false;
    }

    private static Texture2D Render()
    {
        bool self = Recording ? _take.Shot.Kind != (uint)ShotKind.Eye : true;
        if (self) ShowSelf(true);
        try
        {
            _camera.Render();
        }
        finally
        {
            if (self) ShowSelf(false);
        }
        var previous = RenderTexture.active;
        RenderTexture.active = _target;
        _read.ReadPixels(new Rect(0, 0, _target.width, _target.height), 0, 0);
        RenderTexture.active = previous;
        return _read;
    }

    // Writing and encoding happen in order on one background thread, so the game never waits on the disk.
    internal static void Queue(Action work)
    {
        if (_writer == null)
        {
            _writer = new Thread(() =>
            {
                foreach (var w in Work.GetConsumingEnumerable())
                {
                    try
                    {
                        w();
                    }
                    catch (Exception e)
                    {
                        Notes.Enqueue($"couldn't save: {e.Message}");
                    }
                }
            }) { IsBackground = true, Name = "Reel writer", Priority = System.Threading.ThreadPriority.BelowNormal };
            _writer.Start();
        }
        Work.Add(work);
    }

    // To the log, and to the server's log.
    private static void Note(string text)
    {
        Core.Log.Msg(text);
        if (text.Contains(" saved")) State = text;
        var me = Player.Current as Player;
        if (me != null) Wire.SendToServer(me, new Shot { Kind = (uint)ShotKind.Note, Text = text.Length > 600 ? text.Substring(0, 600) : text });
    }
}
