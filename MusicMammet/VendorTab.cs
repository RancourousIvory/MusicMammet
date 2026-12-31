using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using RancourousIvory.Theme;

namespace MusicMammet;

/// <summary>The "Roll vendors" tab: which NPCs to visit for the rolls you're missing, and what to buy from each.</summary>
public sealed class VendorTab(Plugin plugin, Market market, HeldRolls heldRolls)
{
    private Task<List<Vendor>>? loading;
    private VendorRoute? route;
    private DateTime routeAt;
    private int heldVersion = -1;

    /// <summary>The vendors, or null while they're being looked up (which this starts).</summary>
    public IReadOnlyList<Vendor>? Vendors
    {
        get
        {
            loading ??= Task.Run(plugin.FindVendors);
            return loading.IsCompletedSuccessfully ? loading.Result : null;
        }
    }

    public void Reset() => route = null;

    public void Draw()
    {
        heldRolls.Update();
        if (Vendors is not { } vendors)
        {
            if (loading!.IsFaulted)
                ImGui.TextColored(MammetTheme.Bad, "Couldn't read where the vendors are from the game's files. See /xllog.");
            else
                ImGui.TextColored(MammetTheme.Muted, "Looking up the vendors...");
            return;
        }
        if (heldRolls.Held is not { } held)
        {
            ImGui.TextColored(MammetTheme.Muted, $"Checking which rolls you already hold ({heldRolls.Left} left)...");
            return;
        }
        // Once a second, so a roll you just bought or learned drops out.
        var now = DateTime.UtcNow;
        if (route == null || heldVersion != heldRolls.Version || now - routeAt > TimeSpan.FromSeconds(1))
        {
            heldVersion = heldRolls.Version;
            routeAt = now;
            var missing = plugin.Index.AllRolls.Where(r => r.VendorPrice > 0 && !Plugin.IsLearned(r.OrchestrionId) && !held.ContainsKey(r.ItemId)).ToList();
            route = new VendorRoute(vendors, missing, Plugin.EventOn);
            market.Refresh([plugin.Config.DataCenter], missing.Where(r => r.Sellable).Select(r => r.ItemId).ToList());
        }

        ImGui.Spacing();
        if (route.Stops.Count == 0)
            ImGui.TextColored(MammetTheme.Good, "You have every roll that NPCs sell for gil right now.");
        else
        {
            ImGui.TextUnformatted($"{route.Rolls} roll{S(route.Rolls)} from {route.Stops.Count} vendor{S(route.Stops.Count)}:");
            ImGui.SameLine();
            ImGui.TextColored(MammetTheme.Accent, $"{Gil(route.Gil)} gil");
            ImGui.TextColored(MammetTheme.Muted, "Each roll is listed once. Press Rescan after buying some.");
        }
        if (!ImGui.BeginChild("vendors"))
        {
            ImGui.EndChild();
            return;
        }
        for (var i = 0; i < route.Stops.Count; i++)
            DrawStop(route.Stops[i], i);
        DrawEvents(route);
        ImGui.EndChild();
    }

    private void DrawStop(VendorStop stop, int index)
    {
        var v = stop.Vendor;
        ImGui.PushID(index);
        ImGui.Spacing();
        MammetTheme.Heading($"{v.Name}, {(v.Map == 0 ? "place unknown" : $"{v.Place} ({Coord(v.X)}, {Coord(v.Y)})")}");
        if (v.Map != 0)
        {
            if (ImGui.Button("Show on map"))
                Plugin.ShowOnMap(v);
            ImGui.SameLine();
        }
        ImGui.TextUnformatted($"{stop.Buy.Count} roll{S(stop.Buy.Count)}, {Gil(stop.Gil)} gil");
        if (v.Seasonal)
        {
            ImGui.SameLine();
            ImGui.TextColored(MammetTheme.Warn, $"Only here during {v.Event}");
        }
        if (stop.Elsewhere.Count > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, MammetTheme.Muted);
            ImGui.TextWrapped("Same rolls at: " + string.Join("; ", stop.Elsewhere.Select(e => $"{e.Name}, {(e.Map == 0 ? "place unknown" : e.Place)}")));
            ImGui.PopStyleColor();
        }
        if (ImGui.BeginTable("rolls", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Roll");
            ImGui.TableSetupColumn("Gil", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableSetupColumn("Note");
            foreach (var r in stop.Buy)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(r.Song);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Gil(r.VendorPrice));
                ImGui.TableNextColumn();
                if (r.Sellable && market.Get(plugin.Config.DataCenter, r.ItemId)?.Cheapest is { } l && l.Price + l.Tax < r.VendorPrice)
                    ImGui.TextColored(MammetTheme.Info, $"Market board: {Gil(l.Price + l.Tax)} on {l.World}");
            }
            ImGui.EndTable();
        }
        ImGui.PopID();
    }

    private static void DrawEvents(VendorRoute route)
    {
        if (route.EventOnly.Count == 0)
            return;
        ImGui.Spacing();
        MammetTheme.Heading($"Only sold during an event ({route.EventOnly.Count})");
        ImGui.PushStyleColor(ImGuiCol.Text, MammetTheme.Muted);
        ImGui.TextWrapped("These vendors aren't there now and may not come back. Not in the total.");
        ImGui.PopStyleColor();
        foreach (var (roll, v) in route.EventOnly)
            ImGui.TextUnformatted($"{roll.Song}: {v.Event}, {Gil(roll.VendorPrice)} gil");
    }

    private static string Coord(float c) => c.ToString("0.0", CultureInfo.InvariantCulture);
    private static string Gil(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    private static string S(int n) => n == 1 ? "" : "s";
}
