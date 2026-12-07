# PICO Unity SDK - Design Rules (v3.4.0 + OS 6 / SDK 6.x Delta)

<!-- version-anchor: pkg=com.unity.xr.picoxr ver=3.4.0 source=manual note=pico-portal-docs -->

Advisory module, documentation only. The detailed sub-docs are anchored to **official PICO Unity Integration SDK v3.4.0** (crawled 2026-08-13, covering 2.5.0–3.4.0 with release notes back to 2.0.1). The SDK is closed source.

> **Generation Gate (SDK 3.x vs PICO OS 6 / SDK 6.x):** Check the installed `com.unity.xr.picoxr` version in `Packages/manifest.json` before writing code! Projects on **3.x (`2.5.0`–`3.4.0`)** follow the Integration SDK rules and sub-docs below. Projects targeting **PICO OS 6 / PICO Unity SDK 6.x (`6.0`/`6.1+`)** use the restructured **"One SDK, Three Modes"** architecture (see the 6.x delta below) — do **not** mix 3.x `PXR_*` legacy patterns into Spatial/OpenXR 6.x projects or invent unverified 6.x method signatures from memory.

## When to use

- Writing or reviewing PICO Unity Integration SDK code (`PXR_*` / `Pico.Platform`)
- Setting up a PICO XR project, or choosing PICO XR vs Unity OpenXR vs PICO Spatial mode (OS 6 / SDK 6.x)
- Video see-through, spatial anchors, spatial mesh, SecureMR, or platform services
- Migrating from SDK 2.x -> 3.x or assessing 3.x -> 6.x architecture differences

## Critical Rule Summary (Integration SDK v3.4.0)

| # | Rule | Details |
|---|------|---------|
| 1 | PICO XR plugin and Unity OpenXR plugin are mutually exclusive. With both enabled, only PICO XR takes effect. On OpenXR, another vendor's plugin stops the app from running. | [SETUP.md](SETUP.md) |
| 2 | `PXR_Manager` must be on **every scene**, including loading scenes. Since 3.1.0 only 64-bit (IL2CPP, ARM64) is supported, and the menu is `PICO`, not `PXR_SDK`. | [SETUP.md](SETUP.md) |
| 3 | `PXR_MotionTracking` methods return an **int status code** (`0` = success), not `bool`. `SetFoveationLevel` takes two parameters, and `None = -1`. | [API_REFERENCE.md](API_REFERENCE.md) |
| 4 | Legacy haptics (`SetControllerVibration`, `StartVibrateBy*`, `CreateHapticStream`, etc.) were deprecated in 3.2.0. Use `SendHapticImpulse`. | [VERSIONS.md](VERSIONS.md) |
| 5 | Call `StartSenseDataProvider` before any MR feature. Anchor handles die on restart, so persist only the **UUID**. To delete an anchor, `UnPersist` before `Destroy`. | [MR.md](MR.md) |
| 6 | Video see-through (3.x): no post-processing, no HDR under Vulkan, Clear Flags = Solid Color, background RGBA `(0,0,0,0)`. `EnableVideoSeeThrough` is delayed and must be re-called after resume. | [MR.md](MR.md) |
| 7 | Controllers and bare hands **cannot be tracked simultaneously**. Full-body motion capture and body trackers are mutually exclusive. | [INTERACTION.md](INTERACTION.md) |
| 8 | Check `CoreService.AsyncInitialize` at two levels (`IsError`, then `Success` or `AlreadyInitialized`). Rooms, matchmaking, leaderboards, and achievements also need `GameInitialize`. | [PLATFORM.md](PLATFORM.md) |
| 9 | Face tracking is an **official documentation contradiction** in v3.4.0 (APIs are Deprecated with no replacement class). State its status and **do not invent new APIs**. | [PITFALLS.md](PITFALLS.md) |
| 10 | Rendering conflicts (3.x): AppSW × BufferDiscards = tearing; AppSW × content protection = ghosting; LateLatching × composition layers = judder; super resolution + sharpening on one buffer: only super resolution applies. | [RENDERING.md](RENDERING.md) |

