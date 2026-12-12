using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Hfdsp.EngineProbe;

// The native bootstrap owns these pointers for the lifetime of the server.
[StructLayout(LayoutKind.Sequential)]
public unsafe struct HostApi
{
    public int Version, Bytes;
    public nint Objects, Names, World;
    public char* Executable;
    public delegate* unmanaged[Cdecl]<byte*, void> Log;
    public delegate* unmanaged[Cdecl]<nint, nint, void*, uint*, int> CallEvent;
}

public static unsafe class Loader
{
    const string SupportedServer = "1FDCFC0B2FF727D7A5897A4079A3E3EE9C0D518AE1F4AD4473E0BA2A437D9AAA";
    static HostApi* host;
    static DedicatedGame? game;
    static BotPipe? control;
    static string? failure;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    public static nint Initialize(HostApi* native)
    {
        if (native == null || IntPtr.Size != 4 || native->Version != 1 || native->Bytes != sizeof(HostApi)) return 0;
        host = native;
        try
        {
            using var executable = File.OpenRead(new string(native->Executable));
            if (Convert.ToHexString(SHA256.HashData(executable)) != SupportedServer)
                throw new InvalidOperationException("unsupported dedicated server build");

            string? pipe = Environment.GetEnvironmentVariable("HFDSP_BOTS_PIPE");
            bool managedByLauncher = pipe != null && Guid.TryParseExact(pipe, "N", out _);
            game = new DedicatedGame(native, !managedByLauncher && Environment.GetEnvironmentVariable("HFDSP_PROBE_RESPAWN") == "1", Log);
            if (managedByLauncher)
            {
                control = new BotPipe(pipe!, Log);
                _ = control.Listen();
                Log("ready for launcher commands");
            }
            else
            {
                if (!byte.TryParse(Environment.GetEnvironmentVariable("HFDSP_PROBE_TEAM"), out byte team) || team > 1)
                    return 0;
                game.AddProbe(team);
                Log("ready; single dummy requested");
            }
            return (nint)(delegate* unmanaged[Cdecl]<float, void>)&Tick;
        }
        catch (Exception error) { Log(error.Message); return 0; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Tick(float seconds)
    {
        try
        {
            game?.Update(Environment.TickCount64);
        }
        catch (Exception error)
        {
            game = null;
            failure = "Модуль болванчиков остановлен: " + error.Message;
            Log("stopped after an engine error: " + error.Message);
        }
        control?.ProcessOne(game, failure);
    }

    static void Log(string message)
    {
        byte[] line = Encoding.UTF8.GetBytes("[HFDSP engine probe] " + message + '\0');
        fixed (byte* bytes = line) host->Log(bytes);
    }
}
