# Netcode for GameObjects - Design Rules

<!-- version-anchor: pkg=com.unity.netcode.gameobjects ver=2.14.0 source=unity-registry major=2 -->

**Version scope:** `com.unity.netcode.gameobjects` **2.x** LTS line (validated through **`2.14.0`**, Unity 6000.0+), with a migration warning for **NGO `3.0.0`–`3.2.1`** (Unity `6000.7.0b1+` only).

Advisory module. Every core rule is distilled from `com.unity.netcode.gameobjects` 2.x source with file/line anchors so agents do not hallucinate 1.x or 3.x APIs onto 2.x projects.

## When to use

Load before writing or reviewing any of:
- `NetworkBehaviour` scripts (`OnNetworkSpawn` / `OnNetworkDespawn` / RPCs / `NetworkVariable` / `NetworkList`)
- `NetworkManager` startup / shutdown / Distributed Authority / `OnSessionOwnerPromoted` / scene switching
- `NetworkObject` `Spawn` / `Despawn` / `ChangeOwnership` / `TrySetParent` / `AllowOwnerToParent`
- `NetworkTransform` (`UseHalfFloatPrecision`, `TickSyncChildren`) and `NetworkRigidBodyBase` velocity sync
- `UnityTransport` configuration (direct connect / Relay)
- Any code branching on `IsHost` / `IsServer` / `IsClient` / `IsOwner` / `HasAuthority`

## Critical Rule Summary (memorize even if you skip the sub-docs)

| # | Rule | Source anchor |
|---|------|---------------|
| 1 | `Spawn()` / `Despawn()` must be called on Server/Host (or Session Owner in Distributed Authority); non-authoritative client calls fail. | `Runtime/Core/NetworkObject.cs:1884, 1921` |
| 2 | `OnNetworkSpawn()` runs **before** Unity `Start()` and **after** `Awake`/`OnEnable`. | `Runtime/Core/NetworkBehaviour.cs:704` + `InvokeBehaviourNetworkSpawn` callers |
| 3 | Legacy `[ServerRpc]` method names **must** end with `ServerRpc`; `[ClientRpc]` must end with `ClientRpc` (ILPP enforced at compile time). | `Editor/CodeGen/` ILPP validators |
| 4 | Universal `[Rpc(SendTo.X)]` has no suffix constraint; `SendTo` has 11 values (`Server`, `Owner`, `NotOwner`, `ClientsAndHost`, `Authority`, `NotAuthority`, ...). | `Runtime/Messaging/RpcTargets/RpcTarget.cs:9-80` |
| 5 | `PlayerPrefab` needs a `NetworkObject`; `NetworkManager` registers it automatically at startup, so a prefab list entry is only needed for overrides. | `Runtime/Configuration/NetworkConfig.cs:40` + `Runtime/Spawning/NetworkPrefabHandler.cs:452` |
| 6 | **Nested NetworkObjects in prefabs are forbidden.** Reparent at runtime via `TrySetParent` (set `NetworkObject.AllowOwnerToParent` when owner-authoritative clients reparent). | `Runtime/Core/NetworkObject.cs:2135-2215` |
| 7 | `NetworkVariable<T>` requires `T` to be `unmanaged` or implement `INetworkSerializable`. `string`, `List<>`, and `class` are rejected. | `Runtime/NetworkVariable/NetworkVariable.cs:12` + ILPP |
| 8 | `NetworkList<T>` requires `T : unmanaged, IEquatable<T>`. It is NOT `NetworkVariable<List<T>>`. | `Runtime/NetworkVariable/Collections/NetworkList.cs:14` |
| 9 | `NetworkSceneManager.LoadScene` / `UnloadScene` is Server/Session-Owner only. | `Runtime/SceneManagement/NetworkSceneManager.cs:1496, 1252` |
| 10 | `UnityTransport.SetRelayServerData` and `SetConnectionData` are **mutually exclusive**; call only one. | `Runtime/Transports/UTP/UnityTransport.cs:776-897` |

## 2.13.3 – 2.14.0 Additions (Unity 6000.0+ LTS Line)

