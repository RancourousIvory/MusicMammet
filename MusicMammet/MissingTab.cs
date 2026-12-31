using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Dalamud.Bindings.ImGui;
using RancourousIvory.Theme;

namespace MusicMammet;

/// <summary>The "Rolls to buy" tab: every roll not learned yet, what it costs on the market board, and the total.</summary>
public sealed class MissingTab : IDisposable
{
    private const double FrameBudgetMs = 1.0;
    private static readonly TimeSpan OldListing = TimeSpan.FromDays(3);

    private readonly Plugin plugin;
    private readonly Market market = new();
    private readonly SortedDictionary<string, List<string>> worlds;

    // Which unlearned rolls you hold. Allagan Tools walks every inventory for each count and there are hundreds of
    // rolls, so they're counted a few per frame; the last finished count stays in use meanwhile.
    private readonly Queue<uint> toCount = new();
    private Dictionary<uint, Holding> counting = new();
    private Dictionary<uint, Holding>? held;
    private bool countDue = true;

    private MissingRolls? list;
    private List<MissingRoll> shown = new();
    /// <summary>The unlearned rolls that have a price to fetch.</summary>
    private List<uint> sellable = new();
    private DateTime? oldestPrice;
    private DateTime listAt;
    private int listVersion = -1;
    private bool shownDirty = true;
    private string filter = "";
    private bool onlyForSale;
    private int sortColumn = 1;
    private bool sortDown;

    public MissingTab(Plugin plugin)
    {
        this.plugin = plugin;
        worlds = Worlds.Build(Plugin.DataManager.Excel);
    }

    public void Dispose() => market.Dispose();

    /// <summary>Counts again the next time the tab is drawn.</summary>
    public void Recount() => countDue = true;

    /// <summary>Another character's rolls and bags mustn't be shown for this one. Prices stay: they're nobody's.</summary>
    public void Reset()
    {
        toCount.Clear();
        counting = new Dictionary<uint, Holding>();
        held = null;
        list = null;
        shown = new List<MissingRoll>();
        countDue = true;
    }

    private string[] Places => [plugin.Config.DataCenter, plugin.Config.HomeWorld];

    /// <param name="plan">What your faded copies can make.</param>
    public void Draw(Planner plan)
    {
        Count();
        Rebuild(plan);
        if (list == null)
            return;

        DrawWorlds();
        ImGui.BeginDisabled(market.Running);
        if (ImGui.Button("Update prices"))
            market.Refresh(Places, sellable, force: true);
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (market.Running)
            ImGui.TextColored(MammetTheme.Muted, "Fetching prices from Universalis...");
        else if (market.Problem.Length > 0)
            ImGui.TextColored(MammetTheme.Bad, $"{market.Problem}. Trying again in a few minutes.");
        else
            ImGui.TextColored(MammetTheme.Muted, oldestPrice is { } at ? $"Prices from Universalis ({at.ToLocalTime():t})" : "Prices from Universalis");

        ImGui.Spacing();
        var total = plugin.Index.AllRolls.Count;
        if (list.Rolls.Count == 0)
        {
            ImGui.TextColored(MammetTheme.Good, $"You've learned all {total} orchestrion rolls.");
            return;
        }
        DrawTotals(total);

        if (ImGui.Checkbox("Only for sale", ref onlyForSale))
            shownDirty = true;
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        if (ImGui.InputTextWithHint("##missingfilter", "Filter", ref filter, 64))
            shownDirty = true;
        DrawTable();
    }

