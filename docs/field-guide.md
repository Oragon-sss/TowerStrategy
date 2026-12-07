# TowerStrategy field guide

[Project home](../README.md) · [Русский](field-guide.ru.md)

<img src="../media/fortified-base.webp" alt="A developed fortress and the surrounding canyon in a development view" width="880">

*Fortress preview from the newer Unity prototype.* The eight-wave playtest includes four enemy types and the four weapon classes pictured in the README. The liquid-metal network, raised decks and dedicated drone bays are shown here from newer development snapshots.

## Enemy types

| Small bug | Medium bug |
| :---: | :---: |
| <img src="../media/small-bug.webp" alt="Render of the small ground bug model" width="440"> | <img src="../media/climber-bug.webp" alt="Render of the medium bug model" width="440"> |
| Fast ground attacker that arrives in packs. A minigun can cover a crowded approach, while an autocannon can pick off gaps in the line. | A tougher ground attacker. In a newer test it climbs over fortifications, making a wall alone less reliable. |

| Heavy bug | Flying bug |
| :---: | :---: |
| <img src="../media/heavy-bug.webp" alt="Render of the armored heavy bug model" width="440"> | <img src="../media/winged-bug.webp" alt="Render of the flying bug with its wings spread" width="440"> |
| A slow armored ram that hits structures hard. Put a heavy cannon where it can reach the bug before it reaches your wall. | Crosses walls in flight and dives toward structures. It can cling to a tall target and bite, or land in front of a low wall. |

The enemy images are renders of the game's 3D models. A gun with flyers on it fires slower and less accurately. Anti-air launchers engage airborne bugs, so catch the swarm on approach. In the newer prototype, guard drones can remove bugs that have already latched on. [Flyer behavior in the playtest](https://github.com/Oragon-sss/TowerStrategy/blob/medium-and-flying-bugs/Assets/_Project/Scripts/Runtime/Enemies/EnemySystem.Flyers.cs)

## Liquid metal

| Molten-metal deposit | Tank |
| :---: | :---: |
| <img src="../media/metal-pool.webp" alt="Reflective pool of molten metal bordered by dark rocks" width="440"> | <img src="../media/storage-tank.webp" alt="Storage building with three light-colored vessels on the roof" width="440"> |

1. **Find a pool.** Nearby deposits are cheaper to connect. Distant deposits yield more metal per second and leave longer stretches of pipe exposed.
2. **Build a pump on the bank.** It filters metal into a small internal buffer. It needs power from the core or from a relay that is itself powered. Relays can form a chain.
3. **Run pipe from the pump's outlet.** Connect the line to the core or a tank that already connects to it. A powered pump can fill its local buffer while the route is under construction, then send metal into the base once the line is linked.
4. **Protect the route.** Parts of the swarm can damage pipes. Repair drones can restore damaged sections, and rebuilding a broken connection brings the line back into service. A tank increases the amount you can stockpile for construction and upgrades.

| Mini-reactor | Power relay |
| :---: | :---: |
| <img src="../media/reactor.webp" alt="Compact mini-reactor with a visible blue core" width="440"> | <img src="../media/relay.webp" alt="Tall power relay with blue beacon" width="440"> |
| Supplements the command core's power generation. A nearby tower can fire faster. | Extends power coverage to remote pumps and defenses. |

## Citadel and fortifications

<img src="../media/core-growth.webp" alt="Four stages of the command core, growing taller with each upgrade" width="880">

The **command core** powers the base and stores metal. Upgrading it adds a level, increases power output and storage, and opens up higher construction. In the newer prototype, lower core levels have balconies for light weapons.

| Rampart | Support block and raised deck |
| :---: | :---: |
| <img src="../media/rampart.webp" alt="Armored wall segments on the canyon floor" width="440"> | <img src="../media/platform.webp" alt="Stackable support block for upper levels" width="220"><img src="../media/deck.webp" alt="Raised deck segment with a low parapet" width="220"> |
| Draw a wall to redirect ground enemies or buy time while guns cover the approach. | Stack support blocks or draw a deck. A deck can extend from the core or supports and collapse when they are destroyed. |

**Defense towers** carry the guns shown in the [weapon gallery](../README.md#weapons). Their height affects range and the ground area close to the base that the gun can reach. Heavy guns use towers, while light weapons can also sit on core balconies in the newer prototype.

## Drone bays

| Builder bay | Repair bay | Guard bay |
| :---: | :---: | :---: |
| <img src="../media/builder-bay.webp" alt="Construction drone bay with a blue landing ring" width="280"> | <img src="../media/repair-bay.webp" alt="Repair drone bay with a green landing ring" width="280"> | <img src="../media/guard-bay.webp" alt="Guard drone bay with an orange landing ring" width="280"> |
| Adds a builder drone, so another project can run in parallel. | Adds a repair drone for damaged buildings and pipes. | Adds a guard drone that attacks threats near the base and removes landed flyers. |
