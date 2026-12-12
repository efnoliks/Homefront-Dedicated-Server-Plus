<p align="center">
  <img src="HFDSP/Assets/banner.png" alt="Homefront Dedicated Server Plus" width="760">
</p>

<p align="center">
  <strong>Version 1.0</strong> · <strong>Windows</strong> · <strong>GPL 3.0</strong><br>
  <a href="README.ru.md">Русский</a> · <a href="../../releases/tag/v1.0.0">Download release</a>
</p>

# Homefront Dedicated Server Plus

HFDSP is a launcher and administration panel for the **Homefront** dedicated server, with built-in bots for local matches. The project was written with the help of **OpenAI Codex (GPT-6.2 Sol)**. The interface is available in English and Russian.

## Features

- **Host and play on the same PC.** HFDSP runs the dedicated server in a separate Windows environment. You can host and play with a single Steam account.
- **Manage matches from one window.** Configure profiles and map rotations, manage players and team balance, restart matches on the same map even after a win or draw, and send RCON commands.
- **Practice bots.** Add stationary bots to either Korea or the USA and remove them individually or all at once. Bots respawn after death.
- **One executable.** HFDSP finds your Homefront Dedicated Server installation, offers to create a default profile, and unpacks the bot module on the supported server build.

## Quick start

1. Install **Homefront Dedicated Server** from the **Tools** section of Steam. HFDSP uses that installation and the official Steamworks libraries.
2. Extract `HFDSP-1.0.0-windows.zip` to a writable folder and open **`HFDSP-Launcher.exe`**. If the launcher asks for a path, select the server installation folder.
3. Create a profile if prompted, then click **Start**. The first launch takes longer while HFDSP prepares a server copy under `HFDSP-Data` next to the executable.
4. To play on the same PC, set the profile IP to `127.0.0.1`. In Homefront, open the LAN server browser or connect to `127.0.0.1:27015` if you kept the default query port. Use the **Bots** tab to add bots.

Matches started through HFDSP run with VAC disabled. To play with friends over LAN or Radmin VPN, set the profile IP to the IPv4 address of the relevant network adapter.

New HFDSP profiles use **HFDSP Server** as the server name. The selected installation path is stored in `HFDSP-Data\HFDSP-Launcher.path`.

**Changing maps.** Use **Next map** to finish the round and move through the lobby to the next map in the rotation. Bots rejoin their teams in small intervals once the new round is ready. They wait up to 15 seconds for the first player to spawn.

**Restarting the server.** Select **Restart server** on the Maps tab and confirm. The launcher removes the bots, disconnects players and spectators, checks that the server is empty, then starts it again with the saved profile. Reconnect once it is ready. The profile determines how many bots join at startup.

## Build from source

On Windows, install PowerShell 7, .NET SDK 10 and Zig 0.15.2, and extract the **.NET Runtime 10 for Windows x86**. This release was built with .NET SDK 10.0.402 and Runtime 10.0.15. [.NET 10 downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) · [Zig downloads](https://ziglang.org/download/).

Run these commands from the repository root. Set the path to your extracted x86 runtime. Both `dotnet` and `zig` need to be on `PATH`.

```powershell
.\HFDSP\Bots\EngineProbe\Build-Probe.ps1
.\HFDSP\Build-Launcher.ps1 -RuntimeDirectory 'C:\BuildTools\dotnet-runtime-x86'
```

The executable appears at `dist\HFDSP-Launcher.exe`.

## License

The launcher and bot module code are released under the GNU General Public License version 3.0. The embedded .NET runtime retains its own license and notices. Homefront Dedicated Server and the Steamworks libraries come from the Steam installation. [GPL 3.0 license text](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.txt).
