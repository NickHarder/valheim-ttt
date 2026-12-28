# ValheimTTT — Trouble in Terrorist Town for Valheim 1.0

Native **Trouble in Terrorist Town (TTT)** total-conversion multiplayer mod for **Valheim 1.0** featuring zero-leak two-plane networking, silent deaths with persistent inspectable corpses, Odin's Rune DNA tracking, zero-blackout 6-DOF spectator drones, embedded 3D spatialized `Concentus` Opus proximity/radio voice chat (`2458/UDP`), normalized first-person Viking combat, `Y = 5600m` sky arenas with an in-game Arena Builder, **5 playable game modes**, **5 Chaos round mutators**, **4 turnkey server presets** with live hot-reload & server-to-client config sync, optional custom roles, and solo/group testing bots.

## Documentation

- [PLAN.md](PLAN.md) — File-by-file architecture, RPC tables, Harmony signatures, `.csproj` + `ILRepack` config, and phased roadmap.
- [AGENTS.md](AGENTS.md) — Always-on engineering rules, parallel subagent ownership, and non-negotiable Valheim 1.0 zero-leak invariants.
- [PROMPTS.md](PROMPTS.md) — Autonomous build & verification prompts.

---

## Survival World & `.fch` Character Save Safety

ValheimTTT is **dormant by default** in your normal singleplayer and co-op survival worlds so you never have to uninstall the mod between survival and TTT nights:

- **`WorldActivationMode = TttWorldsOnly`** *(default under `[General]` in `com.valheimttt.mod.cfg`; options: `TttWorldsOnly`, `DedicatedOnly`, `Always`)*:
  - **Normal survival worlds** (singleplayer or listen-host worlds not named `TTT*`): ValheimTTT stays completely inactive — zero sky-arena teleports, zero combat/HUD overrides, and zero inventory interference.
  - **Automatic activation**: Activates automatically on **dedicated servers**, on any world whose name starts with **`TTT`** (e.g. `TTT_Arena`), when launched with **`--ttt`** (or `VALHEIMTTT_ENABLE=1` / `VALHEIM_TTT=1`), or on demand in-game via **`/ttt_enable`**.
- **`.fch` Character & World Save Protection**: While a TTT session is active (`BlockWorldSavesInTtt = true` by default), ValheimTTT blocks destructive `.fch` character profile and survival world overwrites so TTT arena loadouts never clobber your Viking's survival gear or skills.

---

## Installation & Dedicated Server Guides

### Client Installation (r2modman / Gale — Friend Groups)

1. Install **r2modman** or **Gale** and create a fresh **Valheim** profile.
2. Install the two required Thunderstore dependencies:
   - `denikson-BepInExPack_Valheim` (`5.4.2360+`)
   - `ValheimModding-Jotunn` (`2.30.3+`)
3. **Important — Local `.zip` Imports & Profile Codes**: Until ValheimTTT is published directly on Thunderstore, **local `.zip` imports are NOT exported in r2modman/Gale profile codes**. You can share a profile code for `BepInExPack_Valheim` + `Jotunn`, and then **each player must import `ValheimTTT-3.0.0.zip` locally** via **Settings → Import local mod**.
4. Launch Valheim through the mod manager, join the server via IP/Steam, and check the **Voice HUD status indicator** (`HELLO_ACK`) to verify `2458/UDP` audio connectivity.

### Manual BepInEx Installation (Client or Server)

1. Install `BepInExPack_Valheim` (`5.4.2360+`) and `Jotunn` (`2.30.3+`) into your Valheim or Valheim Dedicated Server directory.
2. Extract **only `plugins/ValheimTTT.dll`** from `dist/ValheimTTT-3.0.0.zip` and place it at:
   ```text
   <ValheimRoot>/BepInEx/plugins/ValheimTTT/ValheimTTT.dll
   ```
   > **Warning:** Do **NOT** extract `ValheimTTT-3.0.0.zip` directly into the Valheim game root! Thunderstore archives package DLLs under `plugins/ValheimTTT.dll` (which mod managers map into `BepInEx/plugins/`), not `BepInEx/plugins/...`.

