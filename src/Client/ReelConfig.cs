using System;
using System.IO;
using System.Linq;
using MelonLoader;
using MelonLoader.Utils;

namespace Reel;

// The player's own choices, in MelonPreferences ([Reel]), also on the tablet app.
internal static class ReelConfig
{
    public static MelonPreferences_Entry<string> Folder, Ffmpeg, Font, Watermark, CardColour, Accent, Outro;
    public static MelonPreferences_Entry<Audio.Mode> Sound;
    public static MelonPreferences_Entry<int> Width, Height, Quality, ReplayWidth;
    public static MelonPreferences_Entry<float> Fps, Seconds, Fade, ReplaySeconds, ReplayFps;
    public static MelonPreferences_Entry<bool> KeepFrames, Replay;

    public static void Init()
    {
        var c = MelonPreferences.CreateCategory("Reel");
        Folder = c.CreateEntry("Folder", "", "Folder", "Where recordings and pictures go (empty: UserData/Reel).");
        Width = c.CreateEntry("Width", 1280, "Width", "Recording width in pixels (pictures are twice this).");
        Height = c.CreateEntry("Height", 720, "Height", "Recording height in pixels (pictures are twice this).");
        Fps = c.CreateEntry("Fps", 30f, "Frames a second", "Frames a second in recordings. If the game runs slower, frames repeat so the video keeps time.");
        Quality = c.CreateEntry("Quality", 90, "JPEG quality", "Quality of recorded frames, 1-100.");
        Seconds = c.CreateEntry("Seconds", 10f, "Seconds", "How long the tablet's recordings run.");
        Ffmpeg = c.CreateEntry("Ffmpeg", "", "ffmpeg", "Path to ffmpeg.exe for making MP4s (empty: look on PATH). Without it, recordings stay as frames.");
        KeepFrames = c.CreateEntry("KeepFrames", false, "Keep frames", "Keep the frames after the MP4 is made.");
        Sound = c.CreateEntry("Sound", Audio.Mode.Auto, "Sound",
            "Game: the game's own mix (Wwise). Pc: everything the PC plays (catches Heimdall's voice and other mods' sounds, and other apps too). Auto: the game's if it can, else the PC's. Off: silent.");
        Font = c.CreateEntry("Font", @"C:\Windows\Fonts\arialbd.ttf", "Font", "The font for labels, captions and cards (a .ttf).");
        Watermark = c.CreateEntry("Watermark", "", "Watermark", "Text in the top corner of every take (a mod's name, say); empty for none.");
        CardColour = c.CreateEntry("CardColour", "#2a1c12", "Card colour", "Background of title cards.");
        Accent = c.CreateEntry("Accent", "#F0B060", "Accent colour", "Colour of titles on cards.");
        Outro = c.CreateEntry("Outro", "", "Outro", "Text for a closing card on compiled videos (a link, say); empty for none.");
        Fade = c.CreateEntry("Fade", 0.3f, "Fade", "Seconds each take fades in and out.");
        Replay = c.CreateEntry("Replay", false, "Instant replay", "Keep the last seconds of your view in memory, to save when asked (admins only).");
        ReplaySeconds = c.CreateEntry("ReplaySeconds", 30f, "Replay seconds", "How much instant replay keeps.");
        ReplayFps = c.CreateEntry("ReplayFps", 15f, "Replay frames a second", "Frames a second instant replay keeps (5-30).");
        ReplayWidth = c.CreateEntry("ReplayWidth", 960, "Replay width", "Instant replay's picture width in pixels (16:9).");
    }

    public static string Root
    {
        get
        {
            var dir = string.IsNullOrWhiteSpace(Folder.Value) ? Path.Combine(MelonEnvironment.UserDataDirectory, "Reel") : Folder.Value.Trim();
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    // ffmpeg.exe from the setting, else the first on PATH; null if there's none.
    public static string FfmpegPath
    {
        get
        {
            var set = Ffmpeg.Value?.Trim().Trim('"');
            if (!string.IsNullOrEmpty(set)) return File.Exists(set) ? set : null;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Where(d => d.Length > 0))
            {
                try
                {
                    var p = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                    if (File.Exists(p)) return p;
                }
                catch (ArgumentException)
                {
                    // A malformed PATH entry.
                }
            }
            return null;
        }
    }
}
