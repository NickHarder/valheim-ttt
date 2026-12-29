# ValheimTTT — Always-On Engineering Rules

Project-specific guardrails and non-negotiable Valheim 1.0 engine invariants for `/Users/nharder/Desktop/Games/valheim-mods/valheim-ttt`.

## 1. Parallel Subagent Default

- Whenever implementation, refactoring, or auditing spans **2 or more independent modules**, automatically fan out parallel subagents (`invoke_subagent`) with **strict non-overlapping directory/file ownership**:
  - `src/ValheimTTT/Core/` & `src/ValheimTTT/Config/`
  - `src/ValheimTTT/Server/`
  - `src/ValheimTTT/Network/`
  - `src/ValheimTTT/Death/`
  - `src/ValheimTTT/Spectator/`
  - `src/ValheimTTT/Voice/`
  - `src/ValheimTTT/Combat/`
  - `src/ValheimTTT/UI/`
  - `src/ValheimTTT/Arena/`
  - `tests/ValheimTTT.Tests/`
- Keep cross-module composition (`src/ValheimTTT/Plugin.cs`), solution wiring (`ValheimTTT.sln`), dependency/packaging manifests, and final build/test/security verification in the **coordinator**.

## 2. Non-Negotiable Valheim 1.0 TTT Zero-Leak & Engine Invariants

1. **Zero-Leak Two-Plane Separation**
   - **NEVER** write roles, traitor rosters, credit balances, unconfirmed death states, DNA killer IDs, or `ttt_traitor_button` entities into ANY `ZDO` (`ZDO.Set(...)`, `ZDOVars`, or replicated prefab fields).
   - Every secret MUST reside strictly in server RAM (gated behind `ZNet.instance.IsServer()`) and travel solely via targeted unicast `ZRoutedRpc.instance.InvokeRoutedRPC(targetPeerId, ...)`.
   - Before any release or merge, run a static audit across `src/ValheimTTT/` verifying zero secret keys touch `ZDO` APIs.

2. **Sender & Server Authentication**
   - On the server, resolve every RPC sender's SteamID64 via `ZNet.instance.GetPeer(sender)` and strip Valheim 1.0's `"Steam_"` `PlatformUserID` prefix (`ZNetPeer.m_socket.GetHostName()` / `m_playerName` fallback only for listen-host local peer `sender == ZRoutedRpc.instance.GetServerPeerID()`). Never trust a client-supplied SteamID, peer ID, or `ZDOID` as proof of identity.
   - Every client-side `ZRoutedRpc` handler MUST enforce:
     ```csharp
     if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;
     ```

3. **`HandleRoutedRPC` Stream Cursor Safety**
   - Whenever inspecting `data.m_parameters` (e.g., deserializing `HitData` or text payloads) inside a Harmony patch on `ZRoutedRpc.HandleRoutedRPC`, ALWAYS save and restore the `ZPackage` stream cursor:
     ```csharp
     int pos = data.m_parameters.GetPos();
     try
     {
         // inspect payload
     }
     finally
     {
         data.m_parameters.SetPos(pos);
     }
     ```
   - Failing to restore `pos` causes `EndOfStreamException` when `RouteRPC` subsequently dispatches or forwards the packet.

4. **Silent Death, `TTT_Corpse` & Horizontally-Offset Holding Room**
   - When cloning Valheim's `Player_ragdoll` for `TTT_Corpse`, ALWAYS strip the vanilla `Ragdoll` component using `UnityEngine.Object.DestroyImmediate(ragdoll)` so its hardcoded `m_ttl = 8f` despawn timer cannot destroy the corpse mid-round.
   - `TttCorpseComponent` MUST implement all 3 Valheim 1.0 `Hoverable` interface methods: `GetHoverText()`, `GetHoverName()`, and `GetHoverOffset()`.
   - Default sky-arena origin is **`(-4096, 5600, -4096)`** (relocated away from `(0, 5600, 0)` for clean dual-mod coexistence alongside `ValheimPropHunt`).
   - Teleport dead player avatars with `distantTeleport: false` to `(arenaX + 9600f, 5200f, arenaZ + 9600f)` — more than 6 zones horizontally away from the active arena because `ZoneSystem.GetZone(Vector3)` hashes 2D `(X, Z)` coordinates only (purely vertical separation still replicates the dead player's ZDO into living clients' active zones!).
   - Freeze the dead avatar in the holding room with `m_body.isKinematic = true; m_body.useGravity = false;` so it neither falls nor triggers physics/audio events.

5. **3D Spatialized `Concentus 1.1.7` Opus Voice (`2458/UDP` Sidecar) & Dual Chat Isolation**
   - Play decoded remote voice using a looping non-streaming constant-`1.0f` dummy `AudioClip` multiplied inside `MonoBehaviour.OnAudioFilterRead(float[] data, int channels)` for ~20–60ms latency with genuine Unity 3D spatialization (`spatialBlend = 1f`, logarithmic rolloff). Do NOT use streaming `PCMReaderCallback` clips (excessive buffer latency / spatialization bugs).
   - Route all voice packets exclusively through the server's async `UdpClient` star relay on `2458/UDP`. Living players MUST receive **zero bytes** from dead speakers or from living speakers beyond `30m` (enforced server-side against authoritative player positions).
   - Intercept **BOTH** `Talker.Say` (`"Say"`) and `Chat.SendText` (`"ChatMessage"`) on both client and server firewall so dead players cannot leak information to living players via world bubbles, shout, whisper, or chat box.

6. **Valheim 1.0 Combat, First-Person & HUD Exactness**
   - Normalize vitals via `Player.GetTotalFoodValue` (`100` HP / `100` Stamina / `0` Eitr) and `Player.GetBodyArmor` (`0` base / `+20` Body Armor vest).
   - Detect ranged headshots against Valheim's single-capsule `Player` collider using distance to `Character.GetHeadPoint() <= 0.28f` (`2.0x` damage).
   - Detect PvP Runic Assassin Dagger backstabs explicitly via `Vector3.Dot(victimFwd, toAttacker) < -0.35f` (do NOT rely on Valheim's PvE sneak-attack check, which requires `m_baseAI != null`).
   - Enforce first-person head/helmet/beard culling via `ShadowCastingMode.ShadowsOnly` (keeps player shadows intact while preventing near-plane camera clipping).
   - Patch `EnemyHud.UpdateHuds(Player player, Sadle sadle, float dt)` using Valheim's exact single-`d` `Sadle` type and `TMPro.TMP_Text` (not legacy `UnityEngine.UI.Text`).

7. **Required Verification Gate**
   - Every completed milestone or PR MUST pass all three gates:
     1. `dotnet build -c Release` (clean build with `ILRepack` merging `Concentus.dll` into `ValheimTTT.dll`).
     2. `dotnet test` — including the `Mono.Cecil 0.11.6` Harmony hook & full CIL `assembly_*` member audit against Valheim 1.0 Managed DLLs plus all xUnit logic suites (role/karma, combat math, voice routing matrix).
     3. Forward-slash POSIX Thunderstore `.zip` package verification in `dist/` (`unzip -l` contains no backslashes and includes `manifest.json`, `icon.png`, `README.md`, `CHANGELOG.md`, and `plugins/ValheimTTT.dll`).
