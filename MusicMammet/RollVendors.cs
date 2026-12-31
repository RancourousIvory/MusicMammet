using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace MusicMammet;

/// <summary>An NPC who sells orchestrion rolls for gil, and where they stand.</summary>
/// <param name="Region">The region the place is in, e.g. "La Noscea" for Limsa Lominsa.</param>
/// <param name="Map">0 when the game's files don't place the NPC.</param>
/// <param name="X">Map coordinate.</param>
/// <param name="Festivals">The seasonal events the NPC is there for (Festival rows); empty when always there.</param>
/// <param name="Event">What the event is called, or empty when the NPC is always there.</param>
/// <param name="Indoors">Inside an apartment building or another room you have to enter.</param>
public sealed record Vendor(string Name, string Place, string Region, uint Territory, uint Map, float X, float Y,
    IReadOnlyList<ushort> Festivals, string Event, bool Indoors, IReadOnlySet<uint> Rolls)
{
    public bool Seasonal => Event.Length > 0;
}

/// <summary>
/// Every NPC who sells an orchestrion roll for gil. Who sells what comes from the shop sheets; where they stand comes from
/// the zones' layout files, since the Level sheet leaves out some NPCs and doesn't say who is only there for an event.
/// Reading those takes a moment (about 600 files), so build this in the background.
/// </summary>
public static class RollVendors
{
    private const byte LevelNpc = 8;
    private const uint ApartmentUse = 14, IndoorUse = 15;

    private sealed record Spot(uint Territory, float X, float Z, ushort Festival, string Layer);

    /// <param name="layout">Reads a layout file, or null when it doesn't exist.</param>
    /// <param name="mapCoord">World position, map scale and map offset → map coordinate.</param>
    public static List<Vendor> Build(ExcelModule excel, IReadOnlyList<SongRoll> rolls, Func<string, LgbFile?> layout, Func<float, uint, int, float> mapCoord)
    {
        var sold = rolls.Where(r => r.VendorPrice > 0).Select(r => r.ItemId).ToHashSet();
        var shops = new Dictionary<uint, HashSet<uint>>();
        foreach (var shop in excel.GetSubrowSheet<GilShopItem>())
        {
            var items = shop.Select(e => e.Item.RowId).Where(sold.Contains).ToHashSet();
            if (items.Count > 0)
                shops[shop.RowId] = items;
        }
        var npcs = RollIndex.NpcShops(excel)
            .Select(kv => (Npc: kv.Key, Shops: kv.Value.Where(shops.ContainsKey).ToList()))
            .Where(n => n.Shops.Count > 0).ToDictionary(n => n.Npc, n => n.Shops);

        var spots = FindSpots(excel, npcs.Keys.ToHashSet(), layout);
        // An event's shop can also be opened inside the event's own instance, where the layout doesn't name the event.
        var events = new Dictionary<uint, Spot>();
        foreach (var (npc, list) in spots)
            if (list.All(s => s.Festival != 0))
                foreach (var shop in npcs[npc])
                    events.TryAdd(shop, list[0]);

        var names = excel.GetSheet<ENpcResident>();
        var territories = excel.GetSheet<TerritoryType>();
        var vendors = new List<Vendor>();
        foreach (var (npc, open) in npcs)
        {
            var name = names.TryGetRow(npc, out var n) ? n.Singular.ExtractText() : "";
            if (name.Length == 0)
                continue;
            name = char.ToUpperInvariant(name[0]) + name[1..];
            var items = open.SelectMany(s => shops[s]).ToHashSet();
            var festivals = spots.GetValueOrDefault(npc, []).Select(s => s.Festival).Where(f => f != 0).Distinct().ToList();
            var eventSpot = open.Where(events.ContainsKey).Select(s => events[s]).FirstOrDefault();
            var eventName = eventSpot == null ? "" : EventName(eventSpot.Layer);
            if (eventSpot == null)
                festivals.Clear();
            else if (festivals.Count == 0)
                festivals.Add(eventSpot.Festival);
            if (!spots.TryGetValue(npc, out var at))
            {
                vendors.Add(new Vendor(name, "", "", 0, 0, 0, 0, festivals, eventName, false, items));
                continue;
            }
            // Housing wards repeat the NPC in the subdivision, far from the middle of the map: name the main one.
            var spot = at.OrderBy(s => Math.Abs(s.X) + Math.Abs(s.Z)).First();
            var t = territories.GetRow(spot.Territory);
            var map = t.Map.Value;
            vendors.Add(new Vendor(name, t.PlaceName.Value.Name.ExtractText(), t.PlaceNameRegion.Value.Name.ExtractText(), spot.Territory, map.RowId,
                mapCoord(spot.X, map.SizeFactor, map.OffsetX), mapCoord(spot.Z, map.SizeFactor, map.OffsetY), festivals, eventName,
                t.TerritoryIntendedUse.RowId is ApartmentUse or IndoorUse, items));
        }
        // The same NPC has several ids when the story changes them.
        return vendors.GroupBy(v => (v.Name, v.Place, v.Event))
            .Select(g => g.First() with { Rolls = g.SelectMany(v => v.Rolls).ToHashSet(), Festivals = g.SelectMany(v => v.Festivals).Distinct().ToList() })
            .OrderBy(v => v.Territory).ThenBy(v => v.Name, StringComparer.Ordinal).ToList();
    }

