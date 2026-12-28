# Drop Sight

A Nuclear Option mod that shows where airdropped cargo will actually land.

From high up, cargo hangs under its parachutes for minutes and the wind carries it a long way, so a sight in the cockpit ends up on the floor or behind you. This mod shows the landing point in two other places:

- **On the minimap and the full-size map**: a ring at the landing point, with a line to it from your aircraft. The full-size map also shows the fall time.
- **In a bombsight camera**: a view of the ground from under the aircraft. The cross marks the landing point and the way you are flying is up. Fly so that your target moves down to the cross, then drop.

The camera picture sits in the cockpit, down to your left, where the cockpit blocks the view anyway. Look there to see it; it never covers the view ahead. F11 moves it to a panel on screen instead. It is off in outside views, unless you turn on `ShowInOutsideViews`.

Both appear when cargo is selected and you are more than 5 m up. They turn to the alert colour and say WATER if the cargo would come down in water.

## Doors

In the unmodded game, pressing drop with closed doors only opens them, and you have to press again. With this mod, in flight, **one press opens the doors and drops as soon as they are open**. The marker allows for the time the doors still need, and DOORS shows it, so with doors open or closed it is always where the cargo lands if you press now. Hold your course while they open.

The first drop from each kind of aircraft measures its doors, which makes later ones more exact. Turn all this off with `DropOnFirstPress`: then the marker shows a drop with open doors.

This also works in multiplayer when the host does not have the mod.

## Destroyed airfields

While a vehicle is selected to drop, the HUD's compass marks your side's destroyed airfields, so you can fly there and drop it. Each gets a diamond on the compass with its heading, and the nearest also its name and distance. Those further round than the compass shows are listed beside it, on the side to turn to. Works on the 3D HUD and the flat one.

Destroyed means that no hangar is left standing, the same as "No Hangars" on the game's map. The mark goes once a hangar is repaired. Only your own side's airfields are marked, because the game's map does not show what state the enemy's are in either. Ships are left out. Turn it off with `MarkDestroyedAirfields`.

## With Tactical Map MFD

If [Tactical Map MFD](https://github.com/oguzdeler/TacticalMapMFD) is installed, the panels beside the full-size map get a **DROP** page with the bombsight camera, so you can watch the landing point there with the map open. `GROUND SHOWN` on it does the same as Shift+F11. The page works whatever F11 is set to. Distances follow the units chosen in that mod.

It takes one of the free buttons beside the map. If other mods have used them all, there is no page and the log says so. Tested with 1.2.0. To turn the page off, set `TacticalMapMfdPage` to `false` and restart.

## Install

Needs BepInEx 5. Copy `DropSight.dll` into `Nuclear Option\BepInEx\plugins\DropSight\`.

## Keys

| Key | Action |
|---|---|
| F11 | Bombsight camera: in the cockpit, on screen, off |
| Shift+F11 | Change how much ground it shows: 1, 2, 4 or 8 km |

## Settings

`BepInEx\config\ragessler.dropsight.cfg`, created on first run. Place and size of the camera picture in the cockpit and on screen, a redraw limit if the camera costs too much performance, key, one-press drops, and switches for each map.

## Accuracy

The prediction follows the game's own parachute code, with the current average wind. Gusts are left out, and so is any change of wind during the fall, so high drops are less certain than low ones. In multiplayer, drops leave slightly late by your connection delay.

After each drop the mod writes how far it landed from the marker to `BepInEx\LogOutput.log`.

## Status

Built for game version 0.35. Ten logged drops, with falls of 1 to 4 minutes, landed 1 to 28 m from the marker. One-press drops work, and vehicles dropped that way landed 12 to 30 m from the marker. The view in the cockpit was checked in the C-75, the UH-90 and the VL-49. Multiplayer is not tested.

Two quirks of the game are allowed for. Containers and pallets get two sets of parachutes. And cargo dropped in a climb falls faster, because the game takes the moment it stops rising for a landing and weakens its parachutes. Four test drops of the small munitions pallet from the C-75, two level from 1200 m and two while climbing at about 16 m/s, fell for a time within 4 s of the prediction and came down 17 to 56 m from the marker.

## Build

Run `build.ps1`. It needs the game with BepInEx, but no .NET SDK.
