using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

static class ValveRuntime
{
    internal static readonly string[] Libraries = { "steamclient.dll", "tier0_s.dll", "vstdlib_s.dll" };

    internal static bool HasLibraries(string directory)
    {
        return Libraries.All(name => File.Exists(Path.Combine(directory, name)));
    }

    internal static void Verify(string library)
    {
        var file = new TrustFile { Size = Marshal.SizeOf(typeof(TrustFile)), Path = library };
        IntPtr pointer = Marshal.AllocHGlobal(file.Size);
        Marshal.StructureToPtr(file, pointer, false);
        try
        {
            var data = new TrustData
            {
                Size = Marshal.SizeOf(typeof(TrustData)), UI = 2, Choice = 1,
                File = pointer, Flags = 0x1000 // WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref data) == 0)
            {
                using (var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(library)))
                    if (signer.GetNameInfo(X509NameType.SimpleName, false) == "Valve Corp.") return;
            }
        }
        finally
        {
            Marshal.DestroyStructure(pointer, typeof(TrustFile));
            Marshal.FreeHGlobal(pointer);
        }
        throw new InvalidDataException("Не удалось подтвердить подпись Valve у файла Steam: " + library);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct TrustFile
    {
        public int Size;
        public string Path;
        public IntPtr Handle, Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public int Size;
        public IntPtr Policy, Client;
        public int UI, Revocation, Choice;
        public IntPtr File;
        public int StateAction;
        public IntPtr StateData, Url;
        public int Flags, Context;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);
}
