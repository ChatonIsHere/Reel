using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Reel;

// Instant replay: the last ReplaySeconds of your own view, kept in memory as JPEGs (no sound), saved as an MP4 when
// asked. Only an admin can switch it on (the server says who is one). Frames are read back from the GPU without
// waiting and encoded on a thread of their own.
internal static class Replay
{
    private struct Frame
    {
        public float At;
        public byte[] Jpg;
    }

    private static readonly LinkedList<Frame> Frames = new();
    private static readonly BlockingCollection<(float at, byte[] rgb, int w, int h)> Raw = new(8);
    private static Thread _encoder;
    private static Camera _camera;
    private static RenderTexture _target;
    private static float _next;
    private static bool _told, _warned;

    public static bool Admin { get; private set; }

    // The server says whether we're an admin (when we turn up, and when it changes); we answer with our replay state,
    // so a restarted server knows it too.
    public static void SetAdmin(bool admin)
    {
        Admin = admin;
        _told = On;
        Tell();
        if (!On) Release();
    }

    public static bool On => Admin && ReelConfig.Replay.Value;

    // Every frame: one picture every 1/ReplayFps seconds while it's on, and the server told when that changes.
    public static void Tick()
    {
        if (_told != On)
        {
            _told = On;
            Tell();
            if (!On) Release();
        }
        if (!On || ApplicationManager.IsHeadless || Time.unscaledTime < _next) return;
        if (!SystemInfo.supportsAsyncGPUReadback)
        {
            if (!_warned) Core.Log.Warning("instant replay needs GPU readback, which this PC doesn't have.");
            _warned = true;
            return;
        }
        var eye = PlayerController.Current != null && PlayerController.Current.Head != null ? PlayerController.Current.Head
            : Camera.main != null ? Camera.main.transform : null;
        if (eye == null) return;
        float fps = Mathf.Clamp(ReelConfig.ReplayFps.Value, 5f, 30f);
        _next = Mathf.Max(_next + 1f / fps, Time.unscaledTime);
        Prepare();
        _camera.transform.SetPositionAndRotation(eye.position, eye.rotation);
        _camera.Render();
        float at = Time.unscaledTime;
        int w = _target.width, h = _target.height;
        AsyncGPUReadback.Request(_target, 0, TextureFormat.RGB24, r =>
        {
            if (r.hasError) return;
            // Dropped if the encoder is behind, rather than waiting.
            Raw.TryAdd((at, r.GetData<byte>().ToArray(), w, h));
        });
        StartEncoder();
    }

    // Saves what's in memory as an MP4 (in the background). Says why not when it can't.
    public static void Save()
    {
        if (!On)
        {
            Recorder.Notify("instant replay is off: an admin turns it on in Reel's tablet app.");
            return;
        }
        List<Frame> frames;
        lock (Frames) frames = new List<Frame>(Frames);
        if (frames.Count < 2)
        {
            Recorder.Notify("instant replay has nothing yet.");
            return;
        }
        float fps = Mathf.Clamp(ReelConfig.ReplayFps.Value, 5f, 30f);
        var dir = Path.Combine(ReelConfig.Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-replay");
        Recorder.Queue(() =>
        {
            Directory.CreateDirectory(dir);
            // Each slot of the video gets the latest frame taken by then, so a slow moment repeats rather than skips.
            float start = frames[0].At, end = frames[frames.Count - 1].At;
            int count = Mathf.Max(1, Mathf.FloorToInt((end - start) * fps) + 1), j = 0;
            for (int i = 0; i < count; i++)
            {
                float t = start + i / fps;
                while (j + 1 < frames.Count && frames[j + 1].At <= t) j++;
                File.WriteAllBytes(Path.Combine(dir, $"{i:D5}.jpg"), frames[j].Jpg);
            }
            Studio.Take(dir, fps, count, "Replay", null, null, null);
        });
        Recorder.Notify($"saving the last {frames[frames.Count - 1].At - frames[0].At:F0} s of your view...");
    }

    // The server keeps track of who has it on, for `reel clip`.
    private static void Tell()
    {
        var me = Player.Current as Player;
        if (me != null) Wire.SendToServer(me, new Shot { Kind = (uint)ShotKind.ReplayState, Seconds = On ? 1f : 0f });
    }

    private static void Prepare()
    {
        int w = Mathf.Clamp(ReelConfig.ReplayWidth.Value, 320, 1920) / 2 * 2;
        int h = w * 9 / 16 / 2 * 2;
        if (_camera == null)
        {
            var go = new GameObject("Reel replay camera");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.nearClipPlane = 0.03f;
            _camera.farClipPlane = 3000f;
            _camera.fieldOfView = 70f;
        }
        if (_target == null || _target.width != w)
        {
            if (_target != null) UnityEngine.Object.Destroy(_target);
            _target = new RenderTexture(w, h, 24) { name = "Reel replay" };
            _camera.targetTexture = _target;
            lock (Frames) Frames.Clear();
        }
    }

    // Off: the memory goes, and so does the camera's picture.
    private static void Release()
    {
        lock (Frames) Frames.Clear();
        if (_target != null) UnityEngine.Object.Destroy(_target);
        _target = null;
    }

    private static void StartEncoder()
    {
        if (_encoder != null) return;
        _encoder = new Thread(() =>
        {
            foreach (var (at, rgb, w, h) in Raw.GetConsumingEnumerable())
            {
                try
                {
                    var jpg = ImageConversion.EncodeArrayToJPG(rgb, GraphicsFormat.R8G8B8_UNorm, (uint)w, (uint)h, 0, Mathf.Clamp(ReelConfig.Quality.Value, 1, 100));
                    float keep = Mathf.Clamp(ReelConfig.ReplaySeconds.Value, 5f, 120f);
                    lock (Frames)
                    {
                        Frames.AddLast(new Frame { At = at, Jpg = jpg });
                        while (Frames.Count > 0 && at - Frames.First.Value.At > keep) Frames.RemoveFirst();
                    }
                }
                catch (Exception e)
                {
                    Recorder.Notify($"instant replay couldn't keep a frame: {e.Message}");
                }
            }
        }) { IsBackground = true, Name = "Reel replay", Priority = System.Threading.ThreadPriority.BelowNormal };
        _encoder.Start();
    }
}
