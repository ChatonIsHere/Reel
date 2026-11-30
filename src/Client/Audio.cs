using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Reel;

// Sound for a take, to a WAV beside its frames. Game: the game's own mix, through Wwise's output capture (only the
// game; misses sounds mods play straight to Windows, like Heimdall's voice). Pc: everything the PC plays, through
// Windows' loopback capture of the default output device. Auto tries the game's first.
internal static class Audio
{
    public enum Mode { Auto, Game, Pc, Off }

    private static string _file;
    private static bool _game;
    private static Loopback _pc;

    // Starts capturing into this file; false when there's no sound to capture (Off, or nothing worked).
    public static bool Start(string file)
    {
        Stop();
        var mode = ReelConfig.Sound.Value;
        if (mode == Mode.Off) return false;
        _file = file;
        if (mode is Mode.Auto or Mode.Game && StartGame(file)) return true;
        if (mode is Mode.Auto or Mode.Pc)
        {
            try
            {
                _pc = new Loopback(file);
                return true;
            }
            catch (Exception e)
            {
                Core.Log.Warning($"Couldn't record the PC's sound: {e.Message}");
                _pc = null;
            }
        }
        _file = null;
        return false;
    }

    // Stops; returns the WAV's path (it may take a moment to appear for the game's capture), or null.
    public static string Stop()
    {
        var file = _file;
        _file = null;
        if (_game)
        {
            _game = false;
            try
            {
                AkSoundEngine.StopOutputCapture();
            }
            catch (Exception e)
            {
                Core.Log.Warning($"Wwise output capture didn't stop: {e.Message}");
            }
        }
        if (_pc != null)
        {
            _pc.Dispose();
            _pc = null;
        }
        return file;
    }

    private static bool StartGame(string file)
    {
        try
        {
            var result = AkSoundEngine.StartOutputCapture(file);
            if (result != AKRESULT.AK_Success)
            {
                Core.Log.Warning($"The game's sound can't be captured here (Wwise said {result}).");
                return false;
            }
            _game = true;
            return true;
        }
        catch (Exception e)
        {
            Core.Log.Warning($"The game's sound can't be captured here: {e.Message}");
            return false;
        }
    }

    // Windows loopback capture (WASAPI) of the default output device, on a thread of its own, to a WAV in the device's
    // own format. Windows sends nothing while nothing plays, so the gaps are filled with silence to keep time.
    private sealed class Loopback : IDisposable
    {
        private readonly Thread _thread;
        private volatile bool _stop;
        private readonly IAudioClient _client;
        private readonly IAudioCaptureClient _capture;
        private readonly FileStream _out;
        private readonly int _block, _rate;
        private long _frames;

        public Loopback(string file)
        {
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            Check(enumerator.GetDefaultAudioEndpoint(0, 0, out var device), "no output device");
            var iid = typeof(IAudioClient).GUID;
            Check(device.Activate(ref iid, 23, IntPtr.Zero, out var client), "no audio client");
            _client = (IAudioClient)client;
            Check(_client.GetMixFormat(out var format), "no mix format");
            var header = new byte[18 + Marshal.ReadInt16(format, 16)];
            Marshal.Copy(format, header, 0, header.Length);
            _block = Marshal.ReadInt16(format, 12);
            _rate = Marshal.ReadInt32(format, 4);
            Check(_client.Initialize(0, 0x20000, 10_000_000, 0, format, IntPtr.Zero), "can't start loopback");
            Marshal.FreeCoTaskMem(format);
            var cid = typeof(IAudioCaptureClient).GUID;
            Check(_client.GetService(ref cid, out var capture), "no capture client");
            _capture = (IAudioCaptureClient)capture;
            _out = new FileStream(file, FileMode.Create, FileAccess.Write);
            WriteHeader(header, 0);
            Check(_client.Start(), "can't start");
            _thread = new Thread(Run) { IsBackground = true, Name = "Reel sound" };
            _thread.Start();
        }

        private void Run()
        {
            var started = DateTime.UtcNow;
            var buffer = new byte[0];
            try
            {
                while (!_stop)
                {
                    Thread.Sleep(10);
                    while (_capture.GetNextPacketSize(out int packet) == 0 && packet > 0)
                    {
                        if (_capture.GetBuffer(out var data, out int frames, out int flags, out _, out _) != 0) break;
                        int bytes = frames * _block;
                        if (buffer.Length < bytes) buffer = new byte[bytes];
                        if ((flags & 2) != 0) Array.Clear(buffer, 0, bytes);
                        else Marshal.Copy(data, buffer, 0, bytes);
                        _out.Write(buffer, 0, bytes);
                        _frames += frames;
                        _capture.ReleaseBuffer(frames);
                    }
                    // Silence for the time nothing was played (more than a twentieth of a second behind).
                    long due = (long)((DateTime.UtcNow - started).TotalSeconds * _rate);
                    if (due - _frames > _rate / 20)
                    {
                        int gap = (int)(due - _frames);
                        var zeros = new byte[gap * _block];
                        _out.Write(zeros, 0, zeros.Length);
                        _frames += gap;
                    }
                }
            }
            catch (Exception e)
            {
                Core.Log.Warning($"PC sound capture stopped: {e.Message}");
            }
        }

        public void Dispose()
        {
            _stop = true;
            _thread?.Join(1000);
            try
            {
                _client.Stop();
            }
            catch
            {
                // Already gone.
            }
            long data = _frames * _block;
            _out.Position = 0;
            var header = new byte[0];
            _out.Position = 4;
            WriteInt((int)Math.Min(int.MaxValue, _out.Length - 8));
            _out.Position = _dataSizeAt;
            WriteInt((int)Math.Min(int.MaxValue, data));
            _out.Dispose();
            Marshal.ReleaseComObject(_capture);
            Marshal.ReleaseComObject(_client);
        }

        private long _dataSizeAt;

        // RIFF/WAVE with the device's format chunk as it is (often WAVE_FORMAT_EXTENSIBLE float), then data.
        private void WriteHeader(byte[] fmt, int dataBytes)
        {
            WriteAscii("RIFF");
            WriteInt(0);
            WriteAscii("WAVE");
            WriteAscii("fmt ");
            WriteInt(fmt.Length);
            _out.Write(fmt, 0, fmt.Length);
            WriteAscii("data");
            _dataSizeAt = _out.Position;
            WriteInt(dataBytes);
        }

        private void WriteAscii(string s)
        {
            foreach (char c in s) _out.WriteByte((byte)c);
        }

        private void WriteInt(int v) => _out.Write(BitConverter.GetBytes(v), 0, 4);

        private static void Check(int hr, string what)
        {
            if (hr != 0) throw new InvalidOperationException($"{what} (0x{hr:X8})");
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int padding);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long devicePosition, out long qpcPosition);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
}
