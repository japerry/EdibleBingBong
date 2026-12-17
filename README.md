# Edible Bing Bong

A BepInEx mod for PEAK. While holding Bing Bong, hold the secondary-use button
(right mouse by default) to eat him. He squeaks, your hunger bar is cleared, and
he is gone for good.

His ghost then rises and haunts whoever ate him: it floats beside you for the
rest of the run and says one of his voice lines every 30 seconds. The ghost is
drawn and heard only on the eater's machine.

Only the player doing the eating needs the mod; it uses the game's own consume
and status calls, so everyone else sees him vanish as with any other food.

## Settings

`BepInEx/config/japerry.peak.ediblebingbong.cfg`, created on first launch:

| Key | Default | Meaning |
| --- | --- | --- |
| `HungerRestored` | `1` | Share of the hunger bar cleared (a normal snack is about 0.1) |
| `EatTime` | `1.5` | Seconds to hold the button |
| `Prompt` | `eat` | Text of the on-screen prompt |
| `Haunt` | `true` | Whether the ghost appears |
| `HauntInterval` | `30` | Seconds between the ghost's voice lines |
| `GhostTranslucent` | `true` | See-through ghost; turn off to use his normal materials |

## Build

    nix shell nixpkgs#dotnet-sdk -c dotnet build -c Release

The project references the game's DLLs and a BepInEx copy from an r2modman
profile; override the locations with `-p:PeakDir=...` and `-p:BepInExDir=...`.

## Install

Copy `bin/Release/netstandard2.1/EdibleBingBong.dll` into a profile's
`BepInEx/plugins/` folder, or import `dist/EdibleBingBong-1.1.0.zip` in
r2modman (Settings > Import local mod).
