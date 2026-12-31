using System;
using System.Collections.Generic;
using System.Linq;

namespace MusicMammet;

public enum RollState
{
    /// <summary>You hold the roll and only have to use it.</summary>
    Held,
    ForSale,
    /// <summary>It can be sold, but nobody on the data center is selling one.</summary>
    NoListings,
    /// <summary>The game doesn't let it be sold on the market board.</summary>
    NotSellable,
    /// <summary>No price fetched yet.</summary>
    NoPriceYet,
}

/// <summary>A roll you haven't learned.</summary>
/// <param name="Cheapest">Cheapest on the data center.</param>
/// <param name="Home">Cheapest on your own world.</param>
/// <param name="CanCraft">A faded copy you hold makes it.</param>
public sealed record MissingRoll(SongRoll Roll, RollState State, RollPrice? Cheapest, RollPrice? Home, bool CanCraft);

/// <summary>What buying a set of rolls costs.</summary>
/// <param name="Rolls">How many of them have a listing.</param>
/// <param name="Gil">Their prices together, before tax.</param>
public sealed record BuyTotal(int Rolls, long Gil, long Tax);

/// <summary>
/// Every roll you haven't learned with its market board price, and what buying them costs. The totals leave out rolls
/// you hold, rolls that can't be sold and rolls nobody is selling.
/// </summary>
public sealed class MissingRolls
{
    public IReadOnlyList<MissingRoll> Rolls { get; }
    /// <summary>Buying each roll wherever it's cheapest on the data center.</summary>
    public BuyTotal DataCenterTotal { get; }
    /// <summary>Buying only on your own world.</summary>
    public BuyTotal HomeTotal { get; }

    public MissingRolls(IEnumerable<SongRoll> all, Func<SongRoll, bool> learned, Func<uint, bool> held, Func<uint, bool> canCraft,
        Func<uint, RollPrice?> dataCenter, Func<uint, RollPrice?> home)
    {
        var rolls = new List<MissingRoll>();
        foreach (var roll in all.Where(r => !learned(r)))
        {
            var dc = roll.Sellable ? dataCenter(roll.ItemId) : null;
            var state = held(roll.ItemId) ? RollState.Held
                : !roll.Sellable ? RollState.NotSellable
                : dc == null ? RollState.NoPriceYet
                : dc.Cheapest == null ? RollState.NoListings
                : RollState.ForSale;
            rolls.Add(new MissingRoll(roll, state, dc, roll.Sellable ? home(roll.ItemId) : null, canCraft(roll.ItemId)));
        }
        Rolls = rolls;
        var toBuy = rolls.Where(r => r.State != RollState.Held).ToList();
        DataCenterTotal = Total(toBuy.Select(r => r.Cheapest));
        HomeTotal = Total(toBuy.Select(r => r.Home));
    }

    private static BuyTotal Total(IEnumerable<RollPrice?> prices)
    {
        var listings = prices.Select(p => p?.Cheapest).OfType<Listing>().ToList();
        return new BuyTotal(listings.Count, listings.Sum(l => l.Price), listings.Sum(l => l.Tax));
    }
}
