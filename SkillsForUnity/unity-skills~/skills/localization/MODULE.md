# Unity Localization

### localization

Read the exact action schemas with `GET /skills/schema?names=localization&wire=v2`. The actions use Unity's Localization package.

- Use `locales` to list or register Locale assets (`mode: "add"` auto-creates missing parent folders under `Assets/`), and `table_list` to identify existing string table collections and their locale tables.
- Use `table_create` to create a new string table collection (`tableName`, optional `savePath` defaulting to `Assets/Localization/Tables`, optional `localeCodes` defaulting to all project locales; auto-creates missing parent folders). Register at least one Locale with `locales` (`mode: "add"`) before creating tables.
- Registering a locale or creating a table collection tracks the generated assets, created folders, and Addressables updates in workflow history. The first registration also tracks any Addressables settings and groups it creates.
- `entry_set` accepts a single translation or an `items` array. Each row needs a locale, key and string value. Set `table` on the request or on individual rows. The existing table collection GUID and shared key IDs are preserved.
- Use `audit_missing` to find empty entries and locales without a table. `bind_tmp` wires a shared key to a TextMeshPro component using the collection GUID and key ID so the reference survives a rename.
