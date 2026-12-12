using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HfdspBots;

namespace Hfdsp.EngineProbe;

// Test adapter for the executable fingerprint checked by Loader.
sealed unsafe class DedicatedGame(HostApi* host, bool testRespawn, Action<string> log) : IBotWorld
{
    const int ObjectIndex = 0x04, StateFrame = 0x18, Outer = 0x28, Name = 0x2C, Class = 0x34;
    const int NextField = 0x3C, ParentClass = 0x48, Fields = 0x4C;
    const int NativeIndex = 0x90, ArgumentSize = 0x9E;
    const int Location = 0xBC, Rotation = 0xD4, Velocity = 0xF8, Acceleration = 0x104;
    const int WorldInfo = 0x19C, ActorFlags = 0x1D8, ActorDeleting = 0x8;
    const int NetUpdateFlags = 0x1DC, NetDirty = 0x40000000, ForceNetUpdate = 0x4000;
    const int Physics = 0x1E8;
    const byte Falling = 2;
    const int Pawn = 0x388, PlayerInfo = 0x394, Start = 0x3AC, Enemy = 0x3FC, IsPlayer = 0x448;
    const int Health = 0x418, PlayerId = 0x2D4, PlayerTeam = 0x2D8, TeamIndex = 0x20C;
    const int PawnCylinder = 0x478, CylinderHeight = 0x1E8, CylinderRadius = 0x1EC;
    const int ReplicatedTeams = 0x254, TeamSize = 0x1FC;
    const int BotCount = 0x39C, ReplicationInfo = 0x3D0, TargetDistance = 0x548, BotTeam = 0x57C;
    const int Levels = 0x2B0, LevelLoaded = 0x74, LevelFlags = 0x84;
    const int RoundFlags = 0x42C, RoundEnded = 4, Rank = 0x3E4;

    readonly Dictionary<string, nint> classes = new(StringComparer.Ordinal);
    readonly Dictionary<int, Controller> controllers = [];
    readonly BotRoster roster = new();
    readonly SpawnAnchor?[] teamStarts = new SpawnAnchor?[2];
    readonly SpawnArea?[] spawnAreas = new SpawnArea?[2];
    static readonly (int X, int Y)[] Formation = (from x in Enumerable.Range(-3, 7)
        from y in Enumerable.Range(-3, 7) orderby x * x + y * y select (x, y)).ToArray();
    nint world, match, intermission;
    long actionAfter, dieAfter;
    bool returningFromLobby;
    long roundStartedAt, checkPlayersAt;
    bool testedDeath, mapLoaded;
    string? waiting;

    sealed record Controller(nint Address, int Index, byte Team, float? GroundZ = null, bool NeedsNewPawn = false);
    sealed record SpawnAnchor(nint Point, int Index, Vector Location);
    sealed record SpawnArea(List<SpawnAnchor> Points, long ExpiresAt);

    public void AddProbe(byte team) => roster.TryAdd(1, team);