### Linux Dedicated Server

Always launch via **`./start_server_bepinex.sh`** (provided by `BepInExPack_Valheim`), **NOT** `./valheim_server.x86_64`. `start_server_bepinex.sh` injects Unity Doorstop via `LD_PRELOAD` so BepInEx and `ValheimTTT.dll` load; invoking `./valheim_server.x86_64` directly skips BepInEx completely.

**Explicitly omit `-crossplay`** — ValheimTTT requires direct Steamworks UDP (no PlayFab relay) for deterministic SteamID64 peer authentication, low-jitter PvP hitreg, and `2458/UDP` voice pairing:

```bash
chmod +x ./start_server_bepinex.sh
./start_server_bepinex.sh \
  -name "Viking TTT" \
  -port 2456 \
  -world "TTT_Arena" \
  -password "changeme_secret" \
  -public 0
```

Open UDP ports `2456–2458` on your Linux firewall (example with `ufw`):

```bash
sudo ufw allow 2456:2458/udp
```

### Windows Dedicated Server

1. Install `BepInExPack_Valheim` (`5.4.2360+`), `Jotunn` (`2.30.3+`), and `BepInEx\plugins\ValheimTTT\ValheimTTT.dll` in your Valheim Dedicated Server directory.
2. Edit **`start_headless_server.bat`** and ensure **`-crossplay` is omitted**:
   ```bat
   valheim_server -nographics -batchmode -name "Viking TTT" -port 2456 -world "TTT_Arena" -password "changeme_secret" -public 0
   ```
3. Open UDP ports **`2456–2458`** in Windows Defender Firewall using an elevated PowerShell prompt:
   ```powershell
   New-NetFirewallRule -DisplayName "ValheimTTT Server + Voice (UDP)" -Direction Inbound -Protocol UDP -LocalPort 2456-2458 -Action Allow
   ```

### Docker Dedicated Server (Turnkey `lloesche/valheim-server`)

A ready-to-run Compose stack is included at [packaging/docker-compose.yml](packaging/docker-compose.yml) with `BEPINEX: "true"`, `-crossplay` omitted, `-world TTT_Arena`, and `2456–2458/UDP` mapped:

```bash
docker compose -f packaging/docker-compose.yml up -d
```

1. Place `Jotunn.dll` under `./valheim-data/BepInEx/plugins/Jotunn/` and `ValheimTTT.dll` under `./valheim-data/BepInEx/plugins/ValheimTTT/ValheimTTT.dll`.
2. Add admin SteamID64s to `./valheim-config/adminlist.txt`.
3. Configure `VoicePublicHost` (and `VoicePublicPort` if remapped) in `./valheim-data/BepInEx/config/com.valheimttt.mod.cfg` for Docker/NAT clients, then restart the container.

### Voice Sidecar Networking (`2458/UDP`, `VoicePublicHost` & `HELLO_ACK`)

| Port / Config | Purpose |
| --- | --- |
| **`2456–2457/UDP`** | Standard Valheim game & Steam server query ports. |
| **`2458/UDP`** (`VoiceUdpPort`) | Embedded **ValheimTTT `Concentus` Opus Voice Star Relay** enforcing `<= 30m` 3D proximity, Traitor/Infected radio, and strict 0-byte dead-to-living isolation. |
| **`VoicePublicHost`** (`[Voice]`) | Public IP or DNS hostname advertised to clients via `TTT_VoiceAuth` (leave empty on direct LAN/public hosts; **required** behind Docker, reverse-NAT, or multi-homed servers). |
| **`VoicePublicPort`** (`[Voice]`) | External UDP port advertised to clients (`0` = inherit `VoiceUdpPort`; set when your router/Docker maps `2458/UDP` to a different external port). |
| **`HELLO_ACK` HUD Indicator** | Clients display live voice handshake status on the HUD once the server acknowledges their `HELLO` packet on `2458/UDP`, making blocked firewalls or wrong `VoicePublicHost` settings immediately obvious. |

*Optional Scaling & Hardening (10–16 players)*: Pair with `ValheimTune` or `Better Networking PC` to lift Valheim's default send-queue cap, or `Valheim Enforcer` for client plugin attestation *(do not pair `ServerCharacters` with `Valheim Enforcer`)*.

