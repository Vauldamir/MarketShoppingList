# Market Shopping List

A [Dalamud](https://dalamud.dev) plugin for FFXIV: paste or type a whole
shopping list of items — a gearset, a crafting list — and get the lowest
NQ/HQ price per item and the world to buy it on, across a single world, a
data center, or a whole region. Quantities like `Iron Ore x3` are understood
and priced across as many listings as it takes to fill them.

Market data comes from [Universalis](https://universalis.app), fetched only
when you press Search; nothing is polled in the background. Item names are
resolved against the game's own data sheets, so lookups are instant and
exact.

This is the in-game counterpart of the ffxiv-universalis-search web app —
same idea, usable in a browser without the game.

## Usage

`/mshop` opens the window. One item per line; optional quantities as
`2x Name`, `2 Name`, `Name x2`, `Name (x2)`, `Name ×2` or `Name *2`. Costs
count only the units you need; the market board sells whole stacks, so the
real bill can be higher. Names that match several items
get a dropdown; untradable items are called out rather than silently matched
to a similar tradable one.

**details** opens a second window for one item with every current listing,
recent sales, and the cheapest price on each world.

## Building

Requires the .NET 10 SDK (or newer) and the Dalamud dev distribution.

```sh
# DALAMUD_HOME must point at a Dalamud dev distribution; XIVLauncher
# installs one at ~/.xlcore/dalamud/Hooks/dev (Linux) or
# %AppData%\XIVLauncher\addon\Hooks\dev (Windows).
dotnet build MarketShoppingList
```

The packaged plugin lands in `MarketShoppingList/bin/Release/MarketShoppingList/`
(via DalamudPackager) when built with `-c Release`.

## Testing

```sh
dotnet test MarketShoppingList.Tests
```

## Status

Scaffold / pre-release. Not yet submitted to the official plugin repository.
Portions of this plugin were written with AI assistance (Claude); per the
Dalamud AI policy this will be disclosed in the submission manifest.
