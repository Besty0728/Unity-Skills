# DOTween Skills

DOTween Free and Pro support: project diagnostics, settings, module and API discovery, runtime script generation, and editor-time configuration of `DOTweenAnimation` components through `dotween`. Parameters come from the schema (`GET /skills/schema?category=DOTween&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Setting up DOTween
- Validating install and modules
- Configuring DOTweenAnimation components

## Rules
- Install DOTween Free or Pro first. `DOTweenPresenceDetector` adds the `DOTWEEN` / `DOTWEEN_PRO` defines after install; without them most skills return a "not installed" diagnostic.
- Free skills work with Free and Pro. Actions that configure `DOTweenAnimation` require Pro, because `DG.Tweening.DOTweenAnimation` is Pro-only. Free skills do not create or emulate `DOTweenAnimation` components.
- Runtime tween generation writes `.cs` files only. It never attaches them to scene objects, because Unity may need a Domain Reload first.
- `dotween:generate_tween`, `dotween:generate_sequence` and `dotween:generate_lifetime` are refused under Approval and Auto (`MODE_FORBIDDEN`; writing a `.cs` triggers compilation and a reload), and so is `dotween:remove` (delete-class). Only Bypass or an Allowlist entry runs them, and a grant does not unlock them. The other Pro writers, such as `dotween:add` and `dotween:set_duration`, are grantable.
- For source-level runtime API design, load [dotween-design](../dotween-design/MODULE.md).

## Free actions

### Diagnostics and settings

- `dotween:check` — report DOTween/Pro install status, `DOTweenSettings.asset` path, and visible module count.
- `dotween:find_settings` — list project assets named `DOTweenSettings`.
- `dotween:settings` — read common `DOTweenSettings.asset` fields.
- `dotween:validate_settings` — report missing settings, duplicate settings, invalid capacities, and notable SafeMode warnings.
- `dotween:configure_settings` — edit `Resources/DOTweenSettings.asset`; parameters: `defaultEaseType?`, `defaultAutoKill?`, `defaultLoopType?`, `safeMode?`, `logBehaviour?`, `tweenersCapacity?`, `sequencesCapacity?`. Parameters whose field this DOTween version does not declare come back in an `unsupported` array instead of counting as applied — DOTween Pro 1.0.381 has no capacity fields on the asset at all (its capacities are a runtime call, `DOTween.SetTweensCapacity`). Capacities must be >= 1; a bad enum value is rejected with the accepted names.

### API discovery

- `dotween:list_modules` — list loaded `DG.Tweening.DOTweenModule*`, `ShortcutExtensions`, `TweenExtensions`, and `TweenSettingsExtensions` types. Optional: `includeMethods=false`, `methodLimit=20`.
- `dotween:list_shortcuts` — list public extension methods. Optional filters: `targetType`, `methodPrefix`, `limit=100`.

### Runtime script generation

All generation skills require `className`, default `folder=Assets/Scripts/DOTween`, optional `namespaceName`, and never overwrite existing files.

- `dotween:generate_tween` — create one runtime tween MonoBehaviour.
- `dotween:generate_sequence` — create one runtime `Sequence` MonoBehaviour; optional `stepsJson` array of `{op:"Append|Join|AppendInterval", tweenKind, duration}`.
- `dotween:generate_lifetime` — create a lifecycle-safe wrapper with `SetLink(gameObject)` by default and `KillTween()` on disable/destroy.

Common parameters: `targetKind=Transform`, `tweenKind=DOMove`, `duration=1`, `ease=OutQuad`, `loops=1`, `autoPlay=true`, `useSetLink=true`.

Supported v1 `targetKind` / `tweenKind` pairs:
- `Transform`: `DOMove`, `DOLocalMove`, `DORotate`, `DOLocalRotate`, `DOScale`, `DOPunchPosition`, `DOShakePosition`
- `RectTransform`: `DOAnchorPos`, `DOSizeDelta`
- `CanvasGroup`: `DOFade`
- `Graphic` / `Image`: `DOColor`, `DOFade`
- `Generic`: `DOTween.To`

Example:
```text
dotween:generate_tween className=HeroPanelIntro targetKind=RectTransform tweenKind=DOAnchorPos duration=0.35 ease=OutBack
```

Sequence example:
```text
dotween:generate_sequence className=ButtonPop targetKind=Transform stepsJson='[
  {"op":"Append","tweenKind":"DOScale","duration":0.12},
  {"op":"AppendInterval","duration":0.05},
  {"op":"Join","tweenKind":"DOPunchPosition","duration":0.25}
]'
```

## Pro actions

See the [DOTween action reference](reference/dotween.md) for Pro parameters and examples. Single-target Pro actions locate the GameObject by `targetEntityId` (preferred; the only id on Unity 6000.4+), `targetInstanceId`, `targetPath` or `target` (name).

## animationType → endValue mapping

| animationType | Required parameter |
|---|---|
| `Move / LocalMove / Rotate / LocalRotate / Scale / PunchPosition / PunchRotation / PunchScale / ShakePosition / ShakeRotation / ShakeScale / AnchorPos3D` | `endValueV3` (`"1,2,3"` or `"[1,2,3]"`) |
| `AnchorPos / UIWidthHeight` | `endValueV2` (`"1,2"`) |
| `Fade / FillAmount / CameraOrthoSize / CameraFieldOfView / Value` | `endValueFloat` |
| `Color / CameraBackgroundColor` | `endValueColor` (`"#FF8800"` or `"1,0.5,0,1"`) |
| `Text` | `endValueString` |
| `UIRect` | `endValueRect` (`"x,y,width,height"`) |
