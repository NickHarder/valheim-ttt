# ValheimTTT — Engineering & Architecture Plan (Valheim 1.0)

> Complete, file-by-file architecture for **Trouble in Terrorist Town (TTT)** built natively for **Valheim 1.0** (BepInEx 5.4.21 + Jötunn 2.30.3 + HarmonyX 2.10.2 + embedded `Concentus 1.1.7` 3D Opus voice).

---

## Section 1 — Executive Scope & Two-Tier Friend-Group Security Model

### 1.1 Target Play Environment
- **Audience**: PC Steam friend groups of **6–16 players** running a dedicated Valheim 1.0 Linux/Windows server (or listen host for quick testing).
- **Transport**: Direct Steamworks / RakNet UDP on standard ports **`2456–2457/UDP`** with **`-crossplay` disabled** (mandatory for reliable peer SteamID64 resolution, deterministic low-jitter RTT, and direct peer IP/endpoint mapping), paired with an embedded **`2458/UDP` async voice sidecar** hosted directly inside the Valheim server process.
- **Zero-Mod-Friction Distribution**: Single merged `ValheimTTT.dll` (via `ILRepack` bundling `Concentus.dll`) distributed as a Thunderstore `.zip` installable in one click via **r2modman** or **Gale**.

### 1.2 Two-Tier Security Model
TTT collapses instantly if a client can read hidden roles, unconfirmed deaths, DNA killer IDs, or traitor traps out of network memory. Valheim's vanilla `ZDOMan` replicates every `ZDO` in range to every client indiscriminately, so ValheimTTT enforces a strict **Two-Tier Security Model**:

| Tier | Enforcement Boundary | Guarantees |
| :--- | :--- | :--- |
| **Tier 1 (Mandatory, Built-In)** | **Hard Server-RAM Invariants & Firewall** | Hidden roles, traitor rosters, credit ledgers, unconfirmed deaths, DNA killer IDs, and `ttt_traitor_button` definitions NEVER enter `ZDOMan`. Every secret lives strictly in server RAM (`ZNet.instance.IsServer()`) and leaves the server exclusively via targeted unicast `ZRoutedRpc` or the authenticated `2458/UDP` star voice relay. Dead avatars are banished >6 zones horizontally (`+9600m X, +9600m Z`) so their ZDOs are not even streamed to living clients. |
| **Tier 2 (Optional Hardening)** | **Client Attestation (`Valheim Enforcer`)** | Friend groups wanting tamper resistance against local BepInEx ESP/wallhack plugins can pair the server with **Valheim Enforcer** (SHA-256 plugin & proxy DLL attestation). *Note: Valheim Enforcer is incompatible with `ServerCharacters`; ValheimTTT uses fresh normalized in-memory arena loadouts and does not require `ServerCharacters`.* |

> [!IMPORTANT]
> **Non-Admin Play-Blind Host Guidance**: On a listen server (`ZNet.IsServer() && !ZNet.IsDedicated()`), the host's process holds server RAM, so logs and debug overlays MUST NEVER print hidden roles, killer SteamIDs, or traitor button triggers unless an explicit `DebugLogSecrets = true` config flag (default `false`) is toggled for automated testing. For true zero-knowledge play, run a headless dedicated server (`valheim_server.x86_64`) with `-crossplay` omitted.

---

## Section 2 — Target Solution & File Tree

```text
valheim-ttt/
├── .gitignore
├── .github/
│   └── workflows/
│       ├── ci.yml
│       └── daily-depot-check.yml
├── AGENTS.md
├── PLAN.md
├── PROMPTS.md
├── README.md
├── nuget.config
├── ValheimTTT.sln
├── packaging/
│   ├── manifest.json
│   ├── icon.png
│   └── thunderstore.toml
├── src/
│   └── ValheimTTT/
│       ├── ValheimTTT.csproj
│       ├── Plugin.cs
│       ├── Config/
│       │   └── TttConfig.cs
│       ├── Core/
│       │   ├── TttEnums.cs
│       │   └── TttModels.cs
│       ├── Network/
│       │   ├── SteamIdResolver.cs
│       │   ├── UnicastRpcBus.cs
│       │   └── HandleRoutedRpcFirewall.cs
│       ├── Server/
│       │   ├── RoundStateMachine.cs
│       │   ├── RoleAssigner.cs
│       │   ├── KarmaManager.cs
│       │   ├── ShadowHpAuditor.cs
│       │   ├── DnaTracker.cs
│       │   └── TrapAndTesterController.cs
│       ├── Death/
│       │   ├── SilentDeathPatches.cs
│       │   ├── TttCorpsePrefab.cs
│       │   ├── TttCorpseComponent.cs
│       │   └── CorpseInspectModal.cs
│       ├── Spectator/
│       │   ├── HoldingRoomManager.cs
│       │   └── SpectatorDronePatches.cs
│       ├── Voice/
│       │   ├── OpusCodecWrapper.cs
│       │   ├── MicCaptureService.cs
│       │   ├── SpatialSpeakerProxy.cs
│       │   ├── UdpVoiceServer.cs
│       │   ├── UdpVoiceClient.cs
│       │   └── ChatIsolationPatches.cs
│       ├── Combat/
│       │   ├── VitalsNormalizationPatches.cs
│       │   ├── HeadshotBackstabPatches.cs
│       │   ├── FirstPersonEnforcerPatches.cs
│       │   ├── VikingArsenalFactory.cs
│       │   └── ShopTransactionService.cs
│       ├── UI/
│       │   ├── AnonymityHudPatches.cs
│       │   ├── ReticleHealthBracketPatches.cs
│       │   ├── TttHudOverlay.cs
│       │   ├── BuyMenuModal.cs
│       │   └── ScoreboardModal.cs
│       └── Arena/
│           ├── SkyArenaManager.cs
│           ├── FgdEntityRuntime.cs
│           ├── BlueprintArenaLoader.cs
│           ├── ZdoRoundCleaner.cs
│           └── DefaultArenas/
│               ├── FjordKeep.blueprint
│               └── FjordKeep.entities.json
└── tests/
    └── ValheimTTT.Tests/
        ├── ValheimTTT.Tests.csproj
        ├── HookCheckTests.cs
        ├── RoleAndKarmaTests.cs
        ├── CombatMathTests.cs
        └── VoiceRoutingMatrixTests.cs
```

---

## Section 3 — Exact `.csproj`, `Concentus 1.1.7` + `ILRepack` & Headless CI Build Configuration

### 3.1 `src/ValheimTTT/ValheimTTT.csproj`

