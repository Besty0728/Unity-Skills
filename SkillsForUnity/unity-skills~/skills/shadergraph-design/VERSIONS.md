# Version Matrix

Sub-doc of [shadergraph-design](MODULE.md). This file exists to stop version hallucination between Unity 2022.3 LTS (`com.unity.shadergraph@14.0.12`) and Unity 6 (`17.0`–`17.5`, validated on `17.3.0` / `6000.3.9f1`).

## Validated Versions

Current live validation environments used by this repo:

- Unity 6 (`6000.3.9f1`, `com.unity.shadergraph@17.3.0`, URP `17.3.0`)
- Unity 2022.3 LTS (`2022.3.62f2`, `com.unity.shadergraph@14.0.12`, URP `14.0.12`)
- All portability claims below are constrained by these two real environments plus the checked source trees.

| Area | Unity 2022.3 / ShaderGraph 14.0.12 | Unity 6 / ShaderGraph 17.x (17.3.0) |
|------|------------------------------------|-------------------------------------|
| `GraphData.AddNode / RemoveNode / Connect / RemoveEdge` | Present | Present |
| `AbstractMaterialNode.drawState.position` | Present | Present |
| `AbstractMaterialNode.GetInputSlots/GetOutputSlots` | Present | Present |
| `SlotReference(node, slotId)` shape | Present | Present |
| Shared 28-node editing subset | Present | Present |
| `AppendVectorNode` | Not exposed by installed SG14 package | Present |
| `GraphTemplates/` package directory | Commonly absent | Present in package |
| URP Fullscreen Graph integration | Legacy `ScriptableRenderPass.Execute` | URP **RenderGraph** (`RecordRenderGraph` + `Blitter`) |
| Current skill strategy | Blank fallback + reflection write | Template copy when available + reflection write |

## Concrete Differences That Matter

### 1. Template availability differs

- Unity 2022.3 `com.unity.shadergraph@14.0.12` often does not expose `GraphTemplates/`.
- Unity 6 `17.x` packages include built-in templates (URP Lit, Unlit, Sprite, Fullscreen, Decal).
- Consequence: creation advice must not assume named templates are portable. Query first; otherwise fall back to a blank graph.

### 2. Editing primitives are stable across both versions

The current implementation depends on these shared editor types:
- `GraphData`
- `AbstractMaterialNode`
- `SlotReference`

These allow low-level node operations on both 14.x and 17.x without hard-linking to internal assemblies.

### 3. Guidance must stay inside the cross-version overlap

The shared node subset is intentionally limited to nodes confirmed in both runtime environments. `AppendVectorNode` exists in Unity 6 (`17.x`) but is not exposed by `14.0.12`. If a proposal needs it (or Unity 6 RenderGraph fullscreen passes), state explicitly that the graph is Unity 6 only.

## Practical Portability Rules

- Prefer simple arithmetic/dataflow chains if the graph must move between Unity 2022.3 and Unity 6.
- Keep sampler logic explicit with `SamplerStateNode` when deterministic authoring matters.
- Keep blackboard property reference names stable (`_BaseColor` on URP, `_Color` on Built-in Standard); `PropertyNode` binding depends on the actual property reference name.
- Treat template-dependent setup as optional, and treat live inspected node/slot structure as authoritative.
