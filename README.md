# Music Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

Dalamud plugin that adds a line to every **faded copy** tooltip saying whether you've already learned the
orchestrion roll it makes:

```
Orchestrion roll: Already Learned        (green)
Orchestrion roll: Not Learned            (red)
```

Some copies can be crafted into more than one roll (e.g. *Faded Copy of the Jade Stoa* makes *Amatsu Kaze* or
*Answer on High*; *Thunderer* also goes into the 3-copy *Answers* recipe). Those list every roll:

```
Orchestrion rolls this can make:
  Amatsu Kaze: Already Learned
  Answer on High: Not Learned
```

Below that it shows the recipe and where your materials are (turn off with the checkbox at the top of the window):

```
Craft: ALC 60 (2 stars) - needs Master Alchemist IV        (book/level warnings only when you're short)
  Blank Grade 3 Orchestrion Roll: 1 in bags, 4 on a retainer
  Enchanted Aurum Regis Ink: none - buy from a vendor (3,654 gil)
```

Missing materials say how to get them: a gil vendor and price if any NPC sells it (Mythrite, Hardsilver, Aurum Regis
and Palladium inks), otherwise the crafter and level that makes it (blank rolls are CRP) or the market board. Copies
whose rolls use different recipes print a block per recipe; the 3-copy *Answers* recipe lists the other two copies.

**Counts** come from Allagan Tools (InventoryTools) when it's installed: bags, saddlebags and every retainer it has
seen. Retainer names are remembered from the last time you used a summoning bell with this plugin on. Without
Allagan Tools only your bags (and the saddlebag once opened) are counted. Items a retainer has listed on the market
board aren't counted.

