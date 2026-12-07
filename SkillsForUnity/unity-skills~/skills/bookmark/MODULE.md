# Scene View Bookmarks

Use [camera](../camera/MODULE.md) to persist bookmarks across Editor reloads. A bookmark saves the Scene View pivot, rotation, size, projection and selection.

Use `GET /skills/schema?names=camera&wire=v2` for exact action parameters.

- Save a bookmark with POST /skill/camera and `{"action":"bookmark","operation":"set","bookmarkName":"Lighting review"}`.
- Jump to one with `{"action":"bookmark","operation":"goto","bookmarkName":"Lighting review"}`.
- List saved bookmarks with `{"action":"bookmark_list"}`.
- Delete a bookmark with `{"action":"bookmark_delete","bookmarkName":"Lighting review"}`. The delete requires Bypass or an Allowlist entry.
