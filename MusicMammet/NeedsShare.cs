using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace MusicMammet;

/// <summary>
/// Tells other plugins (Leve Mammet) which inks and blank rolls your orchestrion rolls take, over Dalamud IPC:
/// <list type="bullet">
/// <item><c>MusicMammet.ApiVersion</c>: () → int, 1 today.</item>
/// <item><c>MusicMammet.NeededForHeldCopies</c>: () → item id → amount, for the rolls your copies can make now.</item>
/// <item><c>MusicMammet.NeededForEveryRoll</c>: the same for every roll from a faded copy you haven't learned.</item>
/// </list>
/// Amounts are what the recipes take, before subtracting what you hold. Both answer null until your copies have been
/// counted. Nothing is counted unless a plugin asks: then a few items per frame, once a minute, because each count
/// has Allagan Tools walk every inventory it knows.
/// </summary>
public sealed class NeedsShare : IDisposable
{
    public const int Version = 1;
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    /// <summary>Stop counting this long after the last question.</summary>
    private static readonly TimeSpan AskedRecently = TimeSpan.FromMinutes(2);
    /// <summary>Bags, unlocks and Allagan Tools need a moment after login.</summary>
    private static readonly TimeSpan LoginWait = TimeSpan.FromSeconds(5);
    private const double FrameBudgetMs = 1.0;

    private readonly Plugin plugin;
    private readonly ICallGateProvider<int> version;
    private readonly ICallGateProvider<Dictionary<uint, int>?> heldCopies;
    private readonly ICallGateProvider<Dictionary<uint, int>?> everyRoll;

    private readonly Queue<uint> queue = new();
    private readonly Dictionary<uint, int> counts = new();
    private Planner? plan;
    private DateTime askedAt = DateTime.MinValue;
    private DateTime nextPass = DateTime.MinValue;

    public NeedsShare(Plugin plugin)
    {
        this.plugin = plugin;
        var pi = Plugin.PluginInterface;
        version = pi.GetIpcProvider<int>("MusicMammet.ApiVersion");
        heldCopies = pi.GetIpcProvider<Dictionary<uint, int>?>("MusicMammet.NeededForHeldCopies");
        everyRoll = pi.GetIpcProvider<Dictionary<uint, int>?>("MusicMammet.NeededForEveryRoll");
        version.RegisterFunc(() => Version);
        heldCopies.RegisterFunc(() => Answer(p => p.Materials));
        everyRoll.RegisterFunc(() => Answer(p => p.EveryRoll));
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        version.UnregisterFunc();
        heldCopies.UnregisterFunc();
        everyRoll.UnregisterFunc();
    }

    /// <summary>Login or logout: another character's copies must not be answered for this one.</summary>
    public void Reset()
    {
        plan = null;
        queue.Clear();
        counts.Clear();
        nextPass = DateTime.UtcNow + LoginWait;
    }

    private Dictionary<uint, int>? Answer(Func<Planner, IReadOnlyList<MaterialNeed>> part)
    {
        askedAt = DateTime.UtcNow;
        return plan == null ? null : part(plan).ToDictionary(m => m.Material.ItemId, m => m.Need);
    }

    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        if (now - askedAt > AskedRecently || !Plugin.ClientState.IsLoggedIn)
            return;
        if (queue.Count == 0)
        {
            if (now < nextPass)
                return;
            nextPass = now + Fresh;
            counts.Clear();
            foreach (var copy in plugin.Index.ByCopy.Keys)
                queue.Enqueue(copy);
        }
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        do
        {
            var item = queue.Dequeue();
            counts[item] = plugin.Stock.Get(item).Total;
        }
        while (queue.Count > 0 && System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds < FrameBudgetMs);
        // Only the copies are counted: the amounts sent don't depend on the inks held.
        if (queue.Count == 0)
            plan = new Planner(plugin.Index, id => counts.GetValueOrDefault(id), Plugin.IsLearned);
    }
}
