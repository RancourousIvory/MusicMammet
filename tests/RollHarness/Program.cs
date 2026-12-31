// Usage: RollHarness [sqpack dir]  â€” exits 1 if any check fails.
using System;
using System.Linq;
using System.Collections.Generic;
using MusicMammet;
using Lumina;
using Lumina.Excel.Sheets;

var sqpack = args.FirstOrDefault(a => !a.StartsWith("--")) ?? @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var gd = new GameData(sqpack);
var items = gd.GetExcelSheet<Item>()!;
var index = new RollIndex(gd.Excel);
var failures = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {what}"); if (!ok) failures++; }

// English names are only the yardstick here; the index itself never looks at names.
var named = items.Where(i => i.Name.ExtractText().StartsWith("Faded Copy of ", StringComparison.Ordinal)).Select(i => i.RowId).ToHashSet();
var mapped = index.ByCopy.Keys.ToHashSet();
Check(named.SetEquals(mapped), $"index holds exactly the {named.Count} 'Faded Copy of' items (got {mapped.Count}; extra: {string.Join(", ", mapped.Except(named).Select(id => items.GetRow(id).Name.ExtractText()))}; missing: {string.Join(", ", named.Except(mapped).Select(id => items.GetRow(id).Name.ExtractText()))})");

var mismatched = index.ByCopy.Where(kv => kv.Value.Count == 0 || kv.Value.Any(r => r.OrchestrionId == 0)).ToList();
Check(mismatched.Count == 0, "every copy maps to at least one roll with an Orchestrion id");

var horde = items.First(i => i.Name.ExtractText() == "Faded Copy of Revenge of the Horde");
var hr = index.ByCopy[horde.RowId];
Check(hr.Count == 1 && hr[0].Song == "Revenge of the Horde" && hr[0].CopiesNeeded == 1, $"Revenge of the Horde -> {string.Join(", ", hr)}");

var stoa = items.First(i => i.Name.ExtractText() == "Faded Copy of the Jade Stoa");
Check(index.ByCopy[stoa.RowId].Count == 2, $"Jade Stoa makes two rolls: {string.Join(", ", index.ByCopy[stoa.RowId].Select(r => r.Song))}");

var hc = hr[0].Craft;
string Mats(Craft c) => string.Join(", ", c.Materials.Select(m => $"{m.Amount}x {m.Name} [{m.Kind}{(m.VendorPrice > 0 ? $", vendor {m.VendorPrice}" : "")}{(m.CraftedBy.Length > 0 ? $", {m.CraftedBy}" : "")}]"));
Check(hc.Job == "ALC" && hc.Level == 60 && hc.BookId != 0, $"Horde recipe: {hc.Job} {hc.Level}, {hc.Stars} stars, book '{hc.Book}'");
Check(hc.Materials.Any(m => m.Kind == MaterialKind.BlankRoll && m.Name == "Blank Grade 3 Orchestrion Roll" && m.CraftedBy == "CRP 60" && m.VendorPrice == 0)
      && hc.Materials.Any(m => m.Kind == MaterialKind.Ink && m.Name == "Enchanted Aurum Regis Ink" && m.VendorPrice > 0)
      && hc.Materials.Count(m => m.Kind == MaterialKind.Crystal) == 2
      && hc.Materials.Count(m => m.Kind == MaterialKind.FadedCopy) == 1, "Horde materials: " + Mats(hc));
var answers = items.First(i => i.Name.ExtractText() == "Faded Copy of Answers");
var ac = index.ByCopy[answers.RowId][0].Craft;
Check(ac.Materials.Count(m => m.Kind == MaterialKind.FadedCopy) == 3, "Answers takes three copies: " + Mats(ac));
var every = index.ByCopy.Values.SelectMany(l => l).ToList();
Check(every.All(r => r.Craft.Materials.Count(m => m.Kind == MaterialKind.BlankRoll) == 1 && r.Craft.Materials.Count(m => m.Kind == MaterialKind.Ink) == 1 && r.Craft.Level > 0),
      "every roll recipe has one blank roll, one ink and a level");
