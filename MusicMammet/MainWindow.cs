using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;
using RancourousIvory.Theme;

namespace MusicMammet;

/// <summary>/musicmammet window: a shopping list for the copies you hold, and every faded copy's learned status.</summary>
public sealed class MainWindow : ThemedWindow, IDisposable
{
    private static readonly Vector4 Green = MammetTheme.Good;
    private static readonly Vector4 Red = MammetTheme.Bad;
    private static readonly Vector4 Amber = MammetTheme.Warn;
    private static readonly Vector4 Grey = MammetTheme.Muted;

    private readonly Plugin plugin;
    private readonly (uint Id, string Name)[] copies;
    private readonly Dictionary<uint, string> copyNames;
    private readonly Market market = new();
    private readonly HeldRolls heldRolls;
    private readonly VendorTab vendors;
    private readonly MissingTab missing;
    private readonly AllaganCraftIpc allagan = new();
    /// <summary>What the last "Allagan Tools list" button did, by list name.</summary>
    private readonly Dictionary<string, AllaganLists.Result> listResults = new();
    private bool onlyNotLearned;
    private string filter = "";

    private Planner? plan;
    private DateTime scannedAt;
    private string scanSource = "";
    /// <summary>What the last scan found for each copy and material, so drawing never asks Allagan Tools.</summary>
    private readonly Dictionary<uint, Holding> holdings = new();
    /// <summary>When to scan after a login; null when no scan is due.</summary>
    private DateTime? scanAt;
    /// <summary>Bags, unlocks and Allagan Tools need a moment after login.</summary>
    private static readonly TimeSpan LoginWait = TimeSpan.FromSeconds(5);

    public MainWindow(Plugin plugin) : base("Music Mammet###MusicMammetMain")
    {
        this.plugin = plugin;
        heldRolls = new HeldRolls(plugin);
        vendors = new VendorTab(plugin, market, heldRolls);
        missing = new MissingTab(plugin, market, heldRolls, vendors);
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        copies = plugin.Index.ByCopy.Keys.Select(id => (id, items.GetRow(id).Name.ExtractText())).OrderBy(c => c.Item2).ToArray();
        copyNames = copies.ToDictionary(c => c.Id, c => c.Name);
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(520, 320), MaximumSize = new Vector2(1600, 1600) };
        Size = new Vector2(700, 600);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public void Dispose() => market.Dispose();

    public override void OnOpen()
    {
        if (scanAt == null)
            Scan();
    }

    /// <summary>Drops the old character's plan: its spare copies mustn't be read as the next character's.</summary>
    public void OnLogout()
    {
        plan = null;
        holdings.Clear();
        heldRolls.Reset();
        missing.Reset();
        vendors.Reset();
        listResults.Clear();
        scanAt = null;
    }

    public void OnLogin() => scanAt = DateTime.UtcNow + LoginWait;

    /// <summary>Counts every faded copy and material once (Allagan Tools when present) and plans the crafts.</summary>
    private void Scan()
    {
        scanAt = null;
        holdings.Clear();
        if (!Plugin.ClientState.IsLoggedIn)
        {
            plan = null;
            return;
        }
        plugin.Stock.Clear();
        heldRolls.Recount();
        plan = new Planner(plugin.Index, id => (holdings[id] = plugin.Stock.Get(id)).Total, Plugin.IsLearned);
        scannedAt = DateTime.Now;
        scanSource = plugin.Stock.Problem.Length > 0
            ? $"{plugin.Stock.Problem}: counted your bags and opened saddlebag only."
            : "Counts from Allagan Tools: bags, saddlebags and retainers.";
    }

    private string Where(uint id) => holdings.TryGetValue(id, out var h) ? Plugin.Where(h) : "";

