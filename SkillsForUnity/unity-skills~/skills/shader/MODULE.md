# Unity Shader Skills

Create, search, inspect, delete, and analyze handwritten `.shader` (ShaderLab/HLSL) files and global shader keywords via the unified `shader` skill. Fetch full action schemas with `GET /skills/schema?names=shader&wire=v2` (or narrow with `&action=create`); execution and dryRun rules: root [SKILL.md](../../SKILL.md). For node-based graphs use [shadergraph](../shadergraph/MODULE.md).

## When to use
- Creating handwritten Built-in or URP `.shader` files
- Listing project `.shader` assets or looking up a shader by exact name (`Shader.Find`)
- Reading shader source code, property declarations, keyword spaces, compile errors, or subshader/pass counts
- Querying or toggling Unity global shader keywords

## Rules
- **`template` vs `urpType` on `create`**:
  - `template` is **verbatim ShaderLab/HLSL source code**, not a preset name (passing `template="Standard"` writes the literal word `Standard` into the file).
  - For a built-in URP HLSL preset, omit `template` and pass `urpType: "Unlit"` or `"Lit"`.
  - Omitting both `template` and `urpType` writes a default Built-in unlit shader (`_MainTex` and `_Color`).
- **Case-sensitive shader names**: Pass exact Unity shader names such as `"Standard"` or `"Universal Render Pipeline/Lit"` (not `"standard"` or `"URP Lit"`), or pass the `.shader` asset path under `Assets/`.
- **Properties vs material values**: `shader(action="info")` returns property declarations (name, type, description), not per-material values. Material values, shader reassignment, and per-material keywords belong to `material` in [material](../material/MODULE.md).
- **Operating mode**: `list`, `info`, `compile_check`, `keywords`, and `variant_analysis` are read-only (`SemiAuto`). `create` and `global_keywords` are `FullAuto`. `delete` carries `Operation.Delete` / `high` risk (`NeverInSemi`).

## Pitfalls
- Assigning a shader to a material or editing material color/texture/float properties is handled by `material(action="patch")`, not `shader`.
- `info` reads property declarations by default (`includeProperties=true`); pass `includeSource=true` (or `shaderPath`) to also read raw UTF-8 `.shader` source lines.
- `global_keywords` sets a keyword when `enabled` is supplied, checks one keyword when only `keyword` is supplied, and lists active global keywords when `keyword` is omitted.

### shader

Unified handwritten shader file and global keyword skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Purpose |
|---|---|---|
| `create` | FullAuto | Create a `.shader` file (`shaderName`, `savePath`, `template?` verbatim source, or `urpType?`: `Unlit\|Lit`) |
| `list` | SemiAuto (RO) | List project `.shader` assets (`filter?`, `limit?`) or exact `Shader.Find` lookup (`searchName`) |
| `info` | SemiAuto (RO) | Inspect shader property declarations (`shaderNameOrPath`) and/or source text (`shaderPath`, `includeSource?`, `includeProperties?`) |
| `delete` | NeverInSemi | Delete a `.shader` asset to trash with workflow rollback (`shaderPath`) |
| `compile_check` | SemiAuto (RO) | Inspect shader compilation messages and error count (`shaderNameOrPath`) |
| `keywords` | SemiAuto (RO) | List local/global keyword space defined by a shader (`shaderNameOrPath`) |
| `global_keywords` | FullAuto | Query active global keywords (omit args), check one (`keyword`), or toggle (`keyword`, `enabled`) |
| `variant_analysis` | SemiAuto (RO) | Inspect subshader count and total pass count (`shaderNameOrPath`) |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Shader name or `.shader` path not found. Locate exact names/paths via `shader(action="list")`. |
| `MISSING_PARAM` | Missing `action`, `shaderName`/`savePath`, `shaderPath`, or `shaderNameOrPath`. Query `GET /skills/schema?names=shader&wire=v2`. |
| `SEMANTIC_INVALID` | Invalid `savePath` outside `Assets/`, existing file, or unsupported `urpType` (only `Unlit` or `Lit`). |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
