using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;

static class DedicatedCommand
{
    internal static void CheckServerAvailable()
    {
        var existingServers = Process.GetProcessesByName("HFDedicated");
        foreach (var existing in existingServers) existing.Dispose();
        if (existingServers.Length != 0)
            throw new InvalidOperationException("Homefront Dedicated Server уже открыт.");
    }

    internal static string[] Arguments(BotAdminProfile config, bool legacyBots = false, bool local = false)
    {
        int maxPlayers;
        if (!int.TryParse(config.Read("iMaxPlayers"), out maxPlayers) || maxPlayers < 1 || maxPlayers > 32)
            throw new InvalidDataException("Параметр iMaxPlayers профиля должен быть числом от 1 до 32.");
        int query = config.ReadPort("iAdvertisePort", legacyBots ? 27016 : 27015);
        int auth = config.ReadPort("iSteamAuthorizePort", legacyBots ? 8767 : 8766, true);
        int rcon1 = config.ReadPort("iRConPort1", legacyBots ? 27012 : 27010);
        int rcon2 = config.ReadPort("iRConPort2", legacyBots ? 27013 : 27011);
        IPAddress address;
        if (!IPAddress.TryParse(config.Read("IPAddress"), out address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new InvalidDataException("Укажите IPv4-адрес. Для автоматического выбора используйте 0.0.0.0.");
        var args = new List<string> { "SERVER", "?maxplayers=" + maxPlayers };
        if (!address.Equals(IPAddress.Any))
        {
            args[1] += "?multihome=" + address;
            args.Add("-MULTIHOME=" + address);
        }
        args.AddRange(new[] { "-queryport=" + query, "-authport=" + auth, "-rconport1=" + rcon1, "-rconport2=" + rcon2 });
        if (!legacyBots) args.AddRange(new[] { local ? "-port=5876" : "-port=5476", "-runasserver" });
        args.Add("-configsubdir=" + config.ConfigName);
        return args.ToArray();
    }
}
