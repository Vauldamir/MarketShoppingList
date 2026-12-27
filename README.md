# Market Shopping List

A [Dalamud](https://dalamud.dev) plugin for FFXIV: paste or type a whole
shopping list of items — a gearset, a crafting list — and get the lowest
NQ/HQ price per item and the world to buy it on, across a single world, a
data center, or a whole region. Quantities like `Iron Ore x3` are understood
and priced across as many listings as it takes to fill them.

Market data comes from [Universalis](https://universalis.app), fetched only
when you ask for it, never in the background. Item names are
resolved against the game's own data sheets, so lookups are instant and
exact.

This is the in-game counterpart of the ffxiv-universalis-search web app —
same idea, usable in a browser without the game.

## Usage

`/mshop` opens the window. One item per line; optional quantities as
`2x Name`, `2 Name`, `Name x2`, `Name (x2)`, `Name ×2` or `Name *2`. Costs
count only the units you need; the market board sells whole stacks, so the
real bill can be higher. Names that match several items are not priced until
you choose one from a dropdown; untradable items are called out rather than
silently matched to a similar tradable one.

**details** opens a second window for one item with every current listing,
recent sales, and the cheapest price on each world.

## What it does and doesn't do

Outside the game, the plugin does four things:

- **Requests prices from universalis.app** when you search, refresh, open an
  item's details, or change the scope or an item choice. A request contains
  only item IDs, the name of the world, data center or region, and this
  plugin's name and version. Like any website, Universalis can see your IP
  address.
- **Copies an item name to the clipboard** when you click **copy**.
- **Saves your chosen scope** in Dalamud's plugin settings.
- **Writes failed requests to Dalamud's log**, to help track down problems.

It does not send anything about you or your character, buy or sell for you,
upload market data, or interact with any other programs. Sale history leaves
out buyer names, which are never requested.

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

Working, but not yet submitted to the official plugin repository.
Portions of this plugin were written with AI assistance (Claude); per the
Dalamud AI policy this will be disclosed in the submission manifest.
