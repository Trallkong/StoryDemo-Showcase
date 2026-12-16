# StoryDemo · Enemy navigation and interaction feedback

[Project overview](../../README_EN.md) · [中文](README.md) · [C# decisions](../../samples/gameplay/Decisions.cs) · [Executable checks](../../samples/gameplay/Program.cs)

**Contributor [@jiangjieshi103](https://github.com/jiangjieshi103)** · Godot 4 / C# · Third-person exploration

I built the enemy patrol, pursuit and return behavior, integrated navigation with the team's new terrain, and implemented portrait and pickup feedback. The examples below use independent models. The team keeps the game scripts, levels and assets private.

## 01　Why turn back when the player gets closer?

![The teal circle stays at home. The orange detection circle follows the agent. The player is closer to the agent in the second panel but outside the home boundary.](../../media/gameplay_ranges.svg)

On the left, the player enters the trigger **13 m** from the agent. On the right, the gap has narrowed to **12 m**, but the player is now **32 m** from home. The agent turns back. Using only the gap between the two would let a player draw an enemy indefinitely far from its patrol.

| Decision | Reference point | Rule |
| --- | --- | --- |
| Start pursuit | Moving agent | A spherical 15 m `Area3D` reports entry. Only patrol accepts the event. |
| Break pursuit | Fixed spawn | Check both positions on the horizontal plane. Return if either is over 30 m from home or the target is no longer valid. |
| Resume patrol | Fixed spawn | Come within 1 m of home. Ignore entry events on the way back. |

### Giving the return path a stable destination

Each enemy instance owns its spawn and patrol markers. Initialization preserves their world transforms while detaching them from subsequent character movement. Walking away cannot move the destination along with the enemy.

During pursuit the agent updates the destination on `NavigationAgent3D` every **0.25 s**. Movement follows the path on every physics tick. A fixed return destination needs only one assignment per return trip.

```mermaid
stateDiagram-v2
    [*] --> Patrol
    Patrol --> Follow : Player enters detection area
    Follow --> GoHome : Boundary crossed or target lost
    GoHome --> Patrol : Within one metre of home
```

**A missed entry event.** Suppose the player enters during the return trip and stays inside the trigger. The agent ignores that event. Resuming patrol does not replay it. The last two steps of the trace preserve this behavior. Immediate reacquisition would require an explicit overlap check on arrival.

### Integration with the new map

- **Paths and collisions.** When merging the terrain update I included courtyard geometry, terrain and tree colliders in the navigation bake. To check an obstructed route, move the player behind an obstacle and compare the planned path with the agent's actual motion. A valid list of waypoints alone cannot establish that the agent made it around the obstacle.
- **Health and motion.** The enemy root connects two components. At zero health, a single death signal stops path following, disconnects detection and clears velocity. Enemy-specific reactions can change independently of movement.

## 02　What happens when only two of five items fit?

The pickup uses the quantity the inventory actually accepted. All three attempts below act on the same stack.

| Attempt | Offered | Accepted | Left | Feedback |
| --- | ---: | ---: | ---: | --- |
| Partial capacity | 5 | 2 | 3 | Display the remainder |
| Full inventory | 3 | 0 | 3 | Leave the stack available for retry |
| Space freed | 3 | 3 | 0 | Remove the pickup |

Each step must satisfy **accepted + left = offered**. The world interaction rejects reentrant requests and requests after deletion has been queued. The team's [inventory module](../inventory_system_design.md) owns stack and capacity rules.

## 03　Portrait and scene interactions

| Work | Decision |
| --- | --- |
| Layered 2D portrait | Separate pivots for the body, head, eyes and hair. Compose breathing and action offsets from a saved rest pose each frame to avoid cumulative drift. |
| Event feedback | An action interface triggers blinks, head shakes and expressions. Repeating an action cancels its own tween while independent tracks keep playing. The portrait subscribes to item additions and unsubscribes on scene exit. |
| Early level prototype | Built a cell prototype, a bed interaction and courtyard vegetation dressing. A trigger and pose marker guide the character into the bed. Exiting restores the previous position. |

## Reproduce the examples

With the .NET 10 SDK, run this command at the repository root.

```sh
dotnet run --project samples/gameplay -c Release
```

The [decision model](../../samples/gameplay/Decisions.cs) accepts planar coordinates, entry events and deposit results. The [executable checks](../../samples/gameplay/Program.cs) cover the exact boundary, an offset spawn, target loss, re-entry and partial pickups. A successful run ends with `PASS: 22 checks`. No Godot installation is required. Collision response, navigation baking and animation still need in-engine verification.