## PICO OS 6 / PICO Unity SDK 6.x Architecture Delta (Anti-Hallucination Guard)

PICO OS 6 introduced **PICO Unity SDK 6.x** (`6.0`/`6.1+` via UPM `com.unity.xr.picoxr` + PICO Portal Window), replacing the single-mode Integration SDK model with **"One SDK, Three Modes"**:
1. **PICO XR Mode:** Full-immersion single-app VR/MR pipeline (successor to 3.x PICO XR extensions, now layered over OpenXR).
2. **PICO Spatial Mode:** Multi-app spatial computing under PICO OS 6 (shared/full space windowing, spatial UI/cameras, `Shared Space Lumen Scale`, `PICO SpatialAdapter` asset conversion).
3. **Unity OpenXR Mode:** Standards-based OpenXR integration paired with Unity **XR Interaction Toolkit (XRI)**, **XR Hands**, and **AR Foundation**.

Key 6.x shifts vs 3.x:
- **Clean migration required:** Remove legacy standalone 3.x integration / OpenXR helper packages before installing 6.x to avoid namespace and Gradle conflicts; configure dependencies and target mode through the **PICO Portal Window**.
- **URP Foveated Rendering:** Disabling HDR is no longer strictly required when enabling ETFR / FFR on URP in 6.x (unlike 3.x's strict HDR restriction).
- **Expanded MR & Rendering:** Inclined plane detection (beyond horizontal/vertical), **Positional TimeWarp (PTW)**, **Keyboard Passthrough**, Shader Graph Subgraph / UV-flip fixes, and Spot Light support in Spatial Mode.
- **Closed-source rule still applies:** Because SDK 6.x is closed-source and not yet method-crawled into `API_REFERENCE.md`, inspect the installed package's C# headers or official 6.x docs before citing specific 6.x-only class/method signatures.

## Sub-doc Routing (v3.4.0 Crawled Corpus)

| Sub-doc | Read when |
|---------|-----------|
| [SETUP.md](SETUP.md) | Environment setup, plugin route, project settings, AndroidManifest, Project Validation, Building Blocks, AR Foundation |
| [RENDERING.md](RENDERING.md) | Foveated rendering, super resolution, composition layers, multiview, adaptive resolution, AppSW, Late Latching, URP, spatial audio |
| [INTERACTION.md](INTERACTION.md) | Controller input, haptics, gesture, eye/face/body tracking, body trackers, system keyboard |
| [MR.md](MR.md) | Video see-through, spatial anchors, spatial mesh, scene calibration, plane detection, MR safety, 2.5 -> 3.x MR migration |
| [SECUREMR.md](SECUREMR.md) | SecureMR framework (3.2.0+): Tensor, Operator, Pipeline, glTF rendering, Dynamic Texture, Readback, JS Operator |
| [PLATFORM.md](PLATFORM.md) | Platform services: init, accounts, achievements, leaderboards, IAP, DLC, cloud save, rooms, RTC, enterprise |
| [API_REFERENCE.md](API_REFERENCE.md) | Signature tables for the 9 core XR classes (with Deprecated flags), `PXR_Enterprise`, legacy disposition |
| [VERSIONS.md](VERSIONS.md) | Timeline (2.0.1–3.4.0), method-level added/removed/deprecated tables, 2.x -> 3.x migration |
| [PITFALLS.md](PITFALLS.md) | Deprecated API blacklist, signature traps, conflict matrix, build pitfalls, doc contradictions |

Other modules: general XR Interaction Toolkit → [xr](../xr/MODULE.md) · architecture → [architecture](../architecture/MODULE.md) · performance → [performance](../performance/MODULE.md).

## Usage Rules

1. If an API is not in the corpus (or the project is on SDK 6.x), state clearly that it is not in the crawled v3.4.0 corpus and verify against the installed package source — never fabricate signatures from memory.
2. Check [VERSIONS.md](VERSIONS.md) and the deprecated blacklist in [PITFALLS.md](PITFALLS.md) before writing any `PXR_Input` or `PXR_MotionTracking` call.