    public void Update(long now)
    {
        nint current = Read<nint>(host->World);
        if (world != current)
        {
            if (world != 0 && roster.Slots.Count > 0) returningFromLobby = true;
            roundStartedAt = checkPlayersAt = 0;
            world = current;
            match = 0;
            intermission = 0;
            actionAfter = dieAfter = 0;
            mapLoaded = false;
            classes.Clear();
            controllers.Clear();
            Array.Clear(teamStarts);
            Array.Clear(spawnAreas);
            roster.ResetMap();
        }
        if (world == 0) { Wait("world"); return; }
        if (!Alive(match))
        {
            mapLoaded = false;
            if (now < actionAfter) return;
            actionAfter = now + 1000;
            nint nextMatch = FindMatch();
            if (nextMatch != match)
            {
                Array.Clear(teamStarts);
                Array.Clear(spawnAreas);
            }
            match = nextMatch;
        }
        if (match == 0)
        {
            Wait(intermission == 0 ? "multiplayer game" : "intermission");
            return;
        }
        if (!mapLoaded)
        {
            if (!StreamingReady(Read<nint>(match + WorldInfo))) { Wait("map streaming"); return; }
            mapLoaded = true;
        }
        if (Ended())
        {
            // Seamless travel carries live controllers into the lobby as spectators.
            // Keep the slots, but release the outgoing team before the world changes.
            if (controllers.Count > 0)
            {
                foreach (var slot in roster.Slots)
                {
                    if (controllers.TryGetValue(slot.Number, out var saved)) slot.PreferredTeam = saved.Team;
                    ReleaseController(slot);
                }
                roster.ResetMap();
            }
            return;
        }
        bool running = MatchRunning();
        if (returningFromLobby && roster.Slots.Count == 0) returningFromLobby = false;
        if (returningFromLobby)
        {
            if (!running || !StreamingReady(Read<nint>(match + WorldInfo)))
            {
                roundStartedAt = 0;
                return;
            }
            if (!ReadyToRejoin(now)) return;
            returningFromLobby = false;
            // Spread the new actors across network updates after seamless travel.
            int position = 0;
            foreach (var slot in roster.Slots) slot.NextAttempt = now + 120 * position++;
            log($"returning {roster.Slots.Count} bots after {now - roundStartedAt} ms in the new round");
        }
        roster.Tick(this, now, running);
        if (testRespawn && !testedDeath && dieAfter != 0 && now >= dieAfter && GetLife(1) == BotLife.Alive)
        {
            testedDeath = true;
            Kill(1);
            log("dummy died; waiting five seconds for respawn");
        }
    }

    bool ReadyToRejoin(long now)
    {
        if (roundStartedAt == 0) roundStartedAt = now;
        long elapsed = now - roundStartedAt;
        // The server can begin simulation while players are still loading the new map.
        // Spectators and empty servers must not block the roster indefinitely.
        if (elapsed >= 15000) return true;
        if (elapsed < 3000 || now < checkPlayersAt) return false;
        checkPlayersAt = now + 500;
        nint type = FindClass("Engine", "PlayerController");
        if (type == 0) return false;
        int count = Read<int>(host->Objects + sizeof(nint));
        for (int i = 0; i < count; ++i)
        {
            nint actor = TableItem(host->Objects, i);
            if (actor == 0 || !IsA(actor, type) || !Alive(actor)) continue;
            nint level = Read<nint>(actor + Outer);
            if (level != 0 && Read<nint>(level + Outer) == world && LivingPawn(actor) != 0) return true;
        }
        return false;
    }

    public BotLife GetLife(int number)
    {
        nint bot = FindController(number);
        if (bot == 0) return BotLife.Missing;
        return !controllers[number].NeedsNewPawn && LivingPawn(bot) != 0 ? BotLife.Alive : BotLife.Waiting;
    }

    nint FindController(int number) => controllers.TryGetValue(number, out var item) &&
        TableItem(host->Objects, item.Index) == item.Address && Alive(item.Address) ? item.Address : 0;

    nint LivingPawn(nint bot)
    {
        nint pawn = Read<nint>(bot + Pawn);
        return Alive(pawn) && Read<int>(pawn + Health) > 0 ? pawn : 0;
    }

    void Wait(string reason)
    {
        if (waiting == reason) return;
        waiting = reason;
        log("waiting for " + reason);
    }

    public bool Join(BotSlot slot)
    {
        controllers.Remove(slot.Number);
        byte team = slot.PreferredTeam < 0 ? LeastPopulatedTeam() : (byte)slot.PreferredTeam;
        nint type = FindClass("GCGame", "GCMPBot");
        if (type == 0) { Wait("GCMPBot class"); return false; }
        nint candidate = Spawn(match, type);
        if (!Alive(candidate)) { Wait("a valid bot controller"); return false; }

        Write(candidate + IsPlayer, Read<uint>(candidate + IsPlayer) | 1);
        Invoke(candidate, "InitPlayerReplicationInfo", []);
        nint player = Read<nint>(candidate + PlayerInfo);
        if (!Alive(player)) { Wait("player replication record"); Destroy(candidate); return false; }
        string label = slot.Name;
        fixed (char* name = label)
        {
            StringArgument argument = new() { Text = (nint)name, Length = label.Length + 1, Capacity = label.Length + 1 };
            Invoke(player, "SetPlayerName", Bytes(ref argument));
        }
        Write(player + PlayerId, 10000 + slot.Number);

        if (!ChangeTeam(candidate, team)) { Destroy(candidate); return false; }
        Write(candidate + TargetDistance, 0f);
        Write(match + BotCount, Read<int>(match + BotCount) + 1);
        controllers[slot.Number] = new Controller(candidate, Read<int>(candidate + ObjectIndex), team);
        log($"{slot.Name} joined team {team} with a player replication record");
        return true;
    }

