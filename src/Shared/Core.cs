using System;
using MelonLoader;

namespace Reel;

// What both builds share: the log, and running callbacks without letting an exception into the game.
internal static class Core
{
    public const string Version = Build.Version;

    internal static MelonLogger.Instance Log { get; private set; }

    internal static void Init(MelonLogger.Instance log) => Log = log;

    internal static void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Error($"{what}: {e}");
        }
    }
}
