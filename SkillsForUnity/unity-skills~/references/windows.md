# Windows background operation, PowerShell and Git Bash

## Keeping Unity in the background

Leave the Unity window restored. It can be unfocused or fully covered by other windows. When `/health?summary=1` reports `editorMinimized:true`, restore the window before capturing the Game View or a filmstrip. Windows can suspend the rendering surface while it is minimized to the taskbar. For offscreen rendering, use a camera with `source="camera"`. Window capture needs a live window surface.

The server posts a Win32 `WM_NULL` message to wake the Editor without taking focus. With background keep-alive enabled in Settings, Windows 11 is asked to honor timer resolution requests even under occlusion and to disable execution-speed throttling. If the combined request fails, UnitySkills retries execution speed alone for Windows 10 (1709+). Older systems can still prevent idle sleep during active work. See [Microsoft's process power controls](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-setprocessinformation).

External script edits silently set `pendingScriptChanges:true` without interrupting multi-file edits. Call `asset:refresh` once after all edits finish and poll its `waitUrl` (or, if a dependent skill returns `503 COMPILING`, poll `details.waitUrl` and retry on the same instance). If `assemblyReloadLocked` stays true, check for an Editor extension holding an assembly reload lock. See [compilation proof and recovery](protocol-observability.md#compilation-proof-and-recovery).

## Which shell you are in

- **Git Bash** (Claude Code on Windows runs its commands there): the root doc's `curl` one-liners work unchanged.
- **PowerShell** (the default in many other hosts): use `Invoke-RestMethod` as below. Check `$PSVersionTable.PSVersion`: Windows PowerShell 5.1 and PowerShell 7 differ in the traps.

## Traps

1. **`curl` is not curl in Windows PowerShell 5.1.** It is an alias of `Invoke-WebRequest`; call `curl.exe`. PowerShell 7 has no alias.
2. **JSON in arguments to native programs** (`curl.exe`, `python`): Windows PowerShell 5.1 drops the embedded double quotes (`{"name":"A"}` arrives as `{name:A}`), PowerShell 7.3+ keeps them, so no one quoting works on both. Use `Invoke-RestMethod` (a cmdlet, no native argument passing), `curl.exe -d "@body.json"`, or the Python CLI's `--params-file`.
3. **Body encoding.** Send the body as UTF-8 bytes (the helper below does): before PowerShell 7.4 a string body is not reliably UTF-8, so `"name":"箱子"` can arrive mangled. Keep `charset=utf-8` in the `-ContentType` too.
4. **`$` in double quotes expands.** `$ref` values such as `$0.entityId` must be single-quoted (or the whole JSON body in single quotes).
5. **BOM.** Windows PowerShell 5.1 `Set-Content -Encoding UTF8` writes a BOM (PowerShell 7 does not). The server and the Python CLI accept both.
6. **Asset paths use `/`** (`Assets/Scenes/Main.unity`) on every OS; `Join-Path` and `Resolve-Path` produce `\`, so convert.

## PowerShell equivalents of the root doc

Setup once per session: the port from `/health` probing (`8090`-`8100`) and the project name go in every write's `expectProject`.

```powershell
$u = 'http://localhost:<port>'
$q = '?expectProject=' + [uri]::EscapeDataString('MyProject')
function Invoke-Skill($path, $body) {
    $json = if ($body -is [string]) { $body } else { $body | ConvertTo-Json -Depth 10 -Compress }
    Invoke-RestMethod -Method Post -Uri "$u$path" -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($json))
}
Invoke-RestMethod "$u/health"   # currentMode, surfaceProfile, dryRunPolicy, instanceId
```

One call, targeting by `name` (or the exact `path` / `entityId`):

```powershell
Invoke-Skill "/skill/gameobject$q" @{ action = 'set_transform'; name = 'Crate'; posX = 4; posY = 1.5; posZ = -2 }
```

DryRun first (deletes: `operation` has `Delete`, including `gameobject:delete` / `component:remove`, asset or folder cleanup; every `mayTriggerReload` skill except the script writes `script:create` / `script:append` / `script:replace`, which execute directly; non-transactional multi-step writes; approval mode or a `dryRunPolicy`; or when unsure; see the root doc):

```powershell
Invoke-Skill "/skill/gameobject$q&mode=dryRun&wire=v2" @{ action = 'delete'; name = 'Crate' }
```

Batch, up to 50 steps in one request; `@{ '$ref' = '$0.entityId' }` reads step 0's result. `-Depth` must cover `steps` > step > `args` (the default 2 silently flattens it):

```powershell
$steps = @{ steps = @(
    @{ skill = 'gameobject'; args = @{ action = 'create'; name = 'Rig' } },
    @{ skill = 'component'; args = @{ action = 'add'; entityId = @{ '$ref' = '$0.entityId' }; componentType = 'Rigidbody' } }
) }
Invoke-Skill "/skills/batch$q" $steps
```

Add `&mode=dryRun&wire=v2` to preview, `&mode=transactional` for all-or-nothing.

A script: create (a failed validation writes nothing), then one GET of the returned `waitUrl`, already pinned to this Editor, that waits out compile and domain reload. During the reload the port refuses or answers 503, so the wait is retried. Read `waitUrl` from the response object, not from `ConvertTo-Json` text (Windows PowerShell 5.1 serializes with `JavaScriptSerializer`, which may escape the `&` in it):

```powershell
$source = @'
using UnityEngine;
public class Spin : MonoBehaviour { public float speed = 9f; void Update() { transform.Rotate(0, speed * Time.deltaTime, 0); } }
'@
$body = @{ action = 'create'; scriptName = 'Spin'; content = $source }
$r = Invoke-Skill "/skill/script$q" $body
$wait = $r.result.waitUrl
if ($wait) {
    for ($i = 0; $i -lt 30; $i++) {
        try { $job = Invoke-RestMethod "$u$wait" -TimeoutSec 150; if (-not $job.waitTimedOut) { break } }
        catch { Start-Sleep -Seconds 2 }
    }
    $job.status   # completed, or failed with errors in resultData.compilation
}
```

After editing C# files via PowerShell, Git Bash or external file tools, call `Invoke-Skill "/skill/asset$q" @{ action = 'refresh' }` once (add `forceRecompile = $true` only when timestamps did not change) and follow its `waitUrl` as above so Unity compiles and reloads once in the background. Check `resultData.compilation` for the outcome.

Responses are objects: read `$r.status`, `$r.errorCode`, `$r.suggestedFixes` directly instead of piping through `ConvertFrom-Json`.

## Python CLI with a parameter file

```powershell
Set-Content -Path params.json -Value '{"action":"create","name":"Crate","primitiveType":"Cube"}' -Encoding UTF8
python unity_skills.py --params-file params.json gameobject
```

`key=value` arguments after the skill name override keys from the file.

## Sources

- `curl` alias: [curl on Windows](https://learn.microsoft.com/windows/curl/); native argument quoting: [about_Parsing](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_parsing#passing-arguments-that-contain-quote-characters)
- Body encoding: [Invoke-RestMethod (5.1)](https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/invoke-restmethod?view=powershell-5.1), [Invoke-RestMethod (7.x)](https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/invoke-restmethod)
- `ConvertTo-Json` serializer: [ConvertTo-Json (5.1)](https://learn.microsoft.com/powershell/module/microsoft.powershell.utility/convertto-json?view=powershell-5.1)
- BOM: [about_Character_Encoding](https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_character_encoding)
