# Who Can Wear That?

![Who Can Wear That?](About/Preview.png)

A lightweight, zero-overhead Quality-of-Life mod for **RimWorld 1.7** that makes it effortless to inspect apparel and weapon compatibility across Vanilla, Biotech, and Humanoid Alien Races (HAR) modlists.

## Features

- **Race & Pawn Catalog Links**: Adds **Compatible Apparel** and **Compatible Weapons** buttons inside the `Race` section of pawn and race InfoCards, opening a dedicated compatibility catalog.
- **Searchable, Filterable Catalog Window**: Virtualized gear browser with filters for race, exclusivity (`Race-Exclusive`) / same mod (`Same Mod`), Biotech life stage, gender restriction, apparel layer / weapon type (ranged or melee), source mod, and craftable-only items.
- **InfoCard Compatibility Stats**: Displays **Wearable by** / **Equippable by** stat entries on Apparel, Weapon, and matching Recipe InfoCards with clickable `View: <Race>` links, life stage restrictions, gender restrictions, and craftability details.

## Compatibility & Performance

- **Zero background overhead**: No ticks, no `MapComponent`, and no `GameComponent`. Everything computes strictly on-demand inside the UI when you open an InfoCard or catalog.
- **100% save-safe**: Stores no data in saves and can be added or removed mid-save without side effects.
- **Zero workbench UI patches**: `ITab_Bills` is untouched, keeping full compatibility with mods such as Nice Bill Tab, Dubs Mint Menus, and Better Workbench Management.
- **Vanilla, Biotech & HAR support**: Works in Vanilla and Vanilla + Biotech, and automatically integrates with **Humanoid Alien Races (HAR)** via runtime reflection if installed (soft dependency only).

## Requirements & Load Order

- **Required**: [Harmony](https://github.com/pardeike/HarmonyRimWorld/releases/latest) (`brrainz.harmony`)
- **Load order**: Load after **Harmony** (`brrainz.harmony`), **Biotech** (`Ludeon.RimWorld.Biotech`, if used), and optionally **Humanoid Alien Races** (`erdelf.HumanoidAlienRaces`).

## Building from Source

Requires the **.NET 10 SDK**, a local **RimWorld 1.7** install, and the **Harmony** mod.

```bash
dotnet build Source/WhoCanWearThat/WhoCanWearThat.csproj -c Release
```

The build outputs `1.7/Assemblies/WhoCanWearThat.dll`. If RimWorld or Harmony are installed in non-default locations, override them with MSBuild properties:

```bash
dotnet build Source/WhoCanWearThat/WhoCanWearThat.csproj -c Release -p:RimWorldDir="path/to/RimWorld" -p:HarmonyModDir="path/to/Harmony"
```

## License

A `LICENSE` file will be added on GitHub.
