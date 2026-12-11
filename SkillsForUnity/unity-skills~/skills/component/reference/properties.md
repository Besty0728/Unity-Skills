# Component properties and values

Use the exact `component:get` or `component:set` schema for request parameters. [Component module](../MODULE.md)

## Select a field

- Omit `componentType` and both selectors to list all components. With `componentType` and no selector, `get` lists C# properties and fields or Inspector entries when `serialized:true`. Serialized listings include nested entries by default. Set `includeChildren:false` for top-level entries.
- For one value, pass `componentType` and `propertyName:"enabled"` for a C# member. `get` defaults to public reflection. Use `includePrivate:true` if you need a nonpublic member via reflection.
- Use `propertyPath` to select one Inspector entry in `result.properties`, including private `[SerializeField]` fields. Set `includeChildren:true` to also return its descendants. With `propertyPath:"m_Materials"`, expansion returns the array entry, its size, and its slots in order. The `limit` (default `200`) counts every returned entry, including the selected entry. Use `includeHidden:true` to include entries the Inspector hides.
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