Key build invariants:
- Targets **`net48`** (Valheim 1.0 Unity 2022 Mono runtime).
- References **`JotunnLib 2.30.3`** with `ExcludeAssets="build;buildTransitive" PrivateAssets="all"` to avoid Jötunn's Windows-only MSBuild auto-copy targets breaking headless Linux/macOS CI.
- Uses **`BepInEx.AssemblyPublicizer.MSBuild 0.4.3`** to publicize Valheim 1.0 Managed DLLs at compile time (never redistributing Valheim assemblies).
- Bundles **`Concentus 1.1.7`** directly into `ValheimTTT.dll` using **`ILRepack.Lib.MSBuild.Task 2.0.34.2`** with internalize enabled so players drop a single DLL with zero dependency conflicts.
- Resolves `ManagedDir` cleanly from `$(MANAGED_DIR)` environment variable, optional `Environment.props`, or default fallback `../../.valheim-server/valheim_server_Data/Managed` (or sibling `../../../.valheim-server/valheim_server_Data/Managed`).

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Import Project="$(MSBuildProjectDirectory)\..\..\Environment.props" Condition="Exists('$(MSBuildProjectDirectory)\..\..\Environment.props')" />

  <PropertyGroup>
    <TargetFramework>net48</TargetFramework>
    <AssemblyName>ValheimTTT</AssemblyName>
    <RootNamespace>ValheimTTT</RootNamespace>
    <Version>1.0.0</Version>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <Nullable>enable</Nullable>
    <Deterministic>true</Deterministic>
    <GenerateAssemblyInfo>true</GenerateAssemblyInfo>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>

    <!-- Resolve Valheim 1.0 Managed DLLs (supports env var, Environment.props, or local DepotDownloader cache) -->
    <ManagedDir Condition="'$(ManagedDir)' == '' and '$(MANAGED_DIR)' != ''">$(MANAGED_DIR)</ManagedDir>
    <ManagedDir Condition="'$(ManagedDir)' == '' and Exists('$(MSBuildProjectDirectory)/../../.valheim-server/valheim_server_Data/Managed/assembly_valheim.dll')">$(MSBuildProjectDirectory)/../../.valheim-server/valheim_server_Data/Managed</ManagedDir>
    <ManagedDir Condition="'$(ManagedDir)' == '' and Exists('$(MSBuildProjectDirectory)/../../../.valheim-server/valheim_server_Data/Managed/assembly_valheim.dll')">$(MSBuildProjectDirectory)/../../../.valheim-server/valheim_server_Data/Managed</ManagedDir>
    <ManagedDir Condition="'$(ManagedDir)' == ''">$(MSBuildProjectDirectory)/../../.valheim-server/valheim_server_Data/Managed</ManagedDir>

    <!-- Suppress ILRepack default target so we run an explicit MergeConcentus target -->
    <DoILRepack>false</DoILRepack>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="BepInEx.Core" Version="5.4.21" PrivateAssets="all" />
    <PackageReference Include="HarmonyX" Version="2.10.2" PrivateAssets="all" />
    <PackageReference Include="JotunnLib" Version="2.30.3" ExcludeAssets="build;buildTransitive" PrivateAssets="all" />
    <PackageReference Include="BepInEx.AssemblyPublicizer.MSBuild" Version="0.4.3" PrivateAssets="all" />
    <PackageReference Include="BepInEx.Analyzers" Version="1.0.8" PrivateAssets="all" />
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies" Version="1.0.3" PrivateAssets="all" />
    <PackageReference Include="Concentus" Version="1.1.7" />
    <PackageReference Include="ILRepack.Lib.MSBuild.Task" Version="2.0.34.2" PrivateAssets="all" />
  </ItemGroup>

  <ItemGroup Condition="Exists('$(ManagedDir)/assembly_valheim.dll')">
    <Reference Include="assembly_valheim" HintPath="$(ManagedDir)/assembly_valheim.dll" Publicize="true" Private="false" />
    <Reference Include="assembly_utils" HintPath="$(ManagedDir)/assembly_utils.dll" Publicize="true" Private="false" />
    <Reference Include="assembly_guiutils" HintPath="$(ManagedDir)/assembly_guiutils.dll" Publicize="true" Private="false" />
    <Reference Include="assembly_lux" HintPath="$(ManagedDir)/assembly_lux.dll" Private="false" />
    <Reference Include="Splatform" HintPath="$(ManagedDir)/Splatform.dll" Publicize="true" Private="false" Condition="Exists('$(ManagedDir)/Splatform.dll')" />
    <Reference Include="UnityEngine" HintPath="$(ManagedDir)/UnityEngine.dll" Private="false" />
    <Reference Include="UnityEngine.CoreModule" HintPath="$(ManagedDir)/UnityEngine.CoreModule.dll" Private="false" />
    <Reference Include="UnityEngine.AudioModule" HintPath="$(ManagedDir)/UnityEngine.AudioModule.dll" Private="false" />
    <Reference Include="UnityEngine.PhysicsModule" HintPath="$(ManagedDir)/UnityEngine.PhysicsModule.dll" Private="false" />
    <Reference Include="UnityEngine.UI" HintPath="$(ManagedDir)/UnityEngine.UI.dll" Private="false" />
    <Reference Include="UnityEngine.UIModule" HintPath="$(ManagedDir)/UnityEngine.UIModule.dll" Private="false" />
    <Reference Include="UnityEngine.InputLegacyModule" HintPath="$(ManagedDir)/UnityEngine.InputLegacyModule.dll" Private="false" />
    <Reference Include="UnityEngine.AnimationModule" HintPath="$(ManagedDir)/UnityEngine.AnimationModule.dll" Private="false" />
    <Reference Include="UnityEngine.IMGUIModule" HintPath="$(ManagedDir)/UnityEngine.IMGUIModule.dll" Private="false" />
    <Reference Include="UnityEngine.TextRenderingModule" HintPath="$(ManagedDir)/UnityEngine.TextRenderingModule.dll" Private="false" />
    <Reference Include="Unity.TextMeshPro" HintPath="$(ManagedDir)/Unity.TextMeshPro.dll" Private="false" />
    <Reference Include="com.rlabrecque.steamworks.net" HintPath="$(ManagedDir)/com.rlabrecque.steamworks.net.dll" Private="false" Condition="Exists('$(ManagedDir)/com.rlabrecque.steamworks.net.dll')" />
  </ItemGroup>

  <ItemGroup>
    <EmbeddedResource Include="Arena/DefaultArenas/FjordKeep.blueprint" />
    <EmbeddedResource Include="Arena/DefaultArenas/FjordKeep.entities.json" />
  </ItemGroup>

  <Target Name="MergeConcentus" AfterTargets="Build" Condition="Exists('$(OutputPath)Concentus.dll')">
    <ItemGroup>
      <InputAssemblies Include="$(OutputPath)$(AssemblyName).dll" />
      <InputAssemblies Include="$(OutputPath)Concentus.dll" />
      <LibraryPath Include="$(ManagedDir)" Condition="Exists('$(ManagedDir)')" />
      <LibraryPath Include="$(OutputPath)" />
    </ItemGroup>
    <ILRepack
      Parallel="true"
      Internalize="true"
      InputAssemblies="@(InputAssemblies)"
      LibraryPath="@(LibraryPath)"
      TargetKind="Dll"
      OutputFile="$(OutputPath)$(AssemblyName).dll"
      DebugInfo="true" />
  </Target>