    byte LeastPopulatedTeam()
    {
        nint replication = Read<nint>(match + ReplicationInfo);
        if (replication != 0)
        {
            nint red = Read<nint>(replication + ReplicatedTeams);
            nint blue = Read<nint>(replication + ReplicatedTeams + sizeof(nint));
            if (red != 0 && blue != 0)
                return (byte)(Read<int>(red + TeamSize) <= Read<int>(blue + TeamSize) ? 0 : 1);
        }
        int korea = controllers.Values.Count(controller => controller.Team == 0);
        return (byte)(korea <= controllers.Count - korea ? 0 : 1);
    }

    bool ChangeTeam(nint candidate, byte team)
    {
        Span<byte> change = stackalloc byte[16];
        change.Clear();
        MemoryMarshal.Write(change, in candidate);
        change[4] = team;
        change[8] = 1;
        Invoke(match, "ChangeTeam", change);
        nint player = Read<nint>(candidate + PlayerInfo);
        nint assigned = player == 0 ? 0 : Read<nint>(player + PlayerTeam);
        if (assigned == 0 || Read<byte>(assigned + TeamIndex) != team)
        {
            Wait("team assignment (result " + change[12] + ", team " + (assigned == 0 ? "none" : Read<byte>(assigned + TeamIndex).ToString()) + ")");
            return false;
        }
        Write(candidate + BotTeam, team);
        return true;
    }

    public bool Spawn(int number)
    {
        nint bot = FindController(number);
        if (bot == 0) return false;
        byte team = controllers[number].Team;
        var points = SpawnPoints(bot, team);
        if (points.Count == 0) { Wait("team spawn point"); return false; }
        string className = team == 0 ? "GCChar_MP_CH_AST_C" : "GCChar_MP_US_AST_C";
        nint soldier = FindClass("GCGameContent", className);
        if (soldier == 0) return false;
        if (controllers[number].NeedsNewPawn) RemovePawn(bot);
        else if (Alive(Read<nint>(bot + Pawn))) UnPossess(bot);

        nint point = points[0].Point;
        nint pawn = Spawn(match, soldier, points[0].Location, Read<Rotator>(point + Rotation));
        if (!Alive(pawn)) return false;
        if (!PlaceOnGround(pawn, number, points, out point, out float groundZ))
        {
            Destroy(pawn);
            Wait("clear ground around the team spawn");
            return false;
        }
        Span<byte> possess = stackalloc byte[8];
        possess.Clear();
        MemoryMarshal.Write(possess, in pawn);
        Invoke(bot, "Possess", possess);
        if (Read<nint>(bot + Pawn) != pawn) { Destroy(pawn); return false; }

        Write(bot + Start, point);
        Span<byte> state = stackalloc byte[24];
        state.Clear();
        Invoke(bot, "GotoState", state);
        Span<byte> physics = [Falling];
        Invoke(pawn, "SetPhysics", physics);
        controllers[number] = controllers[number] with { GroundZ = groundZ, NeedsNewPawn = false };
        HoldPosition(number);
        Replicate(pawn);
        nint player = Read<nint>(bot + PlayerInfo);
        if (Alive(player)) Replicate(player);
        bool respawn = roster.Find(number)?.NextAttempt > 0 && testedDeath;
        if (dieAfter == 0) dieAfter = Environment.TickCount64 + 1500;
        log((respawn ? "respawn" : "spawn") + $": team {team}, health {Read<int>(pawn + Health)}, bot {number}, point {SpawnName(point)}");
        return true;
    }

