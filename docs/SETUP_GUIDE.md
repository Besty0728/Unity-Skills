# UnitySkills Setup & Usage Guide

> English | [中文](SETUP_GUIDE_CN.md)

---

## Requirements

- **Unity**: `2022.3+` (LTS recommended; Unity 6 fully supported)
- **Network**: localhost loopback (`127.0.0.1` / `localhost`)
- **Python** (optional): 3.9+ (stdlib only, no third-party packages required) for the Python client helper

> **Fastest Start (`npx skills`)**: Run `npx skills add Besty0728/Unity-Skills` to install the `unity-skills` skill first. When the AI first needs to operate your Unity project and no local server is running, it checks `Packages/manifest.json`, asks your permission to add `com.besty.unity-skills`, and writes a 15-minute one-shot signal under `Library/UnitySkills/` so Unity auto-starts the server once in safe **Auto** mode upon focusing/opening the Editor. Externally managed (`npx skills`) copies are skipped by Unity's auto-sync so ownership stays clean — update with `npx skills update` or take over manually in the AI Config tab.

> **v2.0.0 Efficiency Boost**: Schema caching + exponential backoff polling + BATCH-FIRST guidance → Token consumption ↓ 96%, simple task calls ↓ 75-83%. See [Release Notes](https://github.com/Besty0728/Unity-Skills/releases/tag/v2.0.0).

---

## 1. Install the Unity Package

Open Unity Editor:

```
Window → Package Manager → + → Add package from git URL
```

Choose one of the following:

| Channel | URL |
|---------|-----|
| **Stable** (main) | `https://github.com/Besty0728/Unity-Skills.git?path=/SkillsForUnity` |
| **Beta** (dev) | `https://github.com/Besty0728/Unity-Skills.git?path=/SkillsForUnity#beta` |
| **Pinned version** | `https://github.com/Besty0728/Unity-Skills.git?path=/SkillsForUnity#v2.8.1` |

You can also download a specific release from the [Releases page](https://github.com/Besty0728/Unity-Skills/releases).

---

## 2. Open the Panel & Start the Server

```
Window → UnitySkills          (or press Alt+Shift+U)
```

Then flip the server toggle switch in the top bar. On success, the Console will show:

```
[UnitySkills] REST Server started at http://localhost:8090/
```

To start the server whenever this project opens, enable **Settings → Server → Start on Editor launch**. This is opt-in. It needs **Auto-restart after compile** to stay on as well — otherwise the server won't come back after the first script change triggers a Domain Reload.

Verify with:

```bash
curl http://localhost:8090/health
```

> **Note**: Script compilation, Domain Reload, and certain asset operations will briefly make the server unreachable. This is normal Unity Editor behavior — wait a few seconds and retry.

---

## 3. Install AI Skills

### Recommended: One-Click Installer

```
Window → UnitySkills → AI Config tab
```

Select your AI tool and click **Install**. The installer copies the `unity-skills~/` template directory to the correct location. The installed files include:

```
SKILL.md                    # Main skill definition (AI reads this)
skills/                     # Per-module skill docs (54 REST module docs + 30 advisory = 84; 839 skills)
scripts/unity_skills.py     # Python client library
scripts/agent_config.json   # Agent configuration
references/                 # Unity development references
```

> **Auto-Sync on Package Update**: when the package version changes, every tool you already installed is refreshed to the new version on the next Editor load — you don't have to press Install again. Only existing installs are touched; a tool you never installed is never installed for you. Files are overwritten exactly as a manual Install would, so local edits to an installed copy are replaced. Each copy is stamped with the package version that produced it: a copy shared between projects (global scope) that is already at this version or newer — say, refreshed by another project on a newer package — is left untouched, so a project still on an older package never downgrades it. The panel's Update button follows the same rule and tells you when there is nothing to do; to force a reinstall, Uninstall first. Toggle it off under ⚙ Settings ▸ AI Tools.

> **Guide Line in Agent Instruction Files (opt-in, off by default)**: under ⚙ Settings ▸ AI Tools, "Write guide line to agent instruction files" makes Install and auto-sync also append one line — `When working on a Unity project, use Unity Skills.` — to each installed tool's root instruction file, so the AI proactively prefers Unity Skills. Project scope: `CLAUDE.md` for Claude Code, `AGENTS.md` shared by Codex / Antigravity / Cursor / OpenCode / Kimi Code. Global scope: `~/.claude/CLAUDE.md`, `~/.codex/AGENTS.md`, `~/.gemini/GEMINI.md`, `~/.config/opencode/AGENTS.md`, `~/.kimi-code/AGENTS.md` (Cursor has no reliable global mechanism and is skipped). Enabling the toggle writes to every installed tool immediately; disabling it removes the marked line again — a file that held nothing but the line is deleted.

> **Codex Note**: Antigravity and Codex share `.agents/skills/` in workspace mode — install once for either makes it available to both. Codex auto-discovers skills; no `AGENTS.md` declaration needed.
>
> **Antigravity migration**: the shared global directory for Antigravity App, CLI and IDE is `~/.gemini/config/skills/`. A legacy-only install under `~/.gemini/antigravity/skills/` still counts as installed, so Update and package auto-sync migrate both `unity-skills` and `unity-skills-eval` to the new directory before removing the old template files. User-added files are preserved. When both locations exist, a current or older canonical copy is refreshed before legacy cleanup; a newer canonical copy is left untouched and only the legacy copy is removed. A failed new install leaves the legacy copy intact. Global Uninstall cleans both locations.

> **Per-Scope Uninstall (v1.9.0+)**: Each agent card has a smart Uninstall button that adapts to install state — disabled when nothing's installed, single-button (with scope label) when only one scope is installed, or `Uninstall ▾` dropdown listing Project / Global when both are. Lets you remove just our skill from one scope without touching the other.

### Manual Installation

If one-click installation is not available for your tool, manually copy the contents of `SkillsForUnity/unity-skills~/` to your tool's skill directory.

**Common tool paths:**

| Tool | Workspace | Global |
|------|-----------|--------|
| Claude Code | `.claude/skills/` | `~/.claude/skills/` |
| Antigravity | `.agents/skills/` (shared with Codex) | `~/.gemini/config/skills/` (shared by App / CLI / IDE; also reads `~/.agents/skills/`) |
| Codex | `.agents/skills/` (shared with Antigravity) | `~/.agents/skills/` |
| Cursor | `.cursor/skills/` (also `.agents/skills/`) | `~/.cursor/skills/` (also `~/.agents/skills/`) |
| OpenCode | `.opencode/skills/` (also `.agents/skills/`) | `~/.config/opencode/skills/` (also `~/.agents/skills/`) |
| Kimi Code | `.kimi-code/skills/` (also `.agents/skills/`) | `~/.kimi-code/skills/` (or `$KIMI_CODE_HOME/skills/`; also `~/.agents/skills/`) |

### Supported AI Tools

The following tools have been officially tested:

| Tool | Status | Highlights |
|------|:------:|------------|
| **Antigravity** | ✅ | Open Agent Skills standard; shares `.agents/skills/` with Codex in workspace mode |
| **Claude Code** | ✅ | Intelligent skill intent recognition |
| **Codex** | ✅ | `$skill` explicit call + implicit intent; auto-discovers `.agents/skills/` |
| **Cursor** | ✅ | Auto-discovers `.cursor/skills/` and `.agents/skills/`; supports `/skill-name` explicit trigger; visible in Settings → Rules |
| **OpenCode** | ✅ | Native `.opencode/skills/` workspace and `~/.config/opencode/skills/` global discovery |
| **Kimi Code** | ✅ | Native `.kimi-code/skills/` project and `~/.kimi-code/skills/` user discovery (follows `$KIMI_CODE_HOME`); `/skill:unity-skills` explicit trigger; also scans `.agents/skills/` |

> ⚠️ **Universal Compatibility**: UnitySkills follows an open skill standard. **Any AI tool that can read markdown files and make HTTP requests** can use UnitySkills — not limited to the tools listed above. Simply copy the `unity-skills~/` directory contents to your tool's skill or prompt location and ensure the tool can reach `http://localhost:8090`.

---

## 4. Operating Modes (v1.9.0+)

UnitySkills enforces permissions on the **server side** (not just as AI routing hints), aligned with Claude Code permission modes. Switch modes from the ⚙ Settings button in `Window → UnitySkills` → **Server** section.

> Operating modes are one of four governance layers — the others are `?mode=dryRun` preview before execution, the JSONL audit trail after it, and typed workflow rollback when something goes wrong. See **Built for Trust** in the [README](../README.md) for how they fit together.

| Mode | Default for | Behavior |
|------|-------------|----------|
| **Approval** | — | AI calls FullAuto skill → server returns `MODE_RESTRICTED` + grant token → user approves → AI replays token via `POST /permission/grant` → skill runs |
| **Auto** | New installs | AI runs FullAuto skills directly; only NeverInSemi (auto-detected: `Delete` / `MayEnterPlayMode` / `MayTriggerReload` / `RiskLevel="high"` + ~5 fallback names) is blocked |
| **Bypass** | Upgrades from < v1.9 | Everything passes; only the high-risk `ConfirmationToken` gate stays |

**Two approval channels under Approval mode**:
- **Dialog** (default) — AI explains intent + grant token in chat; you say OK; AI replays the token
- **Panel** — toggle `Panel Approval Required` on; AI-issued grants only take effect after you click **[Approve]** in the Server section; premature AI grants return `GRANT_PENDING_APPROVAL`

**Zero-impact upgrade**: the plugin detects legacy `UnitySkills_*` EditorPrefs keys and keeps **Bypass** for existing users — pre-v1.9 Full-Auto behavior is preserved with no action required.

### Permission REST Endpoints

```bash
curl http://localhost:8090/permission/status      # currentMode / panelApprovalRequired / pending / granted
curl -X POST http://localhost:8090/permission/grant -d '{"token":"..."}'
curl -X POST http://localhost:8090/permission/approve -d '{"token":"..."}'    # panel-side
curl -X POST http://localhost:8090/permission/deny    -d '{"token":"..."}'    # panel-side
curl -X POST http://localhost:8090/permission/revoke  -d '{"skill":"..."}'    # revoke a granted skill
curl http://localhost:8090/permission/audit?limit=100
```

`GET /health` now also returns `currentMode` / `panelApprovalRequired` / `pendingCount` / `grantedCount` — AI agents can pull full permission state with a single call.

### Audit Log

All grants, revokes, restricted hits, and skill calls write to `Library/UnitySkillsAudit.jsonl` (per-project, not in Git, async append, 1MB rotation, 3 historical files kept).

Open the audit browser from the ⚙ Settings drawer → **View Audit Log** (or press Alt+Shift+L) for a Console-style browser:

- Filter by event type or free-text search
- Hover a row → click the trailing **✕** to delete that single entry
- Toolbar **🗑 Clear All** wipes the primary log + all rotated copies
- Both deletions write `audit_deleted` / `audit_cleared` tracer events back into the log — the act of deleting is itself audited, so the log remains a trust anchor

> ❌ Chat trigger words (e.g. `"full auto"` / `"semi-auto"`) are no longer recognized. Mode switches must go through the Server tab.

---

## 5. Python Client

### Basic Usage

```python
import unity_skills

# Check server status
unity_skills.health()

# Call a skill
unity_skills.call_skill("gameobject_create",
    name="MyCube", primitiveType="Cube", x=0, y=1, z=0)

# Get all available skills
unity_skills.get_skills()
```

### Filtered Queries & Recommendations

```python
# Filter skills by metadata
unity_skills.get_skills(category="GameObject", operation="Create")
unity_skills.get_skills(tags="batch")
unity_skills.get_skills(read_only=True)
unity_skills.get_skills(q="screenshot")

# Intent-based recommendation (server-side scoring)
unity_skills.find_skills("create red cube", top_n=5)

# Find skills that produce a specific output
unity_skills.get_skill_chain("instanceId")
```

### Workflow Context

```python
# Group operations for batch undo/redo
with unity_skills.workflow_context("Build Scene", "Create player and environment"):
    unity_skills.call_skill("gameobject_create", name="Player")
    unity_skills.call_skill("component_add", name="Player", componentType="Rigidbody")
# All operations can be rolled back with workflow_undo_task
```

Snapshots are tiered (created / moved / deleted / modified / setting) and asset bytes are kept in a deduplicated content-addressed store rather than embedded in the history JSON, so history stays small and auto-cleans itself. Deletes now restore fully, including `.cs` scripts. **Editor/project setting operations are now revertible too** — e.g. quality level, render pipeline, physics gravity/layer collisions, debug defines, console toggles, and added tags. Use `workflow_clear_history` to wipe all tracking data (irreversible; does not undo already-applied changes).

**Known limitations:** `scene_save` undo restores the on-disk `.unity` file, so an already-open scene needs a manual Reload Scene; objects created in a never-saved scene lose their identity across an Editor restart and will be reported as failed on undo; external side effects such as Package Manager operations cannot be rolled back.

### CLI Usage

```bash
python unity_skills.py --list
python unity_skills.py gameobject_create name=MyCube primitiveType=Cube
```

---

## 6. REST API

### Direct HTTP Calls

```bash
# Health check
curl http://localhost:8090/health

# Get all skills
curl http://localhost:8090/skills

# Filter skills
curl "http://localhost:8090/skills?category=GameObject&operation=Create"

# Intent-based recommendation
curl "http://localhost:8090/skills/recommend?intent=create+cube&topN=5"

# Execute a skill
curl -X POST http://localhost:8090/skill/gameobject_create \
  -H "Content-Type: application/json" \
  -d '{"name":"MyCube","primitiveType":"Cube","x":1,"y":2,"z":3}'
```

### Response Format

All skills return a unified format:

```json
{
  "status": "success",
  "result": {
    "success": true,
    "name": "MyCube",
    "instanceId": 12345,
    "position": {"x": 1, "y": 2, "z": 3}
  }
}
```

---

## 7. Key Concepts

### Domain Reload & Temporary Unavailability

The following operations may trigger Unity compilation and briefly interrupt the server:

- `script_create`, `script_append`, `script_replace`
- `debug_force_recompile`, `debug_set_defines`
- Some `asset_import` / `asset_reimport` / `asset_move` operations
- Package install/remove

**Recommended handling**: Wait a few seconds, then call `wait_for_unity()` or use `call_skill_with_retry()`.

### Batch-First Principle

When operating on 2+ objects, always prefer `*_batch` skills:

```python
# ✅ Good — single request
unity_skills.call_skill("gameobject_create_batch", items=[
    {"name": "A", "primitiveType": "Cube", "x": -1},
    {"name": "B", "primitiveType": "Cube", "x": 1},
])

# ❌ Avoid — multiple requests
for name in ["A", "B"]:
    unity_skills.call_skill("gameobject_create", name=name)
```

### Multi-Instance Routing

When multiple Unity projects are open simultaneously:

```python
unity_skills.set_unity_version("2022.3")   # Route by Unity version
unity_skills.list_instances()               # Enumerate all instances
```

### Unified Job Model

Long-running or reload-prone operations such as batch execution, test runs, package management, and script mutations now return a unified `jobId`.

```python
job = unity_skills.call_skill("script_create", name="PlayerController")
unity_skills.get_job_status(job["jobId"])
unity_skills.wait_for_job(job["jobId"], timeout=90)
```

`test_get_result(jobId)` is still available as a compatibility wrapper, but `job_status`, `job_logs`, `job_list`, `job_wait`, and `job_cancel` are now the primary async APIs.

---

## 8. Troubleshooting

| Problem | Symptom | Solution |
|---------|---------|----------|
| Connection refused | `Cannot connect to http://localhost:8090` | Check if server is started; may be in compilation / Domain Reload |
| Request timeout | No response after 15 minutes | Check if it's a long-running task; increase timeout in Unity panel |
| Empty skill list | `/skills` returns error | Check Console for compilation errors |
| Disconnect after script creation | Server unreachable after `script_create` | Normal — wait for compilation, then retry |
| Wrong instance | Request hits wrong project | Use `set_unity_version()` or connect by project name |
| Workflow state mismatch | Client/server state diverged | Read `workflow_session_status`; client has built-in recovery |
| Permission denied | Response has `errorCode: MODE_RESTRICTED` / `MODE_FORBIDDEN` / `GRANT_PENDING_APPROVAL` | Check current mode at `GET /permission/status`; in Approval mode replay the grant token; if `Panel Approval Required` is on, user must click Approve in the Server tab |

---

## 9. References

| Resource | Description |
|----------|-------------|
| [README.md](../README.md) | Project overview (English) |
| [README_CN.md](../README_CN.md) | Project overview (Chinese) |
| [SKILL.md](../SkillsForUnity/unity-skills~/SKILL.md) | Complete skill API reference |
| [CHANGELOG.md](../CHANGELOG.md) | Version history |
| [AGENTS.md](../AGENTS.md) | AI agent project overview |
