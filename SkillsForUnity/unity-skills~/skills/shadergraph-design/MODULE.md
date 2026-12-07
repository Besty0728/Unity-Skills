# ShaderGraph - Design Rules

<!-- version-anchor: pkg=com.unity.shadergraph ver=17.3.0 source=manual note=unity-editor-bundled -->

**Version scope:** ShaderGraph **14.0.12** (Unity 2022.3 LTS) and **17.0 – 17.5** (Unity 6 `6000.0`–`6000.5`, validated on `17.3.0` / `6000.3.9f1` bundled with the Unity Editor). Read the sub-docs below before writing graph advice.

Advisory module. Read this before giving Shader Graph guidance so recommendations stay anchored to actual package/source behavior across both 2022.3 LTS and Unity 6 URP/HDRP.

## Source Scope

Validated against:
- `com.unity.shadergraph@14.0.12` package source (Unity 2022.3 LTS)
- `com.unity.shadergraph@17.3.0` (Unity 6 `6000.3` URP/Graphics source tree)
- Runtime/editor behavior in this repo's `shadergraph` skills and dual-version test environments

Core anchors:
- `Editor/Data/Graphs/GraphData.cs`
- `Editor/Data/Nodes/AbstractMaterialNode.cs`
- `Editor/Data/Interfaces/Graph/SlotReference.cs`
- Specific node files under `Editor/Data/Nodes/...`

## When to use

Load before:
- Designing a new Graph or SubGraph architecture across Built-in, URP, or HDRP
- Reviewing a proposed Shader Graph node chain or Unity 6 URP RenderGraph compatibility
- Advising on blackboard properties, keywords, samplers, or SubGraph boundaries
- Suggesting graph edits through the constrained `shadergraph` skills

## What This Module Assumes

- Graph editing is limited to the safe node whitelist reported by the `shadergraph` inspect/supported-nodes action.
- Guidance must stay inside what Unity 2022.3 (14.x) and Unity 6 (17.x) both support unless the project is confirmed to be Unity 6 only.
- Live graph inspection is the fact source for current `nodeId`, `slotId`, and live topology.
- The practical cross-version overlap is 28 nodes across 14.x and 17.x; `AppendVectorNode` is Unity 6 (17.x) only in live validation.

## Unity 6 (17.x) Cross-Pipeline Notes

- **URP RenderGraph (Unity 6 default):** Surface Shader Graphs compile cleanly under RenderGraph without custom pass changes, whereas fullscreen Shader Graphs used in custom `ScriptableRenderFeature` passes must consume `RenderGraph` / `Blitter` textures rather than legacy `ScriptableRenderPass.Execute` `CommandBuffer.Blit`.
- **Target portability:** Keep graphs on `UniversalTarget` (URP) or `BuiltInTarget` matching the active render pipeline; changing targets mutates Master Stack blocks and may drop pipeline-specific outputs (e.g., URP Decals / Fullscreen / HDRP Diffusion Profile).
- **Color property convention:** URP Lit / Unlit Shader Graphs default to `_BaseColor` (whereas Built-in Standard uses `_Color`); match the graph's actual Blackboard reference name rather than assuming `_Color`.

## Sub-doc Routing

| Sub-doc | Read when |
|---------|-----------|
| [VERSIONS.md](VERSIONS.md) | Version differences (14.0.12 vs Unity 6 17.x) and portability rules |
| [NODES.md](NODES.md) | Supported node subset and editable fields |
| [RECIPES.md](RECIPES.md) | Patterns the current skill subset can actually build |
| [PITFALLS.md](PITFALLS.md) | Reviewing a graph or checking hidden costs / bad advice |
| [REVIEW.md](REVIEW.md) | Checklist for judging a Shader Graph plan |

## Hard Rules

- Do not recommend nodes outside the current whitelist unless you explicitly state the `shadergraph` skills cannot create them automatically.
- Never reference "editing by node name"; the serializer and skills address nodes by `nodeId` and `slotId`.
- Do not assume Unity 2022.3 ships `GraphTemplates/` inside the package; query availability first or create from a blank graph.
- Do not instruct mutation of Master Stack, Target, Context, Block, or SubGraph output topology through low-level node edits unless supported by the target settings action.
- For `PropertyNode`, create or verify the Blackboard property first; the node binds a real property GUID/reference, not an arbitrary string.
- Prefer small SubGraphs for reuse and portability, keeping their internal nodes inside the cross-version subset if both 2022.3 and Unity 6 must edit them.

When in doubt, cite the source path or inspect the live graph structure first.
