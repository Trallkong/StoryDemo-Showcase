# StoryDemo — Technical Showcase

[中文](./README.md) | English

> [!NOTE]
> This repository is a **Public Technical Showcase** for a **Godot 4.8 (.NET / C#)** third-person 3D narrative exploration project. It publishes real-time showcase visuals, engineering design documentation, and curated code samples covering shaders, hair physics, over-the-shoulder camera control, decoupled pure-C# domain models, and world streaming.
> The full playable project, `.tscn` scenes, gameplay scripts, and 3D/audio assets remain in a private repository.

---

## Tech Stack Overview

| Area | Technology & Implementation |
| :--- | :--- |
| **Engine & Physics** | Godot 4.8-beta5 (.NET 10 / C# + GDScript), Jolt Physics |
| **Character & Hair Rendering** | Custom `GDShader`: Dual-lobe Kajiya-Kay anisotropic hair highlights, soft-clamped multi-light anime cel shading, inverted-hull outlines |
| **Hair Physics & Animation** | `SpringBoneSimulator3D` (9 spring chains + 3 anatomical colliders) + vertex micro-flutter; procedural 2-bone IK idle & look-around state machine |
| **Camera System** | Over-The-Shoulder (OTS) extension on `PhantomCamera3D`: camera-space lateral offset, anti-wall-clipping raycast, aim zoom & shoulder swap |
| **Software Architecture** | Decoupled pure-C# domain models (`VitalsModel` / `Inventory`), event-driven HUDs, and versioned snapshot DTOs |
| **World & Optimization** | `Terrain3D`, `Sky3D`, `LightmapGI` baked lighting, threaded async chunk streaming, and 32×32 spatial cell pooled trunk colliders |
| **Offline Pipelines** | Blender Python procedural hair card/atlas & animation pipeline; procedural audio synthesis & loop verification tools |

---

## Visual Showcase

### 1. Stylized Character & Anisotropic Hair Physics (Aila)

Generated via an offline Blender Python pipeline producing a 2048px 4-column layered hair-strand atlas, tangent-space cylindrical normal maps, and a 360° `BVHTree`-fitted scalp cap, paired at runtime with a dual-lobe Kajiya-Kay `GDShader` and two-tier physics (`SpringBoneSimulator3D` + per-strand vertex micro-flutter) — see [`docs/aila_hair_system.md`](./docs/aila_hair_system.md):

<img src="./media/aila_hair_show.gif" width="520" alt="Aila hair physics and anisotropic highlights showcase" />

### 2. Baked Lighting, Terrain & In-Engine Character Renders

| Baked Interior Lighting | Exterior Fog & Architectural Lighting |
| :---: | :---: |
| <img src="./media/world_cell_interior.jpg" width="420" alt="Interior cell with LightmapGI baked lighting" /> | <img src="./media/world_cell_exterior.jpg" width="420" alt="Exterior structure in dense morning fog" /> |
| Enclosed interior materials, `LightmapGI` baked GI, and practical local point lighting | Exterior surface wear, practical door light, and atmospheric fog blending |

| Open Terrain & Instanced Forest | In-Engine Character & Hair Lighting |
| :---: | :---: |
| <img src="./media/world_terrain_forest.jpg" width="420" alt="Terrain3D instanced forest and Sky3D morning fog" /> | <img src="./media/world_aila_showcase.jpg" width="420" alt="Aila material and hair response under multi-light scene" /> |
| `Terrain3D` MultiMesh-instanced forest, `Sky3D` dawn atmosphere, and clearing overview | Soft-clamped anime cel skin shading and anisotropic hair strands under combined scene lights |

---

## Architecture & Technical Highlights

```mermaid
flowchart TB
    subgraph Rendering["Rendering & Shaders (GDShader)"]
        S1["hair_strand.gdshader<br/>Dual-lobe Kajiya-Kay + Vertex Flutter"]
        S2["anime_cel_toon.gdshader<br/>Cel Ramp + Multi-light Headroom Clamp"]
    end

    subgraph Character["Physics & OTS Camera (GDScript + PhantomCamera3D)"]
        C1["spring_bone_simulator_3d.gd<br/>9 Spring Chains + Wind/Drag + Shader Sync"]
        C2["ots_camera_excerpt.gd<br/>Lateral Offset + Wall Raycast + Aim/Swap"]
    end

    subgraph Domain["Pure C# Domain Layer (Zero Engine Coupling)"]
        D1["VitalsModel / VitalStat<br/>IDamageModifier Pipeline + Exhaustion Hysteresis"]
        D2["Inventory / ItemDefinition<br/>24-Slot Stacking + Unique Rules + Slot Events"]
    end

    subgraph World["World Streaming & Optimization (C#)"]
        W1["WorldChunkManager<br/>LoadThreadedRequest Preload + Unload"]
        W2["TerrainTreeCollider<br/>32x32 Spatial Query + Bounded Collider Pool"]
    end

    Character -->|"Wind & Flutter Uniforms"| Rendering
    Domain -.->|"Events & Snapshots"| Character
    World -->|"Local Trunk Colliders"| Character
```

### Key Engineering Highlights

1. **Two-Tier Hair Physics & Kajiya-Kay Anisotropic Shading**
   - Bone tier drives 9 `SpringBoneSimulator3D` chains against 3 anatomical colliders (head sphere, neck capsule, collar sphere) with multi-wave wind, aerodynamic drag, and per-chain phase-shifted gravity ripples.
   - Shader tier syncs smoothed world velocity and wind forces into [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) for tip-weighted micro-flutter, dual-lobe shifted specular highlights, and backlit scatter.
2. **Multi-Light Safe Anime Cel Shading**
   - Prevents skin wash-out under stacked PBR lights via soft headroom clamping (`highlight_soft_clamp`) in [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader) combined with offline ellipsoid-smoothed facial normals.
3. **Over-The-Shoulder (OTS) Camera with Anti-Wall-Clipping**
   - Dynamically offsets `PhantomCamera3D` along camera-right space, raycasting each physics frame from spine to shoulder and retracting at `2x` speed near walls to prevent clipping, while supporting right-click aim zoom and `Q` shoulder swapping.
4. **Strictly Decoupled Pure-C# Vitals & Inventory Cores**
   - `samples/vitals_architecture/` has zero scene-tree or gameplay dependencies, featuring extensible `IDamageModifier` pipelines, stamina exhaustion hysteresis, and versioned snapshot DTOs.
5. **World Streaming & Bounded MultiMesh Collider Pooling**
   - Uses enclosed exploration zones as background preloading windows via `WorldChunkManager` (`ResourceLoader.LoadThreadedRequest`), and supplements `Terrain3D` `MultiMesh` foliage with a distance-sorted `StaticBody3D` pool queried over 32×32 spatial cells (`TerrainTreeCollider`).

---

## Gameplay · Enemy navigation and interaction feedback

[@jiangjieshi103](https://github.com/jiangjieshi103) contributed enemy behavior and navigation integration, the layered 2D portrait and world pickup feedback.

**Why does an enemy turn back when the player is only 12 metres away?** The detection area travels with the agent. The pursuit boundary stays at its spawn. The two distances govern different decisions.

[Diagram and case studies](./docs/gameplay/README_EN.md) · [C# decisions](./samples/gameplay/Decisions.cs) · [22 executable checks](./samples/gameplay/Program.cs)

---

## Technical Documentation (`docs/`)

> Note: Detailed engineering design docs in `docs/` are written in Chinese and follow a consistent structure: *Implementation Principles -> Issues Encountered & Fixes -> Limitations & Next Steps*.

| Document | Topic |
| :--- | :--- |
| [Aila Hair System (`aila_hair_system.md`)](./docs/aila_hair_system.md) | Procedural 2048px hair atlas, `BVHTree` scalp cap, Kajiya-Kay shader & dual-layer physics |
| [Toon Skin & Head Polish (`aila_toon_and_head_polish.md`)](./docs/aila_toon_and_head_polish.md) | Soft-clamped multi-light cel shader, ellipsoid facial normals & forehead coverage |
| [Idle & Look-Around Animation (`aila_idle_and_look_around.md`)](./docs/aila_idle_and_look_around.md) | Procedural 2-bone IK posture fix, `quintic_smooth` look-around & instant interruption |
| [Over-The-Shoulder Camera (`over_the_shoulder_camera.md`)](./docs/over_the_shoulder_camera.md) | Camera-space OTS offset, wall-avoidance raycast, aim zoom & shoulder swap |
| [Vitals System Implementation (`vitals_system.md`)](./docs/vitals_system.md) | Decoupled pure-C# `VitalStat` / `HealthModel` / `StaminaModel`, ghost-bar HUD & verification |
| [Health System Design (`health_system_design.md`)](./docs/health_system_design.md) | Light-survival narrative feedback, damage sources, avatar expression hooks & save boundaries |
| [Inventory System Design (`inventory_system_design.md`)](./docs/inventory_system_design.md) | 24-slot grid model, stacking/unique rules, input locking & readable document schema |
| [Footstep System Design (`footstep_system_design.md`)](./docs/footstep_system_design.md) | Animation-event + displacement-fallback dual trigger, 3-tier surface resolution & non-repeating pitch pool |
| [World Streaming & Optimization (`world_streaming_and_optimization.md`)](./docs/world_streaming_and_optimization.md) | Occlusion culling, async chunk preloading/unloading, fog distance clipping & pooled MultiMesh tree colliders |

---

## Curated Code Samples (`samples/`)

See [**`samples/README.md`**](./samples/README.md) for the complete annotated file index:

- **Shaders**: [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) · [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader)
- **Physics & Camera**: [`spring_bone_simulator_3d.gd`](./samples/physics_and_camera/spring_bone_simulator_3d.gd) · [`ots_camera_excerpt.gd`](./samples/physics_and_camera/ots_camera_excerpt.gd)
- **Vitals Pure-C# Architecture**: [`VitalStat.cs`](./samples/vitals_architecture/VitalStat.cs) · [`VitalsModel.cs`](./samples/vitals_architecture/VitalsModel.cs) · [`HealthModel.cs`](./samples/vitals_architecture/HealthModel.cs) · [`StaminaModel.cs`](./samples/vitals_architecture/StaminaModel.cs) · [`IDamageModifier.cs`](./samples/vitals_architecture/IDamageModifier.cs) (plus state, contract & snapshot DTOs)
- **Inventory Architecture**: [`Inventory.cs`](./samples/inventory_architecture/Inventory.cs) · [`InventorySlot.cs`](./samples/inventory_architecture/InventorySlot.cs) · [`ItemDefinition.cs`](./samples/inventory_architecture/ItemDefinition.cs)
- **World Streaming & Pooling**: [`WorldChunkManager.cs`](./samples/world_streaming/WorldChunkManager.cs) · [`TerrainTreeCollider_Excerpt.cs`](./samples/world_streaming/TerrainTreeCollider_Excerpt.cs)

---

## License

- Code samples under `samples/` are licensed under the **MIT License**.
- Visual media under `media/` and the private full project source, scenes, and assets remain **All Rights Reserved**. See [`LICENSE`](./LICENSE).
