using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

sealed class BotAdminProfile
{
    internal const string DefaultName = "HFDSPBots";
    internal const string StockName = "HFDSP";
    const string Prefix = "DedicatedProfile_";
    static readonly string[] ProfileFiles = { "DedicatedPlaylist", "DefaultEngine.ini", "DefaultInput.ini",
        "GCEngine.ini", "GCInput.ini", "GlobalBanlist.ini", "LocalBanlist.ini", "HFDSP.ini" };
    static readonly Encoding FileEncoding = Encoding.GetEncoding(28591);
    static readonly Regex CustomPlaylist = new Regex(@"(?im)^\[CustomPlaylist\][ \t]*\r?\n(?<body>[\s\S]*?)(?=^\[|\z)");
    static readonly Regex MapLine = new Regex(@"(?im)^[ \t]*Map[ \t]*=[ \t]*(?<value>[^\r\n]+)(?:\r?\n|\z)");
    readonly string path;
    internal readonly string Name;
    internal string DirectoryPath { get { return Path.GetDirectoryName(path); } }
    internal string ConfigName { get { return Prefix + Name; } }
    internal bool CanArchive
    {
        get { return !new[] { DefaultName, StockName, "DefaultProfile" }.Contains(Name, StringComparer.OrdinalIgnoreCase); }
    }

    public BotAdminProfile(string root, string name = DefaultName)
    {
        ValidateName(name);
        Name = name;
        path = Path.Combine(ConfigRoot(root), Prefix + name, "DedicatedPlaylist");
    }

    static string ConfigRoot(string root) { return Path.Combine(root, "GCGame", "Config"); }

    static void ValidateName(string name)
    {
        if (name == null || !Regex.IsMatch(name, @"\A[A-Za-z0-9_-]{1,32}\z"))
            throw new InvalidDataException("Для имени профиля используйте до 32 латинских букв, цифр, дефисов или подчёркиваний.");
    }