    List<SpawnAnchor> SpawnPoints(nint bot, byte team)
    {
        long now = Environment.TickCount64;
        if (spawnAreas[team] is SpawnArea cached && now < cached.ExpiresAt && IsValid(cached.Points[0]))
            return cached.Points;

        Span<byte> points = stackalloc byte[20];
        points.Clear();
        points[0] = team;
        Invoke(match, "GetSpawnPoints", points);
        nint entries = MemoryMarshal.Read<nint>(points[4..]);
        int count = MemoryMarshal.Read<int>(points[8..]);
        if (points[16] == 0 || entries == 0 || count is <= 0 or > 4096) return [];

        nint anchor = teamStarts[team]?.Point ?? 0;
        var candidates = new List<SpawnAnchor>(count);
        for (int i = 0; i < count; ++i)
        {
            nint point = Read<nint>(entries + i * sizeof(nint));
            if (!Alive(point)) continue;
            candidates.Add(new SpawnAnchor(point, Read<int>(point + ObjectIndex), Read<Vector>(point + Location)));
        }
        if (candidates.Count == 0) return [];
        var primary = candidates.Find(candidate => candidate.Point == anchor);
        if (primary == null || !TraceGround(primary.Location, out _))
            primary = ChooseAnchor(bot, team, candidates);
        if (primary == null) return [];
        if (primary.Point != anchor) spawnAreas[1 - team] = null;
        teamStarts[team] = primary;

        // Keep the formation at its usual spawn while there is space. Try nearby team starts if it is blocked.
        var opposite = teamStarts[1 - team];
        var ordered = candidates.Where(candidate => candidate.Point != primary.Point &&
                (opposite == null || HorizontalDistanceSquared(candidate.Location, opposite.Location) >= 450 * 450))
            .OrderBy(candidate => HorizontalDistanceSquared(candidate.Location, primary.Location)).Take(7).ToList();
        ordered.Insert(0, primary);
        spawnAreas[team] = new SpawnArea(ordered, now + 1000);
        return ordered;
    }

    bool IsValid(SpawnAnchor anchor) => TableItem(host->Objects, anchor.Index) == anchor.Point && Alive(anchor.Point);

    SpawnAnchor? ChooseAnchor(nint bot, byte team, List<SpawnAnchor> candidates)
    {
        Span<byte> preferred = stackalloc byte[24];
        preferred.Clear();
        MemoryMarshal.Write(preferred, in bot);
        preferred[4] = team;
        Invoke(match, "FindPlayerStart", preferred);
        nint chosen = MemoryMarshal.Read<nint>(preferred[20..]);

        const float minimumSeparation = 600;
        SpawnAnchor? opposite = teamStarts[1 - team];
        var target = (candidates.Find(candidate => candidate.Point == chosen) ?? candidates[0]).Location;
        SpawnAnchor? fallback = null;
        float fallbackDistance = -1;
        foreach (var candidate in candidates.OrderBy(candidate => HorizontalDistanceSquared(candidate.Location, target)))
        {
            float distance = opposite == null ? float.PositiveInfinity : HorizontalDistanceSquared(candidate.Location, opposite.Location);
            if (!TraceGround(candidate.Location, out _)) continue;
            if (distance >= minimumSeparation * minimumSeparation) return candidate;
            if (distance > fallbackDistance)
            {
                fallback = candidate;
                fallbackDistance = distance;
            }
        }
        return fallback;
    }

    bool PlaceOnGround(nint pawn, int number, List<SpawnAnchor> points, out nint point, out float groundZ)
    {
        point = 0;
        groundZ = 0;
        nint cylinder = Read<nint>(pawn + PawnCylinder);
        if (cylinder == 0) return false;
        float height = Read<float>(cylinder + CylinderHeight);
        float radius = Read<float>(cylinder + CylinderRadius);
        if (!float.IsFinite(height) || !float.IsFinite(radius) || height <= 0 || radius <= 0) return false;
        float spacing = 2 * radius + 12;
        Span<Vector> occupied = stackalloc Vector[BotRoster.Capacity];
        int occupiedCount = 0;
        foreach (int id in controllers.Keys)
        {
            if (id == number) continue;
            nint other = FindController(id);
            nint body = other == 0 ? 0 : LivingPawn(other);
            if (body != 0) occupied[occupiedCount++] = Read<Vector>(body + Location);
        }
        Span<byte> move = stackalloc byte[16];
        foreach (var spawn in points)
        {
            if (!IsValid(spawn)) continue;
            Vector anchor = spawn.Location;
            if (!TraceGround(anchor, out float anchorGround)) continue;
            foreach (var (x, y) in Formation)
            {
                var position = new Vector { X = anchor.X + x * spacing, Y = anchor.Y + y * spacing, Z = anchor.Z };
                if (!HasRoom(position, occupied[..occupiedCount], spacing)) continue;
                if (!TraceGround(position, out float floor) || Math.Abs(floor - anchorGround) > 48) continue;
                position.Z = floor + height + 2;
                move.Clear();
                MemoryMarshal.Write(move, in position);
                Invoke(pawn, "SetLocation", move);
                if (move[12] == 0) continue;
                point = spawn.Point;
                groundZ = floor;
                return true;
            }
        }
        return false;
    }

