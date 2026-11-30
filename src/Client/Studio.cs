using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Reel;

// Finished video with ffmpeg: each take gets its sound, fades, label, captions and watermark; cards match; Compile
// joins a session with an intro and outro. Runs on the writer thread.
internal static class Studio
{
    public struct Caption
    {
        public float At, Seconds;
        public string Text;
    }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Frames (and a WAV, if any) to a finished take. Returns the MP4, or null (frames kept).
    public static string Take(string dir, float fps, int frames, string label, List<Caption> captions, string wav, string[] wavSearch)
    {
        var ffmpeg = ReelConfig.FfmpegPath;
        if (ffmpeg == null)
        {
            Recorder.Notify($"frames saved in {dir} (install ffmpeg, or set [Reel] Ffmpeg, for an MP4).");
            return null;
        }
        float length = frames / fps;
        wav = FindSound(wav, wavSearch);
        float fade = Math.Min(ReelConfig.Fade.Value, length / 3f);
        var video = new List<string> { $"fade=t=in:st=0:d={F(fade)}", $"fade=t=out:st={F(length - fade)}:d={F(fade)}" };
        var font = Font();
        if (font != null)
        {
            if (!string.IsNullOrWhiteSpace(label))
                video.Add(Text(font, label, "h/22", "white", "h/34", "h-h/11", box: true));
            foreach (var c in captions ?? new List<Caption>())
                video.Add(Text(font, c.Text, "h/18", "white", "(w-text_w)/2", "h*0.74", box: true,
                    enable: $"between(t,{F(c.At)},{F(c.At + c.Seconds)})"));
            if (!string.IsNullOrWhiteSpace(ReelConfig.Watermark.Value))
                video.Add(Text(font, ReelConfig.Watermark.Value, "h/30", "white@0.7", "w-text_w-h/30", "h/30", box: false));
        }
        var mp4 = dir + ".mp4";
        var args = $"-y -v error -framerate {F(fps)} -i \"{Path.Combine(dir, "%05d.jpg")}\" "
            + (wav != null ? $"-i \"{wav}\" " : "-f lavfi -i anullsrc=r=48000:cl=stereo ")
            + $"-vf \"{string.Join(",", video)}\" "
            + (wav != null ? $"-af \"afade=t=in:st=0:d={F(fade)},afade=t=out:st={F(Math.Max(0f, length - fade))}:d={F(fade)}\" " : "")
            + $"-t {F(length)} " + Encoding(fps) + $" \"{mp4}\"";
        if (!Run(ffmpeg, args, out var errors) || !File.Exists(mp4))
        {
            Recorder.Notify($"ffmpeg couldn't make {mp4}; frames kept in {dir}. {errors}");
            return null;
        }
        if (!ReelConfig.KeepFrames.Value)
        {
            Directory.Delete(dir, true);
            if (wav != null) Try(() => File.Delete(wav));
        }
        Recorder.Notify($"video saved: {mp4}{(wav == null && ReelConfig.Sound.Value != Audio.Mode.Off ? " (no sound was captured)" : "")}");
        return mp4;
    }

    // A title card: the title large in the accent colour, a line under it, on the card colour, with silence.
    public static string Card(string path, string title, string sub, float seconds, int width, int height, float fps)
    {
        var ffmpeg = ReelConfig.FfmpegPath;
        var font = Font();
        if (ffmpeg == null || font == null)
        {
            Recorder.Notify(ffmpeg == null ? "cards need ffmpeg." : $"cards need a font: {ReelConfig.Font.Value} isn't there.");
            return null;
        }
        seconds = Math.Max(1f, seconds);
        var video = new List<string>
        {
            Text(font, title, "h/9", Colour(ReelConfig.Accent.Value), "(w-text_w)/2", "h*0.36", box: false),
            $"fade=t=in:st=0:d=0.4", $"fade=t=out:st={F(seconds - 0.4f)}:d=0.4",
        };
        if (!string.IsNullOrWhiteSpace(sub)) video.Insert(1, Text(font, sub, "h/22", "white", "(w-text_w)/2", "h*0.56", box: false));
        var args = $"-y -v error -f lavfi -i color=c={Colour(ReelConfig.CardColour.Value)}:s={width}x{height}:r={F(fps)}:d={F(seconds)} "
            + "-f lavfi -i anullsrc=r=48000:cl=stereo "
            + $"-vf \"{string.Join(",", video)}\" -t {F(seconds)} " + Encoding(fps) + $" \"{path}\"";
        if (!Run(ffmpeg, args, out var errors) || !File.Exists(path))
        {
            Recorder.Notify($"ffmpeg couldn't make the card {path}. {errors}");
            return null;
        }
        return path;
    }

