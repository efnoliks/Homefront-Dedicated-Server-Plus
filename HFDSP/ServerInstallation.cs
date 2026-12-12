using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

sealed class ServerInstallation
{
    const string SteamFolderName = "Homefront Dedicated Server";
    internal const string InstallUri = "steam://install/55280";
    internal readonly string Root;

    ServerInstallation(string root)
    {
        Root = root;
    }

    internal static ServerInstallation Open(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new IOException("Выберите папку Homefront Dedicated Server.");
        string root = Path.GetFullPath(path.Trim().Trim('"'));
        if (root.Length > Path.GetPathRoot(root).Length) root = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var directory = new DirectoryInfo(root);
        if (directory.Name.Equals("Binaries", StringComparison.OrdinalIgnoreCase) && directory.Parent != null)
            root = directory.Parent.FullName;

        string binaries = Path.Combine(root, "Binaries");
        string config = Path.Combine(root, "GCGame", "Config");
        if (!File.Exists(Path.Combine(binaries, "HFDedicated.exe")) || !Directory.Exists(config))
            throw new IOException("В папке должны быть Binaries\\HFDedicated.exe и GCGame\\Config.");

        return new ServerInstallation(root);
    }

    internal static ServerInstallation[] Discover(string launcherRoot, string previous, IEnumerable<string> steamRoots)
    {
        var candidates = new List<string> { previous };
        var location = new DirectoryInfo(launcherRoot);
        candidates.Add(location.FullName);
        candidates.Add(Path.Combine(location.FullName, "HFDSP-Bots"));
        candidates.Add(Path.Combine(location.FullName, SteamFolderName));
        if (location.Parent != null)
        {
            candidates.Add(location.Parent.FullName);
            candidates.Add(Path.Combine(location.Parent.FullName, "HFDSP-Bots"));
            candidates.Add(Path.Combine(location.Parent.FullName, SteamFolderName));
        }

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string steamRoot in steamRoots)
        {
            libraries.Add(steamRoot);
            string folders = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            foreach (Match match in Regex.Matches(ReadOptional(folders), @"(?im)^\s*""(?:path|\d+)""\s*""(?<directory>[^""\r\n]+)"""))
            {
                string library = match.Groups["directory"].Value.Replace(@"\\", @"\");
                if (Path.IsPathRooted(library)) libraries.Add(library);
            }
        }
        foreach (string library in libraries)
        {
            string apps = Path.Combine(library, "steamapps");
            string folder = Regex.Match(ReadOptional(Path.Combine(apps, "appmanifest_55280.acf")),
                @"""installdir""\s*""(?<name>[^""\\/:\r\n]+)""", RegexOptions.IgnoreCase).Groups["name"].Value;
            string common = Path.Combine(apps, "common");
            if (folder != "." && folder != ".." && folder.Length != 0)
            {
                candidates.Add(Path.Combine(common, folder));
                candidates.Add(Path.Combine(common, folder, "HFDSP-Bots"));
            }
            candidates.Add(Path.Combine(common, SteamFolderName));
            candidates.Add(Path.Combine(common, SteamFolderName, "HFDSP-Bots"));
        }

        var found = new Dictionary<string, ServerInstallation>(StringComparer.OrdinalIgnoreCase);
        var installations = new List<ServerInstallation>();
        foreach (string candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;
            try
            {
                var server = Open(candidate);
                if (found.ContainsKey(server.Root)) continue;
                found.Add(server.Root, server);
                installations.Add(server);
            }
            catch (Exception error) { if (!IsUnavailable(error)) throw; }
        }
        return installations.ToArray();
    }

    static bool IsUnavailable(Exception error)
    {
        return error is IOException || error is UnauthorizedAccessException || error is ArgumentException ||
            error is NotSupportedException || error is SecurityException;
    }

    internal static string[] SteamRoots()
    {
        return new[]
        {
            RegistryPath(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
            RegistryPath(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
            RegistryPath(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam")
        }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static string RegistryPath(RegistryKey hive, string path, string value)
    {
        try { using (var key = hive.OpenSubKey(path)) return key == null ? null : key.GetValue(value) as string; }
        catch (UnauthorizedAccessException) { return null; }
        catch (SecurityException) { return null; }
    }

    internal static string ReadOptional(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : ""; }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
}