---

## Player Quick-Reference Controls

All configurable hotkeys are bound under `[Controls]` and `[Voice]` in `BepInEx/config/com.valheimttt.mod.cfg`:

| Keybind | Action | Config Key (Default) |
| --- | --- | --- |
| **`V`** | Proximity Push-to-Talk (3D spatialized, `<= 30m`) | `ProximityPushToTalkKey` (`V`) |
| **`G`** | Traitor / Infected Radio Push-to-Talk | `TraitorRadioPushToTalkKey` (`G`) |
| **`C`** | Open / Close Traitor or Detective Buy Menu | `BuyMenuKey` (`C`) |
| **`E`** | Publicly Confirm Corpse / Activate Dvergr Tester / Interact | Valheim Use (`E`) |
| **`LeftAlt + E`** | Covert Corpse Search (inspect privately without confirming) | Built-in modifier + Use |
| **`H`** *(hold)* | Drag / Reposition a nearby corpse (`<= 2.8m`) | `CorpseDragKey` (`H`) |
| **`J`** | Hel's Shroud Body Bag — conceal/carry or dump a corpse (`<= 4.5m`) | `CorpseBagKey` (`J`) |
| **`B`** | Toggle Rune Disguiser (hides nameplate & health bracket) | `DisguiserKey` (`B`) |
| **`I`** | Open TTT Inventory / Equipment | `InventoryKey` (`I`) |
| **`Tab`** *(hold)* | Show Live Scoreboard (confirmed deaths, MIA, Karma) | Built-in (`Tab`) |
| **`1`–`4`** | Cast Post-Round Map / Mode Vote during `RoundPhase.Post` | Built-in (`Alpha1`–`Alpha4`) |
| **`/t <msg>`** | Private Adversary Team Text Chat (living Traitors & Infected `[HIVE]`) | Chat prefix `/t ` |

---

## 5 Game Modes & 5 Chaos Round Mutators

### Game Modes (`DefaultGameMode` / `/ttt_mode`)

Configure `DefaultGameMode`, `AllowedGameModes`, `EnableModeVote`, `EnableWaitWarmupDuels`, and `PostRoundPvpEnabled` under `[Rounds]`:

| Mode | Summary & Win Condition |
| --- | --- |
| **`ClassicTtt`** | Classic Trouble in Terrorist Town: Innocents, Traitors, Detectives, optional custom roles (`Jester`/`Glitch`/`Phantom`), buy menus, corpses, DNA tracking, Dvergr Testers, and Traitor traps. |
| **`Infection`** *(Draugr Outbreak)* | Patient-zero Infected (`TTT_DraugrClaws`) hunts Survivors. Slain Survivors respawn mid-round (`TTT_MidRoundRespawn`) as Infected sharing adversary radio (`G`). Infected win by converting everyone; Survivors win by outlasting the clock. |
| **`Murder`** *(One-Knife-One-Crossbow)* | One Murderer (`TTT_MurderKnife`) vs. one armed Bystander (`TTT_MurderCrossbow`) and unarmed Bystanders who collect **5 Rune Shards** (`TTT_RuneShard`) around the arena to earn a crossbow. Shooting an innocent bystander triggers a temporary weapon penalty. |
| **`Hunter`** *(Niflheim Stalker 1vAll)* | A single empowered Hunter stalks the sky arena against cooperating Survivors (`1vAll`). Survivors must coordinate to bring the Hunter down before everyone is eliminated. |
| **`Duel`** *(Sudden Death + Warmup)* | High-tempo Sudden Death arena showdown (also supports optional `EnableWaitWarmupDuels = true` for casual skirmishes during `RoundPhase.Wait` while waiting for `MinPlayers`). |

### Chaos Round Mutators (`ChaosRoundInterval` / `/ttt_mutator`)

Set `ChaosRoundInterval` (`0–10`, default `0` off) and `AllowedMutators` under `[Rounds]`, or toggle live with `/ttt_mutator`:

| Mutator | Effect |
| --- | --- |
| **`GoldenCrossbowsOnly`** | Grants every living player a 1-shot `TTT_InstagibCrossbow` (Valkyrie Instagib Crossbow, no Innocent backfire) for high-stakes arena chaos. |
| **`LowGravityValkyrieLeap`** | Reduced gravity and towering Valkyrie leaps across sky platforms and rooftops. |
| **`NiflheimDenseMist`** | Thick Niflheim fog cutting sightlines for tense close-quarters ambushes. |
| **`DoubleTraitorsParanoia`** | Increased Traitor ratio for maximum paranoia and chaotic crossfire. |
| **`SpeedHaste`** | Accelerated movement speed and faster round tempo. |

---

## Server Presets, Live Hot-Reload & `TTT_ConfigSync`

All server-authoritative settings automatically replicate to connected clients via **`TTT_ConfigSync`** (`TttConfigSnapshotPacket`) — players never have to hand-edit client `.cfg` files to match server weapon scaling, timers, shop overrides, or HUD/voice rules.

### Turnkey Presets (`/ttt_preset <Preset>`)

| Preset | Profile |
| --- | --- |
| **`Classic`** *(default)* | Balanced classic TTT rules (`1.0x` weapon damage, `2.0x` headshot, Haste enabled, Detective halo on, classic 3 roles). |
| **`CasualParty`** | Forgiving friend-group defaults with custom roles (`Jester`/`Glitch`/`Phantom`), faster rounds, relaxed Karma penalties, and Prep All-Talk. |
| **`CompetitiveHardcore`** | Strict deduction settings (`CorpseConfirmMode = DetectiveOnly`, tighter nameplate aim/range, sharper Karma accountability, zero fluff). |
| **`Chaos`** | Enables periodic Chaos mutator rounds, extra wild-card roles, Post-Round PvP, and high-energy round pacing. |

---

## Weapon Arsenal (`1.0x` Exact Damage) & 18-Item Shop

All players spawn normalized at **`100 HP` / `100 Stamina` / `0 Eitr`** with **`0` base armor** (`+20` with Body Armor vest) and **`2.0x` headshot multiplier** (`WeaponDamageMultiplier` and `HeadshotMultiplier` are live-tunable under `[Combat]`).

### Standard Floor & Starter Arsenal

| Item ID | Weapon | Base / Headshot (`1.0x`) | Role & Behavior |
| --- | --- | --- | --- |
| `TTT_Crowbar` | Viking Crowbar *(starter)* | `18` melee | Starter melee weapon + secondary shove knockback. |
| `TTT_Arbalest` | Arbalest | `55` / **`110`** | Precision bolt-action — **1-shot headshot** at `100 HP`. |
| `TTT_HuntsmanBow` | Huntsman Bow | `34` / `68` | Versatile mid-range recurve bow. |
| `TTT_DvergrRepeater` | Dvergr Repeater | `24` / `48` | Rapid-fire CQC repeater (`6.5°` spread). |
| `TTT_Blunderbuss` | Dvergr Blunderbuss | `8 × 9` (`72` max) | Close-quarters 8-pellet scattergun. |
| `TTT_Battleaxe` | Viking Battleaxe | `62` slash | Heavy two-handed melee cleaver. |
| `TTT_SkirmishSpear` | Skirmish Spear | `28` melee / `48` throw | Hybrid thrusting and throwable spear. |
| `TTT_ThrowingKnives` | Throwing Knives | `36` / `72` | `LMB` 3-stack rapid throwing knives. |
| `TTT_Discombobulator` | Discombobulator | Impulse knockback | Concussive rune grenade that launches players & props off ledges. |
| `TTT_SmokeBomb` | Smoke Bomb | LOS screen (`14s`) | Dense smoke cloud to mask escapes or revives. |
| `TTT_FireBomb` | Fire Bomb | `15 HP/s` (`7s`) | Area-denial incendiary pool. |

### 18-Item Traitor & Detective Buy Menu (`C`)

Detectives automatically receive a **free starter `TTT_DnaScanner`** at the start of every Active round — freeing their shop slot for the new **`TTT_FrostCrossbow` (Cryo-Taser)**. Individual item costs, caps, or bans can be tuned live via `ShopOverridesCsv` under `[Combat]`.