    private void DrawTotals(int total)
    {
        var config = plugin.Config;
        ImGui.TextWrapped($"You've learned {total - list!.Rolls.Count} of {total} orchestrion rolls. {list.Rolls.Count} to go: " + string.Join(", ", new[]
        {
            (RollState.ForSale, "for sale"), (RollState.NoListings, "with no listings"), (RollState.NotSellable, "that can't be sold on the market board"),
            (RollState.NoPriceYet, "without a price yet"), (RollState.Held, "you already hold"),
        }.Select(s => (N: list.Rolls.Count(r => r.State == s.Item1), s.Item2)).Where(s => s.N > 0).Select(s => $"{s.N} {s.Item2}")) + ".");
        if (held == null)
        {
            ImGui.TextColored(MammetTheme.Muted, $"Checking which ones you already hold ({toCount.Count} left)...");
            return;
        }
        DrawTotal($"Cheapest on {config.DataCenter}", list.DataCenterTotal);
        DrawTotal($"Only on {config.HomeWorld}", list.HomeTotal);
    }

    private static void DrawTotal(string label, BuyTotal t)
    {
        ImGui.TextUnformatted($"{label}:");
        ImGui.SameLine();
        ImGui.TextColored(MammetTheme.Accent, $"{Gil(t.Gil)} gil");
        ImGui.SameLine();
        ImGui.TextColored(MammetTheme.Muted, $"for {t.Rolls} roll{(t.Rolls == 1 ? "" : "s")}, plus {Gil(t.Tax)} gil tax");
    }