**Shopping list** (`/musicmammet`, first tab): counts every faded copy you hold across bags, saddlebags and retainers,
works out which unlearned rolls they make, and totals what that takes: "N rolls to craft: you need X blank orchestrion
rolls and Y inks", then a table of each blank roll grade and ink with need / have / short and where to get the rest.
Below that: the rolls to craft (recipe level, missing master book), multi-copy rolls still waiting on copies, the
copies held toward those (keep them), and spare copies (every roll they make is learned or already planned; sellable). Each copy is used once: one-copy rolls
first, then 3-copy *Answers*/*Eternal Wind* from what's left; a copy that makes two unlearned rolls (e.g. Jade Stoa)
plans the first alphabetically, and a second copy plans the other. Crystals aren't counted anywhere.

The list is counted when the window opens; press **Rescan** after moving items. It clears on logout, so it never shows
another character's copies.

**Rolls to buy** (second tab): every orchestrion roll in the game you haven't learned, not only the ones faded copies make,
with its market board price and what buying them all costs. "Cheapest" is the cheapest listing on your data center and the
world it's on; "Your world" is the price on your own world. Each has its own total, with the market's tax beside it. Pick
the data center and world at the top (Aether and Siren to start with). Click a column to sort by it.

- A roll that can't be sold on the market board, or that nobody is selling, says so and isn't in the total.
- A roll you already hold says where it is and isn't in the total: use it instead of buying another.
- The note also says when a faded copy you hold makes the roll, or when an NPC sells it for gil. Those stay in the total if they're for sale.
- Prices come from [Universalis](https://universalis.app), which players' uploads keep up to date. Hover a price for when it was last
  seen; a **?** marks one last seen over 3 days ago. They're fetched only while this tab or Roll vendors is open, at most once an hour
  unless you press **Update prices**. Only item numbers and the data center or world name are sent.

**Roll vendors** (third tab): the NPCs to visit for the unlearned rolls that are sold for gil. Each stop has the vendor's place and map
coordinates, a **Show on map** button, the rolls to buy there and what they cost, with the total at the top. Stops in the same region are together.

- Each roll is on one stop only, and the plugin picks as few stops as it can. When another vendor sells all of a stop's rolls, it's named under
  "Same rolls at", so you can go to the one that suits you (any housing ward or apartment lobby, for example).
- Rolls you already hold are left out. Press **Rescan** after buying some.
- Vendors who are only there for a seasonal event are listed at the bottom, outside the total, unless the event is on.
- A note says when a roll costs less on the market board of your data center (picked on the Rolls to buy tab), tax included.
- It doesn't check whether you've unlocked the place yet.

**Inks for every roll** (fourth tab): each ink and blank roll for every roll from a faded copy you haven't learned, whether or
not you hold the copy. "Copies held" is what the first tab plans, "Every roll" is the whole collection, and "Short" is
"Every roll" minus what you have. Hover a name for the songs that take it.

**Make Allagan Tools list** (button on the Shopping list and Inks for every roll tabs): makes a craft list in Allagan Tools with
one of each roll: the ones your copies can make now, or every roll from a faded copy you haven't learned. Rolls you
already hold are left out. Allagan Tools works out the copies, blank rolls, inks and their materials, and counts your bags and
retainers as you gather. Find it in Allagan Tools' Crafts window. Clicking again makes no copy while the same rolls are left. If they've
changed another way (you bought one, say), it makes a new list with a number after the name; delete the old one there.

`/musicmammet` (or the old `/fadedcopy`, or the plugin's Open / Settings buttons) opens the window; the last tab lists every faded copy and roll with its status;
`/musicmammet inv` prints the status of the copies in your inventory and saddlebags to chat.

## How it works

- **Copy → roll mapping** (`RollIndex.cs`) comes from the game's recipes, not item names:
  a roll recipe is one whose result has the orchestrion-unlock item action (25183); the faded copy
  is the ingredient in the same UI category that isn't a roll and isn't shared by lots of recipes (the blank rolls).
  The roll's `Item.AdditionalData` is its Orchestrion row.
- **Learned?** `PlayerState.IsOrchestrionRollUnlocked(orchestrionId)` — the same flag the game uses for
  "Already acquired" on the roll itself.
- **Recipe and materials** (`RollIndex.cs`, `Stock.cs`): recipe level, stars and master book from the Recipe sheet;
  vendor price when a GilShopItem sells it; counts via Allagan Tools IPC `GetItemCountsByCharacter` (categories
  1 bags, 2+3 saddlebags, 4 retainer bags) and `GetCharactersOwnedByActive` for which ids are your retainers.
- **Rolls to buy** (`MissingRolls.cs`, `Market.cs`): a roll is any item with the orchestrion-unlock action, and can be sold when it has
  a market board category. A listing can't be split, so the cheapest one is the lowest price for the whole listing.
- **Roll vendors** (`RollVendors.cs`): who sells what comes from the GilShopItem sheet and the shops each NPC opens. Where they stand comes from the
  zones' layout files (`planevent.lgb`), which also say which NPCs are only there for an event.
- **Tooltip** (`Tooltip.cs`): `PreRequestedUpdate` on the `ItemDetail` addon appends to the description field.
  The string array and field numbers aren't hard-coded: the first time a faded copy is hovered, the plugin searches the
  string arrays for that item's name and description, logs where it found them, and shows them at the top of the **All faded copies** tab.

## For other plugins

[Leve Mammet](https://github.com/RancourousIvory/LeveMammet) (0.1.0.12 or later) asks Music Mammet what your rolls need and keeps those inks, and the
materials to craft them, out of its leves. Any plugin can ask over Dalamud IPC:

| Call | Answer |
|---|---|
| `MusicMammet.ApiVersion` | `int`, 1 |
| `MusicMammet.NeededForHeldCopies` | `Dictionary<uint, int>`: item id and amount for the rolls the copies you hold can make |
| `MusicMammet.NeededForEveryRoll` | The same for every roll from a faded copy you haven't learned |

Amounts are what the recipes take, before subtracting what you hold. Both answer null until your copies are counted, a few
seconds after the first question; ask again later. They're counted again once a minute while some plugin keeps asking.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/MusicMammet/issues/new) and say which one you play in.

## Install

Music Mammet isn't in the official Dalamud plugin list. Add the [Mammet Plugins](https://github.com/RancourousIvory/MammetPlugins) custom repository instead; it covers all my plugins, so skip to step 3 if you already have it:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/MammetPlugins/main/repo.json
   ```
3. Type `/xlplugins`, search for **Music Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

**Coming from Faded Copy Check?** Music Mammet is the same plugin under a new name, but Dalamud sees it as a new one, so it doesn't update by itself. Uninstall Faded Copy Check, then install Music Mammet. Your settings and remembered retainer names come over the first time it starts, unless you deleted Faded Copy Check's settings.

## Building from source

1. Build: `dotnet build -c Release` in the inner `MusicMammet` folder (needs the .NET 10 SDK and XIVLauncher installed).
2. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
   the full path to `MusicMammet\bin\Release\MusicMammet.dll` in your clone → Save.
3. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Music Mammet**.

After a rebuild, disable and re-enable the plugin (or turn on auto-reload in the dev plugin list).

## Releasing

First add a `## <version>` section to [CHANGELOG.md](CHANGELOG.md) saying what changed for players. They see it in Dalamud's plugin installer, and a release without one fails.

Push a version tag such as `v0.9.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`. [Mammet Plugins](https://github.com/RancourousIvory/MammetPlugins) picks that file up within the hour.

## Testing

`dotnet run` in `tests\RollHarness` builds the index from the installed game data and checks it: exactly the 75
"Faded Copy of" items are found, every one maps to a roll with an Orchestrion id, Revenge of the Horde → its own roll,
Jade Stoa → two rolls, Horde's recipe (ALC 60, Master Alchemist IV, Blank Grade 3, vendor Aurum Regis ink), Answers
takes three copies, every recipe has one blank roll and one ink, every song has one roll, every roll sold for gil has a
vendor with a place and is on the route once, and the prices and totals are right on made-up listings. `dotnet run -- --prices` also fetches real prices from Universalis.

## License

Music Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