#### Traitor-Only Equipment (10 Items)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_AssassinDagger` | Runic Assassin Dagger | 1 | Single-use silent backstab (`999` pierce when `Dot < -0.35`). |
| `TTT_SilencedBow` | Silenced Bow | 1 | Suppressed draw/fire SFX, no glow/poison (`45` body / `90` headshot + `24` arrows). |
| `TTT_RunicC4` | Runic C4 | 2 | Deployable timed explosive (`30–60s` configurable fuse, `12m` blast); defusable by cutting 1 of 4 server-random wires. |
| `TTT_Disguiser` | Rune Disguiser | 1 | Passive toggle (`B` key): hides nameplate and health bracket from other players. |
| `TTT_FlareGun` | Muspelheim Flare Gun | 1 | Single-use corpse incinerator (`<= 15m`) that erases body & DNA evidence. |
| `TTT_Decoy` | Loki Decoy Totem | 1 | Deployable rune totem that redirects Detective DNA Scanner & Radar pings. |
| `TTT_MisfireCrossbow` | Cursed Loki Misfire Arbalest | 1 | Spawns a genuine floor `TTT_Arbalest` ZDO trap (tracked strictly in server RAM) that explodes when an Innocent fires it. |
| `TTT_CorpseBag` | Hel's Shroud Body Bag | 1 | Passive sack (`J` key): conceal, carry, and dump an unconfirmed corpse. |
| `TTT_CorpseMine` | Draugr Corpse Booby-Trap | 1 | Rig an unconfirmed corpse (`<= 4.5m`) to detonate when searched. |
| `TTT_Harpoon` | Kraken Abyssal Harpoon | 1 | Single-use `250`-damage throwable heavy harpoon (`MMB` throw; `28` melee). |

#### Shared Traitor & Detective Equipment (3 Items)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_BodyArmor` | Body Armor Vest | 1 | Passive `+20` body armor (`BodyArmorValue`, ~30% non-headshot mitigation). |
| `TTT_Radar` | Odin's Raven Radar | 1 | Passive periodic pulse (`RadarIntervalSeconds`, default `30s`) revealing living player positions. |
| `TTT_Teleporter` | Bifrost Rune Teleporter | 1 | 3-charge mark (`RMB`) and recall (`LMB`) rune stone (`20s` cooldown). |

#### Detective-Only Equipment (5 Shop Items + Free Starter DNA Scanner)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_DnaScanner` | Odin's Rune DNA Scanner | **Free Starter** | Granted automatically to every Detective on Active start; samples killer DNA from corpses for periodic `5s` killer location pings. |
| `TTT_FrostCrossbow` | Cryo-Taser Frost Crossbow | 1 | Detective shop crowd-control crossbow that freezes/slows suspects for non-lethal interrogation and containment. |
| `TTT_HealingStation` | Runic Healing Station | 1 | Deployable shared `200 HP` healing pool (`HealingStationPoolHp`, `+10 HP/s` on interact). |
| `TTT_Binoculars` | Watcher Binoculars | 1 | Long-range zoom (`RMB`) and remote corpse identification (`26m` LOS `E`). |
| `TTT_Defuser` | Runic Wire Defuser | 1 | Passive `100%` safe Runic C4 wire cutter that preserves planter DNA. |
| `TTT_GoldenCrossbow` | Odin's Golden Judgment | 1 | Single-shot judgment bolt: instant smite on a Traitor, fatal backfire if fired at an Innocent. |

---

## Optional Custom Roles Pack (`Jester`, `Glitch`, `Phantom`)

Classic 3-role TTT (**Innocent**, **Traitor**, **Detective**) is active by default. Enable wild-card roles under `[Roles]` (`EnableExtraRoles = true`, `MinPlayersForExtraRole = 7`, `ExtraRoleChance = 1.0`) or via `/ttt_preset CasualParty` / `/ttt_preset Chaos`:

| Role | Team / Win Condition | Mechanics |
| --- | --- | --- |
| **`Jester`** | Neutral / Solo | Deals **`0` PvP damage** (enforced server-side). If killed during `Active` by an Innocent-team player, the round ends immediately in a **`WinningTeam.Jester` Solo Victory**! If killed by a Traitor or environment, the Jester dies silently with `0` Karma RDM penalty. |
| **`Glitch`** | Innocent Team | Appears inside every Traitor's `[T]` fellow-Traitor roster (shuffled to avoid position leaks) and triggers a **`[GLITCH MOLE WARNING]`** banner for Traitors. Strictly blocked from Traitor Shop, Traitor Buttons, Traitor Radio (`G`), and Traitor Chat (`/t`). |
| **`Phantom`** | Innocent Team | When killed during `Active`, haunts the killer with wispy black **`TTT_PhantomSmoke`** particles. If the haunted killer dies while the round is still active, the Phantom **revives at `50 HP`** back in the arena! |

---

## Sky Arenas, Map Rotation & In-Game Arena Builder

ValheimTTT plays on isolated **`Y = 5600m`** sky arenas (`ArenaElevationY = 5600`) while dead player avatars are frozen in a horizontally offset holding room (`arenaX + 9600m, Y = 5200m, arenaZ + 9600m`) so living clients never receive dead-player ZDO updates.

### 4 Embedded Sky Arenas

| Arena Name | Dimensions & Theme | Key Tactical Features |
| --- | --- | --- |
| **`FjordKeep`** | `72×72m` Viking Sky Fortress | Great Mead Hall, East Smithy, West Barracks, void sky-bridge, North Watchtower, and Underground Tester Crypt. |
| **`MeadhallVillage`** | `80×68m` Viking Sky-Town | 6 enterable roofed buildings (Tavern, Apothecary, Jarl Longhouse, Bell Tower), Cellar Tunnels, Boathouse Sky-Pier, and Town-Square Cage Tester. |
| **`DvergrExcavation`** | `68×68×20m` 3-Tier Black-Marble Spire | Vertical quarry rings around a bottomless central void shaft with Marble Library, Eitr Refinery, Deep Vault, and Resonance Tester. |
| **`DrakkarSkyFleet`** | `84×56m` 3-Ship Sky-Fleet | Flagship, Cargo Hulk, and Dvergr Ironclad lashed together with Crow's-Nest, below-deck cabins, retracting gangplanks, and Brig Containment Tester. |

- **Rotation & Voting (`[Arena]`)**: `ActiveArenaName`, `ArenaRotation`, `RoundsPerArena` (default `4`), and `EnableMapVote` (default `true`).
- **Custom Arenas**: Drop paired `<MapName>.blueprint` (PlanBuild semicolon format) + `<MapName>.entities.json` files into `BepInEx/config/ValheimTTT/Arenas/`.

---

## Admin Console Commands (`/ttt_*`)

Press **`F5`** to open the Valheim console (enable `-console` in Steam launch options on clients). Every admin command is strictly authenticated **server-side** — only the listen-host peer or SteamIDs listed in `adminlist.txt` (`ZNet.m_adminList`) are authorized.

### Match, Config, Mode & Preset Controls

| Console Command | Arguments | Description |
| --- | --- | --- |
| `ttt_preset` | `Classic \| CasualParty \| CompetitiveHardcore \| Chaos` | Apply a turnkey server preset and immediately broadcast `TTT_ConfigSync` to all clients. |
| `ttt_config` | `list \| get <key> \| set <key> <val> \| reload \| reset` | Inspect, live hot-reload, or update server config keys on the fly and sync changes to clients. |
| `ttt_round` | `restart \| end \| pause \| resume` | Control the active round FSM immediately without restarting the server. |
| `ttt_mode` | `ClassicTtt \| Infection \| Murder \| Hunter \| Duel` | Switch the active game mode for the next (or restarted) round. |
| `ttt_mutator` | `<MutatorName \| none>` | Enable or clear Chaos round mutators (`GoldenCrossbowsOnly`, `LowGravityValkyrieLeap`, `NiflheimDenseMist`, `DoubleTraitorsParanoia`, `SpeedHaste`). |
| `ttt_enable` | *(none)* | Activate ValheimTTT on demand in the current world (useful when `WorldActivationMode = TttWorldsOnly`). |
| `ttt_map` | `<ArenaName>` | Switch the active arena and start a fresh `Prep` phase on `<ArenaName>`. |