    private static Dictionary<uint, List<Spot>> FindSpots(ExcelModule excel, HashSet<uint> npcs, Func<string, LgbFile?> layout)
    {
        var spots = new Dictionary<uint, List<Spot>>();
        void Add(uint npc, Spot spot)
        {
            if (!spots.TryGetValue(npc, out var list))
                spots[npc] = list = new List<Spot>();
            list.Add(spot);
        }
        // Duties and story copies of a zone share its layout; the zone itself is the one its map points back to.
        var zones = excel.GetSheet<TerritoryType>()
            .Where(t => t.Map.RowId != 0 && t.Map.IsValid && t.Map.Value.TerritoryType.RowId == t.RowId)
            .Select(t => (t.RowId, Bg: t.Bg.ExtractText())).Where(t => t.Bg.Contains("/level/"))
            .GroupBy(t => t.Bg).Select(g => g.MinBy(t => t.RowId)).ToList();
        foreach (var (territory, bg) in zones)
        {
            if (layout("bg/" + bg[..(bg.IndexOf("/level/", StringComparison.Ordinal) + 7)] + "planevent.lgb") is not { } file)
                continue;
            foreach (var layer in file.Layers)
                foreach (var o in layer.InstanceObjects)
                    if (o.AssetType == LayerEntryType.EventNPC && o.Object is LayerCommon.ENPCInstanceObject npc && npcs.Contains(npc.ParentData.ParentData.BaseId))
                        Add(npc.ParentData.ParentData.BaseId, new Spot(territory, o.Transform.Translation.X, o.Transform.Translation.Z, layer.FestivalID, layer.Name));
        }
        // An NPC placed by the Level sheet only.
        var found = spots.Keys.ToHashSet();
        foreach (var l in excel.GetSheet<Level>())
            if (l.Type == LevelNpc && npcs.Contains(l.Object.RowId) && !found.Contains(l.Object.RowId) && l.Territory.IsValid && l.Territory.Value.Map.IsValid)
                Add(l.Object.RowId, new Spot(l.Territory.RowId, l.X, l.Z, 0, ""));
        return spots;
    }

    /// <summary>"QST_NewYear2017_Fst001" → "Heavensturn 2017". The game's own event names aren't in its sheets.</summary>
    public static string EventName(string layer)
    {
        var m = Regex.Match(layer, @"^QST_([A-Za-z]+)(\d{4})");
        var name = m.Groups[1].Value switch
        {
            "NewYear" => "Heavensturn",
            "Valentine" => "Valentione's Day",
            "PrincessDay" => "Little Ladies' Day",
            "Anniversary" => "The Rising",
            "Xms" => "Starlight Celebration",
            _ => "",
        };
        return name.Length > 0 ? $"{name} {m.Groups[2].Value}" : "a seasonal event";
    }
}

/// <summary>One vendor to visit.</summary>
/// <param name="Buy">The rolls to buy there: each missing roll is on one stop only.</param>
/// <param name="Elsewhere">Other vendors who sell every one of those rolls.</param>
public sealed record VendorStop(Vendor Vendor, IReadOnlyList<SongRoll> Buy, IReadOnlyList<Vendor> Elsewhere)
{
    public long Gil => Buy.Sum(r => (long)r.VendorPrice);
}

/// <summary>
/// The vendors to visit for the rolls you're missing, in as few stops as it can find: the vendor with the most missing
/// rolls first, then the one with the most of what's left. Between equals it takes one in a region already on the route,
/// then one outdoors. Event vendors only count while they're there.
/// </summary>
public sealed class VendorRoute
{
    /// <summary>Grouped by region.</summary>
    public IReadOnlyList<VendorStop> Stops { get; }
    /// <summary>Missing rolls that only an absent event vendor sells.</summary>
    public IReadOnlyList<(SongRoll Roll, Vendor Vendor)> EventOnly { get; }
    public int Rolls => Stops.Sum(s => s.Buy.Count);
    public long Gil => Stops.Sum(s => s.Gil);

    public VendorRoute(IReadOnlyList<Vendor> vendors, IEnumerable<SongRoll> missing, Func<ushort, bool> eventOn)
    {
        var left = missing.Where(r => r.VendorPrice > 0).ToDictionary(r => r.ItemId);
        var here = vendors.Where(v => !v.Seasonal || v.Festivals.Any(eventOn)).ToList();
        var stops = new List<VendorStop>();
        while (true)
        {
            var next = here.Select(v => (Vendor: v, Count: v.Rolls.Count(left.ContainsKey))).Where(v => v.Count > 0)
                .OrderByDescending(v => v.Count)
                .ThenByDescending(v => stops.Any(s => s.Vendor.Region == v.Vendor.Region))
                .ThenBy(v => v.Vendor.Map == 0).ThenBy(v => v.Vendor.Indoors).ThenBy(v => v.Vendor.Territory)
                .Select(v => v.Vendor).FirstOrDefault();
            if (next == null)
                break;
            var buy = next.Rolls.Where(left.ContainsKey).Select(id => left[id]).OrderBy(r => r.Song, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var r in buy)
                left.Remove(r.ItemId);
            stops.Add(new VendorStop(next, buy, here.Where(v => v != next && buy.All(r => v.Rolls.Contains(r.ItemId))).ToList()));
        }
        Stops = stops.OrderBy(s => stops.FindIndex(x => x.Vendor.Region == s.Vendor.Region)).ThenBy(s => s.Vendor.Territory).ToList();
        EventOnly = left.Values.Select(r => (r, Vendor: vendors.FirstOrDefault(v => v.Seasonal && v.Rolls.Contains(r.ItemId))))
            .Where(x => x.Vendor != null).Select(x => (x.r, x.Vendor!)).OrderBy(x => x.r.Song, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
