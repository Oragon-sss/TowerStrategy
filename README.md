<div align="center">

# TowerStrategy

**Build a fortress. Hold the line on an alien world.**

An in-development 3D strategy game about growing a citadel under pressure from alien swarms.

[The game](#the-game) · [Eight-wave playtest](#eight-wave-playtest) · [Prototype footage](#prototype-footage) · [Run in Unity](#run-in-unity) · [Русский](README.ru.md)

<img src="media/citadel-concept.webp" alt="Concept art of a layered citadel and its supply lines on a red alien plateau" width="100%">

<sub>Citadel concept art</sub>

</div>

## The game

You defend a command core on a red canyon plateau. As the core grows, you can build taller towers and add firing positions. Where you place walls, towers and support buildings determines how the swarm reaches the core and where your guns can cover the approach.

- **Shape the approach.** Draw walls freehand or in straight sections. Ground enemies look for a route to the core and attack structures that block their way.
- **Build while the battle runs.** Construction drones work through the build queue. Workshops let more construction proceed in parallel, and repair bays send drones to damaged structures.
- **Spend metal where it matters.** Add guns to cover a weak approach, invest in repairs or upgrade the core to build higher.

## Eight-wave playtest

You start with two minigun towers and time to build. Each wave starts after a countdown. Call it early to trade preparation time for extra metal. Clearing a wave pays a bonus you can reinvest in the fortress. Keep the core standing through wave eight to win. [Wave rules and schedule](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Runtime/CitadelGame.Waves.cs)

| Defense | Where it helps |
| --- | --- |
| Minigun | Dense groups of small ground enemies |
| Autocannon | Individual targets at longer range |
| Heavy cannon | Armored bugs with splash damage around the impact |
| Air defense | Airborne swarms with guided missiles |

The waves progress from small ground swarms to mixed attacks with flying and armored bugs. By the final wave, groups arrive from several directions in two bursts.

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

`main` contains the earlier fortress prototype with continuous test waves. To play the scenario above, switch to `medium-and-flying-bugs` before opening the arena. The wall-climb clip shows a later development snapshot. [Playtest branch](https://github.com/Oragon-sss/TowerStrategy/tree/medium-and-flying-bugs)

## Project layout

| Path | Contents |
| --- | --- |
| [`Assets/_Project/Scripts/Runtime`](Assets/_Project/Scripts/Runtime) | Construction, drones, combat, enemy movement and HUD |
| [`Assets/_Project/Scripts/Editor`](Assets/_Project/Scripts/Editor) | Scene and asset authoring tools, plus prototype checks |
| [`Assets/_Project/Scenes`](Assets/_Project/Scenes) | Playable arena |

The playtest branch includes a balance simulator that uses a fixed wave seed to compare an idle base, a tower layout and a fortified layout. It reports core health, metal and losses after each wave. [Balance simulator](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Editor/BalanceSimulator.cs)