Console.WriteLine("Inks: " + string.Join("; ", every.SelectMany(r => r.Craft.Materials).Where(m => m.Kind == MaterialKind.Ink).DistinctBy(m => m.ItemId).Select(m => $"{m.Name} ({(m.VendorPrice > 0 ? $"vendor {m.VendorPrice}" : m.CraftedBy)})")));

// Planner on made-up holdings.
uint Id(string name) => items.First(i => i.Name.ExtractText() == name).RowId;
var stoaId = Id("Faded Copy of the Jade Stoa"); var thunder = Id("Faded Copy of Thunderer");
var raven = Id("Faded Copy of Rise of the White Raven"); var answersId = Id("Faded Copy of Answers");
var blank3 = Id("Blank Grade 3 Orchestrion Roll"); var aurum = Id("Enchanted Aurum Regis Ink"); var pall = Id("Enchanted Palladium Ink");

// 2 Horde copies (1 is spare), 1 Stoa copy (two unlearned rolls, only one can be made), 1 blank roll on hand.
var holding = new Dictionary<uint, int> { [horde.RowId] = 2, [stoaId] = 1, [blank3] = 1 };
var p1 = new Planner(index, id => holding.GetValueOrDefault(id), _ => false);
Check(p1.Crafts.Count == 2 && p1.Crafts.Any(c => c.Roll.Song == "Revenge of the Horde"), $"plan 1 crafts: {string.Join(", ", p1.Crafts.Select(c => c.Roll.Song))}");
Check(p1.Spare.SequenceEqual(new[] { (horde.RowId, 1) }), $"plan 1 spare: {string.Join(", ", p1.Spare)}");
var b3 = p1.Materials.Single(m => m.Material.ItemId == blank3);
Check(b3.Need == 2 && b3.Have == 1 && b3.ToBuy == 1, $"plan 1 blank grade 3: need {b3.Need} have {b3.Have} buy {b3.ToBuy}");
Check(p1.Materials.Single(m => m.Material.ItemId == aurum).Need == 1 && p1.Materials.Single(m => m.Material.ItemId == pall).Need == 1, "plan 1 inks: 1 Aurum Regis, 1 Palladium");
Check(p1.Materials.All(m => m.Material.Kind != MaterialKind.Crystal), "no crystals in the shopping list");

// Horde learned: its copies are all spare and nothing is needed for them.
var p2 = new Planner(index, id => holding.GetValueOrDefault(id), r => r.Song == "Revenge of the Horde");
Check(p2.Crafts.Count == 1 && p2.Spare.Any(s => s.CopyId == horde.RowId && s.Count == 2), "plan 2: learned Horde -> 2 spare copies, 1 craft");

// Answers needs Thunderer + Raven + Answers; Thunderer and Raven go to their own rolls first.
var h3 = new Dictionary<uint, int> { [thunder] = 2, [raven] = 2, [answersId] = 1 };
var p3 = new Planner(index, id => h3.GetValueOrDefault(id), _ => false);
Check(p3.Crafts.Select(c => c.Roll.Song).OrderBy(x => x).SequenceEqual(new[] { "Answers", "Rise of the White Raven", "Thunderer" }) && p3.Spare.Count == 0,
      $"plan 3: own rolls then Answers: {string.Join(", ", p3.Crafts.Select(c => c.Roll.Song))}");
var h4 = new Dictionary<uint, int> { [thunder] = 1, [answersId] = 1 };
var p4 = new Planner(index, id => h4.GetValueOrDefault(id), _ => false);
Check(p4.Blocked.Count == 1 && p4.Blocked[0].Roll.Song == "Answers" && p4.Blocked[0].Missing.Count == 2,
      $"plan 4: Answers waits on {string.Join(", ", p4.Blocked.SelectMany(b => b.Missing).Select(id => items.GetRow(id).Name.ExtractText()))}");

