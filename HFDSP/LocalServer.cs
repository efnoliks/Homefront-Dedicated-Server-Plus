using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Hfdsp.Sandbox;

static class LocalServer
{
    internal const int QueryPort = 27015;
    const string HomefrontAppId = "55100";

    internal static string DataDirectory(string launcher)
    {
        return Path.Combine(launcher, "HFDSP-Data");
    }

    static string FindRuntime(string data)
    {
        return ServerInstallation.SteamRoots().Concat(new[] { Path.Combine(data, "Steam"), Path.Combine(data, "SteamCMD") })
            .FirstOrDefault(ValveRuntime.HasLibraries);
    }

    internal static Process Start(string launcher, string source, BotAdminProfile profile, out NamespaceBox sandbox,
        out string pipe)
    {
        sandbox = null;
        pipe = null;
        DedicatedCommand.CheckServerAvailable();
        string data = DataDirectory(launcher);
        Directory.CreateDirectory(data);
        data = NamespaceBox.ShortPath(data);
        string runtime = FindRuntime(data);
        if (runtime == null)
            throw new FileNotFoundException("Не найдены библиотеки Valve. Установите обычный Steam и откройте его один раз для обновления.");

        string cache = Path.Combine(data, "Steam");
        foreach (string name in ValveRuntime.Libraries)
        {
            string library = Path.Combine(runtime, name);
            if (!string.Equals(Path.GetFullPath(runtime), cache, StringComparison.OrdinalIgnoreCase)) Copy(library, cache);
        }

        string key;
        using (var hash = SHA256.Create())
            key = BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(source.ToUpperInvariant()))).Replace("-", "");
        string root = Path.Combine(data, "LocalServer", key.Substring(0, 16));
        string bins = Path.Combine(root, "Binaries");
        string sourceBins = Path.Combine(source, "Binaries");
        string channel = EngineBotModule.SupportsServer(Path.Combine(sourceBins, "HFDedicated.exe")) ? Guid.NewGuid().ToString("N") : null;
        foreach (string file in Directory.EnumerateFiles(sourceBins))
            if (!ValveRuntime.Libraries.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase) &&
                !Path.GetFileName(file).Equals("msimg32.dll", StringComparison.OrdinalIgnoreCase)) Copy(file, bins);
        string appId = Path.Combine(bins, "steam_appid.txt");
        // Steam supplies the application context when it starts the original launcher.
        if (!File.Exists(appId)) File.WriteAllText(appId, HomefrontAppId + Environment.NewLine, Encoding.ASCII);
        foreach (string name in ValveRuntime.Libraries)
        {
            Copy(Path.Combine(cache, name), bins);
            ValveRuntime.Verify(Path.Combine(bins, name));
        }

        CopyTree(Path.Combine(source, "Engine"), Path.Combine(root, "Engine"));
        foreach (string name in new[] { "CookedPC", "CookedWindows" })
            CopyTree(Path.Combine(source, "GCGame", name), Path.Combine(root, "GCGame", name));
        string config = Path.Combine(root, "GCGame", "Config");
        foreach (string file in Directory.EnumerateFiles(Path.Combine(source, "GCGame", "Config"))) Copy(file, config);

        var local = new BotAdminProfile(root, profile.Name);
        profile.EnsureAdminPassword();
        foreach (string file in Directory.EnumerateFiles(profile.DirectoryPath))
            if (!Path.GetFileName(file).Equals("LocalBanlist.ini", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(local.DirectoryPath, "LocalBanlist.ini"))) Copy(file, local.DirectoryPath, true);
        IPAddress bind;
        if (IPAddress.TryParse(local.Read("IPAddress"), out bind) && IPAddress.IsLoopback(bind))
            local.SaveSettings(new Dictionary<string, string> { { "iSteamAuthorizePort", "8796" }, { "bInternet", "False" } });
        local.EnsureVacOff();
        local.ConfigureLocalLobby();

        Dictionary<string, string> variables = null;
        if (channel != null)
        {
            EngineBotModule.Install(bins);
            string dotnet = NamespaceBox.ShortPath(EmbeddedDotNetRuntime.Prepare(data, true));
            variables = new Dictionary<string, string>
            {
                { "HFDSP_BOTS_PIPE", channel }, { "DOTNET_ROOT(x86)", dotnet },
                { "DOTNET_ROOT_X86", dotnet }, { "DOTNET_ROOT", dotnet }
            };
        }
        else File.Delete(Path.Combine(bins, "msimg32.dll"));

        var box = new NamespaceBox();
        try
        {
            DedicatedCommand.CheckServerAvailable();
            using (var child = box.Start(Path.Combine(bins, "HFDedicated.exe"), variables, true, DedicatedCommand.Arguments(local, local: true)))
            {
                var process = Process.GetProcessById(checked((int)child.Id));
                sandbox = box;
                pipe = channel;
                return process;
            }
        }
        catch { box.Dispose(); throw; }
    }

    static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.EnumerateFiles(source)) Copy(file, destination);
        foreach (string child in Directory.EnumerateDirectories(source))
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                CopyTree(child, Path.Combine(destination, Path.GetFileName(child)));
    }

    static void Copy(string source, string directory, bool overwrite = false)
    {
        Directory.CreateDirectory(directory);
        string target = Path.Combine(directory, Path.GetFileName(source));
        var existing = new FileInfo(target);
        var original = new FileInfo(source);
        if (!overwrite && existing.Exists && existing.Length == original.Length && existing.LastWriteTimeUtc == original.LastWriteTimeUtc) return;
        string staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, staging);
            File.SetAttributes(staging, FileAttributes.Normal);
            if (existing.Exists) File.Replace(staging, target, null);
            else File.Move(staging, target);
        }
        finally { File.Delete(staging); }
    }
}