### Testing Bots, Roles & In-Game Arena Builder

| Console Command | Arguments | Description |
| --- | --- | --- |
| `ttt_bots` | `<0–15>` | Spawn synthetic Viking testing bots (walkable stand-ins, arena waypoint wandering, Dvergr Tester visits, real `TTT_Corpse` + DNA drops on death). Use `ttt_bots 0` to clear. |
| `ttt_clearbots` | *(none)* | Immediately despawn all active bots and remove their sessions. |
| `ttt_forcerole` | `<role> [target]` | Force your own role (or `[target]`'s role) to `Innocent`, `Traitor`, `Detective`, `Jester`, `Glitch`, `Phantom`, `Infected`, or `Hunter`. |
| `ttt_addcredits` | `<amount> [target]` | Grant shop credits to yourself or `[target]` and sync the Buy Menu balance. |
| `ttt_edit` | `<MapName \| off>` | Enter or exit admin Arena Builder mode at `Y = 5600m` (Hammer + `NoCost`, `16×16m` starter platform for new maps, live gizmos). |
| `ttt_mark` / `ttt_unmark` / `ttt_tag` / `ttt_validate` / `ttt_save` | *(editor subcommands)* | Place/remove entity markers (`spawn\|weapon\|ammo\|tester\|button`), tag trap `Piece` ZDOs, validate, and export `.blueprint` + `.entities.json` to `BepInEx/config/ValheimTTT/Arenas/`. |

---

## Building, Testing & Packaging Locally

### 1. Fetch Valheim 1.0 Managed DLLs

Populate `.valheim-server/valheim_server_Data/Managed` automatically via SteamRE DepotDownloader (anonymous app `896660` / depot `896662`), or copy from an existing local Valheim installation:

```bash
# Option A: Download Valheim 1.0 Managed DLLs via DepotDownloader
./scripts/fetch-valheim-managed.sh

# Option B: Copy from an existing local Steam Valheim install
./scripts/fetch-valheim-managed.sh "/path/to/Valheim/valheim_Data/Managed"
```

### 2. Build & Run Full Verification Suite

```bash
dotnet restore ValheimTTT.sln
dotnet build ValheimTTT.sln -c Release
dotnet test tests/ValheimTTT.Tests/ValheimTTT.Tests.csproj -c Release --no-build
```

The Release build automatically merges `Concentus.dll` into `ValheimTTT.dll` via `ILRepack`, producing a single drop-in plugin DLL. The xUnit suite runs:
- **Mono.Cecil 0.11.6 Harmony & CIL Audit** (`HookCheckTests`) — verifies every `[HarmonyPatch]` target signature, `assembly_*` member reference, direct `GetServerPeerID()` guards on client RPC handlers, and static zero-leak ZDO enforcement against Valheim 1.0 Managed DLLs.
- **Core Logic, Modes, Combat, Voice & Security Suites** — role/karma math, custom roles, game modes & Chaos mutators, presets & config sync, combat/weapon stats, 3D voice routing matrix, RPC firewall & anti-exploit boundaries, arena builder export, and round FSM fuzzing.

### 3. Build & Verify POSIX Thunderstore Release Zip

```bash
./scripts/package.sh
```

`scripts/package.sh` reads `version_number` from [packaging/manifest.json](packaging/manifest.json), stages `manifest.json`, `icon.png`, `README.md`, and `plugins/ValheimTTT.dll`, writes `dist/ValheimTTT-3.0.0.zip` with strict POSIX forward slashes, and verifies all 4 entries, zero backslashes, and matching `SHA-256` against `src/ValheimTTT/bin/Release/net48/ValheimTTT.dll`.

### 4. Zero-Leak Static Audit

```bash
grep -rnE "ttt_role|ttt_credits|ttt_traitors|ttt_killer|ttt_button" src/ValheimTTT/
# Must return exit code 1 (zero matches).
```
