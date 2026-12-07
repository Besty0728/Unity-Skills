### addressables

Exact request schemas are available through `GET /skills/schema?names=addressables&wire=v2`. Each action is sent to `POST /skill/addressables` in the JSON body.

#### build

`AddressableAssetSettings.BuildPlayerContent()` for the **current** build target. Long-running and blocking: it runs on the Editor main thread and is not an async job.
**Parameters:** None
Returns `success`, `duration` (seconds), and `message`. On a build failure it returns `success: false` with `duration` and the build system's `error`; on an exception it returns `success: false` with `error` and `details`.

#### check_installed

Probe for the package and the settings asset. **The only skill that works without either.** Call it first.
**Parameters:** None
Returns `installed`, `configured`, `packageId`, and a `hint` naming the next action. When installed it adds `version` (from `PackageInfo.FindForAssembly`) and `settingsPath` (null when `configured` is false).

#### entry

Add an asset to a group by asset path, optionally under a custom address.

| Parameter | Type | Required | Description |
|---|---|---|---|
| `assetPath` | string | Yes | Project-relative path, e.g. `Assets/Prefabs/Enemy.prefab`. Resolved via `AssetPathToGUID`; a miss returns `Asset not found`. |
| `groupName` | string | Yes | Target group. Matched **case-insensitively**; a miss returns `Group not found` with `addressables:group` as the suggested fix. |
| `address` | string | No | Custom address. Omit to keep the address Addressables assigns (the asset path for a new entry, the existing address for one being moved). |

Returns `assetPath`, `groupName`, `address` (the final address read back off the entry) and `guid`.

#### create_group

Create a group with the standard `BundledAssetGroupSchema` + `ContentUpdateGroupSchema` pair. Not set as the default group and not read-only.

| Parameter | Type | Required | Description |
|---|---|---|---|
| `groupName` | string | Yes | Desired group name. Rejected when blank. |

Returns `groupName` (**the name that actually landed on disk**), `requestedName`, `renamed`, `guid`, and a `note` when the two differ. The skill renames on collision instead of failing: always use the returned `groupName` in follow-up calls.

#### delete_group

Remove a group from the settings asset.

| Parameter | Type | Required | Description |
|---|---|---|---|
| `groupName` | string | Yes | Matched case-insensitively. The default group is refused (`Cannot delete default group`). |

Returns `groupName` and `deleted`. The group's entries are dropped with it; the underlying assets are untouched.

#### group

List every group in the settings asset.
**Parameters:** None
Returns `count` plus `groups[]`, each entry carrying `name`, `guid`, `isDefault`, `readOnly` and `entryCount`. Use it to resolve a real group name before any group-scoped call.

#### profile

Read the active profile and the full profile list.
**Parameters:** None
Returns `activeProfile` (the resolved name, falling back to the id when the name cannot be resolved), `activeProfileId`, and `profiles[]` — the names accepted by `addressables:set_profile`.

#### set_profile

Switch the active profile by name.

| Parameter | Type | Required | Description |
|---|---|---|---|
| `profileName` | string | Yes | Must be a name from `addressables:profile`. A miss returns `Profile not found` with `addressables:profile` as the suggested fix. |

Returns `activeProfile`, `profileId`, and `changed` (false when that profile was already active).
