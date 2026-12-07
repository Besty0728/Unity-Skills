# Unity PrimeTween Skills

PrimeTween Free support follows its own API rather than DOTween's: it discovers static factories, reads process-wide configuration, and generates runtime scripts that own and stop their `Tween` or `Sequence` handles. It does not write a DOTween-style settings asset or create PrimeTween Pro components. Parameters come from the schema (`GET /skills/schema?category=PrimeTween&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Checking a PrimeTween installation
- Exploring which PrimeTween APIs are available
- Generating Transform or Sequence animation scripts

## Rules
- PrimeTween must be installed as `com.kyrylokuzyk.primetween`.
- Query skills (`primetween:check`, `primetween:inspect`, `primetween:discover_factories`) run in every mode.
- `primetween:generate_script` and `primetween:generate_sequence` write a `.cs` file, which triggers compilation and a Domain Reload. They are high risk: refused under Approval and Auto, and they run only in Bypass or when allowlisted. Do not attempt the grant flow.
- Generated scripts support Transform `Position`, `LocalPosition`, `EulerAngles`, `LocalEulerAngles` and `Scale`. Run `primetween:discover_factories` before requesting any other API.
- Generated scripts stop their owned handle on disable. PrimeTween handles are not reusable; there is no DOTween `SetLink` equivalent.
- `PrimeTweenConfig` is runtime state, not a serialized project asset.

See the [PrimeTween action reference](reference/primetween.md) for request and return details.
