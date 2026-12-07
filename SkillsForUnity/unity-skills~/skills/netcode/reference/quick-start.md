# Netcode quick start

Detail behind [MODULE.md](../MODULE.md): one session from setup to shutdown. Each step is a `POST /skill/<name>?expectProject=<project>` call; steps that need no PlayMode can share one `POST /skills/batch`.

1. Inspect the current state:

```bash
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"check"}'
```

2. Create the NetworkManager with UnityTransport, then configure its NetworkConfig:

```bash
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"setup","name":"NetworkManager"}'
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"configure","tickRate":30,"connectionApproval":false,"enableSceneManagement":true,"networkTopology":"ClientServer"}'
```

3. Transport: on a client `address` is the server IP; on a server `serverListenAddress` is the bind address (usually `0.0.0.0`).

```bash
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"transport","address":"127.0.0.1","port":7777,"serverListenAddress":"0.0.0.0"}'
```

4. Player prefab. Attaching a NetworkObject to a prefab asset path depends on object lookup support; the safer route is to instantiate the prefab in the scene, attach there, then register it:

```bash
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"create_prefabs","path":"Assets/NetworkPrefabs.asset"}'
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"add_prefab","listPath":"Assets/NetworkPrefabs.asset","prefabPath":"Assets/Prefabs/Player.prefab"}'
curl -s "http://localhost:<port>/skill/netcode?expectProject=<project>" -d '{"action":"set_player_prefab","prefabPath":"Assets/Prefabs/Player.prefab"}'
```

5. Generate a NetworkBehaviour template (`netcode_codegen:script_template` is refused under Approval and Auto; see [MODULE.md](../MODULE.md)):

```bash
curl -s "http://localhost:<port>/skill/netcode_codegen?expectProject=<project>" -d '{"action":"script_template","className":"PlayerController","path":"Assets/Scripts/PlayerController.cs","includeRpc":true,"includeNetworkVariable":true}'
```

6. Drive the session in PlayMode: enter Play Mode with `editor:play`, then `netcode:start_host`, `netcode:status`, `netcode:shutdown`, and `editor:stop`.
