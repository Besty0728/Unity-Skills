# Unity Input Actions

### input_actions

Use the [Input System design guide](../inputsystem-design/MODULE.md) for runtime action ownership and lifecycle. Read the exact action schemas with `GET /skills/schema?names=input_actions&wire=v2`.

- Discover maps, action names, binding IDs and scheme names with `get_asset`. `action_map` with `mode:"add"` can create a new `Assets/*.inputactions` file in an existing folder.
- Use `action` to add an input action, then `binding` to supply a control path or all parts of a `2DVector` or `1DAxis` composite. Use the binding ID to change or remove a binding.
- Create a control scheme and its device requirements before assigning it as the default with `player_input`. Configure PlayerInput in Edit Mode.
- `player_input` saves the stable map ID and reports its display name in `mapName`. To upgrade a component that still stores a map name, configure it again with the same asset. If the name has already changed, pass the current `mapName` explicitly.
- Changes to an input asset can regenerate an enabled C# wrapper. `generate_csharp` configures the importer and returns a job for compilation. Poll its `waitUrl` before calling the generated API.
