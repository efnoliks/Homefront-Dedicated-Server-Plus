using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

static class EmbeddedDotNetRuntime
{
    const string ResourceName = "HFDSP.DotNetRuntime-x86.zip";

    internal static string Prepare(string root, bool compact = false)
    {
        string existing = Path.Combine(root, "dotnet-x86");
        if (IsUsable(existing)) return existing;

        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
        {
            if (resource == null) throw new IOException("В этой сборке отсутствует встроенная среда .NET 10 x86.");
            string package;
            using (var sha = SHA256.Create())
                package = BitConverter.ToString(sha.ComputeHash(resource)).Replace("-", "");
            resource.Position = 0;

            string directory = Path.GetFullPath(Path.Combine(root, compact ? "rt" : "dotnet-x86-hfdsp"));
            if (compact) package = package.Substring(0, 16);
            string destination = Path.Combine(directory, package);
            if (IsUsable(destination)) return destination;
            if (Directory.Exists(destination))
                throw new IOException("Встроенная среда .NET повреждена. Переименуйте папку «" + destination + "» и повторите запуск.");

            Directory.CreateDirectory(directory);
            string staging = Path.Combine(directory, ".extract-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            try
            {
                using (var archive = new ZipArchive(resource, ZipArchiveMode.Read, true))
                    archive.ExtractToDirectory(staging);
                if (!IsUsable(staging)) throw new InvalidDataException("Встроенная среда .NET 10 x86 содержит неполный набор файлов.");
                try { Directory.Move(staging, destination); }
                catch (IOException) { if (!IsUsable(destination)) throw; }
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
            return destination;
        }
    }

    static bool IsUsable(string path)
    {
        string host = Path.Combine(path, "host", "fxr");
        string shared = Path.Combine(path, "shared", "Microsoft.NETCore.App");
        return IsX86Host(Path.Combine(path, "dotnet.exe")) && Directory.Exists(host) && Directory.Exists(shared) &&
            Directory.EnumerateDirectories(host, "10.*").Any(version => File.Exists(Path.Combine(version, "hostfxr.dll"))) &&
            Directory.EnumerateDirectories(shared, "10.*").Any(version =>
                File.Exists(Path.Combine(version, "coreclr.dll")) && File.Exists(Path.Combine(version, "hostpolicy.dll")) &&
                File.Exists(Path.Combine(version, "System.Private.CoreLib.dll")) &&
                File.Exists(Path.Combine(version, "Microsoft.NETCore.App.deps.json")));
    }

    static bool IsX86Host(string path)
    {
        if (!File.Exists(path)) return false;
        using (var binary = new BinaryReader(File.OpenRead(path)))
        {
            if (binary.BaseStream.Length < 64 || binary.ReadUInt16() != 0x5a4d) return false;
            binary.BaseStream.Position = 60;
            int header = binary.ReadInt32();
            if (header < 64 || header > binary.BaseStream.Length - 6) return false;
            binary.BaseStream.Position = header;
            return binary.ReadUInt32() == 0x4550 && binary.ReadUInt16() == 0x014c;
        }
    }
}