    // The parts, in order, between an intro card and an outro card (when the outro text is set), as one video.
    public static string Compile(List<string> parts, string path, string title, string sub, int width, int height, float fps)
    {
        var ffmpeg = ReelConfig.FfmpegPath;
        if (ffmpeg == null || parts.Count == 0)
        {
            Recorder.Notify(ffmpeg == null ? "a compiled video needs ffmpeg." : "nothing to compile yet: film some takes first.");
            return null;
        }
        var all = new List<string>();
        var temp = new List<string>();
        if (!string.IsNullOrWhiteSpace(title) && Card(path + ".intro.mp4", title, sub, 3f, width, height, fps) is { } intro)
        {
            all.Add(intro);
            temp.Add(intro);
        }
        all.AddRange(parts.Where(File.Exists));
        if (!string.IsNullOrWhiteSpace(ReelConfig.Outro.Value) && Card(path + ".outro.mp4", ReelConfig.Outro.Value, "", 3f, width, height, fps) is { } outro)
        {
            all.Add(outro);
            temp.Add(outro);
        }
        var list = path + ".txt";
        File.WriteAllLines(list, all.Select(p => $"file '{p.Replace("\\", "/").Replace("'", "'\\''")}'"));
        temp.Add(list);
        bool ok = Run(ffmpeg, $"-y -v error -f concat -safe 0 -i \"{list}\" -c copy \"{path}\"", out var errors) && File.Exists(path);
        foreach (var t in temp) Try(() => File.Delete(t));
        Recorder.Notify(ok ? $"compiled video saved: {path} ({all.Count} parts)" : $"ffmpeg couldn't compile {path}. {errors}");
        return ok ? path : null;
    }

    // Every take and card the same way, so they join without re-encoding.
    private static string Encoding(float fps) =>
        $"-r {F(fps)} -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p -c:a aac -b:a 160k -ar 48000 -ac 2";

    // drawtext reading its words from a file (no escaping of what people type), with a dark box behind when asked.
    private static string Text(string font, string text, string size, string colour, string x, string y, bool box, string enable = null)
    {
        var file = Path.Combine(ReelConfig.Root, "text", Guid.NewGuid().ToString("N") + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, text ?? "");
        Pending.Add(file);
        var s = $"drawtext=fontfile='{FilterPath(font)}':textfile='{FilterPath(file)}':expansion=none:fontsize={size}:fontcolor={colour}:x={x}:y={y}";
        if (box) s += ":box=1:boxcolor=black@0.45:boxborderw=12";
        if (enable != null) s += $":enable='{enable}'";
        return s;
    }

    private static readonly List<string> Pending = new();

    private static bool Run(string ffmpeg, string args, out string errors)
    {
        try
        {
            var p = new ProcessStartInfo(ffmpeg, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            using var proc = Process.Start(p);
            errors = proc.StandardError.ReadToEnd().Trim();
            proc.WaitForExit();
            return proc.ExitCode == 0;
        }
        catch (Exception e)
        {
            errors = e.Message;
            return false;
        }
        finally
        {
            foreach (var f in Pending) Try(() => File.Delete(f));
            Pending.Clear();
        }
    }

    // The take's WAV: where it was asked for, or (Wwise writes its capture relative to its own base path) under the
    // game's folders; it can take a moment to be finished.
    private static string FindSound(string wav, string[] search)
    {
        if (wav == null) return null;
        for (int i = 0; i < 30; i++)
        {
            if (File.Exists(wav) && new FileInfo(wav).Length > 44) return wav;
            foreach (var root in search ?? new string[0])
            {
                try
                {
                    var found = Directory.Exists(root) ? Directory.GetFiles(root, Path.GetFileName(wav), SearchOption.AllDirectories).FirstOrDefault() : null;
                    if (found != null)
                    {
                        Thread.Sleep(300);
                        File.Move(found, wav);
                        return wav;
                    }
                }
                catch (Exception)
                {
                    // Still being written, or a folder we can't read.
                }
            }
            Thread.Sleep(100);
        }
        return null;
    }

    private static string Font()
    {
        var f = ReelConfig.Font.Value?.Trim().Trim('"');
        return !string.IsNullOrEmpty(f) && File.Exists(f) ? f : null;
    }

    private static string FilterPath(string path) => path.Replace("\\", "/").Replace(":", "\\:");

    private static string Colour(string c) => (c ?? "").Trim().StartsWith("#") ? "0x" + c.Trim().Substring(1) : c.Trim();

    private static string F(float v) => v.ToString("0.###", Inv);

    private static void Try(Action a)
    {
        try
        {
            a();
        }
        catch (Exception)
        {
            // Left behind: harmless.
        }
    }
}
