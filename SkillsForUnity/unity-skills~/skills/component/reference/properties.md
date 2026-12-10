# Component properties and values

Use the exact `component:get` or `component:set` schema for request parameters. [Component module](../MODULE.md)

## Select a field

- `get` without `componentType` lists all components. With `componentType` and no selector, `get` lists C# properties and fields or Inspector entries when `serialized:true`. Use `includeChildren` and `limit` to control a serialized listing.
- For one value, pass `componentType` and `propertyName:"enabled"` for a C# member. `get` defaults to public reflection. Use `includePrivate:true` if you need a nonpublic member via reflection.
- Use `propertyPath` for an Inspector-serialized field, including private `[SerializeField]`, e.g. `m_Materials.Array.data[0]`. `includeHidden:true` also searches entries the Inspector hides. Read the selected entry in `result.properties` or `result.fields`.
- `set` accepts C# member names via `propertyName` (case-insensitive, including private fields). Pass the `SerializedProperty` path in `propertyPath` or explicitly set `serialized:true` for an Inspector write, e.g. `m_Mass`, `nested.vector`, or `items.Array.data[0]`. A serialized path in `propertyName` is also detected when reflection misses.

## Encode a value

| Type | Accepted forms |
| --- | --- |
| Number | Numeric value |
| Bool | `true`/`false`/`1`/`0`/`yes`/`no`/`on`/`off`. Other values are rejected. |
| Enum | Member name, or index/flags for a serialized enum |
| Vector | `"1,2,3"` or JSON `{"x":1,"y":2,"z":3}` with all components present |
| Quaternion | Three Euler components or four xyzw components |
| Rect | `x,y,w,h` |
| Bounds | `cx,cy,cz,sx,sy,sz` |
| Color | `"r,g,b[,a]"` (0–1), `#RRGGBB[AA]`, name, or JSON `{"r":1,"g":0,"b":0,"a":1}` with `a` defaulting to 1 |
| LayerMask | Layer name or bitmask |
| AnimationCurve | Preset `linear`, `easeIn`, `easeOut`, `easeInOut`, `constant`, or `{"keys":[...]}` |