// Thunderer's own roll learned, Answers waiting on Raven: the Thunderer and Answers copies are kept, not spare.
var p5 = new Planner(index, id => h4.GetValueOrDefault(id), r => r.Song == "Thunderer");
Check(p5.Blocked.Count == 1 && p5.Spare.Count == 0 && p5.Kept.Sum(k => k.Count) == 2,
      $"plan 5: copies for a waiting Answers are kept (kept {string.Join(", ", p5.Kept)}; spare {string.Join(", ", p5.Spare)})");

// Every roll: all of them count with no copies held, and learned ones drop out. The held-copy totals stay separate.
var allRolls = every.DistinctBy(r => r.ItemId).ToList();
var p6 = new Planner(index, _ => 0, _ => false);
Check(p6.Materials.Count == 0 && p6.Unlearned.Count == allRolls.Count
      && p6.EveryRoll.Where(m => m.Material.Kind == MaterialKind.Ink).Sum(m => m.Need) == allRolls.Count
      && p6.EveryRoll.Where(m => m.Material.Kind == MaterialKind.BlankRoll).Sum(m => m.Need) == allRolls.Count,
      $"no copies: {allRolls.Count} rolls take {string.Join(", ", p6.EveryRoll.Select(m => $"{m.Need} {m.Material.Name}"))}");
var p7 = new Planner(index, id => holding.GetValueOrDefault(id), r => r.Song == "Revenge of the Horde");
Check(p7.EveryRoll.Single(m => m.Material.ItemId == aurum).Need == p6.EveryRoll.Single(m => m.Material.ItemId == aurum).Need - 1
      && p7.EveryRoll.Single(m => m.Material.ItemId == blank3).Have == 1 && p7.Materials.Single(m => m.Material.ItemId == blank3).Need == 1,
      "learning Horde takes one Aurum Regis ink off the total");
var rollRecipes = gd.GetExcelSheet<Recipe>()!.Where(r => r.ItemResult.RowId != 0 && r.ItemResult.IsValid && RollIndex.IsRoll(r.ItemResult.Value)).Select(r => r.ItemResult.RowId).Distinct().ToHashSet();
Check(rollRecipes.SetEquals(allRolls.Select(r => r.ItemId)), $"every roll with a recipe ({rollRecipes.Count}) is counted");

// Every roll in the game, and what the missing ones cost.
var songs = gd.GetExcelSheet<Orchestrion>()!.Where(o => o.Name.ExtractText().Length > 0).Select(o => o.RowId).ToHashSet();
Check(index.AllRolls.Count == songs.Count && index.AllRolls.Select(r => r.OrchestrionId).ToHashSet().SetEquals(songs),
      $"one roll for each of the {songs.Count} songs; {index.AllRolls.Count(r => r.Sellable)} can be sold, {index.AllRolls.Count(r => r.VendorPrice > 0)} are sold by an NPC for gil");
Check(allRolls.All(r => index.AllRolls.Any(a => a.ItemId == r.ItemId && a.OrchestrionId == r.OrchestrionId && a.Song == r.Song)), "every roll from a faded copy is among them");
Check(index.AllRolls.All(r => r.Sellable != items.GetRow(r.ItemId).IsUntradable), "exactly the tradable ones can be sold");
var worlds = Worlds.Build(gd.Excel);
Check(worlds["Aether"].Contains("Siren") && worlds["Aether"].Count == 8, $"{worlds.Count} data centers; Aether: {string.Join(", ", worlds["Aether"])}");

