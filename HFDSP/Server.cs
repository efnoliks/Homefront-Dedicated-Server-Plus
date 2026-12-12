using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace HomefrontDedicatedServerPlus
{
    sealed class Server
    {
        public const int QueryPort = 27015;
        const int EnginePort = 5476;
        const int AuthPort = 8766;
        const int RconPort1 = 27010;
        const int RconPort2 = 27011;
        const string ProfileName = "DedicatedProfile_HFDSP";
        const string Playlist = "DedicatedPlaylist";
        const string DefaultMap = "fl-farm?GameMode=FL";
        const string SteamSection = "OnlineSubsystemSteamworks.OnlineSubsystemSteamworks";
        static readonly string[] EngineFiles = { "DefaultEngine.ini", "GCEngine.ini" };
        static readonly string[] ProfileFiles =
        {
            Playlist, "DefaultEngine.ini", "GCEngine.ini", "DefaultInput.ini",
            "GCInput.ini", "GlobalBanlist.ini", "LocalBanlist.ini"
        };
        // The settings we write are ASCII. Preserve all other bytes from the legacy profile.
        static readonly Encoding ProfileEncoding = Encoding.GetEncoding(28591);
        const string DefaultPlaylistSettings = @"[CustomPlaylist]
PlaylistId=1
Banner=
bInternet=True
bVAC=True
bDemoRec=False
iMaxPlayers=32
PrivateClanTag=
iPrivateConnections=0
iFLScoreLimit=800
iTDMScoreLimit=16000
iTimeLimit=25
iSpawnDelaySeconds=10
iInitialBP=500
fBPScale=1.0
iMaxIdleTime=120
bSquadMapOnly=False
bSquadNamesOnly=False
bIncreasedWeaponDamage=False
bIncreasedWeaponRecoil=False
bReduceUI=False
bManualReload=False
bDisableFollowCam=False
bSquadSpawning=True
bDisable3PCamera=False
bReduceAbilities=False
bForceAceHelis=False
bFriendlyFire=False
bNoVehicles=False
bIncreaseFootstepVolume=False
IPAddress=0.0.0.0
EnableHighPingKick=True
HighPingKick=500
TeamKillWarn=5
TeamKillKick=10
bEnableVoting=True
iMaxVoteTime=60
iMaxVoteRetryTime=300
iMinPlayersToVote=8
fPercentForVotePass=66";

        readonly string binaries;
        readonly string config;
        public string LogDirectory { get; private set; }
        public Process Process { get; private set; }

        public Server(string root)
        {
            binaries = Path.Combine(root, "Binaries");
            config = Path.Combine(root, "GCGame", "Config");
            LogDirectory = Path.Combine(root, "GCGame", "Logs");
        }

        internal void InitializeProfile(string name = ProfileName)
        {
            EnsureProfile(Path.Combine(config, name));
        }

        public void Start(IPAddress address)
        {
            if (Process != null) throw new InvalidOperationException("Сервер уже запущен.");
            var executable = Path.Combine(binaries, "HFDedicated.exe");
            if (!File.Exists(executable)) throw new FileNotFoundException("Поместите HFDSP.exe в папку Homefront Dedicated Server рядом с папкой Binaries.");
            var existing = Process.GetProcessesByName("HFDedicated");
            foreach (var instance in existing) instance.Dispose();
            if (existing.Length != 0)
                throw new InvalidOperationException("Уже работает HFDedicated.exe. Остановите его перед запуском HFDSP.");

            var profile = Path.Combine(config, ProfileName);
            InitializeProfile();
            foreach (string file in EngineFiles)
                UpdateSettings(Path.Combine(profile, file), SteamSection, new Dictionary<string, string> { { "bUseVAC", "false" } });

            string playlistPath = Path.Combine(profile, Playlist);
            string maxPlayersText = ReadSetting(playlistPath, "CustomPlaylist", "iMaxPlayers");
            int maxPlayers;
            if (!int.TryParse(maxPlayersText, out maxPlayers) || maxPlayers < 1 || maxPlayers > 32)
                throw new InvalidDataException("Параметр iMaxPlayers профиля HFDSP должен быть числом от 1 до 32.");

            UpdateSettings(playlistPath, "CustomPlaylist", new Dictionary<string, string>
            {
                { "bVAC", "False" }, { "bInternet", "True" }, { "IPAddress", address.ToString() },
                { "iAdvertisePort", QueryPort.ToString() }, { "iSteamAuthorizePort", AuthPort.ToString() },
                { "iRConPort1", RconPort1.ToString() }, { "iRConPort2", RconPort2.ToString() }
            });

            Directory.CreateDirectory(LogDirectory);
            string logPath = Path.Combine(LogDirectory, "HFDSP.log");
            string arguments = string.Format(
                "SERVER ?maxplayers={0}?multihome={1} -multihome={1} -port={2} -queryport={3} -authport={4} -rconport1={5} -rconport2={6} -runasserver -configsubdir={7} -abslog=\"{8}\"",
                maxPlayers, address, EnginePort, QueryPort, AuthPort, RconPort1, RconPort2, ProfileName, logPath);
            Process = Process.Start(new ProcessStartInfo(executable, arguments)
            {
                WorkingDirectory = binaries,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }

        public void Stop()
        {
            var process = Process;
            if (process == null) return;
            if (!process.HasExited)
            {
                if (!process.CloseMainWindow() || !process.WaitForExit(2500))
                {
                    try { process.Kill(); }
                    catch (InvalidOperationException) { if (!process.HasExited) throw; }
                    if (!process.WaitForExit(2500))
                        throw new InvalidOperationException("Сервер ещё завершает работу.");
                }
            }
            process.Dispose();
            Process = null;
        }

        void EnsureProfile(string destination)
        {
            if (File.Exists(Path.Combine(destination, Playlist))) return;
            string template = Path.Combine(config, "DedicatedProfile_DefaultProfile");
            string temporary = Path.Combine(config, "HFDSP-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporary);
            try
            {
                foreach (string file in ProfileFiles)
                {
                    string source = Path.Combine(template, file);
                    if (!File.Exists(source)) source = Path.Combine(config, ProfileName, file);
                    if (!File.Exists(source)) source = Path.Combine(config, file);
                    string target = Path.Combine(temporary, file);
                    if (file == Playlist && !File.Exists(source))
                        CreateDefaultPlaylist(target);
                    else
                        File.Copy(source, target);
                }
                string playlist = Path.Combine(temporary, Playlist);
                var defaults = new Dictionary<string, string>
                {
                    { "ServerName", "HFDSP Server" },
                    { "GamePassword", "" },
                    { "AdminPassword", Guid.NewGuid().ToString("N") },
                    { "BanlistURL", "" },
                    { "bEnableCheatDetection", "True" }
                };
                if (ReadSetting(playlist, "CustomPlaylist", "Map").Length == 0)
                    defaults.Add("Map", DefaultMap);
                UpdateSettings(playlist, "CustomPlaylist", defaults);
                if (!Directory.Exists(destination)) Directory.Move(temporary, destination);
                else
                {
                    foreach (string file in ProfileFiles.Where(file => file != Playlist))
                    {
                        string target = Path.Combine(destination, file);
                        if (!File.Exists(target)) File.Move(Path.Combine(temporary, file), target);
                    }
                    File.Move(Path.Combine(temporary, Playlist), Path.Combine(destination, Playlist));
                }
            }
            finally
            {
                if (Directory.Exists(temporary))
                {
                    foreach (string file in ProfileFiles) File.Delete(Path.Combine(temporary, file));
                    Directory.Delete(temporary);
                }
            }
        }

        void CreateDefaultPlaylist(string destination)
        {
            string catalog = Path.Combine(config, "playlists.txt");
            if (!File.Exists(catalog))
                throw new FileNotFoundException("В папке GCGame\\Config отсутствует штатный список карт playlists.txt.", catalog);

            const string sections = @"(?im)^\[(?:GameMode|Map|TDMMap|GCBCMap|TDMBCMap) \d+\][ \t]*\r?\n[\s\S]*?(?=^\[|\z)";
            string maps = string.Join("\r\n\r\n", Regex.Matches(File.ReadAllText(catalog, ProfileEncoding), sections)
                .Cast<Match>().Select(match => match.Value.TrimEnd()));
            string settings = DefaultPlaylistSettings.Replace("\r\n", "\n").Replace("\n", "\r\n");
            string ports = "iAdvertisePort=" + QueryPort + "\r\n" + "iSteamAuthorizePort=" + AuthPort + "\r\n" +
                "iRConPort1=" + RconPort1 + "\r\n" + "iRConPort2=" + RconPort2 + "\r\n";
            File.WriteAllText(destination, "[MOTD]\r\nMessage=\r\nDemoURL=\r\n\r\n" + maps + "\r\n\r\n" +
                settings + "\r\n" + ports, ProfileEncoding);
        }

        static Match FindSection(string contents, string name, string path)
        {
            string pattern = @"(?im)^\[" + Regex.Escape(name) + @"\][ \t]*\r?\n(?<body>[\s\S]*?)(?=^\[|\z)";
            Match section = Regex.Match(contents, pattern);
            if (!section.Success)
                throw new InvalidDataException("Раздел [" + name + "] отсутствует в " + Path.GetFileName(path) + ".");
            return section;
        }

        static string ReadSetting(string path, string section, string key)
        {
            string contents = ProfileEncoding.GetString(File.ReadAllBytes(path));
            var body = FindSection(contents, section, path).Groups["body"];
            return SettingPattern(key).Match(body.Value).Groups["value"].Value.Trim();
        }

        static Regex SettingPattern(string key)
        {
            return new Regex(@"(?im)^([ \t]*" + Regex.Escape(key) + @"[ \t]*=[ \t]*)(?<value>[^\r\n]*)");
        }

        static void UpdateSettings(string path, string section, IDictionary<string, string> updates)
        {
            string contents = ProfileEncoding.GetString(File.ReadAllBytes(path));
            var body = FindSection(contents, section, path).Groups["body"];
            string updated = body.Value;
            string newline = contents.Contains("\r\n") ? "\r\n" : "\n";
            foreach (var setting in updates)
            {
                var pattern = SettingPattern(setting.Key);
                updated = pattern.IsMatch(updated)
                    ? pattern.Replace(updated, match => match.Groups[1].Value + setting.Value)
                    : setting.Key + "=" + setting.Value + newline + updated;
            }
            if (updated == body.Value) return;
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, contents.Remove(body.Index, body.Length).Insert(body.Index, updated), ProfileEncoding);
                File.Replace(temporary, path, null);
            }
            finally { File.Delete(temporary); }
        }

        public static ServerStatus ReadStatus(IPAddress address, int queryPort = QueryPort)
        {
            try
            {
                using (var socket = new UdpClient())
                {
                    socket.Client.ReceiveTimeout = 800;
                    socket.Connect(address, queryPort);
                    byte[] query = new byte[] { 255, 255, 255, 255, 0x54 }
                        .Concat(Encoding.ASCII.GetBytes("Source Engine Query\0")).ToArray();
                    var peer = new IPEndPoint(IPAddress.Any, 0);
                    socket.Send(query, query.Length);
                    byte[] response = socket.Receive(ref peer);
                    if (response.Length == 9 && IsSinglePacket(response) && response[4] == 0x41)
                    {
                        query = query.Concat(response.Skip(5)).ToArray();
                        socket.Send(query, query.Length);
                        response = socket.Receive(ref peer);
                    }
                    return ParseStatus(response);
                }
            }
            catch (SocketException) { return null; }
            catch (IOException) { return null; }
        }

        static bool IsSinglePacket(byte[] response)
        {
            return response.Length >= 5 && BitConverter.ToInt32(response, 0) == -1;
        }

        static ServerStatus ParseStatus(byte[] response)
        {
            if (!IsSinglePacket(response) || response[4] != 0x49) return null;
            using (var reader = new BinaryReader(new MemoryStream(response, 5, response.Length - 5)))
            {
                reader.ReadByte(); // Protocol version
                ReadCString(reader); // Name
                string map = ReadCString(reader);
                ReadCString(reader); // Game directory
                ReadCString(reader); // Game description
                ushort appId = reader.ReadUInt16();
                if (appId != 55100 && appId != 55280) return null;
                byte players = reader.ReadByte();
                byte maxPlayers = reader.ReadByte();
                reader.ReadBytes(4); // Bots, server type, environment, visibility
                bool secure = reader.ReadByte() == 1;
                return new ServerStatus(map, players, maxPlayers, secure);
            }
        }

        static string ReadCString(BinaryReader reader)
        {
            var bytes = new List<byte>();
            for (byte value = reader.ReadByte(); value != 0; value = reader.ReadByte())
                bytes.Add(value);
            return Encoding.UTF8.GetString(bytes.ToArray());
        }
    }

    sealed class ServerStatus
    {
        public readonly string Map;
        public readonly byte Players;
        public readonly byte MaxPlayers;
        public readonly bool Secure;

        public ServerStatus(string map, byte players, byte maxPlayers, bool secure)
        {
            Map = map;
            Players = players;
            MaxPlayers = maxPlayers;
            Secure = secure;
        }
    }
}
