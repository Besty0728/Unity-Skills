# Unity Localization

### localization

Read the exact action schemas with `GET /skills/schema?names=localization&wire=v2`. The actions use Unity's Localization package.

- Use `locales` to list or register Locale assets and `table_list` to identify a string table collection and its locale tables. Create the collection and any missing locale tables in Unity's Localization Tables window before writing entries.
- Registering a locale tracks the Locale asset and its Addressables registration in workflow history. The first registration also tracks any Addressables settings and groups it creates.
- `entry_set` accepts a single translation or an `items` array. Each row needs a locale, key and string value. Set `table` on the request or on individual rows. The existing table collection GUID and shared key IDs are preserved.
- Use `audit_missing` to find empty entries and locales without a table. `bind_tmp` wires a shared key to a TextMeshPro component using the collection GUID and key ID so the reference survives a rename.
