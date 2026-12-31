using System.Collections.Generic;
using System.Diagnostics;

namespace MusicMammet;

/// <summary>
/// Which unlearned rolls you hold, for the "Rolls to buy" and "Roll vendors" tabs. Allagan Tools walks every inventory for
/// each count and there are hundreds of rolls, so they're counted a few per frame; the last finished count stays in use
/// meanwhile.
/// </summary>
public sealed class HeldRolls(Plugin plugin)
{
    private const double FrameBudgetMs = 1.0;

    private readonly Queue<uint> toCount = new();
    private Dictionary<uint, Holding> counting = new();
    private bool countDue = true;

    /// <summary>The held rolls by item, or null until the first count is done.</summary>
    public IReadOnlyDictionary<uint, Holding>? Held { get; private set; }
    public int Left => toCount.Count;
    /// <summary>Goes up whenever a count finishes or is dropped.</summary>
    public int Version { get; private set; }

    /// <summary>Counts again the next time a tab is drawn.</summary>
    public void Recount() => countDue = true;

    /// <summary>Another character's bags mustn't be shown for this one.</summary>
    public void Reset()
    {
        toCount.Clear();
        counting = new Dictionary<uint, Holding>();
        Held = null;
        countDue = true;
        Version++;
    }

    /// <summary>Counts for up to a millisecond. Call it each frame while a tab shows the rolls.</summary>
    public void Update()
    {
        if (countDue)
        {
            countDue = false;
            toCount.Clear();
            counting = new Dictionary<uint, Holding>();
            foreach (var roll in plugin.Index.AllRolls)
                if (!Plugin.IsLearned(roll.OrchestrionId))
                    toCount.Enqueue(roll.ItemId);
            if (toCount.Count == 0)
                Finish();
        }
        if (toCount.Count == 0)
            return;
        var start = Stopwatch.GetTimestamp();
        do
        {
            var id = toCount.Dequeue();
            var holding = plugin.Stock.Get(id);
            if (holding.Total > 0)
                counting[id] = holding;
        }
        while (toCount.Count > 0 && Stopwatch.GetElapsedTime(start).TotalMilliseconds < FrameBudgetMs);
        if (toCount.Count == 0)
            Finish();
    }

    private void Finish()
    {
        Held = counting;
        Version++;
    }
}
