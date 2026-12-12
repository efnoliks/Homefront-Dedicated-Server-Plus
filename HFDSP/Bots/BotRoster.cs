using System.Collections.Generic;

namespace HfdspBots;

internal enum BotLife
{
    Missing,
    Waiting,
    Alive
}

internal interface IBotWorld
{
    BotLife GetLife(int number);
    bool Join(BotSlot slot);
    bool Spawn(int number);
    void HoldPosition(int number);
}

internal sealed class BotSlot(int number, int preferredTeam)
{
    public int Number { get; } = number;
    public string Name => $"Bot {Number}";
    public int PreferredTeam { get; set; } = preferredTeam;
    public bool HadPawn;
    public long NextAttempt;
}

internal sealed class BotRoster
{
    internal const int Capacity = 16;
    const long RespawnDelayMs = 5000;
    const long RetryDelayMs = 1000;
    readonly List<BotSlot> slots = [];
    int nextNumber = 1;

    public int FreeSlots => Capacity - slots.Count;
    public IReadOnlyList<BotSlot> Slots => slots;

    public bool TryAdd(int count, int team)
    {
        if (count < 1 || count > FreeSlots || team is < -1 or > 1) return false;
        for (int i = 0; i < count; i++) slots.Add(new BotSlot(nextNumber++, team));
        return true;
    }

    public BotSlot? Find(int number) => slots.Find(slot => slot.Number == number);

    public void Remove(BotSlot slot) => slots.Remove(slot);

    public void ResetMap()
    {
        foreach (var slot in slots)
        {
            slot.HadPawn = false;
            slot.NextAttempt = 0;
        }
    }

    public void Clear()
    {
        slots.Clear();
        nextNumber = 1;
    }

    public void Tick(IBotWorld world, long now, bool matchRunning)
    {
        foreach (var slot in slots)
        {
            BotLife life = world.GetLife(slot.Number);
            if (life == BotLife.Alive)
            {
                slot.HadPawn = true;
                world.HoldPosition(slot.Number);
                continue;
            }
            if (slot.HadPawn)
            {
                slot.HadPawn = false;
                slot.NextAttempt = now + RespawnDelayMs;
            }
            if (now < slot.NextAttempt) continue;

            slot.NextAttempt = now + RetryDelayMs;
            if (life == BotLife.Missing && !world.Join(slot)) continue;
            if (matchRunning && world.Spawn(slot.Number)) slot.HadPawn = true;
        }
    }
}