    internal static string[] Names(string root)
    {
        return Directory.EnumerateDirectories(ConfigRoot(root), Prefix + "*")
            .Where(item => File.Exists(Path.Combine(item, "DedicatedPlaylist")))
            .Select(item => Path.GetFileName(item).Substring(Prefix.Length))
            .Where(name => Regex.IsMatch(name, @"\A[A-Za-z0-9_-]{1,32}\z") &&
                !name.Equals("DefaultProfile", StringComparison.OrdinalIgnoreCase))
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static BotAdminProfile Selected(string root, string defaultName = DefaultName)
    {
        string selection = Path.Combine(root, "hfdsp-profile.txt");
        string name = File.Exists(selection) ? File.ReadAllText(selection).Trim() : defaultName;
        return new BotAdminProfile(root, Names(root).FirstOrDefault(candidate =>
            candidate.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? defaultName);
    }

    internal void Remember(string root)
    {
        WriteAtomic(Path.Combine(root, "hfdsp-profile.txt"), Encoding.UTF8.GetBytes(Name));
    }

    internal BotAdminProfile Create(string root, string name)
    {
        var target = new BotAdminProfile(root, name);
        if (Directory.Exists(target.DirectoryPath))
            throw new IOException("Профиль с таким именем уже существует.");
        string temporary = target.DirectoryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(temporary);
        try
        {
            CopyProfile(DirectoryPath, temporary);
            Directory.Move(temporary, target.DirectoryPath);
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                foreach (string file in ProfileFiles) File.Delete(Path.Combine(temporary, file));
                Directory.Delete(temporary);
            }
        }
        return target;
    }

    internal void Archive(string root)
    {
        if (!CanArchive)
            throw new InvalidOperationException("Основной профиль нельзя удалить.");
        string archive = Path.Combine(root, "Backups", "Profiles");
        Directory.CreateDirectory(archive);
        Directory.Move(DirectoryPath, Path.Combine(archive, Name + "-" + Guid.NewGuid().ToString("N")));
    }

    internal int InitialBots
    {
        get
        {
            int count;
            return int.TryParse(ReadOption("InitialBots"), out count) && count >= 0 && count <= 16 ? count : 4;
        }
        set { WriteOption("InitialBots", value.ToString()); }
    }

    internal int StartupBots
    {
        get
        {
            int count;
            if (int.TryParse(ReadOption("StartupBots"), out count) && count >= 0 && count <= 16) return count;
            return ReadOption("LocalBots").Equals("true", StringComparison.OrdinalIgnoreCase) ? InitialBots : 0;
        }
        set { WriteOption("StartupBots", value.ToString()); }
    }

    string ReadOption(string key)
    {
        string file = Path.Combine(DirectoryPath, "HFDSP.ini");
        return File.Exists(file) ? Setting(key).Match(File.ReadAllText(file)).Groups["value"].Value.Trim() : "";
    }

    void WriteOption(string key, string value)
    {
        string file = Path.Combine(DirectoryPath, "HFDSP.ini");
        string contents = File.Exists(file) ? File.ReadAllText(file) : "";
        string next = Set(contents, "\r\n", key, value);
        if (next != contents) WriteAtomic(file, Encoding.UTF8.GetBytes(next));
    }

    static void CopyProfile(string source, string destination)
    {
        foreach (string file in ProfileFiles)
        {
            string from = Path.Combine(source, file);
            string to = Path.Combine(destination, file);
            if (File.Exists(from) && !File.Exists(to)) File.Copy(from, to);
        }
    }

    public string Read(string key)
    {
        return DecodeTitle(ReadRaw(key));
    }

    public string ReadRaw(string key)
    {
        return Setting(key).Match(ReadBody(ReadFile()).Value).Groups["value"].Value.Trim();
    }

    internal Dictionary<string, string> Settings(IEnumerable<string> keys)
    {
        string contents = ReadFile();
        string body = ReadBody(contents).Value;
        Group motd = Section(contents, "MOTD");
        return keys.ToDictionary(key => key, key => DecodeTitle(Setting(key).Match(
            key == "Message" ? motd.Value : body).Groups["value"].Value.Trim()), StringComparer.OrdinalIgnoreCase);
    }

    public int ReadPort(string key, int fallback, bool allowZero = false)
    {
        string value = Read(key);
        if (value.Length == 0) return fallback;
        int port;
        if (!int.TryParse(value, out port) || port < (allowZero ? 0 : 1) || port > 65535)
            throw new InvalidDataException("Проверьте порт " + key + " в профиле сервера.");
        return port;
    }

    public string EnsureAdminPassword()
    {
        string password = ReadRaw("AdminPassword");
        if (password.Length != 0) return password;
        password = Guid.NewGuid().ToString("N");
        Update((body, newline) => Set(body, newline, "AdminPassword", password));
        return password;
    }

    internal void EnsureVacOff()
    {
        if (!ReadRaw("bVAC").Equals("false", StringComparison.OrdinalIgnoreCase))
            Update((body, newline) => Set(body, newline, "bVAC", "False"));
        foreach (string file in new[] { "GCEngine.ini", "DefaultEngine.ini" })
        {
            string engine = Path.Combine(DirectoryPath, file);
            string contents = FileEncoding.GetString(File.ReadAllBytes(engine));
            const string sectionName = "OnlineSubsystemSteamworks.OnlineSubsystemSteamworks";
            Group section = Section(contents, sectionName);
            if (Setting("bUseVAC").Match(section.Value).Groups["value"].Value.Trim()
                .Equals("false", StringComparison.OrdinalIgnoreCase)) continue;
            string newline = contents.Contains("\r\n") ? "\r\n" : "\n";
            string updated = section.Success ? contents.Remove(section.Index, section.Length)
                .Insert(section.Index, Set(section.Value, newline, "bUseVAC", "false")) :
                contents.TrimEnd('\r', '\n') + newline + "[" + sectionName + "]" + newline + "bUseVAC=false" + newline;
            WriteAtomic(engine, FileEncoding.GetBytes(updated));
        }
    }

    // Applied only to the launcher's working copy. Small local matches can be
    // below the stock lobby's player threshold for the entire intermission.
    internal void ConfigureLocalLobby()
    {
        foreach (string file in new[] { "GCEngine.ini", "DefaultEngine.ini" })
        {
            string path = Path.Combine(DirectoryPath, file);
            string contents = FileEncoding.GetString(File.ReadAllBytes(path));
            const string sectionName = "GCGame.FL2GameIntermission";
            Group section = Section(contents, sectionName);
            string newline = contents.Contains("\r\n") ? "\r\n" : "\n";
            string body = Set(section.Value, newline, "MinPlayerWaitTime", "1");
            body = Set(body, newline, "IntermissionLobbyTime", "5");
            body = Set(body, newline, "MatchBeginTime", "2");
            if (body == section.Value) continue;
            string updated = section.Success ? contents.Remove(section.Index, section.Length).Insert(section.Index, body)
                : contents + newline + "[" + sectionName + "]" + newline + body;
            WriteAtomic(path, FileEncoding.GetBytes(updated));
        }
    }

    public string[] Rotation()
    {
        return MapLine.Matches(ReadBody(ReadFile()).Value).Cast<Match>()
            .Select(match => match.Groups["value"].Value.Trim()).ToArray();
    }

    public MapOption[] AvailableMaps()
    {
        var choices = new List<MapOption>();
        var sections = Regex.Matches(ReadFile(), @"(?im)^\[(?<kind>Map|TDMMap|GCBCMap|TDMBCMap) \d+\][ \t]*\r?\n(?<body>[\s\S]*?)(?=^\[|\z)");
        foreach (Match section in sections)
        {
            string kind = section.Groups["kind"].Value.ToUpperInvariant();
            string mode = kind == "MAP" ? "FL" : kind == "TDMMAP" ? "TDM" : kind == "GCBCMAP" ? "FL,BC" : "TDM,BC";
            string body = section.Groups["body"].Value;
            string name = Setting("Name").Match(body).Groups["value"].Value.Trim();
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9_-]+\z")) continue;
            string label = DecodeTitle(Setting("Title").Match(body).Groups["value"].Value.Trim());
            choices.Add(new MapOption("fl-" + name + "?GameMode=" + mode, mode, label.Length == 0 ? name : label));
        }
        return choices.GroupBy(choice => choice.Code, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToArray();
    }

    static string DecodeTitle(string value)
    {
        byte[] bytes = FileEncoding.GetBytes(value);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1251).GetString(bytes); }
    }

    internal void SaveSettings(IDictionary<string, string> values)
    {
        string contents = ReadFile();
        string newline = contents.Contains("\r\n") ? "\r\n" : "\n";
        Group playlist = ReadBody(contents);
        string body = playlist.Value;
        foreach (var item in values.Where(item => item.Key != "Message"))
        {
            string value = item.Key == "AdminPassword" && item.Value.Length == 0 ? Guid.NewGuid().ToString("N") : item.Value;
            if (DecodeTitle(Setting(item.Key).Match(body).Groups["value"].Value.Trim()) != value)
                body = Set(body, newline, item.Key, value);
        }
        contents = contents.Remove(playlist.Index, playlist.Length).Insert(playlist.Index, body);
        Group motd = Section(contents, "MOTD");
        string message, demo;
        if (values.TryGetValue("Message", out message) || values.TryGetValue("DemoURL", out demo))
        {
            string header = motd.Value;
            if (values.TryGetValue("Message", out message) &&
                DecodeTitle(Setting("Message").Match(header).Groups["value"].Value.Trim()) != message)
                header = Set(header, newline, "Message", message);
            if (values.TryGetValue("DemoURL", out demo) &&
                DecodeTitle(Setting("DemoURL").Match(header).Groups["value"].Value.Trim()) != demo)
                header = Set(header, newline, "DemoURL", demo);
            contents = motd.Success ? contents.Remove(motd.Index, motd.Length).Insert(motd.Index, header) :
                "[MOTD]" + newline + header + newline + contents;
        }
        WriteAtomic(path, FileEncoding.GetBytes(contents));
    }

    public void SaveRotation(IEnumerable<string> maps)
    {
        string[] entries = maps.ToArray();
        if (entries.Length == 0) throw new InvalidOperationException("Добавьте хотя бы одну карту в ротацию.");
        Update((body, newline) => MapLine.Replace(body, "").TrimEnd('\r', '\n') + newline +
            string.Join(newline, entries.Select(map => "Map=" + map)) + newline);
    }

    string ReadFile() { return FileEncoding.GetString(File.ReadAllBytes(path)); }

    static Group ReadBody(string contents)
    {
        var section = CustomPlaylist.Match(contents);
        if (!section.Success) throw new InvalidDataException("В профиле отсутствует раздел CustomPlaylist.");
        return section.Groups["body"];
    }

    static Group Section(string contents, string name)
    {
        return Regex.Match(contents, @"(?im)^\[" + Regex.Escape(name) + @"\][ \t]*\r?\n(?<body>[\s\S]*?)(?=^\[|\z)").Groups["body"];
    }

    static Regex Setting(string key)
    {
        return new Regex(@"(?im)^[ \t]*" + Regex.Escape(key) + @"[ \t]*=[ \t]*(?<value>[^\r\n]*)");
    }

    static string Set(string contents, string newline, string key, string value)
    {
        if (value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            throw new InvalidDataException("Значение настройки должно занимать одну строку.");
        string entry = key + "=" + FileEncoding.GetString(Encoding.UTF8.GetBytes(value));
        var pattern = Setting(key);
        return pattern.IsMatch(contents) ? pattern.Replace(contents, match => entry) : entry + newline + contents;
    }

    void Update(Func<string, string, string> change)
    {
        string contents = ReadFile();
        Group body = ReadBody(contents);
        string newline = contents.Contains("\r\n") ? "\r\n" : "\n";
        string updated = change(body.Value, newline);
        if (body.Value == updated) return;
        WriteAtomic(path, FileEncoding.GetBytes(contents.Remove(body.Index, body.Length).Insert(body.Index, updated)));
    }

    static void WriteAtomic(string path, byte[] contents)
    {
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, contents);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
        finally { File.Delete(temporary); }
    }
}

sealed class MapOption
{
    public readonly string Code;
    public readonly string Mode;
    public readonly string Title;

    public MapOption(string code, string mode, string title)
    {
        Code = code;
        Mode = mode;
        Title = title;
    }

    public static string ModeTitle(string mode)
    {
        return mode == "FL" ? "GC" : mode == "FL,BC" ? "BC GC" : mode == "TDM,BC" ? "BC TDM" : mode;
    }

    public override string ToString()
    {
        return Mode.Length == 0 ? Title : ModeTitle(Mode) + ": " + Title;
    }
}
