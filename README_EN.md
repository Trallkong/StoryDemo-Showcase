# StoryDemo — Technical Showcase

[中文](./README.md) | English

> [!NOTE]
> This repository is a **Public Technical Showcase** for a **Godot 4.8 (.NET / C#)** third-person 3D narrative exploration project. It publishes real-time showcase visuals, engineering design documentation, and curated code samples covering shaders, hair physics, over-the-shoulder camera control, decoupled pure-C# domain models, and world streaming.
> The full playable project, `.tscn` scenes, gameplay scripts, and 3D/audio assets remain in a private repository.

---

## Tech Stack Overview

| Area | Technology & Implementation |
| :--- | :--- |
| **Engine & Physics** | Godot 4.8-stable (.NET 10 / C# + GDScript), Vulkan Forward+, Jolt Physics |
| **Upscaling & Low Latency** | NVIDIA DLSS Super Resolution / DLAA + Reflex (locally compiled Godot 4.8-compatible build of an open-source GDExtension, camera-cut history resets & F3 live telemetry) |
| **Character & Hair Rendering** | Custom `GDShader`: Dual-lobe Kajiya-Kay anisotropic hair highlights, soft-clamped multi-light anime cel shading with optional Face SDF & NPR+PBR hybrid maps, inverted-hull outlines |
| **Hair Physics & Animation** | `SpringBoneSimulator3D` (9 hair chains + 4 accessory chains + 6 anatomical colliders, dual-time-constant band-pass inertia, Godot 4.8 boot & Issue #125026 fixes) + monotonic-phase vertex micro-flutter; procedural 2-bone IK idle & look-around state machine |
| **Camera System** | Over-The-Shoulder (OTS) extension on `PhantomCamera3D`: camera-space lateral offset, anti-wall-clipping raycast, aim zoom & shoulder swap |
| **Software Architecture** | Decoupled pure-C# domain models (`VitalsModel` / `Inventory`), event-driven HUDs, and versioned snapshot DTOs |
| **World & Optimization** | `Terrain3D`, `Sky3D`, `LightmapGI` baked lighting, threaded async chunk streaming, and 32×32 spatial cell pooled trunk colliders; realistic ocean & coast system (CPU/GPU-synced 8-wave Gerstner ocean, concentric Clipmap LOD, multi-probe Archimedes buoyancy, procedural cove & seamless surf audio) |
| **Offline Pipelines** | Blender Python procedural hair card/atlas & animation pipeline; procedural audio synthesis & loop verification tools |

---

## Visual Showcase

### 1. Stylized Character, Hair Physics & Tactical Combat (Aila)

Captured from the latest 1080p real-time showcase render, featuring updated character textures, two-tier hair physics, and tactical rifle firing/reload sequences — see [`docs/aila_hair_physics.md`](./docs/aila_hair_physics.md) and [`docs/aila_hair_system.md`](./docs/aila_hair_system.md):

| Updated Look & Two-Tier Hair Physics | Tactical Rifle Firing & Reload |
| :---: | :---: |
| <img src="./media/aila_hair_show.gif" width="440" alt="Aila updated hair physics flutter and sprint inertia showcase" /> | <img src="./media/aila_combat_show.gif" width="440" alt="Aila tactical rifle firing and reload showcase" /> |
| Updated skin/face shading, bi-directional wind gusts, jog/sprint drag & stride sway, Face SDF & blinking | Two-point grip solver, burst muzzle flash/tracers/brass shells/smoke VFX, mag swap & bolt rack, plus crosswind hair/strap physics |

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
        S1["hair_strand.gdshader<br/>Dual-lobe Kajiya-Kay + Monotonic Flutter"]
        S2["anime_cel_toon.gdshader<br/>Cel Ramp + Face SDF / NPR+PBR Hybrid"]
        S3["ocean_water / coastal_seabed.gdshader<br/>8-Wave Gerstner + Refraction/Caustics + Wet Swash"]
    end

    subgraph Upscaling["Upscaling & Low Latency (Vulkan Forward+)"]
        U1["godot-latency-upscaling (Godot 4.8 Patch)<br/>DLSS SR / DLAA + Reflex + History Reset"]
    end

    subgraph Character["Physics & OTS Camera (GDScript + PhantomCamera3D)"]
        C1["spring_bone_simulator_3d.gd<br/>9 Hair + 4 Accessory Chains + 6-Force Synthesis"]
        C2["ots_camera_excerpt.gd<br/>Lateral Offset + Wall Raycast + Aim/Swap"]
    end

    subgraph Domain["Pure C# Domain Layer (Zero Engine Coupling)"]
        D1["VitalsModel / VitalStat<br/>IDamageModifier Pipeline + Exhaustion Hysteresis"]
        D2["Inventory / ItemDefinition<br/>24-Slot Stacking + Unique Rules + Slot Events"]
    end

    subgraph World["World Streaming & Ocean Physics (C#)"]
        W1["WorldChunkManager<br/>LoadThreadedRequest Preload + Unload"]
        W2["TerrainTreeCollider<br/>32x32 Spatial Query + Bounded Collider Pool"]
        W3["OceanWaveParams / Clipmap / Buoyancy<br/>CPU-GPU Synced Sampling + Seamless LOD + Buoyancy"]
    end

    Character -->|"Wind & Flutter Uniforms"| Rendering
    Domain -.->|"Events & Snapshots"| Character
    World -->|"Local Trunk Colliders"| Character
    World -->|"Wave Height & Sea State"| S3
    Rendering -->|"Motion Vectors & Depth"| Upscaling
    Character -->|"Camera-Cut History Reset"| Upscaling
```

### Key Engineering Highlights

1. **Two-Tier Hair Physics & Kajiya-Kay Anisotropic Shading**
   - Bone tier drives 9 hair chains (plus 4 clothing/accessory chains) against 6 zero-penetration anatomical colliders. `spring_bone_simulator_3d.gd` runs 60 Hz six-component force synthesis (breeze/gust, aerodynamic drag/lift, dual-time-constant band-pass inertia, yaw swirl, and monotonic stride sway/bounce), pins `center_node = NodePath("..")` (avoiding Godot Issue #125026), and defers activation to work around the Godot 4.8 direct-boot `0°` freeze bug.
   - Shader tier syncs smoothed forces and a CPU-integrated `hair_flutter_phase` into [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) using local-space phase and a `0.026 m` hard clamp to eliminate speed-change jitter alongside dual-lobe Kajiya-Kay highlights and backlit scatter.
2. **Multi-Light Safe Anime Cel Shading & NPR+PBR Hybrid Maps**
   - Prevents skin wash-out under stacked PBR lights via soft headroom clamping (`highlight_soft_clamp`) in [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader), extended with optional Face SDF shadow mapping (synced every physics tick), normal/ORM maps, matcap, and stylized toon specular.
3. **Over-The-Shoulder (OTS) Camera with Anti-Wall-Clipping**
   - Dynamically offsets `PhantomCamera3D` along camera-right space, raycasting each physics frame from spine to shoulder and retracting at `2x` speed near walls to prevent clipping, while supporting right-click aim zoom and `Q` shoulder swapping.
4. **Strictly Decoupled Pure-C# Vitals & Inventory Cores**
   - `samples/vitals_architecture/` has zero scene-tree or gameplay dependencies, featuring extensible `IDamageModifier` pipelines, stamina exhaustion hysteresis, and versioned snapshot DTOs.
5. **World Streaming & Bounded MultiMesh Collider Pooling**
   - Uses enclosed exploration zones as background preloading windows via `WorldChunkManager` (`ResourceLoader.LoadThreadedRequest`), and supplements `Terrain3D` `MultiMesh` foliage with a distance-sorted `StaticBody3D` pool queried over 32×32 spatial cells (`TerrainTreeCollider`).
6. **Realistic Ocean Optics, Concentric Clipmap LOD & Multi-Probe Buoyancy**
   - `OceanWaveParams.cs` and `ocean_water.gdshader` share 8 Gerstner waves with two-step fixed-point inversion on CPU for accurate `BuoyancyBody3D` multi-probe Archimedes lift and mooring tethers. `OceanClipmapMesh.cs` builds zero-crack stitched rings; the shader adds Nyquist wave anti-aliasing, Reverse-Z depth reconstruction and refraction, Voronoi caustics, Beer-Lambert absorption, and dual-layer foam. `OceanAmbientAudio.cs` synthesizes a 16s seamless stereo surf loop.
7. **Drop-In Godot 4.8 NVIDIA DLSS & Reflex Integration**
   - Applies a 3-change C++ compatibility patch to upstream `godot-latency-upscaling` (`v1.0.0`) — allowing `4.8`, shifting `RenderSceneDataRD::UBO` `taa_frame_count` offset `2820 → 2836`, and calling `set_access_resolved_depth(true)` — compiled locally and paired with cross-platform singleton-guarded camera-cut resets and F3 `DebugOverlay` telemetry. Verified on RTX 4070 Laptop GPU + Godot 4.8-stable Vulkan Forward+ running `DLSS 310.9.1 through Streamline 2.14.16` (`853×480 → 1280×720`, `ubo_checks: 10 / ubo_mismatches: 0`, `reflex.active: true`).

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
| [Aila Hair Physics Tuning (`aila_hair_physics.md`)](./docs/aila_hair_physics.md) | 60 Hz 6-component force synthesis, zero-penetration colliders, Godot 4.8 boot & Issue #125026 fixes, and benchmarks |
| [3D Anime Hair Modeling Spec (`HAIR_MODELING_SPEC.md`)](./docs/HAIR_MODELING_SPEC.md) | Layered solid-strand geometry, bevel profiles, UV/proxy-normal rules & automated QA protocol |
| [Aila Hair System (`aila_hair_system.md`)](./docs/aila_hair_system.md) | Procedural 2048px hair atlas, `BVHTree` scalp cap, Kajiya-Kay shader & dual-layer physics |
| [Toon Skin & Head Polish (`aila_toon_and_head_polish.md`)](./docs/aila_toon_and_head_polish.md) | Soft-clamped multi-light cel shader, ellipsoid facial normals & forehead coverage |
| [Idle & Look-Around Animation (`aila_idle_and_look_around.md`)](./docs/aila_idle_and_look_around.md) | Procedural 2-bone IK posture fix, `quintic_smooth` look-around & instant interruption |
| [Over-The-Shoulder Camera (`over_the_shoulder_camera.md`)](./docs/over_the_shoulder_camera.md) | Camera-space OTS offset, wall-avoidance raycast, aim zoom & shoulder swap |
| [Vitals System Implementation (`vitals_system.md`)](./docs/vitals_system.md) | Decoupled pure-C# `VitalStat` / `HealthModel` / `StaminaModel`, ghost-bar HUD & verification |
| [Health System Design (`health_system_design.md`)](./docs/health_system_design.md) | Light-survival narrative feedback, damage sources, avatar expression hooks & save boundaries |
| [Inventory System Design (`inventory_system_design.md`)](./docs/inventory_system_design.md) | 24-slot grid model, stacking/unique rules, input locking & readable document schema |
| [Footstep System Design (`footstep_system_design.md`)](./docs/footstep_system_design.md) | Animation-event + displacement-fallback dual trigger, 3-tier surface resolution & non-repeating pitch pool |
| [NVIDIA DLSS & Reflex Integration (`dlss_and_reflex_integration.md`)](./docs/dlss_and_reflex_integration.md) | Drop-in `godot-latency-upscaling` Godot 4.8 patch, local build guide, camera-cut resets & RTX 4070 verification |
| [Realistic Ocean & Wave Physics (`ocean_system.md`)](./docs/ocean_system.md) | CPU/GPU-synced 8-wave Gerstner ocean, concentric Clipmap LOD, optical water shader, multi-probe buoyancy & seamless surf audio |
| [World Streaming & Optimization (`world_streaming_and_optimization.md`)](./docs/world_streaming_and_optimization.md) | Occlusion culling, async chunk preloading/unloading, fog distance clipping & pooled MultiMesh tree colliders |

---

## Curated Code Samples (`samples/`)

See [**`samples/README.md`**](./samples/README.md) for the complete annotated file index:

- **Shaders**: [`hair_strand.gdshader`](./samples/shaders/hair_strand.gdshader) · [`anime_cel_toon.gdshader`](./samples/shaders/anime_cel_toon.gdshader) · [`ocean_water.gdshader`](./samples/shaders/ocean_water.gdshader) · [`coastal_seabed.gdshader`](./samples/shaders/coastal_seabed.gdshader)
- **Rendering & Upscaling (DLSS / Reflex)**: [`godot48_latency_upscaling.patch`](./samples/rendering_and_upscaling/godot48_latency_upscaling.patch) · [`dlss_reflex_integration_excerpt.cs`](./samples/rendering_and_upscaling/dlss_reflex_integration_excerpt.cs) · [`dlss_camera_cut_reset.gd`](./samples/rendering_and_upscaling/dlss_camera_cut_reset.gd)
- **Ocean & Wave Physics**: [`OceanWaveParams.cs`](./samples/ocean_system/OceanWaveParams.cs) · [`OceanClipmapMesh.cs`](./samples/ocean_system/OceanClipmapMesh.cs) · [`BuoyancyBody3D.cs`](./samples/ocean_system/BuoyancyBody3D.cs) · [`OceanAmbientAudio.cs`](./samples/ocean_system/OceanAmbientAudio.cs)
- **Physics & Camera**: [`spring_bone_simulator_3d.gd`](./samples/physics_and_camera/spring_bone_simulator_3d.gd) · [`ots_camera_excerpt.gd`](./samples/physics_and_camera/ots_camera_excerpt.gd)
- **Vitals Pure-C# Architecture**: [`VitalStat.cs`](./samples/vitals_architecture/VitalStat.cs) · [`VitalsModel.cs`](./samples/vitals_architecture/VitalsModel.cs) · [`HealthModel.cs`](./samples/vitals_architecture/HealthModel.cs) · [`StaminaModel.cs`](./samples/vitals_architecture/StaminaModel.cs) · [`IDamageModifier.cs`](./samples/vitals_architecture/IDamageModifier.cs) (plus state, contract & snapshot DTOs)
- **Inventory Architecture**: [`Inventory.cs`](./samples/inventory_architecture/Inventory.cs) · [`InventorySlot.cs`](./samples/inventory_architecture/InventorySlot.cs) · [`ItemDefinition.cs`](./samples/inventory_architecture/ItemDefinition.cs)
- **World Streaming & Pooling**: [`WorldChunkManager.cs`](./samples/world_streaming/WorldChunkManager.cs) · [`TerrainTreeCollider_Excerpt.cs`](./samples/world_streaming/TerrainTreeCollider_Excerpt.cs)

---

## License

- Code samples under `samples/` are licensed under the **MIT License**.
- Visual media under `media/` and the private full project source, scenes, and assets remain **All Rights Reserved**. See [`LICENSE`](./LICENSE).
