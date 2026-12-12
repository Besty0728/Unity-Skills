# Unity 2D

### unity_2d

Read the exact action schemas with `GET /skills/schema?names=unity_2d&wire=v2`.

- Use `tilemap_query` with `offset` and `limit` (indexed over occupied tiles `0..totalOccupied-1`, returning `hasMore` and `nextOffset`) to inspect large maps. `tilemap_paint` takes a TileBase asset path and a cell, a rectangle or an array of cell positions. Coordinate values are grid cells. `tilemap_clear` removes every tile on the selected Tilemap.
- `sprite_atlas` accepts existing `.spriteatlas` and `.spriteatlasv2` files. Packables are sprite and texture paths or folders. Create an atlas before using its pack, add or remove modes.
- `physics2d_query` uses world coordinates and a layer bitmask. `physics2d_layer_matrix` reads or sets a pair of layer indices.
- Use `sorting_layer` to find or create a sorting layer before assigning it to a SpriteRenderer, SortingGroup or URP Light2D. `light2d_configure` requires URP. Use a project with a 2D Renderer to see the light.