// A made-up reply: a dear stack with a low unit price, an item without listings, one it doesn't know, one left out.
var fetched = DateTime.UtcNow;
var reply = Market.Parse("""
    {"items":{"1":{"lastUploadTime":9000,"listings":[
        {"pricePerUnit":100,"quantity":20,"worldName":"Jenova","worldID":40,"tax":100},
        {"pricePerUnit":900,"quantity":1,"worldName":"Siren","worldID":57,"tax":45}],"worldUploadTimes":{"40":9000,"57":5000}},
      "2":{"lastUploadTime":0,"listings":[],"worldUploadTimes":{}}},"unresolvedItems":[3]}
    """, "Aether", [1u, 2u, 3u, 4u], fetched);
Check(reply.Count == 3 && reply[1].Cheapest == new Listing(900, 1, 45, "Siren", DateTimeOffset.FromUnixTimeMilliseconds(5000))
      && reply[2].Cheapest == null && reply[3].Cheapest == null, $"cheapest way to get one roll, not the lowest unit price: {reply[1].Cheapest}");
var homeReply = Market.Parse("""{"items":{"1":{"lastUploadTime":7000,"listings":[{"pricePerUnit":50,"quantity":1,"tax":2}]}},"unresolvedItems":[]}""", "Siren", [1u], fetched);
Check(homeReply[1].Cheapest == new Listing(50, 1, 2, "Siren", DateTimeOffset.FromUnixTimeMilliseconds(7000)), "a single world's reply");

// Made-up rolls: 1 for sale, 2 no listings, 3 can't be sold, 4 no price yet, 5 held, 6 learned.
SongRoll Made(uint id, bool sellable = true) => new(id, id, $"Song {id}", sellable, 0);
RollPrice At(long gil) => new(new Listing(gil, 1, gil / 20, "Siren", null), fetched);
var dcPrices = new Dictionary<uint, RollPrice> { [1] = At(1000), [2] = new(null, fetched), [5] = At(5000), [6] = At(6000) };
var homePrices = new Dictionary<uint, RollPrice> { [1] = At(2000), [5] = At(7000) };
var m1 = new MissingRolls([Made(1), Made(2), Made(3, false), Made(4), Made(5), Made(6)], r => r.ItemId == 6, id => id == 5, id => id == 2,
    dcPrices.GetValueOrDefault, homePrices.GetValueOrDefault);
Check(m1.Rolls.Select(r => r.State).SequenceEqual(new[] { RollState.ForSale, RollState.NoListings, RollState.NotSellable, RollState.NoPriceYet, RollState.Held })
      && m1.Rolls[1].CanCraft, $"states: {string.Join(", ", m1.Rolls.Select(r => $"{r.Roll.Song} {r.State}"))}");
Check(m1.DataCenterTotal == new BuyTotal(1, 1000, 50) && m1.HomeTotal == new BuyTotal(1, 2000, 100),
      $"totals leave out held, unsellable and unlisted rolls: {m1.DataCenterTotal}, {m1.HomeTotal}");

if (args.Contains("--prices"))
{
    using var market = new Market();
    var ids = index.AllRolls.Where(r => r.Sellable).Select(r => r.ItemId).ToList();
    market.Refresh(["Aether", "Siren"], ids);
    while (market.Running)
        System.Threading.Thread.Sleep(100);
    var m2 = new MissingRolls(index.AllRolls, _ => false, _ => false, _ => false, id => market.Get("Aether", id), id => market.Get("Siren", id));
    Check(market.Problem == "" && m2.Rolls.All(r => r.State != RollState.NoPriceYet) && market.OldestFetch(["Aether", "Siren"], ids) != null, $"live prices for all {ids.Count} rolls {market.Problem}");
    Check(m2.Rolls.All(r => r.Home?.Cheapest == null || r.Cheapest?.Cheapest?.Price <= r.Home.Cheapest.Price), "Siren is never cheaper than Aether's cheapest");
    Console.WriteLine($"  Aether {m2.DataCenterTotal}, Siren {m2.HomeTotal}; {string.Join(", ", m2.Rolls.GroupBy(r => r.State).Select(g => $"{g.Count()} {g.Key}"))}");
    foreach (var r in m2.Rolls.Where(r => r.State == RollState.ForSale).OrderByDescending(r => r.Cheapest!.Cheapest!.Price).Take(3))
        Console.WriteLine($"  {r.Roll.Song}: {r.Cheapest!.Cheapest}");
}