</Project>
```

### 3.2 `tests/ValheimTTT.Tests/ValheimTTT.Tests.csproj`

Runs on **`net8.0`** with **xUnit** and **`Mono.Cecil 0.11.6`**:
- `HookCheckTests.cs`: Loads the compiled `ValheimTTT.dll` plus Valheim 1.0 Managed DLLs (`assembly_valheim.dll`, `assembly_utils.dll`, `assembly_guiutils.dll`, `Splatform.dll`) via `Mono.Cecil` and asserts:
  1. **Every `[HarmonyPatch]` attribute** resolves to an existing declaring type, method name, and exact parameter signature in the Valheim 1.0 assemblies.
  2. **Full CIL Member Reference Audit**: Walks every instruction (`Call`, `Callvirt`, `Newobj`, `Ldfld`, `Stfld`, `Ldsfld`, `Stsfld`, `Ldftn`) in `ValheimTTT.dll` referencing any `assembly_*` or `Splatform` type and asserts the referenced method/field actually exists in the Valheim 1.0 Managed DLLs (catching any Valheim 1.0 signature drift or missing field at CI time before launching the game).
  3. **Zero-Leak Static Audit**: Scans `ValheimTTT.dll` IL to verify no forbidden secret key literal (`ttt_role`, `ttt_credits`, `ttt_traitors`, `ttt_killer`, `ttt_button`) is ever passed to `ZDO.Set`.
- `RoleAndKarmaTests.cs`: Verifies role ratios (`25%` Traitor, `13%` Detective with `Karma >= 600`), anti-repeat weighting, Karma RDM penalties, Karma damage scaling (`0.5x–1.0x`), and Haste timer transitions.
- `CombatMathTests.cs`: Verifies `100` HP / `100` Stamina normalization, `0`/`+20` armor curve, `<= 0.28m` ranged headshot `2.0x` math, `Dot(victimFwd, toAttacker) < -0.35f` Assassin Dagger backstab, and TTT health bracket thresholds.
- `VoiceRoutingMatrixTests.cs`: Verifies every cell of the `(SpeakerState x Channel x Distance x ListenerState)` voice relay matrix — guaranteeing **zero bytes** leak from dead speakers to living listeners or beyond `30m`.

### 3.3 Headless GitHub Actions CI (`ci.yml` & `daily-depot-check.yml`)

- **`ci.yml`** (triggers on `push`, `pull_request`, `workflow_dispatch`):
  1. Installs `SteamRE/DepotDownloader` (cached) and fetches Valheim Dedicated Server Linux Managed DLLs anonymously via:
     `DepotDownloader -app 896660 -depot 896662 -filelist managed-filelist.txt -dir .valheim-server`
     (strictly downloading `valheim_server_Data/Managed/*.dll` so CI runs in seconds without gigabytes of Unity assets).
  2. Runs `dotnet restore` using `nuget.config`.
  3. Runs `dotnet build -c Release -p:ManagedDir=$GITHUB_WORKSPACE/.valheim-server/valheim_server_Data/Managed`.
  4. Runs `dotnet test -c Release --no-build` with `MANAGED_DIR` set, validating all 4 xUnit suites including the `Mono.Cecil` hook & full CIL audit.
  5. Packages `dist/ValheimTTT-<version>.zip` with forward-slash POSIX paths (`python3 -m zipfile` or `zip`) and validates the archive contents (`manifest.json`, `icon.png`, `README.md`, `plugins/ValheimTTT.dll`, zero `\` separators).
- **`daily-depot-check.yml`** (cron `0 7 * * *` + `workflow_dispatch`):
  - Pulls the latest `app 896660 / depot 896662` Managed DLLs and runs `dotnet build -c Release` + `HookCheckTests` to detect any Valheim game patch breaking Harmony signatures or `assembly_*` member references within 24 hours.

---

## Section 4 — Two-Plane Network Architecture & Complete RPC Protocol Table

### 4.1 Plane 1 — Public ZDO Plane (Zero Secrets Allowed)

Only publicly observable physical state exists in `ZDOMan`:
- Living player transforms, animations, held weapon visuals, and equipped cosmetic/armor visuals.
- Arena geometry (single static `CustomLocation` ZDO or static blueprint pieces with `WearNTear` locked).
- Floor loot pickups (`ItemDrop` prefabs spawned at `ttt_random_weapon` / `ttt_random_ammo` markers).
- `TTT_Corpse` ragdoll prefabs containing **ONLY**:
  - Copied vanilla appearance hashes from `ZDOVars` (`s_beardItem`, `s_hairItem`, `s_skinColor`, `s_hairColor`, `s_modelIndex`, equipped visual hashes) so the corpse looks identical to the fallen Viking.
  - `ttt_corpse_uid` (`int` opaque server-assigned corpse token — NOT SteamID, NOT killer ID).
  - `ttt_id` (`bool`, initially `false`, flipped to `true` ONLY after a public `E` identification confirms the body).
  - Once `ttt_id == true`, optional confirmed display metadata (`ttt_id_name`, `ttt_id_role`, `ttt_id_cause`) may be published — NEVER before confirmation.

**Hard Prohibition**: Roles, traitor lists, detective status before reveal, credit balances, unconfirmed death lists, DNA killer SteamIDs, and `ttt_traitor_button` coordinates/states are **strictly forbidden** in `ZDOMan`.

### 4.2 Plane 2 — Private Unicast `ZRoutedRpc` Plane

All hidden state flows exclusively via `UnicastRpcBus` calling `ZRoutedRpc.instance.InvokeRoutedRPC(targetPeerId, rpcName, ...)` (and Jötunn `NetworkManager.Instance.AddRPC` for larger compressed summary payloads):

| RPC Name | Direction | Transport | Audience | Payload (`ZPackage`) |
| :--- | :--- | :--- | :--- | :--- |
| `TTT_AssignRole` | S → C | Unicast `ZRoutedRpc` | Per-player | `int roundId, byte role (Innocent/Detective/Traitor), int credits, ulong[] fellowTraitorSteamIds` (empty for non-Traitors), `ulong[] detectiveSteamIds` |
| `TTT_RoundState` | S → C | Per-peer Unicast | All peers (tailored) | `int roundId, byte phase (Wait/Prep/Active/Post), float remainingSec, bool isHaste, float hasteAddedSec, bool isDead` |
| `TTT_CreditUpdate` | S → C | Unicast `ZRoutedRpc` | Specific Traitor/Detective | `int newCredits, string reasonCode` |
| `TTT_EnterSpectator` | S → C | Unicast `ZRoutedRpc` | Newly dead peer ONLY | `Vector3 deathPos, Quaternion deathRot, Vector3 holdingPos` |
| `TTT_SpectatorTargets` | S → C | Unicast `ZRoutedRpc` (4 Hz) | Dead peers ONLY | `int count, { ulong steamId, string name, Vector3 pos, byte hpBracket, byte role }[]` |
| `TTT_SearchCorpse` | C → S | Server `ZRoutedRpc` | Invoker → Server | `int corpseUid, bool covert (true = LShift+E, false = E)` |
| `TTT_OpenCorpseUI` | S → C | Unicast `ZRoutedRpc` | Searcher (covert) or All (public confirm) | `int corpseUid, bool isPublicConfirm, string victimName, byte victimRole, string weaponName, float timeSinceDeathSec, bool hasDna, float dnaRemainingSec, string lastWords` |
| `TTT_DnaPing` | S → C | Unicast `ZRoutedRpc` (5s tick) | Detective holding scanner ONLY | `Vector3 killerWorldPos, float dnaRemainingSec, bool expired` |
| `TTT_TraitorButtons` | S → C | Unicast `ZRoutedRpc` | Traitors ONLY | `int count, { int buttonId, Vector3 pos, string label, float cooldownRemaining, bool usable }[]` |
| `TTT_ActivateTraitorButton` | C → S | Server `ZRoutedRpc` | Traitor → Server | `int buttonId` |
| `TTT_ShopPurchase` | C → S | Server `ZRoutedRpc` | Traitor/Detective → Server | `string itemId` |
| `TTT_VoiceAuth` | S → C | Unicast `ZRoutedRpc` | Per-player on connect/round | `ushort udpPort (2458), ulong sessionToken, uint speakerNumericId` |
| `TTT_ClientChat` | C → S | Server `ZRoutedRpc` | Client → Server | `byte channel (All/Traitor/Spectator), string message` |
| `TTT_ReceiveChat` | S → C | Unicast `ZRoutedRpc` | Authorized recipients ONLY | `byte channel, string senderName, byte senderTag, string message` |
| `TTT_RoundSummary` | S → C | Jötunn `CustomRPC` (gzip) | All peers in `ROUND_POST` | `byte winningTeam, string summaryJson` (full role reveal, kill timeline, Karma deltas) |

### 4.3 `ZRoutedRpc.HandleRoutedRPC` Server Firewall (`HandleRoutedRpcFirewall.cs`)

Every routed RPC arriving on the server passes through a Prefix patch on `ZRoutedRpc.HandleRoutedRPC(ZRoutedRpc.RoutedRPCData data)`:

1. **Stream Cursor Safety (Invariant #3)**:
   Whenever the firewall reads `data.m_parameters` (e.g., inspecting `HitData` on `"Damage"` or chat strings on `"Say"`/`"ChatMessage"`), it MUST capture `int pos = data.m_parameters.GetPos();` and restore `data.m_parameters.SetPos(pos);` inside a `finally` block before returning `true` to vanilla `RouteRPC`.
2. **Sender SteamID64 Resolution (`SteamIdResolver.cs`)**:
   - Look up `ZNetPeer peer = ZNet.instance.GetPeer(data.m_senderPeerID)`.
   - Extract SteamID64 from `peer.m_socket.GetHostName()` (or `PlatformUserID`), stripping Valheim 1.0's `"Steam_"` prefix via `raw.StartsWith("Steam_") ? raw.Substring(6) : raw`.
   - For a listen host (`data.m_senderPeerID == ZRoutedRpc.instance.GetServerPeerID()`), fall back cleanly to the local Steam user ID (`PrivilegeManager` / `SteamUser.GetSteamID()`).
3. **Client Guard**:
   Every client RPC receiver executes `if (sender != ZRoutedRpc.instance.GetServerPeerID()) return;` on line 1, blocking peer-to-peer spoofing completely.
4. **Intercepted Vanilla RPC Hashes (`StringExtensionMethods.GetStableHashCode`)**:
   - `"OnDeath"`: Suppressed from broadcasting death announcements/kill feeds to living players; triggers server-side silent death pipeline instead.
   - `"Damage"`: Deserializes `HitData` (with cursor save/restore!), enforces `ROUND_ACTIVE` gate (blocks pre-round RDM during `ROUND_WAIT`/`ROUND_PREP`), applies server-authoritative Karma damage scaling (`0.5x–1.0x`), updates `ShadowHpAuditor`, and detects silent lethal damage.
   - `"RPC_DamageText"` (hash `15349388`): Dropped on the server so floating damage numbers are never broadcast to clients.
   - `"Say"` & `"ChatMessage"` (hash `-1182660091`): Dropped from vanilla broadcast and re-routed through `ChatIsolationPatches` / `TTT_ReceiveChat` enforcing Alive-vs-Dead and `/t` Traitor-only rules.
   - `"SpawnObject"` / unauthorized admin RPCs: Dropped for non-server senders to prevent prefab/item injection.
5. **`ZNet.SendPlayerList` Privacy Patch**:
   - Postfix/Prefix on `ZNet.SendPlayerList` forces `m_publicPosition = false` for all players and strips dead/unconfirmed indicators so the F2 player list and minimap can never expose player locations or alive/dead status.

---

## Section 5 — Deep Subsystem Specifications (Exact Classes, Harmony Targets & Valheim 1.0 Signatures)

### 5.1 Server FSM, Haste Mode, Role Assignment & Karma

- **`Server/RoundStateMachine.cs`**:
  - Drives the authoritative 4-state server loop via `ZNet.Update` (server-only):
    1. `ROUND_WAIT`: Waits until `MinPlayers` (default `4`, configurable to `2` for local dev) are connected and spawned in the arena.
    2. `ROUND_PREP` (`30s` configurable): Teleports all players to `info_player_deathmatch` spawns, resets vitals/inventories, clears prior round dynamic ZDOs, spawns floor weapons/ammo; all PvP damage blocked by firewall.
    3. `ROUND_ACTIVE` (`300s` base = `5:00`, Haste Mode enabled by default):
       - Assigns roles via `RoleAssigner`, sends unicast `TTT_AssignRole` and `TTT_TraitorButtons` (Traitors only).
       - **Haste Mode**: Every time an Innocent or Detective dies, `remainingSec += 30f` (capped at `300s` or configurable `HasteMaxSeconds`). Living Innocents see only the base Haste clock (never seeing the real bonus time until Haste expires, or exact TTT Haste rules where Traitors see real time and Innocents see Haste time!).
       - Win checks on every death & 1s tick:
         - All Traitors dead → **Innocents Win**.
         - All Innocents & Detectives dead → **Traitors Win**.
         - Timer reaches `0` → **Innocents Win**.
    4. `ROUND_POST` (`15s` configurable): Disables Karma penalties, broadcasts compressed `TTT_RoundSummary` via Jötunn `CustomRPC`, reveals full roles on scoreboard, enables all-talk voice, then transitions cleanly back to `ROUND_PREP`.
- **`Server/RoleAssigner.cs`**:
  - Ratios: `traitorCount = Math.Max(1, (int)Math.Floor(playerCount * 0.25))` (`25%` Traitors), `detectiveCount = playerCount >= 8 ? Math.Max(1, (int)Math.Floor(playerCount * 0.13)) : 0` (`13%` Detectives; configurable threshold `MinPlayersForDetective = 8`).
  - Detective eligibility requires `Karma >= 600`.
  - **Anti-Repeat SteamID Weighting**: Tracks consecutive rounds played as Traitor/Detective per SteamID64; weights selection by `1.0 / (1 + recentRoleCount * 2)` using `System.Security.Cryptography.RandomNumberGenerator` for unbiased shuffles.
  - Starting credits: Traitors start with `2` credits (plus `+1` when `35%` of Innocents die); Detectives start with `1` credit (plus `+1` per confirmed Traitor kill).
- **`Server/KarmaManager.cs`**:
  - Starting Karma `1000`, max `1000`, min `100`, persisted across rounds in server RAM (and optional JSON file in BepInEx config dir).
  - Clean round bonus: `+5` (`+10` if zero team damage).
  - Team damage / team kill (RDM): Penalty proportional to victim's Karma (`damage * 0.25 * (victimKarma / 1000)` + `-150` kill penalty); killing an enemy Traitor grants `+35` Karma.
  - **Damage Scaling**: Next round damage multiplier = `Mathf.Clamp(0.5f + 0.5f * (karma / 1000f), 0.5f, 1.0f)` (or quadratic GMod TTT curve `1 - 0.0000025 * (1000 - karma)^2`, clamped `[0.5f, 1.0f]`).
- **`Server/ShadowHpAuditor.cs`**:
  - Maintains authoritative server-side HP (`100f` max) and Armor (`0f` or `20f`) per SteamID64.
  - Intercepts `"Damage"` RPCs in `HandleRoutedRpcFirewall`, applies the exact same armor + headshot + backstab + Karma formula, and triggers server-authoritative silent death the instant `shadowHp <= 0f` — neutralizing client-side godmode or HP desync.

### 5.2 Silent Death, `TTT_Corpse`, DNA Scanner & Zero-Blackout Holding-Room Spectator Drone

- **`Death/SilentDeathPatches.cs`**:
  - `Player.CreateTombStone`: Prefix returning `false` during TTT sessions (no gravestones, no loot bags exposing death).
  - `Skills.OnDeath`: Prefix returning `false` (no skill loss).
  - `Player.OnDeath`: Intercepted so vanilla death animation, scream, world death pin, and death screen are suppressed; instead triggers server silent death transition and drops the player's held weapon cleanly.
  - `Game.RequestRespawn`: Suppressed while dead in `ROUND_ACTIVE` so dead players remain in spectator mode until `ROUND_PREP`.
  - `Hud.UpdateBlackScreen`: Prefix/Postfix forcing `m_loadingScreen.alpha = 0f` and disabling `m_loadingBlack` during holding-room teleports so transitions are **zero-blackout** and instantaneous.
  - `Player.TakeInput`: Prefix returning `false` whenever local player is in Spectator Drone mode so holding-room avatar never walks, swings, or eats.
- **`Death/TttCorpsePrefab.cs` & `Death/TttCorpseComponent.cs`**:
  - Clones Valheim's `Player_ragdoll` via Jötunn `PrefabManager.Instance.CreateClonedPrefab("TTT_Corpse", "Player_ragdoll")`.
  - **CRITICAL (`m_ttl = 8f` trap)**: Immediately calls `UnityEngine.Object.DestroyImmediate(corpse.GetComponent<Ragdoll>())` so vanilla's 8-second ragdoll despawner is completely removed! Preserves the skinned mesh / ragdoll rigidbodies (sleeping them after `2.5s` for CPU stability).
  - Copies visual appearance from victim's ZDO using `ZDOVars` hashes (`s_beardItem`, `s_hairItem`, `s_skinColor`, `s_hairColor`, `s_modelIndex`, chest/legs/helmet/cape visual hashes).
  - Attaches `TttCorpseComponent : MonoBehaviour, Hoverable, Interactable` implementing **all 3 Valheim 1.0 `Hoverable` methods**:
    - `public string GetHoverText()` → Shows `"[<color=yellow>E</color>] Search Body\n[<color=yellow>LShift+E</color>] Covert Search"` (if unconfirmed) or confirmed identity summary.
    - `public string GetHoverName()` → `"Unidentified Body"` until `ttt_id == true`, then `"{VictimName}'s Body ({Role})"`.
    - `public Vector3 GetHoverOffset()` → `new Vector3(0f, 0.5f, 0f)`.
  - `Interact(Humanoid user, bool hold, bool alt)`: Reads `Input.GetKey(KeyCode.LeftShift)` (`covert = true` for Traitors/Detectives inspecting silently without broadcasting confirmation; `covert = false` triggers public identification and scoreboard reveal) and sends `TTT_SearchCorpse` to server.
- **`Death/CorpseInspectModal.cs`**:
  - Jötunn `GUIManager` modal displaying victim name, role badge (color-coded Green/Blue/Red), cause of death / weapon, elapsed time since death, last words, and a `"Sample DNA"` button (visible only to Detectives carrying Odin's Rune DNA Scanner when `hasDna == true`).
- **`Server/DnaTracker.cs`**:
  - Records killer SteamID64, weapon, and kill distance on every player death.
  - Decay formula: `dnaLifetime = Mathf.Max(30f, 120f - killDistanceMeters * 2.5f)` (`ExpireAt = now + dnaLifetime`).
  - Once sampled by a Detective, sends a unicast `TTT_DnaPing` every **`5.0s`** with the killer's live world position until `ExpireAt` elapses or the killer dies.
- **`Spectator/HoldingRoomManager.cs` & `Spectator/SpectatorDronePatches.cs`**:
  - Computes holding-room coordinates horizontally offset from the active sky arena center:
    `holdingPos = new Vector3(arenaCenter.x + 9600f, 5200f, arenaCenter.z + 9600f)`.
  - Why `+9600m X, +9600m Z`? Valheim's `ZoneSystem.GetZone(Vector3 pos)` divides **only `X` and `Z`** by `64m` (`Vector2i`). Purely vertical separation keeps the dead player in the exact same ZDO zone as living players, leaking their existence and position! A `9600m` horizontal offset places dead avatars `150` zones away (>6 active zones), guaranteeing `ZDOMan` sends zero dead-player ZDOs to living clients.
  - Teleports dead player via `RPC_TeleportTo(holdingPos, Quaternion.identity, distantTeleport: false)` (instant, zero loading screen) and freezes physics: `player.m_body.isKinematic = true; player.m_body.useGravity = false;`.
  - `SpectatorDronePatches` patches `GameCamera.UpdateCamera`:
    - **Free-Cam 6-DOF Drone**: `WASD` + `Space`/`LCtrl` + Mouse look + `LShift` speed boost starting from `deathPos`.
    - **Living-Player Orbit**: Left/Right click cycles through `TTT_SpectatorTargets` (4 Hz server unicasts sent strictly to dead peers) to orbit living players smoothly without touching the local avatar's transform.

### 5.3 Embedded `Concentus 1.1.7` Opus Voice (`2458/UDP` Async Sidecar) & Dual Chat Isolation

- **`Voice/OpusCodecWrapper.cs`**:
  - Wraps `Concentus.Structs.OpusEncoder` and `Concentus.Structs.OpusDecoder`:
    - Sample rate: `48000 Hz`, Mono (`1` channel), `OpusApplication.OPUS_APPLICATION_VOIP`.
    - Frame size: `960` samples (`20ms`).
    - Bitrate: `24000 bps`, VBR enabled (`UseVBR = true`), In-band FEC enabled (`UseInbandFEC = true`), Packet Loss Perc `10`.
- **`Voice/MicCaptureService.cs`**:
  - Uses `UnityEngine.Microphone.Start(deviceName, loop: true, lengthSec: 1, frequency: 48000)`.
  - Reads circular ring deltas every `Update`, accumulates exact `960`-sample (`20ms`) frames, applies configurable Push-to-Talk (`V` for Proximity, `G` / `Mouse4` for Traitor Radio) or Voice Activity Detection (RMS gate), encodes via `OpusCodecWrapper`, and hands opus frames to `UdpVoiceClient`.
- **`Voice/SpatialSpeakerProxy.cs`**:
  - Attached to a lightweight proxy `GameObject` per remote speaker (`AudioSource` with `spatialBlend = 1.0f` for Proximity or `0.0f` for Traitor Radio / Dead Spectator chat, `rolloffMode = AudioRolloffMode.Logarithmic`, `minDistance = 2.0f`, `maxDistance = 30.0f`).
  - **Low-Latency Spatialized Playback Pattern (Invariant #5)**:
    - Assigns a looping, non-streaming `AudioClip` pre-filled with constant `1.0f` samples (`AudioClip.Create("TTT_DummyCarrier", 48000, 1, 48000, stream: false)`).
    - Implements `OnAudioFilterRead(float[] data, int channels)` pulling decoded PCM samples from a lock-free `60ms` jitter ring buffer (with Opus PLC `Decode(null, ...)` on packet miss) and multiplying `data[i] *= sample`.
    - Result: ~20–60ms end-to-end latency while Unity's native 3D audio DSP applies genuine distance attenuation, HRTF panning, and occlusion to the multiplied carrier!
- **`Voice/UdpVoiceServer.cs` & `Voice/UdpVoiceClient.cs`**:
  - Server binds async `UdpClient` on port **`2458/UDP`** (configurable `VoiceUdpPort`).
  - Clients receive a 64-bit `sessionToken` and `speakerNumericId` via unicast `TTT_VoiceAuth` over `ZRoutedRpc`.
  - **Binary UDP Packet Format (Little-Endian, 21-byte header)**:
    - `[0..1]` Magic `0x5454` (`"TT"`)
    - `[2]` PacketType: `0x01 = HELLO` (5s NAT keepalive), `0x02 = VOICE`
    - `[3]` Channel: `0x00 = Proximity`, `0x01 = TraitorRadio`, `0x02 = Spectator`
    - `[4..11]` `ulong SessionToken` (validated on C→S; replaced with `0` on S→C)
    - `[12..15]` `uint SpeakerId`
    - `[16..19]` `uint SequenceNumber`
    - `[20]` `byte Flags` (`0x01 = EndOfTransmission`)
    - `[21..N]` Raw Opus frame bytes (max ~200 bytes)
  - **Server Star-Relay Routing Matrix (Zero-Leak Enforced)**:

    | Speaker State | Requested Channel | Living Innocent Listener | Living Detective Listener | Living Traitor Listener | Dead Spectator Listener |
    | :--- | :--- | :--- | :--- | :--- | :--- |
    | **Alive** | `Proximity` | Sent **ONLY if `dist <= 30.0m`** (3D) | Sent **ONLY if `dist <= 30.0m`** (3D) | Sent **ONLY if `dist <= 30.0m`** (3D) | Sent (3D at speaker pos) |
    | **Alive (Traitor)** | `TraitorRadio` | **0 bytes** | **0 bytes** | Sent (2D radio) | Sent (2D radio) |
    | **Alive (Non-Traitor)** | `TraitorRadio` | Downgraded to `Proximity` (`<=30m`) | Downgraded to `Proximity` (`<=30m`) | Downgraded to `Proximity` (`<=30m`) | Sent |
    | **Dead** | Any | **0 bytes** | **0 bytes** | **0 bytes** | Sent (2D spectator) |
    | **`ROUND_WAIT` / `ROUND_POST`** | Any | Sent (2D all-talk) | Sent (2D all-talk) | Sent (2D all-talk) | Sent (2D all-talk) |

- **`Voice/ChatIsolationPatches.cs`**:
  - Patches **BOTH** `Talker.Say` (`"Say"`) and `Chat.SendText` (`"ChatMessage"`).
  - Intercepts `/t <msg>` prefix for Traitor-only text chat (strictly validated server-side; non-Traitors attempting `/t` receive local error without leaking).
  - Dead players' text chat routes exclusively to dead spectators via `TTT_ReceiveChat` (zero bubbles, zero chat lines delivered to living clients).

### 5.4 Combat Overhaul, First-Person Lock, Anonymity HUD & Viking TTT Arsenal

- **`Combat/VitalsNormalizationPatches.cs`**:
  - `Player.GetTotalFoodValue(out float hp, out float stamina)`: Postfix sets `hp = 100f; stamina = 100f;` (and `GetMaxEitr` → `0f`), completely neutralizing food/stat disparities between players.
  - `Player.GetBodyArmor()`: Postfix returns `hasBodyArmorVest ? 20f : 0f`.
  - `HitData.DamageTypes.ApplyArmor(float ac)`: Ensures clean, predictable TTT damage reduction (`20` armor = flat `~30%` damage mitigation matching GMod Body Armor rather than Valheim's steep nonlinear PvE curve).
- **`Combat/HeadshotBackstabPatches.cs`**:
  - **Ranged Headshots**: Because Valheim's `Player` uses a single `CapsuleCollider`, patches projectile impact (`Projectile.OnHit` / `Character.Damage`) and computes `Vector3.Distance(hit.m_point, target.GetHeadPoint()) <= 0.28f`. On match, multiplies pierce/ranged damage by **`2.0x`** and plays a crisp headshot crunch SFX for the shooter.
  - **PvP Backstab (Runic Assassin Dagger)**: Valheim's vanilla backstab requires `m_baseAI != null` (PvE only). Patches melee hits from `TTT_AssassinDagger` checking `Vector3.Dot(victim.transform.forward, (attacker.transform.position - victim.transform.position).normalized) < -0.35f` (attacker behind victim's rear cone). On match, sets `hit.m_damage.m_pierce = 999f` (instant silent kill) and consumes the single-use dagger.
- **`Combat/FirstPersonEnforcerPatches.cs`**:
  - Patches `GameCamera.GetCameraPosition` / `GameCamera.UpdateCamera` during living play to lock camera at eye height (`player.GetHeadPoint() + forward * 0.08f`) and disable scroll-wheel zoom-out.
  - Applies `ShadowCastingMode.ShadowsOnly` to the local player's head, hair, beard, and helmet `Renderer`s so the first-person camera never clips inside the Viking's skull while preserving full third-person shadows and remote visibility.
- **`UI/AnonymityHudPatches.cs` & `UI/ReticleHealthBracketPatches.cs`**:
  - Suppresses `DamageText.ShowText` (no floating damage numbers), `Minimap.UpdatePlayerPins` / `Minimap.OnMapLeftClick` (no radar/player pins), F2 player list health/position columns, and ESC server status leaks.
  - `EnemyHud.TestShow(Character c, bool isVisible)`: Prefix enforces `distance <= 10.0f` and unobstructed physics raycast (`Physics.Linecast` against `Piece`/`Default`/`Terrain`) so nameplates never show through walls.
  - `EnemyHud.UpdateHuds(Player player, Sadle sadle, float dt)` (exact Valheim 1.0 signature with single-`d` `Sadle`): Replaces vanilla HP bar with `TMPro.TMP_Text` TTT Health Brackets:
    - `90–100%`: `<color=#4CFF4C>Healthy</color>`
    - `70–89%`: `<color=#B6FF4C>Hurt</color>`
    - `45–69%`: `<color=#FFD24C>Wounded</color>`
    - `20–44%`: `<color=#FF7A33>Badly Wounded</color>`
    - `1–19%`: `<color=#FF3333>Near Death</color>`
  - Displays Traitor-only red `T` icon above fellow Traitors (read strictly from private `TTT_AssignRole` RAM list, never ZDOs) and public blue `D` icon above Detectives.
- **`UI/TttHudOverlay.cs`, `UI/BuyMenuModal.cs`, `UI/ScoreboardModal.cs`**:
  - Compact bottom-left role badge + Haste countdown + HP/Stamina + Voice PTT indicator (`PROX` / `RADIO` / `SPEC`).
  - `C`-key Buy Menu built with Jötunn `GUIManager`, unlocked only for alive Traitors and Detectives, sending `TTT_ShopPurchase` to `ShopTransactionService` (server validates role, alive state, credit balance, and stock limit before spawning/granting the item).
  - `Tab` Scoreboard displaying Confirmed Dead, Missing in Action (MIA — shown ONLY to Traitors & Spectators!), Alive, and Karma columns.
- **`Combat/VikingArsenalFactory.cs` & `Combat/ShopTransactionService.cs`**:
  - All weapons cloned from vanilla Valheim 1.0 prefabs via Jötunn `ItemManager` (zero custom `.unity3d` asset bundles required for v1.0):

| Category | Item ID | Base Valheim Prefab | TTT Role & Stats |
| :--- | :--- | :--- | :--- |
| **Floor Primary** | `TTT_Arbalest` | `CrossbowArbalest` | High-burst marksman crossbow (`55` body / `110` HS, slow reload) |
| **Floor Primary** | `TTT_HuntsmanBow` | `BowHuntsman` | Mid-range accurate bow (`32` body / `64` HS, fast draw) |
| **Floor Primary** | `TTT_DvergrRepeater` | `CrossbowRipper` | Rapid close-quarters repeater (`22` body / `44` HS) |
| **Floor Primary** | `TTT_SkirmishSpear` | `SpearCarapace` | Throwable high-impact spear (`40` throw / `28` melee) |
| **Floor Secondary** | `TTT_ThrowingKnives` | `KnifeSilver` | Quiet secondary blade (`24` slash) |
| **Floor Grenade** | `TTT_SmokeBomb` | `BombOoze` (re-tinted gray) | Thick LoS smoke screen (`14s`, zero damage) |
| **Floor Grenade** | `TTT_FireBomb` | `BombLava` | Area-denial incendiary (`8s` burn zone) |
| **Default Melee** | `TTT_Crowbar` | `AxeBronze` (rebalanced) | Low-damage (`15`) melee + shove knockback |
| **Traitor Shop (1 cr)** | `TTT_AssassinDagger` | `KnifeSkollAndHati` | Single-use silent backstab (`999` pierce when `Dot < -0.35f`) |
| **Traitor Shop (1 cr)** | `TTT_BodyArmor` | Passive flag (`+20` AC) | Reduces incoming non-headshot damage by `~30%` |
| **Traitor Shop (1 cr)** | `TTT_SilencedBow` | `BowDraugrFang` | Suppressed fire SFX, `40` body / `80` HS, no tracer glow |
| **Traitor Shop (2 cr)** | `TTT_RunicC4` | Cloned `demister_ball` / ward | Timed explosive (`45s` armed beep, defusable by cutting 1 of 4 wires) |
| **Traitor Shop (1 cr)** | `TTT_Disguiser` | Toggleable server flag | Hides nameplate & health bracket while toggled active |
| **Detective Shop (1 cr)** | `TTT_DnaScanner` | `Wishbone` (custom icon) | Extracts DNA from corpses; triggers `5s` server `TTT_DnaPing` |
| **Detective Shop (1 cr)** | `TTT_HealingStation` | Cloned `piece_artisanstation` | Deployable `200` HP shared healing pool (`+10 HP/s` on `E`) |
| **Detective Shop (1 cr)** | `TTT_BodyArmor` | Passive flag (`+20` AC) | Identical `+20` body armor vest |
| **Detective Shop (1 cr)** | `TTT_Binoculars` | Custom spyglass item | Long-range zoom + remote corpse identification (`25m` LOS) |

### 5.5 `Y = 5600m` Sky Arenas, `.fgd` Entities & Ownership-Claiming Fast Reset

- **`Arena/SkyArenaManager.cs` & `Arena/BlueprintArenaLoader.cs`**:
  - Builds/loads enclosed Viking TTT arenas floating at **`Y = 5600m`** (completely above world terrain, ocean, Ashlands/Mistlands weather, and raids; dungeon-safe skybox lighting).
  - Supports both **AssetBundle `CustomLocation`** (single static ZDO for maximum FPS) and human-editable **PlanBuild `.blueprint` + `.entities.json`** files (shipping with embedded **`DefaultArenas/FjordKeep.blueprint`** + **`FjordKeep.entities.json`** — a multi-level Viking keep with courtyard, battlements, underground traitor-tester crypt, sniper tower, and 2 traitor traps).
  - Locks static arena architecture with `WearNTear` indestructibility (`m_noSupportWear = true`, damage immunity) so explosions or attacks never collapse the arena.
- **`Arena/ZdoRoundCleaner.cs`**:
  - Between `ROUND_POST` and `ROUND_PREP`, sweeps every dynamic ZDO within the arena bounding box (`TTT_Corpse`, dropped `ItemDrop`s, `TTT_RunicC4`, `TTT_HealingStation`, arrow/bolt debris) using the **UpgradeWorld ownership-claiming pattern**:
    1. `zdo.SetOwnerInternal(ZDOMan.GetSessionID());`
    2. Mark in `ZDOMan.instance.m_deadZDOs` / invoke `ZDOMan.instance.DestroyZDO(zdo);`
  - Executes in `< 20ms` with zero server reload or client disconnect.
- **`Arena/FgdEntityRuntime.cs` & `Server/TrapAndTesterController.cs`**:
  - Parses `.entities.json` defining classic TTT `.fgd` logical entities:
    - `info_player_deathmatch`: 16+ spaced spawn points with facing yaw.
    - `ttt_random_weapon` & `ttt_random_ammo`: Weighted floor loot spawners refreshed every `ROUND_PREP`.
    - `ttt_traitor_check`: Interactive **Dvergr-Lantern Traitor Tester** chamber — closes iron gate, scans single occupant server-side, illuminates **Green Dvergr Lantern** (Innocent/Detective) or **Red Surtling Lantern** (Traitor) for `8s`, with `30s` cooldown.
    - `ttt_traitor_button`: **Zero-ZDO Server-RAM Entity**! Never instantiated as a networked prefab or ZDO. Server sends coordinates/labels exclusively to Traitors via unicast `TTT_TraitorButtons`. Traitor clients project screen-space diamond markers via `Camera.WorldToScreenPoint` and press `E` within range to send `TTT_ActivateTraitorButton`, triggering server-side arena traps (floor trapdoor drop, poison-vent burst, or tester sabotage).

### 5.6 Optional `10–16` Player Scaling & Tier-2 Hardening

- **Networking at 10–16 Players**: Vanilla Valheim's default send queue (`~150 KB/s` cap) can bottleneck at 12–16 active PvP players. Server admins running >10 players are recommended to pair ValheimTTT with **`ValheimTune`** or **`Better Networking PC`** (both drop-in server/client compatible; ValheimTTT detects neither as required).
- **Tier-2 Tamper Attestation**: Servers wanting plugin-list verification can install **`Valheim Enforcer`** (SHA-256 BepInEx plugin + proxy check). Do **not** install `ServerCharacters` alongside `Valheim Enforcer` (known incompatibility; ValheimTTT already isolates arena loadouts in memory).

---

## Section 6 — Phased Build Roadmap & Verification / Playtest Acceptance Checklist

### Phase 1 — Foundation, Build Pipeline, Cecil Audit & Zero-Leak Core
- Solution scaffold (`ValheimTTT.sln`, `ValheimTTT.csproj` with `Concentus 1.1.7` + `ILRepack`), `Core/`, `Config/`.
- `Network/` (`SteamIdResolver`, `UnicastRpcBus`, `HandleRoutedRpcFirewall` with cursor save/restore).
- `Server/` (`RoundStateMachine`, `RoleAssigner`, `KarmaManager`, `ShadowHpAuditor`).
- `tests/ValheimTTT.Tests/` (`HookCheckTests` via `Mono.Cecil 0.11.6`, `RoleAndKarmaTests`) + GitHub Actions CI (`ci.yml`, `daily-depot-check.yml`).

### Phase 2 — Silent Death, `TTT_Corpse`, DNA Scanner & Zero-Blackout Spectator Drone
- `Death/` (`SilentDeathPatches`, `TttCorpsePrefab` stripping `Ragdoll`, 3-method `Hoverable` `TttCorpseComponent`, `CorpseInspectModal`) + `Server/DnaTracker`.
- `Spectator/` (`HoldingRoomManager` at `arena + (9600, 5200, 9600)` with `distantTeleport: false` + `isKinematic = true`, `SpectatorDronePatches` 6-DOF + living orbit).

### Phase 3 — Embedded `2458/UDP` Opus Voice Engine & Dual Chat Isolation
- `Voice/` (`OpusCodecWrapper`, `MicCaptureService`, `SpatialSpeakerProxy` dummy `1.0f` clip + `OnAudioFilterRead`, `UdpVoiceServer` star relay, `UdpVoiceClient` + 5s `HELLO`, `ChatIsolationPatches` for both `Talker.Say` and `Chat.SendText`).
- `tests/ValheimTTT.Tests/VoiceRoutingMatrixTests.cs`.

### Phase 4 — Combat Overhaul, First-Person, Arsenal, HUD, Sky Arenas & Packaging
- `Combat/` (`VitalsNormalizationPatches`, `HeadshotBackstabPatches`, `FirstPersonEnforcerPatches`, `VikingArsenalFactory`, `ShopTransactionService`).
- `UI/` (`AnonymityHudPatches`, `ReticleHealthBracketPatches`, `TttHudOverlay`, `BuyMenuModal`, `ScoreboardModal`).
- `Arena/` (`SkyArenaManager`, `BlueprintArenaLoader`, `ZdoRoundCleaner`, `FgdEntityRuntime`, `Server/TrapAndTesterController`, `FjordKeep.blueprint` + `FjordKeep.entities.json`).
- `tests/ValheimTTT.Tests/CombatMathTests.cs`, `Plugin.cs` full wiring, Thunderstore `packaging/` + POSIX `.zip` verification.

### Verification & Playtest Acceptance Checklist
- [ ] `dotnet build -c Release` succeeds with 0 errors and merges `Concentus.dll` into `ValheimTTT.dll` via `ILRepack`.
- [ ] `dotnet test` passes 100%: `HookCheckTests` (0 broken Harmony targets, 0 missing `assembly_*` CIL references, 0 ZDO secret leaks), `RoleAndKarmaTests`, `CombatMathTests`, and `VoiceRoutingMatrixTests`.
- [ ] Static grep audit confirms zero occurrences of secret keys (`ttt_role`, `ttt_credits`, `ttt_traitors`, `ttt_killer`, `ttt_button`) passed to any `ZDO` setter.
- [ ] `dist/ValheimTTT-1.0.0.zip` uses forward-slash POSIX entry names and contains `manifest.json`, `icon.png`, `README.md`, and `plugins/ValheimTTT.dll`.
- [ ] **Live 2–4 Client Playtest**:
  - [ ] `ROUND_PREP -> ROUND_ACTIVE -> ROUND_POST -> ROUND_PREP` cycles cleanly in `< 1s` without disconnects or leftover corpses/loot.
  - [ ] Killing an Innocent produces zero death notification, zero gravestone, persistent `TTT_Corpse` (>30s verified), zero black screen for victim, and instant 6-DOF spectator drone.
  - [ ] Dead player speaking on `2458/UDP` or typing in chat delivers **zero bytes** to living clients; living speaker beyond `30m` delivers **zero bytes**.
  - [ ] Ranged headshot (`<= 0.28m` from `GetHeadPoint()`) deals `2.0x`; Assassin Dagger backstab (`Dot < -0.35f`) deals `999` pierce; Dvergr Tester lights Green/Red correctly; Traitor buttons invisible to Innocents.

---

## v3.1.0 Architecture & Hardening Summary

### New Unicast & Server-Authoritative RPCs
- **`TTT_BotSync` (S → C)** & **`TTT_BotHit` (C → S)**: Replicates authoritative multiplayer bot states (position, orientation, vitals/brackets, weapon visuals, and Traitor-only `[T]` markers) and validates client-reported bot attacks server-side with full ray-headshot, Karma, Assassin Dagger backstab, and Frost Cryo parity.
- **`TTT_QuickCallout` (C → S)** & **`TTT_ReceiveQuickCallout` (S → C)**: Delivers `[Z]` 8-slice Tactical Quick-Callout radial selections with crosshair target auto-fill and 28m earshot world pings.
- **`TTT_ModeVote` (C → S)**: Extends post-round voting into dual Next Arena & Next Game Mode selection gated by `EnableModeVote` and `AllowedGameModes`.
- **`TTT_WeaponPickup` (C → S)** & **`TTT_StripWeapon` (S → C)**: Synchronizes Murder dropped-crossbow pickups (offset, ammo, blind-pickup fix) and authoritative weapon stripping with inventory-full protection.

### Zero-Console UI & De-Conflicted Controls
- **`[F6]` Host & Match Setup Wizard**: Full in-game host configuration (mode, arena, mutators, bots, round control) paired with `/ttt ...` chat commands so `-console`/`F5` is never required.
- **`[F1]` Role & Controls Guide** & **4.5s Role Reveal Objective Splash**: Immediate onboarding for all roles and controls, plus `[Z]` 8-slice Quick-Callout Radial Wheel and post-round chronological event timeline.
- **De-Conflicted Hotkeys (`M` / `Y`)**: Remapped overlapping shortcuts to `M`/`Y` to prevent keybind collisions with vanilla Valheim and `ValheimPropHunt`.

### Networked Bots & Navigation
- **`BotWaypointGraph`**: Per-arena waypoint graph driving server-authoritative bot roaming, combat targeting, cover/ledge awareness, and `Wait`-phase sky-arena warmup presence.
- Bots participate in full combat math (headshots, Karma adjustments, backstabs, Cryo effects) while preserving zero-leak secret isolation (Traitor bot markers visible only to fellow Traitors).

### Dual-Mod Coexistence (`ValheimPropHunt`) & Security Hardening
- **Sky-Arena Origin `(-4096, 5600, -4096)`**: Relocated default sky-arena coordinates away from `(0, 5600, 0)` so ValheimTTT and `ValheimPropHunt` never overlap spatially, keeping the dead-player holding room offset `+9600m X, +9600m Z` from the active arena origin.
- **World Activation & Dormancy**: `WorldActivationMode.TttWorldNamesOnly`, `/ttt disable`, and a dormant-safe OS microphone lifecycle ensure zero interference and zero microphone capture outside TTT sessions.
- **Anti-Cheat & Headless Guards**: Hardened `TTT_FireBombDeploy`, `TTT_DiscombobulatorBlast`, `HasRangedWeapon` firewall checks, `TTT_FrostCryoHit` LOS/proximity checks, zero-leak Traitor-only `TTT_Decoy` sync, `GUIManager.IsHeadless()` guards across all `ZNet.IsDedicated()` checks, and expanded `Mono.Cecil` convention-named Harmony patch auditing with zero reflection-loaded game assemblies in tests.

---

## v3.2.0 Architecture & Expansion Summary

### Custom Roles Pack #2 (12 Total Roles & Individual Toggles)
- Added 4 server-authoritative roles with full zero-leak isolation and individual `[Roles]` + `[F6]` Host Menu toggles (plus individual toggles `EnableRoleJester`, `EnableRoleGlitch`, `EnableRolePhantom` for Pack #1):
  - **Swapper** (`EnableRoleSwapper`, default `true` when `EnableExtraRoles` is on): `0` outgoing damage; on player-inflicted lethal damage, swaps role and life onto the Swapper while killing the attacker (`0` RDM penalty); environmental/self deaths kill normally.
  - **Deputy** (`EnableRoleDeputy`, default `true`): Innocent-team backup auto-promoted to Detective (`+1` credit, free `TTT_DnaScanner`, public badge announcement) when the Detective dies.
  - **Jackal** (`EnableRoleJackal`, default `false`; enabled in `Chaos` preset & guaranteed in `JackalHunt`): Independent 3rd faction starting with `1` credit (`+1` per 2 kills), curated 7-item shop (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`), and `WinningTeam.Jackal` victory when sole faction standing.
  - **Medium** (`EnableRoleMedium`, default `true`): Innocent-team seer receiving unicast `[SPIRIT ECHO]` HUD markers every `10s` for unconfirmed corpses within `22m` and witness counts (living players within `14m` at time of death) on corpse inspection.

### 6th Game Mode (`JackalHunt`) & Environmental Sabotage (`TTT_EclipseBlackout`)
- **`JackalHunt` (*Three-Way Jackal Hunt*)**: Guarantees a 3-faction round (Jackal vs. Traitors vs. Innocents/Detective), integrated into `[F6]`, `/ttt mode jackalhunt`, and Post-Round Mode Vote.
- **`TTT_EclipseBlackout` (*Fenrir Eclipse Blackout*)**: 19th shop item (`1` credit, Traitor-only, max `1`/round) plunging the sky arena into a `20s` dark eclipse with thunder and pulsing HUD banner/vignette (`60s` global cooldown). Tunable via `[Combat]` (`EnableSabotageEvents`, default `true` / off in `CompetitiveHardcore`; `EclipseDurationSeconds = 20`; `EclipseCooldownSeconds = 60`), `ShopOverridesCsv`, and `[F6]`.

### 2 New Built-In Sky Arenas (6 Total) & Release Verification
- Embedded **`AshlandsCitadel`** (`76×64m`, 4 Traitor traps + `citadel_tester`) and **`MistlandsSanctum`** (`74×62m`, 5 Traitor traps + `sanctum_tester`) alongside `FjordKeep`, `MeadhallVillage`, `DvergrExcavation`, and `DrakkarSkyFleet`.
- **Verification**: `0` build warnings/errors + `ILRepack` merge and **`3802 / 3802`** xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection + zero-leak ZDO audit tests passing.

---

## v3.3.0 Architecture, Valheim-Themed Twists, Polish & Hardening Summary

### 4 Authentic Valheim-Themed Twists (22-Item Shop, 8-Item Jackal Shop & 8 Chaos Mutators)
- **Hugin's Ward Stone (`TTT_WardStone`, 1-CR Detective Deployable)**: Deploys Valheim's `guard_stone` rune ward (`14m` radius); flashes and chimes on nearby PvP violence or corpse tampering, dispatching directional `[WARD TRIGGERED — Nm]` HUD pings strictly to living Detectives with zero role leak.
- **Venom-Laced Banquet Mead (`TTT_PoisonedMead`, 1-CR Traitor Item + `EnableMeadHallFeast`)**: Spawns 2 wholesome banquet tankards (`+15 HP`, 1/round) when `EnableMeadHallFeast` is enabled (`false` in `CompetitiveHardcore`). Traitors can covertly lace an existing tankard (tracked strictly in server RAM with zero ZDO secret keys) or deploy an identical poisoned tankard: victims gain an immediate `+15 HP` alibi, followed `8s` later by `8 HP/s` silent Ooze Venom for `10s` (`80` dmg, curable at a Detective's `Runic Healing Station`).
- **Odin's Raven Horn (`TTT_OdinRavenHorn`, 1-CR Detective & Jackal Recon Gadget)**: 2-use recon horn (bringing the total shop to **22 items** and the curated Jackal shop to **8 items**) granting `6s` of tethered aerial Hugin flight (`32m` radius, nameplates hidden beyond `6m`) while leaving the caster's Viking body vulnerable (auto-cancels immediately upon taking damage).
- **3 New Valheim Chaos `RoundMutator`s (8 Total)**:
  - **`AshlandsCinderStorm`**: Periodic `10s` ember squalls singeing uncovered outdoor Vikings (`3 dmg/s` down to `10 HP` floor unless sheltered under roof cover).
  - **`ForsakenEikthyrRush`**: Infinite sprint/jump stamina, `+20%` movement speed, and `2.2x` Viking Crowbar shove knockback.
  - **`DraugrValkyriePact`**: Unconfirmed, unburned corpses left `>45s` rise as hostile emerald-rot Draugr Thralls (up to 4 active), pressuring rapid corpse identification and flare burns.

### Animations, Ragdolls & VFX Polish
- **Corpses & Ragdolls**: Fixed magenta missing-shader particles on corpse burns (`Particles/Standard Unlit` + 3D fire-ignition SFX), deterministic Viking gear on bot ragdolls, pelvis drift re-alignment at `2.5s` settle, and trapdoor corpse wake.
- **Bot & World Visuals**: Smooth `60–144 Hz` bot position/rotation interpolation, synced melee chop (`AttackPulse`), red hit-flinch (`HurtPulse`), frost-cyan tint + slowed stride when `IsCryoSlowed`, `"attach"` weapon hand sockets, gadget deploy animations + SFX, exponential Runic C4 beep/pitch/flash curve, Fenrir Eclipse initial lightning flash + `EnvMan.m_dirLight` sun dimming (ordered cleanly after Niflheim mist), and hovering 3D cyan Spirit Wisp orbs over unconfirmed corpses for the Medium.

### Zero-GC Performance, Security Hardening & Release Verification
- **Zero-GC & Idle Optimization**: Zero-alloc `50 Hz` `UdpVoiceClient` TX scratch buffer, cached 3D world-marker/nameplate/scoreboard/keybind strings, static `TttBotAvatar.ActiveAvatars` & `TttCorpseComponent.ActiveCorpses` registries, cached Dvergr tester lights, and idle server tick skips (`GetPeers().Count == 0`, 0 spectators, event-driven config sync).
- **Anti-Exploit & RPC Hardening**: Fixed Swapper & Jester `8s` disconnect exploit (disconnecting after non-lethal damage never triggers Swapper Soul-Trade or Jester Solo Victory), purged disconnected role rosters, mid-round late-joiner sync, grounded arena floor checks for `LastSafeArena`, C4 defuse modal auto-close on death, post-round vote deduplication + `0.25s` cooldown, `0.10s–0.35s` C→S RPC rate limits, `4096B` C→S packet size guard, and `256 KB` GZip decompression cap.
- **Verification**: `0` build warnings, `0` errors + `ILRepack` merge, `0` unauthorized `zdo.Set(` writes, and **`3,811 / 3,811`** xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection tests passing.
