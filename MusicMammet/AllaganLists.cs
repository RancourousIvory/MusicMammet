using System;
using System.Collections.Generic;
using System.Linq;

namespace MusicMammet;

/// <summary>The Allagan Tools craft list calls used here (AllaganTools.*, the same ones Leve Mammet uses).</summary>
public interface IAllaganCraftLists
{
    /// <summary>False when Allagan Tools is still starting. Like the others, throws when it isn't loaded.</summary>
    bool Ready();
    /// <summary>GetCraftLists: every craft list, key → name.</summary>
    Dictionary<string, string> Lists();
    /// <summary>GetCraftItems: the items a list makes and how many are left to craft (not their ingredients).</summary>
    Dictionary<uint, uint> Items(string key);
    /// <summary>AddNewCraftList: makes a list and returns its key. A name already in use gets a number after it.</summary>
    string Add(string name, Dictionary<uint, uint> items);
}

/// <summary>
/// Makes an Allagan Tools craft list of orchestrion rolls, one of each. Allagan Tools works out the faded copies, blank
/// rolls, inks and their materials itself, takes off what you hold, and counts a roll as done when you craft it.
/// Lists are never changed or removed from here: when the rolls have changed, another list is made.
/// </summary>
public static class AllaganLists
{
    public sealed record Result(bool Ok, string Message);

    public static Result Send(IAllaganCraftLists allagan, IEnumerable<Roll> rolls, string name)
    {
        var items = rolls.Select(r => r.ItemId).Distinct().ToDictionary(id => id, _ => 1u);
        if (items.Count == 0)
            return new(true, "No rolls left to craft, so no list was made.");
        try
        {
            if (!allagan.Ready())
                return new(false, "Allagan Tools isn't ready. Try again once it has loaded.");
            // A second click would only make a copy ("... 2"), so look for a list with the same rolls left.
            foreach (var (key, existing) in allagan.Lists())
                if (IsNamed(existing, name) && Same(allagan.Items(key), items))
                    return new(true, $"\"{existing}\" in Allagan Tools already has these rolls.");

            var made = allagan.Add(name, new Dictionary<uint, uint>(items));
            if (string.IsNullOrEmpty(made) || !allagan.Lists().TryGetValue(made, out var madeName))
                return new(false, "Allagan Tools didn't make the list.");
            if (!Same(allagan.Items(made), items))
                return new(false, $"Allagan Tools made \"{madeName}\", but its rolls don't match. Check it before you use it.");
            return new(true, $"Made \"{madeName}\" in Allagan Tools' craft lists: {items.Count} roll{(items.Count == 1 ? "" : "s")}.");
        }
        catch (Exception e)
        {
            // Not installed, turned off, or a version whose calls have changed.
            return new(false, $"Allagan Tools isn't answering ({e.GetType().Name}). Is it installed and turned on?");
        }
    }

    /// <summary>The name itself, or the name with the number Allagan Tools adds to a repeat.</summary>
    private static bool IsNamed(string existing, string name) =>
        existing == name || (existing.StartsWith(name + " ", StringComparison.Ordinal) && int.TryParse(existing[(name.Length + 1)..], out _));

    /// <summary>Same items and amounts. Finished items can stay on a list with 0 left, so those don't count.</summary>
    private static bool Same(Dictionary<uint, uint> a, Dictionary<uint, uint> b)
    {
        var left = a.Where(kv => kv.Value > 0).ToList();
        return left.Count == b.Count && left.All(kv => b.TryGetValue(kv.Key, out var n) && n == kv.Value);
    }
}