// Allagan Tools craft lists, against a stand-in that numbers repeated names and drops unknown items like the real one.
const string listName = "Music Mammet: every roll";
var at = new FakeAllagan();
at.Add("Music Mammet: every rollX", new() { [1] = 1 });
var s1 = AllaganLists.Send(at, p6.Unlearned, listName);
Check(s1.Ok && at.All.Count == 2 && at.All.Values.Last().Items.Count == allRolls.Count && at.All.Values.Last().Items.Values.All(n => n == 1), s1.Message);
var s2 = AllaganLists.Send(at, p6.Unlearned, listName);
Check(s2.Ok && at.All.Count == 2, $"second click makes no copy: {s2.Message}");
at.All.Values.Last().Items[hr[0].ItemId] = 0; // crafted since
var s3 = AllaganLists.Send(at, p7.Unlearned, listName);
Check(s3.Ok && at.All.Count == 2, $"still the same list after crafting one: {s3.Message}");
var s4 = AllaganLists.Send(at, p7.Unlearned.Skip(1), listName);
Check(s4.Ok && at.All.Values.Last() is { Name: listName + " 2" } && AllaganLists.Send(at, p7.Unlearned.Skip(1), listName).Ok && at.All.Count == 3, $"a roll learned another way: {s4.Message}");
Check(AllaganLists.Send(at, [], listName).Ok && at.All.Count == 3, "nothing to craft makes no list");
var s5 = AllaganLists.Send(new FakeAllagan { Unknown = hr[0].ItemId }, p6.Unlearned, listName);
var s6 = AllaganLists.Send(new FakeAllagan { Up = false }, p6.Unlearned, listName);
var s7 = AllaganLists.Send(new FakeAllagan { Loaded = false }, p6.Unlearned, listName);
Check(!s5.Ok && !s6.Ok && !s7.Ok, $"problems are reported: {s5.Message} | {s6.Message} | {s7.Message}");

// Who sells rolls for gil, and the route. The map coordinate formula is a stand-in for Dalamud's.
var clock = System.Diagnostics.Stopwatch.StartNew();
var vendors = RollVendors.Build(gd.Excel, index.AllRolls, p => gd.FileExists(p) ? gd.GetFile<Lumina.Data.Files.LgbFile>(p) : null,
    (w, scale, offset) => 0.02f * offset + 2048f / scale + 0.02f * w + 1f);
Console.WriteLine($"  {vendors.Count} vendors in {clock.ElapsedMilliseconds} ms");
foreach (var v in vendors)
    Console.WriteLine($"  {v.Name}, {v.Place} [{v.Region}] ({v.X:0.0}, {v.Y:0.0}): {v.Rolls.Count} rolls{(v.Seasonal ? $", {v.Event} [{string.Join(",", v.Festivals)}]" : "")}");
var priced = index.AllRolls.Where(r => r.VendorPrice > 0).ToList();
Check(priced.All(r => vendors.Any(v => v.Rolls.Contains(r.ItemId))) && vendors.All(v => v.Map != 0), $"each of the {priced.Count} rolls sold for gil has a vendor, and every vendor a place");
Check(vendors.Where(v => v.Name is "Syznthota" or "Roarich" or "Frine" or "Housing merchant").All(v => !v.Seasonal)
      && vendors.Where(v => v.Name is "Rising vendor" or "Starlight supplier" or "House Valentione maid").All(v => v.Seasonal && v.Festivals.Count > 0 && v.Event != "a seasonal event"), "event vendors are told apart");