    static bool HasRoom(Vector position, ReadOnlySpan<Vector> occupied, float spacing)
    {
        float minimumDistance = spacing * spacing * 0.9f;
        foreach (var other in occupied)
            if (HorizontalDistanceSquared(position, other) < minimumDistance) return false;
        return true;
    }

    bool TraceGround(Vector position, out float height)
    {
        Span<byte> trace = stackalloc byte[100];
        trace.Clear();
        var end = new Vector { X = position.X, Y = position.Y, Z = position.Z - 256 };
        position.Z += 24;
        MemoryMarshal.Write(trace[24..], in end);
        MemoryMarshal.Write(trace[36..], in position);
        Invoke(match, "Trace", trace);
        height = MemoryMarshal.Read<Vector>(trace).Z;
        return MemoryMarshal.Read<nint>(trace[96..]) != 0 && MemoryMarshal.Read<Vector>(trace[12..]).Z >= 0.65f;
    }

    static float HorizontalDistanceSquared(Vector first, Vector second) =>
        (first.X - second.X) * (first.X - second.X) + (first.Y - second.Y) * (first.Y - second.Y);

    string SpawnName(nint point) => point == 0 ? "" : ObjectName(point) + "#" + Read<int>(point + Name + sizeof(int));

    public void HoldPosition(int number)
    {
        nint bot = FindController(number);
        if (bot == 0) return;
        nint pawn = LivingPawn(bot);
        if (pawn == 0) return;
        Write(bot + Enemy, (nint)0);
        Write(pawn + Acceleration, default(Vector));
        Vector velocity = Read<Vector>(pawn + Velocity);
        Write(pawn + Velocity, new Vector { Z = velocity.Z });
    }

    bool Kill(int number)
    {
        nint bot = FindController(number);
        if (bot == 0) return false;
        nint pawn = LivingPawn(bot);
        if (pawn == 0) return false;
        Invoke(pawn, "Suicide", []);
        return true;
    }

    void UnPossess(nint bot)
    {
        Span<byte> args = stackalloc byte[4];
        args.Clear();
        Invoke(bot, "UnPossess", args);
    }

    void RemovePawn(nint bot)
    {
        nint pawn = Read<nint>(bot + Pawn);
        if (!Alive(pawn)) return;
        UnPossess(bot);
        if (Alive(pawn)) Destroy(pawn);
    }

    void ReleaseController(BotSlot slot)
    {
        nint bot = FindController(slot.Number);
        if (bot != 0)
        {
            RemovePawn(bot);
            Destroy(bot);
            if (FindController(slot.Number) != 0) throw new InvalidOperationException("Сервер отклонил удаление бота.");
            if (Alive(match) && Read<int>(match + BotCount) > 0)
                Write(match + BotCount, Read<int>(match + BotCount) - 1);
        }
        controllers.Remove(slot.Number);
    }

    void Remove(BotSlot slot)
    {
        ReleaseController(slot);
        roster.Remove(slot);
    }

