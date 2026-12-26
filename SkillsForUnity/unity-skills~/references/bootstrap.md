# Bootstrap — First-Run Unity Environment Check & UPM Setup

Read this file **only** when `localhost:8090-8100` is unreachable, `~/.unity_skills/registry.json` has no `reloading` entry for this project, **and** the user's task requires operating the Unity Editor.

> **Never read or run this for pure Unity design/architecture questions** (answer those directly from `skills/INDEX.md` and `*-design` modules without asking to install anything).

## Fast Deterministic Path (Recommended)

Prefer the zero-dependency bundled helper `scripts/unity_skills.py` (Python 3.9+ stdlib only) instead of hand-editing JSON:

1. **Diagnose workspace & running Editors** (read-only):
   ```bash
   python3 <skill-dir>/scripts/unity_skills.py --doctor
   ```
   Checks Unity projects (root + up to 2 subfolder levels), `Packages/manifest.json`, `git`, active Editors, and IDE skill copies.
2. **Preview UPM setup** (dry-run, writes nothing):
   ```bash
   python3 <skill-dir>/scripts/unity_skills.py --bootstrap [--project <dir>] [--beta]
   ```
3. **Ask for explicit user approval**, showing the returned `manifestPath`, `dependencyEntry`, and `signalPath`.
4. **Apply & wait for auto-connect** (only after user approval):
   ```bash
   python3 <skill-dir>/scripts/unity_skills.py --bootstrap --apply [--project <dir>] [--beta] --wait-seconds 120
   ```
   Atomically updates `Packages/manifest.json` (never overwrites an existing entry), writes the 15-minute one-shot `Library/UnitySkills/bootstrap_autostart.json` signal, and polls `/health?summary=1` while asking the user to open/focus Unity.

## Manual Fallback Rules

If you cannot run the helper script directly, follow the exact rules below:

## 1. Locate the Unity project

Inspect the workspace root (and up to 2 levels of subdirectories if the root is a monorepo) for a folder containing both:
- `ProjectSettings/ProjectVersion.txt`
- `Packages/manifest.json`

- **0 projects found**: tell the user no Unity project was detected in this workspace and stop. Do not create project files.
- **Multiple Unity projects found**: list their relative paths and ask the user which project to target before touching any file.

## 2. Check `Packages/manifest.json`

Read `<project>/Packages/manifest.json` and check `dependencies["com.besty.unity-skills"]`:

- **Already present** (Git URL, `file:...`, tarball, or OpenUPM): **never overwrite or edit `manifest.json`**.
  - If the user uses Unity CLI cold start, follow [protocol-unity-cli.md](protocol-unity-cli.md).
  - Otherwise tell the user the package is already installed and ask them to open the Unity project and turn on the server in **Window > UnitySkills** (`Alt+Shift+U`).
- **Missing**: continue to Step 3.

## 3. Ask for explicit user approval (mandatory)

Never modify `Packages/manifest.json` silently. Before editing anything, clearly show the user:
1. The exact file path: `<project>/Packages/manifest.json`
2. The exact dependency entry to add (Stable `main` by default; note that `#beta` can be used if they prefer beta):
   ```json
   "com.besty.unity-skills": "https://github.com/Besty0728/Unity-Skills.git?path=/SkillsForUnity"
   ```
3. That you will also write a one-shot, 15-minute TTL signal file at `<project>/Library/UnitySkills/bootstrap_autostart.json` so the newly imported package starts its local REST server once in the default safe **Auto** mode (deleted automatically on consumption; never runs in `batchmode`).

Wait for explicit confirmation. If the user declines, stop or offer manual instructions (Package Manager -> Add package from git URL).

## 4. Apply cleanly (after approval)

1. Verify `git --version` succeeds on this machine (Unity Package Manager requires Git on `PATH` for Git URL dependencies). If `git` is missing, inform the user instead of breaking `manifest.json`.
2. Edit `<project>/Packages/manifest.json` cleanly, preserving existing indentation and all other dependencies, adding `"com.besty.unity-skills"` under `"dependencies"` (use the user's chosen URL if they asked for `#beta` or a specific tag).
3. Create `<project>/Library/UnitySkills/bootstrap_autostart.json` (UTF-8, no BOM):
   ```json
   {
     "schemaVersion": 1,
     "createdAtUtc": "<current ISO-8601 UTC timestamp, e.g. 2026-12-26T08:00:00Z>",
     "ttlSeconds": 900,
     "source": "skill-bootstrap"
   }
   ```

## 5. Hand off & connect

1. Tell the user the UPM dependency has been added and ask them to **open or focus the Unity Editor window** so Unity Package Manager resolves and compiles the package.
2. Poll `GET /health?summary=1` across ports `8090`-`8100` (matching the target project path/name) for up to ~90-120 seconds while Unity imports and compiles.
3. Once `/health?summary=1` answers for this project, verify `instanceId` and `currentMode` (defaults to `auto`), then seamlessly continue the original task.
4. If the poll times out (for example Unity is closed or still downloading packages), pause cleanly and ask the user to let you know once Unity finishes importing (or after toggling **Window > UnitySkills**).
