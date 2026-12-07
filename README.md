<div align="center">

# TowerStrategy

**Build a fortress. Hold the line on an alien world.**

An in-development 3D strategy game about growing a citadel under pressure from alien swarms.

[The game](#the-game) · [Prototype footage](#prototype-footage) · [Run in Unity](#run-in-unity) · [Русский](README.ru.md)

<img src="media/citadel-concept.webp" alt="Concept art of a layered citadel and its supply lines on a red alien plateau" width="100%">

<sub>Citadel concept art</sub>

</div>

## The game

Your citadel starts with a single command core. Add walls and towers, place automated defenses and use construction and repair drones to keep the base standing. As the core grows taller, so do the positions you can build around it. The swarm tests the layout you chose.

- **Build under pressure.** Place structures, draw defensive lines and let builder drones assemble them while the arena stays active.
- **Make height matter.** Upgrade the core and add firing positions as the fortress grows.
- **Adapt to the swarm.** On the playtest branch, mix ground defenses and air defense across an eight-wave scenario with different enemy roles.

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

The default branch contains the earlier fortress prototype. The [playtest branch](https://github.com/Oragon-sss/TowerStrategy/tree/medium-and-flying-bugs) contains the eight-wave scenario, flying enemies and anti-air defenses. The wall-climb clip shows a later development snapshot.

## Project layout

| Path | Contents |
| --- | --- |
| [`Assets/_Project/Scripts/Runtime`](Assets/_Project/Scripts/Runtime) | Construction, drones, combat, enemy movement and HUD |
| [`Assets/_Project/Scripts/Editor`](Assets/_Project/Scripts/Editor) | Scene and asset authoring tools, plus prototype checks |
| [`Assets/_Project/Scenes`](Assets/_Project/Scenes) | Playable arena |