var r1 = new VendorRoute(vendors, index.AllRolls, _ => false);
foreach (var s in r1.Stops)
    Console.WriteLine($"  {s.Vendor.Name}, {s.Vendor.Place}: {s.Buy.Count} rolls, {s.Gil} gil; also {string.Join(", ", s.Elsewhere.Select(v => v.Place))}");
Check(r1.Stops.SelectMany(s => s.Buy).Select(r => r.ItemId).Concat(r1.EventOnly.Select(e => e.Roll.ItemId)).Order().SequenceEqual(priced.Select(r => r.ItemId).Order())
      && r1.Gil == priced.Except(r1.EventOnly.Select(e => e.Roll)).Sum(r => (long)r.VendorPrice), $"every roll is on the route once: {r1.Rolls} rolls, {r1.Gil} gil; event only: {string.Join(", ", r1.EventOnly.Select(e => $"{e.Roll.Song} ({e.Vendor.Event})"))}");
Check(r1.Stops.All(s => !s.Vendor.Seasonal), "no absent event vendor is a stop");
var kiss = r1.EventOnly.Single(e => e.Roll.Song == "The Kiss");
var r2 = new VendorRoute(vendors, index.AllRolls, f => kiss.Vendor.Festivals.Contains(f));
Check(r2.Stops.Any(s => s.Vendor.Seasonal && s.Buy.Contains(kiss.Roll)) && r2.EventOnly.Count == r1.EventOnly.Count - 1, "its event brings a vendor onto the route");
Check(new VendorRoute(vendors, [], _ => true) is { Rolls: 0, Gil: 0, Stops.Count: 0 }, "nothing missing, no stops");

// Settings from before the rename (made-up retainers).
var oldNames = new Dictionary<ulong, string>();
OldSettings.Read("""
    {"$type":"FadedCopyCheck.Configuration, FadedCopyCheck","Version":1,"ShowCraft":false,"TooltipArray":31,
     "RetainerNames":{"$type":"System.Collections.Generic.Dictionary`2[[System.UInt64],[System.String]]","123":"Alpha","456":"Beta-two"}}
    """, out var oldShow, out var oldArray, oldNames);
Check(oldShow == false && oldArray == 31 && oldNames.Count == 2 && oldNames[456] == "Beta-two", "Faded Copy Check settings are read");
OldSettings.Read("{}", out oldShow, out oldArray, oldNames);
Check(oldShow == null && oldArray == null, "an empty settings file changes nothing");

Console.WriteLine();
foreach (var (id, rolls) in index.ByCopy.Where(kv => kv.Value.Count > 1 || kv.Value[0].CopiesNeeded > 1).OrderBy(kv => kv.Key))
    Console.WriteLine($"  {items.GetRow(id).Name.ExtractText()}: {string.Join(" | ", rolls.Select(r => $"{r.Song} [orch {r.OrchestrionId}, {r.CopiesNeeded} copies]"))}");
Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
return failures == 0 ? 0 : 1;

sealed class FakeAllagan : IAllaganCraftLists
{
    public bool Up = true, Loaded = true;
    public uint Unknown;
    public readonly Dictionary<string, (string Name, Dictionary<uint, uint> Items)> All = new();
    public bool Ready() => Loaded ? Up : throw new InvalidOperationException("not registered");
    public Dictionary<string, string> Lists() => All.ToDictionary(kv => kv.Key, kv => kv.Value.Name);
    public Dictionary<uint, uint> Items(string key) => new(All[key].Items);
    public string Add(string name, Dictionary<uint, uint> items)
    {
        var (fixedName, n) = (name, 1);
        while (All.Values.Any(l => l.Name == fixedName))
            fixedName = $"{name} {++n}";
        var key = Guid.NewGuid().ToString("N");
        All[key] = (fixedName, items.Where(i => i.Key != Unknown).ToDictionary());
        return key;
    }
}
