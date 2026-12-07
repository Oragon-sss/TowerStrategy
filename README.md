<div align="center">

# TowerStrategy

An in-development 3D strategy game about growing a citadel under pressure from alien swarms.

[How to play](#the-game) · [Weapons](#weapons) · [Liquid metal](#liquid-metal-and-base-building) · [Enemies](#the-swarm) · [Run in Unity](#run-in-unity) · [Русский](README.ru.md)

<img src="media/citadel-concept.webp" alt="TowerStrategy cover showing a layered citadel and its supply lines on a red alien plateau" width="100%">

<sub>Citadel concept art</sub>

</div>

## The game

You defend a command core on a red canyon plateau. As the core grows, you can build taller towers and add firing positions. Where you place walls, towers and support buildings determines how the swarm reaches the core and where your guns can cover the approach.

- **Shape the approach.** Draw walls freehand or in straight sections. Ground enemies look for a route to the core and attack structures that block their way.
- **Build while the battle runs.** Construction drones work through the build queue. Workshops let more construction proceed in parallel, and repair bays send drones to damaged structures.
- **Spend metal where it matters.** Add guns to cover a weak approach, invest in repairs or upgrade the core to build higher.

## Eight-wave playtest

You start with two minigun towers and time to build. Each wave starts after a countdown. Call it early to trade preparation time for extra metal. Clearing a wave pays a bonus you can reinvest in the fortress. Keep the core standing through wave eight to win. [Wave rules and schedule](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Runtime/CitadelGame.Waves.cs)

The waves progress from small ground swarms to mixed attacks with flying and armored bugs. By the final wave, groups arrive from several directions in two bursts.

## Weapons

| Minigun | Autocannon |
| :---: | :---: |
| <img src="media/minigun.webp" alt="Close-up of the minigun with its rotary barrel cluster" width="440"> | <img src="media/autocannon.webp" alt="Close-up of the autocannon turret" width="440"> |
| Sustained fire against dense groups of small bugs. | Accurate shots against individual targets at longer range. |

| Heavy cannon | Air defense |
| :---: | :---: |
| <img src="media/heavy-cannon.webp" alt="Close-up of the heavy cannon turret" width="440"> | <img src="media/air-defense.webp" alt="Anti-air launcher with missile tubes and radar" width="440"> |
| Armor-piercing shells with splash damage. | Guided missiles against groups of airborne bugs. |

The playtest's guns have different jobs. A wall can funnel a ground swarm into the minigun's range, but airborne bugs can pass over it. Elevating ground guns adds range and changes the space they can cover close to the tower. [Weapon behavior in the playtest](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Runtime/Combat/WeaponStats.cs)

## Liquid metal and base building

The newer economy prototype starts resource production at pools of molten metal. Put a **pump** on the bank, supply power from the core or a relay, then connect its outlet to the core or a linked storage tank. Richer pools sit farther from the core, so extracting more metal means running and defending longer pipelines.

| Pump at a deposit | Metal pipeline |
| :---: | :---: |
| <img src="media/metal-pump.webp" alt="In-engine development view of a pump collecting molten metal at the edge of a pool" width="440"> | <img src="media/metal-pipeline.webp" alt="In-engine development view of the pump outlet and metal pipes crossing the arena" width="440"> |

The citadel also grows vertically. Upgrade the core, stack support blocks and build raised decks. A lost support can bring down the deck and everything on it. [Illustrated building and enemy guide](docs/field-guide.md)

## The swarm

Small bugs attack in groups, medium bugs pressure the perimeter, armored heavies batter defenses, and flyers dive onto structures. A flyer can cling to a tall target and bite it, then take off again if it falls. Air defense intercepts flyers in flight. Guard drones go after landed flyers in the newer prototype.

<img src="media/winged-bug.webp" alt="Render of the game's winged bug model with its outstretched wings" width="660">

*Winged bug rendered from the game's 3D model.* [See all four enemy types](docs/field-guide.md#enemy-types)

## Prototype footage

| The arena in Unity | Wall-climb playtest |
| :---: | :---: |
| <img src="media/arena.webp" alt="Unity arena preview with the command core in a red canyon basin" width="480"> | <img src="media/wall-climb.gif" alt="An alien bug climbs a fortress wall in an in-engine development clip" width="480"> |
| Command core and canyon environment | A medium bug climbs a fortified wall |

## Run in Unity

1. Install **Unity 6000.6.7f1** through Unity Hub.
2. Clone this repository and add its root folder in Unity Hub.
3. Open [`Assets/_Project/Scenes/Arena.unity`](Assets/_Project/Scenes/Arena.unity) and press **Play**.

Move the camera with **WASD** or the arrow keys, rotate with **Q/E** or right-drag, and zoom with the mouse wheel. Use the build menu to place defenses.

`main` contains the earlier fortress prototype with continuous test waves. To play the eight-wave scenario, switch to `medium-and-flying-bugs` before opening the arena. The pump network, raised decks and wall-climb clip are from newer development snapshots. [Playtest branch](https://github.com/Oragon-sss/TowerStrategy/tree/medium-and-flying-bugs)

## Project layout

| Path | Contents |
| --- | --- |
| [`Assets/_Project/Scripts/Runtime`](Assets/_Project/Scripts/Runtime) | Construction, drones, combat, enemy movement and HUD |
| [`Assets/_Project/Scripts/Editor`](Assets/_Project/Scripts/Editor) | Scene and asset authoring tools, plus prototype checks |
| [`Assets/_Project/Scenes`](Assets/_Project/Scenes) | Playable arena |

The playtest branch includes a balance simulator that uses a fixed wave seed to compare an idle base, a tower layout and a fortified layout. It reports core health, metal and losses after each wave. [Balance simulator](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Editor/BalanceSimulator.cs)
