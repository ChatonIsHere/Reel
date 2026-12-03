using System;
using System.Linq;
using MelonLoader;

[assembly: MelonInfo(typeof(Reel.ClientMod), "Reel", Reel.Core.Version, "ChatonIsHere", "https://github.com/ChatonIsHere/Reel")]
[assembly: MelonGame("Alta", "A Township Tale")]
[assembly: MelonOptionalDependencies("TabletUILib")]

namespace Reel;

// The client build: films what the server asks (from cameras of its own, never your screen), and what you ask from
// the tablet. Recordings go to UserData/Reel as MP4 (with ffmpeg) or frames; pictures as PNG.
public class ClientMod : MelonMod
{
    private static bool IsServer { get; } =
        Environment.GetCommandLineArgs().Any(a => string.Equals(a, "/start_server", StringComparison.OrdinalIgnoreCase));

    public override void OnInitializeMelon()
    {
        Core.Init(LoggerInstance);
        if (IsServer)
        {
            LoggerInstance.Warning("This is Reel's client build, on a server: it does nothing here. Install Reel.Server.");
            return;
        }
        ReelConfig.Init();
        Wire.Start();
        Wire.Received += Recorder.Handle;
        if (RegisteredMelons.Any(m => m.Info.Name == "TabletUILib")) AddTabletApp();
        var ffmpeg = ReelConfig.FfmpegPath;
        LoggerInstance.Msg($"Reel {Core.Version} (client): recordings to {ReelConfig.Root}, " + (ffmpeg != null ? $"MP4 with {ffmpeg}." : "as frames (no ffmpeg found)."));
    }

    // Apart, so TabletApp (and TabletUILib) only load when TabletUILib is installed.
    private static void AddTabletApp() => TabletApp.Add();

    public override void OnLateUpdate()
    {
        if (IsServer) return;
        Core.Guard("reel bodies", () => Avatars.Tick(Recorder.Recording || Replay.On));
        Core.Guard("reel", Recorder.Tick);
        Core.Guard("reel replay", Replay.Tick);
    }

    public override void OnApplicationQuit()
    {
        if (!IsServer) Recorder.Finish();
    }
}