- **`NetworkTransform.UseHalfFloatPrecision`**: compresses position/rotation/scale to 16-bit half-floats (~50% bandwidth reduction); 2.13+/2.14 refined stationary non-authoritative jitter and maintains ~1 mm resolution consistency across world distances.
- **`NetworkTransform.TickSyncChildren`**: forces parented child `NetworkObject` transforms to synchronize on the exact same tick as the root parent, eliminating parent/child visual stutter.
- **`NetworkObject.AllowOwnerToParent`**: allows the client owner to manage runtime parenting hierarchies dynamically (pair with `SwitchTransformSpaceWhenParented` for smooth owner-authoritative motion).
- **`NetworkManager.OnSessionOwnerPromoted`** (`Action<ulong>` / `OnSessionOwnerPromotedDelegateHandler`): fires across peers when Distributed Authority promotes a client to session owner.
- **`NetworkRigidBodyBase` velocity API**: use `linearVelocity` / `angularVelocity` (aligned with Unity 6 `Rigidbody.linearVelocity`) rather than obsolete `Rigidbody.velocity`.

## WARNING — NGO 3.0.0 – 3.2.1 (Unity 6000.7 Beta Only)

UnitySkills C# `netcode` skills stay pinned to **`[2.0,3.0)`** (`NETCODE_GAMEOBJECTS` asmdef define) for Unity 6000.0–6000.6 stability. Do **not** upgrade a Unity 6.0–6.6 project to NGO 3.x:
- **Hard engine & package requirements**: NGO `3.0.0`–`3.2.1` requires **Unity `6000.7.0b1+`** (`6000.7.0b8+` for `3.2.x`) and pulls in **`com.unity.netcode` 7.x (Netcode for Entities, Entities, Burst, Collections)** plus `com.unity.transport 6.7.0`.
- **Editor assembly renames**: `Unity.Netcode.Editor` -> `Unity.Netcode.GameObjects.Editor` (same `Unity.Netcode.GameObjects.*` prefix for `CodeGen`, `PackageChecker`, `Tests`). Any `.asmdef` referencing `Unity.Netcode.Editor` breaks on 3.x.
- **Namespace moves (timing types)**: `NetworkTime`, `NetworkTimeSystem`, and `NetworkTickSystem` moved from `Unity.Netcode` to **`Unity.Netcode.GameObjects.Timing`**.
- **Stricter compiler enforcement**: APIs that were `[Obsolete]` warnings in 2.x are compile **errors** in 3.x.
- **Unity 2022.3 LTS note**: NGO 2.x requires Unity `6000.0+`; Unity 2022.3 projects are capped on NGO **1.x** (latest `1.15.1`), which lacks `[Rpc(SendTo.X)]`, `SendTo.Authority`, and Distributed Authority.

## Sub-doc Routing

| Sub-doc | When to read |
|---------|--------------|
| [LIFECYCLE.md](LIFECYCLE.md) | Lifecycle, callback ordering, `Awake`/`OnNetworkSpawn`/`Start` differences |
| [OWNERSHIP.md](OWNERSHIP.md) | `IsOwner`/`IsServer`/`IsHost` permission matrix, `ChangeOwnership`, Distributed Authority |
| [RPC.md](RPC.md) | Choosing RPC attributes, `SendTo` semantics, `RpcInvokePermission`, deprecated paths |
| [VARIABLES.md](VARIABLES.md) | `NetworkVariable`/`NetworkList` init and serialization constraints |
| [SPAWNING.md](SPAWNING.md) | Prefab registration -> `Spawn` -> `Despawn`, `GlobalObjectIdHash`, `SpawnAsPlayerObject` |
| [SCENE.md](SCENE.md) | `NetworkSceneManager`, `EnableSceneManagement`, in-scene object sync |
| [TRANSPORT.md](TRANSPORT.md) | `UnityTransport` direct / Relay configuration; removed `DebugSimulator` |
| [PITFALLS.md](PITFALLS.md) | 30 concrete hallucination pitfalls |

## Routing to Other Modules

- Generating `NetworkBehaviour` scripts or configuring scene network components → use the `netcode` REST module
- Architecture decisions (Server-authoritative vs Distributed Authority) → [architecture](../architecture/MODULE.md)