    public override void Draw()
    {
        if (scanAt is { } due && DateTime.UtcNow >= due)
            Scan();

        var showCraft = plugin.Config.ShowCraft;
        if (ImGui.Checkbox("Show recipe and materials in the tooltip", ref showCraft))
        {
            plugin.Config.ShowCraft = showCraft;
            plugin.Config.Save();
        }

        if (!ImGui.BeginTabBar("tabs"))
            return;
        if (ImGui.BeginTabItem("Shopping list"))
        {
            DrawShopping();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Rolls to buy"))
        {
            if (DrawScan() && plan != null)
                missing.Draw(plan);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Roll vendors"))
        {
            if (DrawScan() && plan != null)
                vendors.Draw();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Inks for every roll"))
        {
            DrawEveryRoll();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("All faded copies"))
        {
            DrawAll();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    /// <summary>The Rescan button and what was counted; false when there's no plan to draw.</summary>
    private bool DrawScan()
    {
        if (ImGui.Button("Rescan"))
            Scan();
        ImGui.SameLine();
        if (plan == null)
        {
            ImGui.TextColored(Grey, scanAt == null ? "Log in to scan." : "Scanning in a few seconds.");
            return false;
        }
        ImGui.TextColored(Grey, $"{scanSource} ({scannedAt:t})");
        return true;
    }

    /// <summary>A button that makes an Allagan Tools craft list of these rolls, minus the ones you already hold.</summary>
    private void DrawListButton(string name, IEnumerable<Roll> rolls)
    {
        if (ImGui.Button("Make Allagan Tools list"))
        {
            var result = AllaganLists.Send(allagan, rolls.Where(r => plugin.Stock.Get(r.ItemId).Total == 0), name);
            Plugin.Log.Information($"Music Mammet: {result.Message}");
            listResults[name] = result;
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Makes a craft list of these rolls in Allagan Tools. It shows the copies, blank rolls, inks and\n" +
                             "materials you still need, and keeps count of your bags and retainers as you gather.\n" +
                             "Rolls you already hold are left out.");
        if (listResults.TryGetValue(name, out var last))
        {
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, last.Ok ? Green : Amber);
            ImGui.TextWrapped(last.Message);
            ImGui.PopStyleColor();
        }
    }

    /// <summary>Each ink and blank roll for every roll still to learn, next to what the copies you hold take now.</summary>
    private void DrawEveryRoll()
    {
        if (!DrawScan() || plan == null)
            return;
        var total = plugin.Index.ByCopy.Values.SelectMany(l => l).DistinctBy(r => r.ItemId).Count();
        ImGui.Spacing();
        if (plan.Unlearned.Count == 0)
        {
            ImGui.TextColored(Green, $"You've learned all {total} rolls that faded copies make.");
            return;
        }
        ImGui.TextWrapped($"You've learned {total - plan.Unlearned.Count} of the {total} rolls that faded copies make. This is what the other {plan.Unlearned.Count} take, " +
                          "including the ones you don't have a copy for yet. Crystals aren't counted. Hover a name for its rolls.");
        DrawListButton("Music Mammet: every roll", plan.Unlearned);
        DrawEveryRollTable("Ink", MaterialKind.Ink);
        DrawEveryRollTable("Blank roll", MaterialKind.BlankRoll);
        DrawEveryRollTable("Other", MaterialKind.Other);
    }

    private void DrawEveryRollTable(string title, MaterialKind kind)
    {
        if (plan == null || plan.EveryRoll.All(m => m.Material.Kind != kind))
            return;
        ImGui.Spacing();
        if (!ImGui.BeginTable($"every{kind}", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
            return;
        ImGui.TableSetupColumn(title);
        ImGui.TableSetupColumn("Copies held", ImGuiTableColumnFlags.WidthFixed, 80);
        ImGui.TableSetupColumn("Every roll", ImGuiTableColumnFlags.WidthFixed, 70);
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableSetupColumn("Short", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableSetupColumn("Where you have it / how to get it");
        ImGui.TableHeadersRow();
        foreach (var m in plan.EveryRoll)
        {
            if (m.Material.Kind != kind)
                continue;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(m.Material.Name);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(string.Join("\n", plan.Unlearned.Where(r => r.Craft.Materials.Any(x => x.ItemId == m.Material.ItemId))
                    .Select(r => r.Song).OrderBy(s => s, StringComparer.Ordinal)));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted((plan.Materials.FirstOrDefault(x => x.Material.ItemId == m.Material.ItemId)?.Need ?? 0).ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(m.Need.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(m.Have.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(m.ToBuy > 0 ? Red : Green, m.ToBuy.ToString());
            ImGui.TableNextColumn();
            var where = Where(m.Material.ItemId);
            if (m.ToBuy > 0)
                ImGui.TextWrapped(where.Length > 0 ? $"{where}; {Plugin.HowToGet(m.Material)}" : Plugin.HowToGet(m.Material));
            else
                ImGui.TextColored(Green, where);
        }
        ImGui.EndTable();
    }

    private void DrawShopping()
    {
        if (!DrawScan() || plan == null)
            return;

        if (plan.Held.Count == 0)
        {
            ImGui.TextUnformatted("You don't hold any faded copies.");
            return;
        }

        var blanks = plan.Materials.Where(m => m.Material.Kind == MaterialKind.BlankRoll).Sum(m => m.Need);
        var inks = plan.Materials.Where(m => m.Material.Kind == MaterialKind.Ink).Sum(m => m.Need);
        ImGui.Spacing();
        if (plan.Crafts.Count == 0)
            ImGui.TextUnformatted("None of your faded copies make a roll you haven't learned.");
        else
        {
            ImGui.TextUnformatted($"{plan.Crafts.Count} roll{S(plan.Crafts.Count)} to craft: you need {blanks} blank orchestrion roll{S(blanks)} and {inks} ink{S(inks)}.");
            var toBuy = plan.Materials.Sum(m => m.ToBuy);
            if (toBuy == 0)
                ImGui.TextColored(Green, "You already have everything (crystals not counted).");
            DrawListButton("Music Mammet: rolls from your copies", plan.Crafts.Select(c => c.Roll));
        }

        if (plan.Materials.Count > 0 && ImGui.BeginTable("mats", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
        {
            ImGui.TableSetupColumn("Material");
            ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, 45);
            ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 45);
            ImGui.TableSetupColumn("Short", ImGuiTableColumnFlags.WidthFixed, 45);
            ImGui.TableSetupColumn("Where you have it / how to get it");
            ImGui.TableHeadersRow();
            foreach (var m in plan.Materials)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(m.Material.Name);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(m.Need.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(m.Have.ToString());
                ImGui.TableNextColumn();
                ImGui.TextColored(m.ToBuy > 0 ? Red : Green, m.ToBuy.ToString());
                ImGui.TableNextColumn();
                var where = Where(m.Material.ItemId);
                if (m.ToBuy > 0)
                    ImGui.TextWrapped(where.Length > 0 ? $"{where}; {Plugin.HowToGet(m.Material)}" : Plugin.HowToGet(m.Material));
                else
                    ImGui.TextColored(Green, where);
            }
            ImGui.EndTable();
        }

        if (plan.Crafts.Count > 0 && ImGui.CollapsingHeader($"Rolls to craft ({plan.Crafts.Count})", ImGuiTreeNodeFlags.DefaultOpen))
        {
            if (ImGui.BeginTable("crafts", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
            {
                ImGui.TableSetupColumn("Roll");
                ImGui.TableSetupColumn("Recipe");
                ImGui.TableSetupColumn("Blank roll and ink");
                ImGui.TableHeadersRow();
                foreach (var c in plan.Crafts.OrderBy(c => c.Roll.Craft.Level).ThenBy(c => c.Roll.Song))
                {
                    var craft = c.Roll.Craft;
                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(c.Roll.Song);
                    if (c.CopiesUsed.Count > 1 && ImGui.IsItemHovered())
                        ImGui.SetTooltip(string.Join("\n", c.CopiesUsed.Select(id => copyNames[id])));
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted($"{craft.Job} {craft.Level}");
                    var lvl = Plugin.JobLevel(craft.JobId);
                    if (lvl >= 0 && lvl < craft.Level)
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Red, $"(you: {lvl})");
                    }
                    if (craft.BookId != 0 && !Plugin.BookLearned(craft.BookId))
                    {
                        ImGui.SameLine();
                        ImGui.TextColored(Red, $"needs {craft.Book}");
                    }
                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(string.Join(", ", craft.Materials
                        .Where(m => m.Kind is MaterialKind.BlankRoll or MaterialKind.Ink)
                        .Select(m => m.Name.Replace(" Orchestrion Roll", "").Replace("Enchanted ", ""))));
                }
                ImGui.EndTable();
            }
        }

        if (plan.Blocked.Count > 0 && ImGui.CollapsingHeader($"Waiting on more copies ({plan.Blocked.Count})"))
            foreach (var b in plan.Blocked)
                ImGui.TextColored(Amber, $"{b.Roll.Song}: still need {string.Join(", ", b.Missing.Select(id => copyNames[id]))}");

        if (plan.Kept.Count > 0 && ImGui.CollapsingHeader($"Keep for those rolls ({plan.Kept.Sum(s => s.Count)}): don't sell"))
            foreach (var (id, n) in plan.Kept.OrderBy(s => copyNames[s.CopyId]))
                ImGui.TextColored(Amber, $"{copyNames[id]} x{n}  ({Where(id)})");

        if (plan.Spare.Count > 0 && ImGui.CollapsingHeader($"Spare copies ({plan.Spare.Sum(s => s.Count)}): every roll they make is learned or already planned; safe to sell"))
            foreach (var (id, n) in plan.Spare.OrderBy(s => copyNames[s.CopyId]))
                ImGui.TextColored(Grey, $"{copyNames[id]} x{n}  ({Where(id)})");
    }

    private void DrawAll()
    {
        var tip = plugin.TooltipHook;
        if (tip.ArrayIndex >= 0)
            ImGui.TextColored(Grey, $"Tooltip: string array {tip.ArrayIndex}, name field {tip.NameField}, description field {tip.DescriptionField}");
        else
            ImGui.TextColored(Grey, tip.LastIssue);

        var loggedIn = Plugin.ClientState.IsLoggedIn;
        if (!loggedIn)
            ImGui.TextColored(Grey, "Log in to see which rolls you've learned.");

        ImGui.Checkbox("Only not learned", ref onlyNotLearned);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220);
        ImGui.InputTextWithHint("##filter", "Filter", ref filter, 64);

        if (!ImGui.BeginTable("copies", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Faded copy");
        ImGui.TableSetupColumn("Roll");
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableHeadersRow();
        foreach (var (id, name) in copies)
        {
            if (filter.Length > 0 && !name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var roll in plugin.Index.ByCopy[id])
            {
                var learned = loggedIn && Plugin.IsLearned(roll);
                if (onlyNotLearned && learned)
                    continue;
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(name);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(roll.CopiesNeeded > 1 ? $"{roll.Song} ({roll.CopiesNeeded}-copy recipe)" : roll.Song);
                ImGui.TableNextColumn();
                if (loggedIn)
                    ImGui.TextColored(learned ? Green : Red, learned ? Plugin.Learned : Plugin.NotLearned);
                else
                    ImGui.TextColored(Grey, "-");
            }
        }
        ImGui.EndTable();
    }

    private static string S(int n) => n == 1 ? "" : "s";
}