    public JsonNode Reply(JsonObject request) => request["cmd"]?.GetValue<string>() switch
    {
        "info" => new JsonObject { ["mapLoaded"] = mapLoaded },
        "bots.list" => ListBots(),
        "bots.status" => new JsonObject { ["mapLoaded"] = mapLoaded, ["bots"] = ListBots(), ["round"] = Round(null) },
        "bots.match" => Round(request["result"]?.GetValue<string>()),
        "command" => new JsonArray(Command(request["line"]?.GetValue<string>() ?? "")),
        _ => throw new InvalidOperationException("Команда недоступна.")
    };

    JsonArray ListBots()
    {
        var result = new JsonArray();
        foreach (var slot in roster.Slots)
        {
            nint bot = FindController(slot.Number);
            nint pawn = bot == 0 || controllers[slot.Number].NeedsNewPawn ? 0 : LivingPawn(bot);
            var item = new JsonObject { ["name"] = slot.Name, ["number"] = slot.Number, ["playerId"] = 10000 + slot.Number, ["dummy"] = true,
                ["team"] = bot == 0 ? slot.PreferredTeam : controllers[slot.Number].Team,
                ["state"] = pawn == 0 ? "Waiting" : "Alive" };
            if (pawn != 0)
            {
                item["pawn"] = (long)pawn;
                item["pawnClass"] = ObjectName(Read<nint>(pawn + Class));
                item["spawn"] = SpawnName(Read<nint>(bot + Start));
                Vector location = Read<Vector>(pawn + Location);
                item["x"] = location.X;
                item["y"] = location.Y;
                item["physics"] = Read<byte>(pawn + Physics);
                nint cylinder = Read<nint>(pawn + PawnCylinder);
                if (cylinder != 0 && controllers[slot.Number].GroundZ is float ground)
                    item["groundGap"] = location.Z - Read<float>(cylinder + CylinderHeight) - ground;
            }
            result.Add(item);
        }
        return result;
    }