    private void DrawWorlds()
    {
        var config = plugin.Config;
        ImGui.SetNextItemWidth(120);
        if (ImGui.BeginCombo("Data center", config.DataCenter))
        {
            foreach (var name in worlds.Keys)
                if (ImGui.Selectable(name, name == config.DataCenter) && name != config.DataCenter)
                {
                    config.DataCenter = name;
                    if (!worlds[name].Contains(config.HomeWorld))
                        config.HomeWorld = worlds[name][0];
                    WorldChanged();
                }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        if (ImGui.BeginCombo("World", config.HomeWorld))
        {
            foreach (var name in worlds.GetValueOrDefault(config.DataCenter) ?? new List<string>())
                if (ImGui.Selectable(name, name == config.HomeWorld) && name != config.HomeWorld)
                {
                    config.HomeWorld = name;
                    WorldChanged();
                }
            ImGui.EndCombo();
        }
    }

    private void WorldChanged()
    {
        plugin.Config.Save();
        market.RetryNow();
        listVersion = -1;
    }

    private void DrawTable()
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Sortable | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("missing", 4, flags))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Roll");
        ImGui.TableSetupColumn("Cheapest", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort, 175);
        ImGui.TableSetupColumn("Your world", ImGuiTableColumnFlags.WidthFixed, 95);
        ImGui.TableSetupColumn("Note", ImGuiTableColumnFlags.NoSort);
        ImGui.TableHeadersRow();
        var specs = ImGui.TableGetSortSpecs();
        if (!specs.IsNull && specs.SpecsDirty && specs.SpecsCount > 0)
        {
            var spec = specs.Specs;
            sortColumn = spec.ColumnIndex;
            sortDown = spec.SortDirection == ImGuiSortDirection.Descending;
            specs.SpecsDirty = false;
            shownDirty = true;
        }
        if (shownDirty)
            Arrange();

        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(shown.Count);
        while (clipper.Step())
            for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                DrawRow(shown[i]);
        clipper.Destroy();
        ImGui.EndTable();
    }

    private void DrawRow(MissingRoll r)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(r.Roll.Song);
        ImGui.TableNextColumn();
        switch (r.State)
        {
            case RollState.NotSellable:
                ImGui.TextColored(MammetTheme.Muted, "Can't be sold");
                break;
            case RollState.NoListings:
                ImGui.TextColored(MammetTheme.Warn, "No listings");
                break;
            case RollState.NoPriceYet:
                ImGui.TextColored(MammetTheme.Muted, "No price yet");
                break;
            default:
                DrawPrice(r.Cheapest, r.State == RollState.Held, showWorld: true);
                break;
        }
        ImGui.TableNextColumn();
        if (r.Roll.Sellable && r.Home != null)
            DrawPrice(r.Home, r.State == RollState.Held, showWorld: false);
        ImGui.TableNextColumn();
        if (r.State == RollState.Held)
            ImGui.TextColored(MammetTheme.Good, $"You have it: {Plugin.Where(held![r.Roll.ItemId])}");
        else if (r.CanCraft)
            ImGui.TextColored(MammetTheme.Good, "Your faded copy makes it");
        else if (r.Roll.VendorPrice > 0)
            ImGui.TextColored(MammetTheme.Info, $"An NPC sells it for {Gil(r.Roll.VendorPrice)} gil");
    }

    private static void DrawPrice(RollPrice? price, bool dim, bool showWorld)
    {
        if (price?.Cheapest is not { } l)
        {
            ImGui.TextColored(MammetTheme.Muted, price == null ? "" : "No listings");
            return;
        }
        var text = Gil(l.Price) + (showWorld ? $" ({l.World})" : "");
        ImGui.BeginGroup();
        ImGui.TextColored(dim ? MammetTheme.Muted : MammetTheme.Text, text);
        var age = l.SeenAt is { } seen ? DateTimeOffset.UtcNow - seen : (TimeSpan?)null;
        var old = age is null || age > OldListing;
        if (old)
        {
            ImGui.SameLine(0, 4);
            ImGui.TextColored(MammetTheme.Warn, "?");
        }
        ImGui.EndGroup();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{Gil(l.Price)} gil + {Gil(l.Tax)} gil tax on {l.World}" +
                             (l.Quantity > 1 ? $"\nSold as a stack of {l.Quantity}, which can't be split." : "") +
                             (age is { } a ? $"\nLast seen {Ago(a)} ago." : "\nNot known when it was last seen.") +
                             (old ? " It may be gone by now." : ""));
    }

    private void Arrange()
    {
        shownDirty = false;
        var rows = list!.Rolls.Where(r => (!onlyForSale || r.State == RollState.ForSale)
                                          && (filter.Length == 0 || r.Roll.Song.Contains(filter, StringComparison.OrdinalIgnoreCase)));
        // Rolls without a price go last whichever way the prices are sorted.
        long Price(MissingRoll r) => (sortColumn == 2 ? r.Home : r.Cheapest)?.Cheapest?.Price ?? (sortDown ? long.MinValue : long.MaxValue);
        var byName = StringComparer.OrdinalIgnoreCase;
        shown = (sortColumn == 0
                ? sortDown ? rows.OrderByDescending(r => r.Roll.Song, byName) : rows.OrderBy(r => r.Roll.Song, byName)
                : (sortDown ? rows.OrderByDescending(Price) : rows.OrderBy(Price)).ThenBy(r => r.State).ThenBy(r => r.Roll.Song, byName))
            .ToList();
    }

    /// <summary>Counts for up to a millisecond this frame.</summary>
    private void Count()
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
                held = counting;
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
        {
            held = counting;
            listVersion = -1;
        }
    }

    /// <summary>Once a second, so a roll you just learned drops out, or at once when a price or a count changed.</summary>
    private void Rebuild(Planner plan)
    {
        var now = DateTime.UtcNow;
        var version = market.Version;
        if (list != null && version == listVersion && now - listAt < TimeSpan.FromSeconds(1))
            return;
        listVersion = version;
        listAt = now;
        var crafts = plan.Crafts.Select(c => c.Roll.ItemId).ToHashSet();
        var config = plugin.Config;
        list = new MissingRolls(plugin.Index.AllRolls, r => Plugin.IsLearned(r.OrchestrionId), id => held?.ContainsKey(id) == true, crafts.Contains,
            id => market.Get(config.DataCenter, id), id => market.Get(config.HomeWorld, id));
        shownDirty = true;
        sellable = list.Rolls.Where(r => r.Roll.Sellable).Select(r => r.Roll.ItemId).ToList();
        oldestPrice = market.OldestFetch(Places, sellable);
        market.Refresh(Places, sellable);
    }

    private static string Ago(TimeSpan t) =>
        t.TotalHours < 1 ? $"{Math.Max(1, (int)t.TotalMinutes)} min" : t.TotalDays < 2 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalDays} days";

    private static string Gil(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
}
