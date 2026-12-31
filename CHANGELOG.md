# Changelog

What changed in each version, newest first.

## 0.9.0.0

- New tab, "Roll vendors": which NPCs to visit for the rolls you're missing, where they stand (with a button to show them on the map), what to buy from each, and the total in gil.
- Each roll is listed once, in as few stops as possible. Other vendors with the same rolls are named too.
- Rolls you already hold are left out. A note says when a roll is cheaper on the market board.
- Rolls only sold during a seasonal event are listed separately and aren't in the total, unless that event is on. The note on "Rolls to buy" now says so too.

## 0.8.0.0

- New button, "Make Allagan Tools list": makes a craft list in Allagan Tools that tracks the faded copies, blank rolls, inks and materials you still need, counting your bags and retainers as you gather.
- On the "Inks for every roll" tab it covers every roll you haven't learned. On the "Shopping list" tab it covers only the rolls your copies can make now.
- Rolls you already hold are left out. This needs the Allagan Tools plugin.

## 0.7.0.0

- New tab, "Rolls to buy": every orchestrion roll you haven't learned, what it costs on the market board, and the total for buying them all.
- It shows the cheapest listing on your data center and the price on your own world. It starts on Aether and Siren; pick yours at the top of the tab.
- Rolls that can't be sold, or that nobody is selling, say so and aren't in the total. Rolls you already hold are marked so you don't buy them twice.
- Prices come from Universalis and are fetched only while the tab is open.

## 0.6.0.0

- New tab, "Inks for every roll": how many of each ink and blank roll you need for every roll you haven't learned, even without the faded copy. What the copies you hold take is shown next to it.
- Music Mammet now tells Leve Mammet which inks and blank rolls you need, so its leves don't use them up. This needs Leve Mammet 0.1.0.12 or later.

## 0.5.0.0

- Faded Copy Check is now called Music Mammet.
- Dalamud treats the new name as a new plugin. If you had Faded Copy Check, uninstall it so its tooltip lines don't show twice.
- Your settings and remembered retainer names come over the first time Music Mammet starts.
- New command: /musicmammet. /fadedcopy still works.