    string Command(string line)
    {
        string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2 || words[0] != "!bots") return "Команда недоступна.";
        switch (words[1])
        {
            case "add":
                int team = -1;
                if (words.Length < 3 || words.Length > 4 || !int.TryParse(words[2], out int count) ||
                    (words.Length == 4 && !int.TryParse(words[3], out team)) || !roster.TryAdd(count, team))
                    throw new InvalidOperationException($"Не удалось добавить ботов. Свободных мест для ботов: {roster.FreeSlots}.");
                return $"Добавлено ботов: {count}.";
            case "kill":
                foreach (var botSlot in roster.Slots.ToArray()) Remove(botSlot);
                roster.Clear();
                return "Боты удалены.";
            case "remove":
                if (words.Length != 3 || !int.TryParse(words[2], out int removed) || roster.Find(removed) is not BotSlot selected)
                    throw new InvalidOperationException("Выбранный бот уже отсутствует.");
                Remove(selected);
                return $"{selected.Name} удалён.";
            case "die":
                return words.Length == 3 && int.TryParse(words[2], out int dying) && Kill(dying) ?
                    "Бот возродится через пять секунд." : "Нет живого бота с таким номером.";
            case "switch":
                if (words.Length != 3 || !int.TryParse(words[2], out int number)) throw new InvalidOperationException("Укажите номер бота.");
                nint bot = FindController(number);
                if (bot == 0 || !mapLoaded) throw new InvalidOperationException("Бот ещё не вошёл в матч.");
                byte side = (byte)(1 - controllers[number].Team);
                if (!ChangeTeam(bot, side)) throw new InvalidOperationException("Сервер отклонил смену команды.");
                controllers[number] = controllers[number] with { Team = side, GroundZ = null, NeedsNewPawn = true };
                var slot = roster.Find(number)!;
                slot.PreferredTeam = side;
                slot.HadPawn = false;
                slot.NextAttempt = 0;
                RemovePawn(bot);
                return "Команда бота изменена.";
            default:
                return "Команда недоступна.";
        }
    }

    bool Ended() => mapLoaded && (Read<uint>(match + RoundFlags) & RoundEnded) != 0;

    JsonObject Round(string? requested)
    {
        bool ended = Ended(), canRestart = mapLoaded;
        bool active = canRestart && !ended && MatchRunning();
        if (requested == null) return new JsonObject
        {
            ["available"] = active, ["ended"] = ended, ["canRestart"] = canRestart
        };

        if (requested == "restart" && canRestart)
        {
            Restart();
            return Result(true, "Матч перезапущен.");
        }
        if (!active) return Result(false, "Нет активного матча.");
        if (requested == "score") Invoke(match, "TimeLimitEndGame", []);
        else
        {
            int winner = requested switch { "korea" => 0, "usa" => 1, "draw" => 2, _ => -1 };
            if (winner < 0) return Result(false, "Неизвестный результат матча.");
            Span<byte> args = stackalloc byte[20];
            args.Clear();
            const string reason = "TimeLimit";
            fixed (char* text = reason)
            {
                SetString(args, text, reason.Length);
                args[12] = (byte)winner;
                Invoke(match, "TeamEndGame", args);
            }
        }
        return Result(true, "Сервер завершает матч.");
    }

    static JsonObject Result(bool success, string message) => new() { ["success"] = success, ["message"] = message };

    void Restart()
    {
        var ranks = new List<(int Index, nint Player, int Value)>();
        nint type = FindClass("GCGame", "GCPlayerReplicationInfo");
        if (type != 0)
        {
            int count = Read<int>(host->Objects + sizeof(nint));
            for (int i = 0; i < count; ++i)
            {
                nint actor = TableItem(host->Objects, i);
                if (actor == 0 || !IsA(actor, type) || !Alive(actor)) continue;
                nint level = Read<nint>(actor + Outer);
                if (level == 0 || Read<nint>(level + Outer) != world) continue;
                int rank = Read<int>(actor + Rank);
                if (rank > 0) ranks.Add((i, actor, rank));
            }
        }
        Invoke(match, "ServerRestartGame", []);
        foreach (var (index, player, rank) in ranks)
        {
            if (TableItem(host->Objects, index) != player || !Alive(player) || Read<int>(player + Rank) != 0) continue;
            Write(player + Rank, rank);
            Replicate(player);
        }
    }

    static void Replicate(nint actor)
    {
        Write(actor + ActorFlags, Read<uint>(actor + ActorFlags) | NetDirty);
        Write(actor + NetUpdateFlags, Read<uint>(actor + NetUpdateFlags) | ForceNetUpdate);
    }

    static void SetString(Span<byte> args, char* text, int length)
    {
        StringArgument value = new() { Text = (nint)text, Length = length + 1, Capacity = length + 1 };
        MemoryMarshal.Write(args, in value);
    }

    nint Spawn(nint owner, nint type, Vector position = default, Rotator rotation = default)
    {
        if (type == 0) return 0;
        SpawnArguments args = new() { Type = type, Position = position, Rotation = rotation, AllowOverlap = 1 };
        Invoke(owner, "Spawn", Bytes(ref args));
        return args.Result;
    }

    void Destroy(nint actor)
    {
        uint result = 0;
        Invoke(actor, "Destroy", Bytes(ref result));
    }

    bool MatchRunning()
    {
        uint result = 0;
        Invoke(match, "MatchIsInProgress", Bytes(ref result));
        return result != 0;
    }

    nint FindMatch()
    {
        nint multiplayer = FindClass("GCGame", "FL2GameMP"), lobby = FindClass("GCGame", "FL2GameIntermission");
        if (multiplayer == 0) { Wait("multiplayer class"); return 0; }
        intermission = 0;
        int count = Read<int>(host->Objects + sizeof(nint));
        for (int i = 0; i < count; ++i)
        {
            nint actor = TableItem(host->Objects, i);
            if (actor == 0) continue;
            nint level = Read<nint>(actor + Outer);
            if (level == 0 || Read<nint>(level + Outer) != world) continue;
            if (lobby != 0 && IsA(actor, lobby) && Alive(actor))
            {
                intermission = actor;
                continue;
            }
            if (!IsA(actor, multiplayer) || !Alive(actor)) continue;
            nint info = Read<nint>(actor + WorldInfo);
            if (info != 0 && Read<nint>(actor + ReplicationInfo) != 0)
            {
                intermission = 0;
                return actor;
            }
        }
        return 0;
    }

    static bool StreamingReady(nint info)
    {
        if (info == 0) return false;
        int count = Read<int>(info + Levels + sizeof(nint));
        if (count < 0 || count > 1024) return false;
        for (int i = 0; i < count; ++i)
        {
            nint level = TableItem(info + Levels, i);
            if (level == 0) continue;
            uint flags = Read<uint>(level + LevelFlags);
            if ((flags & 6) != 0 || ((flags & 0x100) != 0 && Read<nint>(level + LevelLoaded) == 0) ||
                ((flags & 0x200) != 0 && (flags & 1) == 0)) return false;
        }
        return true;
    }

    bool Alive(nint obj) => obj != 0 && TableItem(host->Objects, Read<int>(obj + ObjectIndex)) == obj &&
        (Read<uint>(obj + ActorFlags) & ActorDeleting) == 0;

    static bool IsA(nint obj, nint wanted)
    {
        for (nint type = Read<nint>(obj + Class); type != 0; type = Read<nint>(type + ParentClass))
            if (type == wanted) return true;
        return false;
    }

    nint FindClass(string package, string type)
    {
        string key = package + "." + type;
        if (classes.TryGetValue(key, out nint cached)) return cached;
        int count = Read<int>(host->Objects + sizeof(nint));
        for (int i = 0; i < count; ++i)
        {
            nint item = TableItem(host->Objects, i);
            if (item == 0 || !string.Equals(ObjectName(item), type, StringComparison.OrdinalIgnoreCase) ||
                ObjectName(Read<nint>(item + Class)) != "Class" ||
                !string.Equals(ObjectName(Read<nint>(item + Outer)), package, StringComparison.OrdinalIgnoreCase)) continue;
            classes.Add(key, item);
            return item;
        }
        return 0;
    }

    void Invoke(nint obj, string name, Span<byte> args)
    {
        nint frame = Read<nint>(obj + StateFrame);
        nint function = frame == 0 ? 0 : FindFunction(Read<nint>(frame + 0x28), name);
        if (function == 0) function = FindFunction(Read<nint>(obj + Class), name);
        if (function == 0 || Read<ushort>(function + ArgumentSize) != args.Length)
            throw new InvalidOperationException("unexpected signature for " + name);
        ushort index = Read<ushort>(function + NativeIndex);
        uint error = 0;
        Write(function + NativeIndex, (ushort)0);
        try
        {
            byte noArguments = 0;
            fixed (byte* parameters = args)
                if (host->CallEvent(obj, function, args.IsEmpty ? &noArguments : parameters, &error) == 0)
                    throw new InvalidOperationException($"{name} reported 0x{error:X8}");
        }
        finally { Write(function + NativeIndex, index); }
    }

    nint FindFunction(nint parent, string name)
    {
        for (nint scope = parent; scope != 0; scope = Read<nint>(scope + ParentClass))
            for (nint field = Read<nint>(scope + Fields); field != 0; field = Read<nint>(field + NextField))
                if (ObjectName(field) == name && ObjectName(Read<nint>(field + Class)) == "Function") return field;
        return 0;
    }

    string? ObjectName(nint item)
    {
        if (item == 0) return null;
        nint entry = TableItem(host->Names, Read<int>(item + Name));
        return entry == 0 || (Read<int>(entry + 8) & 1) != 0 ? null : Marshal.PtrToStringAnsi(entry + 16);
    }

    static nint TableItem(nint table, int index) => (uint)index < (uint)Read<int>(table + sizeof(nint))
        ? Read<nint>(Read<nint>(table) + index * sizeof(nint)) : 0;

    static T Read<T>(nint address) where T : unmanaged => *(T*)address;
    static void Write<T>(nint address, T value) where T : unmanaged => *(T*)address = value;
    static Span<byte> Bytes<T>(ref T value) where T : unmanaged => MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref value, 1));

    [StructLayout(LayoutKind.Sequential)]
    struct Vector { public float X, Y, Z; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rotator { public int Pitch, Yaw, Roll; }
    [StructLayout(LayoutKind.Sequential)]
    struct StringArgument { public nint Text; public int Length, Capacity; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct SpawnArguments
    {
        public nint Type, Owner;
        public ulong Tag;
        public Vector Position;
        public Rotator Rotation;
        public nint Template;
        public uint AllowOverlap;
        public nint Result;
    }
}
