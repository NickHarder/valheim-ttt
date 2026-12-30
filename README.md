# ValheimTTT (`v3.6.0`) — Trouble in Terrorist Town for Valheim 1.0

Native **Trouble in Terrorist Town (TTT)** total-conversion multiplayer mod for **Valheim 1.0** featuring **zero-console `[F6]` host setup & `[Z]` social-deduction quick-callouts**, zero-leak two-plane networking, silent deaths with persistent inspectable corpses, in-hand Odin's Rune DNA scanning, zero-blackout 6-DOF spectator drones, embedded 3D spatialized `Concentus` Opus proximity/radio voice chat (`2458/UDP`), normalized first-person Viking combat, **8 built-in `Y = 5600m` sky arenas** with a **`Wait` warmup lobby** and in-game Arena Builder, **6 playable game modes**, **8 Chaos round mutators**, **4 turnkey server presets** with live hot-reload & config sync, **12 total roles** (all individually toggleable), a **25-item equipment shop** with **42 unique `4×-SSAA` procedural SDF icons** & authentic Valheim 1.0 signature twists, **AI 2.0 `VisEquipment` zero-RDM bots with `Y = 5600m` Sky NavMesh & synced emotes**, a **zero-leak `128×128` Tactical Minimap Radar with legend**, and **`ValheimPartyHub` `[F2]` playlist integration**.

## Documentation

- [PLAN.md](PLAN.md) — File-by-file architecture, RPC tables, Harmony signatures, `.csproj` + `ILRepack` config, and phased roadmap.
- [AGENTS.md](AGENTS.md) — Always-on engineering rules, parallel subagent ownership, and non-negotiable Valheim 1.0 zero-leak invariants.
- [PROMPTS.md](PROMPTS.md) — Autonomous build & verification prompts.

---

## What's New in `v3.6.0` — 8 Sky Arenas, 42 Procedural SDF Icons & AI 2.0 Animation Overhaul

- **2 New Built-In Valheim 1.0 Sky Arenas (8 Total)**: Added **`DeepNorthBastion`** (glacial frost citadel with abyssal trapdoor bridge, twin central hearths, and frost-lantern Dvergr tester) and **`SunkenCatacombs`** (Swamp Sunken Crypt fortress with dual iron-grate poison-vent chambers, chasm trapdoor bridge, and Meadhall sanctuary).
- **42-Item `4×-SSAA` Procedural Icon Atlas (`TttIconAtlas`)**: Eliminates all `30` vanilla `m_icons` collisions with unique role-accented `64×64` sprites across all 37 `TTT_*` weapons/gadgets and 5 passive upgrades, plus upgraded Buy Menu role-accent bars & `[PASSIVE]`/`[ACTIVE]` pills, 8 `[Z]` Callout Wheel radial glyphs, `18×18` HUD passive status icons, and a compact Tactical Radar Legend strip (zero GPU allocations in headless server mode).
- **Valheim 1.0 Bot Animations & Gadget VFX**: Fixed `"onGround"`, `"swing_longsword0"`, and upper-body weapon stance (`"statei"` / `"statef"`) in `VikingVisualCloneFactory`, added 1-byte synced bot emotes to `TTT_BotSync`, and added distinct animations & zero-ZDO VFX for `TarFlask`, `PocketPortal`, `OdinRavenHorn`, `PoisonedMead`, `FramingVial`, `WardStone`, and `RunicC4`.

### Highlights From `v3.5.2` — Tactical Radar Material/UV Lock & 1440p/4K/Steam Deck UI Scaling

- **P0 Tactical Minimap Radar `_FogTex` Material & `uvRect` Lock**: `TttTacticalRadar` now clears Valheim's fog-of-war minimap shader material (`material = null`) and locks `m_mapImageSmall.uvRect` to `(0, 0, 1, 1)` on swap, per-frame updates, and a `Minimap.CenterMap` postfix, cleanly restoring the original texture, material, and `uvRect` on exit.
- **1440p / 4K / Steam Deck Resolution-Aware UI Scaling (`TttUiScale`)**: Added `[UI] UiScale` (`0.75–2.0`, default `1.0`) and `GUI.matrix` scaling across HUD, Host Setup Wizard, Scoreboard, Quick-Callout Wheel, FGD entity overlays, and Arena Editor gizmos with aligned world-to-screen projections.

### Highlights From `v3.5.1` — PartyHub Mutator Polish & Solo Playlist Auto-Bot Fill

- **Compound & Aliased PartyHub Twist Presets**: `RoundStateMachine.TryParsePartyHubMutator` now parses compound mutator expressions separated by `|`, `+`, or `,` and maps friendly `ValheimPartyHub` aliases (`ChaosMode` / `PartyChaos`, `NightHunt` / `Mist`, `Hardcore`, `CinderStorm`, and `EikthyrRush`).
- **Solo / 1-Human PartyHub Launch Hardening**: `StartLegFromPartyHub` now automatically spawns enough AI bots (`Math.Max(2 - _sessions.Count, 3)`) whenever fewer than 2 sessions exist after applying `requestedBots`, preventing solo host or 1-human playlist legs from stalling in `Wait`.

### Highlights From `v3.5.0` — AI 2.0 Zero-RDM Bots, Valheim 1.0 Twists, Tactical Radar, PartyHub Bridge & P0/P1 Hardening

- **P0/P1 Multiplayer Hardening**:
  - **Fixed `[Z]` Quick-Callout Wheel ID Scramble (`TttCalloutCatalog`)**: Unified client wheel labels and server broadcasts for IDs `1..8` onto a single canonical catalog so `[2] PROVEN INNOCENT` and `[3] TRAITOR!` (and all 8 options) match 1:1.
  - **Fixed `JackalHunt` Traitor Buttons & Dvergr Testers**: `FgdEntityRuntime.IsClassicTttFamily` now enables Traitor Buttons and Dvergr Testers across both `ClassicTtt` and `JackalHunt`.
  - **Complete `/ttt config reload` & Remote `[F6]` Sync**: `/ttt config reload` now reloads `WeaponAndGadgetBalance.json` and broadcasts `TTT_BalanceSync`; `TttConfigSnapshotPacket` syncs `BotCombatInClassic`, `SpectatorsSeeAllRoles`, and server `ProfileNames[]` to remote `[F6]` admins.
  - **Survival Map Fog-of-War Guard**: Patched `Minimap.UpdateExplore(float, Player)` so sky arena and holding-cell sessions never permanently paint explored circles onto survival maps.
- **AI 2.0 Overhaul (`VisEquipment` Avatars, Sky NavMesh & Zero-RDM Tactical Brains)**:
  - Zero-ZDO skinned Valheim 1.0 Viking bot avatars (`VikingVisualCloneFactory` + `TttBotOutfitCatalog`) matching corpse ragdolls 1:1 on death, backed by `SkyArenaPathfindingPatches` unlocking Recast NavMesh at `Y = 5600m`.
  - Evidence-driven zero-RDM `TttBotSuspicionEngine`: Innocent/Detective bots never attack unrevealed Traitors without evidence (`+100` witnessed attack / Tester red / DNA lock / self-defense, `+85` contraband held, `+95` C4/corpse tamper, `-100` Tester green clear).
  - Full Detective & Traitor playbooks (corpse ID & DNA sampling, Tester operation, Healing Stations/Ward Stones/Defusers, covert C4/Venom Mead/Traitor Buttons/Fenrir Eclipse), `[Z]` quick-callouts, `18m` LOS ranged combat, Cinder Storm roof seeking, and live trapdoor gravity.
- **4 Authentic Valheim 1.0 Signature Twists (Toggleable in `WeaponAndGadgetBalance.json` & `[F6]`, 25-Item Shop)**:
  - **Paired 2-Way Bifrost Pocket Portals (`TTT_BifrostPortals`, 1 CR Traitor & Detective)**: 2-anchor portable warp (`25s` lifetime or `4` transits) carrying players, thrown bombs, and dragged corpses.
  - **Gjall Tar Flask (`TTT_GjallTarFlask`, 1 CR Traitor & Detective)**: Non-lethal `3.8m` sticky slow (`0.65x`, `5s`); igniting with `FireBomb`, `FlareGun`, or Traitor fire jets triggers `45` burst fire damage + `12 DPS` burn.
  - **Loki's Framing Vial (`TTT_FramingVial`, 1 CR Traitor)**: Silently frames a living Innocent (`<= 3m`, server-RAM only, zero ZDO leaks) so the next kill's corpse DNA points to the framed Innocent for `40s` before decaying back to the true killer.
  - **Meadhall Hearth Rested Social Hub**: Huddling peacefully near a lit arena hearth (`<= 4.5m`) with `>= 1` other living Viking for `6s` grants `+15%` stamina regen and `+4m` fog piercing in `NiflheimDenseMist`.
- **Atmosphere Polish, Tactical Radar & `ValheimPartyHub` Bridge**:
  - Added `MusicMan` tension cues + `AudioMan.SetIndoor(true)` sky-wind suppression, a zero-leak `4 Hz` `128×128` Tactical Minimap Radar (showing only client-known corpses, Ward pings, DNA/Radar blips, lit hearths, and known Pocket Portals), and `PartyHubBridge` pure-BCL `AppDomain` integration for `ValheimPartyHub` (`[F2]`).

### Highlights From `v3.4.0` — Live Balance Studio, Dynamic Firewall Ceilings & Post-Audit Hardening

- **Live Balance Studio (`WeaponAndGadgetBalance.json` + Named Profiles)**: Auto-generated, hot-reloadable JSON balance config (`BepInEx/config/ValheimTTT/WeaponAndGadgetBalance.json`) synced to clients via `TTT_BalanceSync` covering all 31 weapon profiles plus Mead, Raven Horn, Ward Stone, C4, Medium, Cinder Storm, Draugr Pact, and Jackal parameters — paired with `/ttt profile <save|load|list|reset> [name]` and an overhauled **`[F6]` Host Setup Wizard** (`[-]`/`[+]` live steppers, multi-flag mutator toggles, custom `.blueprint` arena discovery, synced pause state, and Profile Save/Load bar).
- **Dynamic Anti-Cheat Envelopes**: `WeaponStatRegistry`, `HandleRoutedRpcFirewall`, and `TttBotManager` compute melee, ranged, Harpoon, and bot-hit damage/range ceilings directly from live weapon profiles (fixing `CompetitiveHardcore` & `Chaos` Harpoon headshot drops and keeping custom JSON weapon tuning friction-free).
- **Gameplay & Edge-Case Hardening**: Non-lethal PvP hits now cancel `OdinRavenScout` and trigger `Hugin's Ward Stone`; Traitors/Jackals can `[E] Shatter Ward Stone`; `BuildCurrentConfigSnapshot()` preserves live `BotCount`, `EnableModeVote`, `ActiveArenaName`, and `RoundPaused`; Cinder Storm roof shelter covers 4m–5m 45° roofs while excluding `iron_grate`/`trapdoor*`; Draugr Thralls are filtered from Radar/Spectator/Medium/Tester and fought by regular bots; Phantom haunts clear on corpse burn/consumption; Venom-Laced Mead deals `10.5 HP/s × 10s = 105 HP` (lethal to full-HP drinkers without a Healing Station); and `TttCorpseComponent` displays all 12 role badges.
- **Verified Release Quality**: **`0` build warnings**, **`0` errors** (`ILRepack` merge), **`0` unauthorized `zdo.Set(` writes**, and **`3,820 / 3,820`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection tests.

### Highlights From `v3.3.0` — Valheim-Themed Twists, Animations & VFX Polish, Zero-GC & Security Hardening

- **4 Authentic Valheim-Themed Twists (All Configurable / Toggleable)**:
  - **Hugin's Ward Stone (`TTT_WardStone`, 1-CR Detective Deployable)**: Deploys Valheim's `guard_stone` rune ward (`14m` radius); flashes and chimes on nearby PvP violence or corpse tampering, sending directional `[WARD TRIGGERED — Nm]` HUD pings to living Detectives (zero role leak).
  - **Venom-Laced Banquet Mead (`TTT_PoisonedMead`, 1-CR Traitor Item + `EnableMeadHallFeast`)**: Spawns 2 wholesome banquet tankards (`+15 HP`, 1/round) when `EnableMeadHallFeast` is enabled (`false` in `CompetitiveHardcore`). Traitors can covertly lace an existing tankard (zero ZDO secret keys) or deploy an identical poisoned one: victims receive an immediate `+15 HP` alibi, followed **`8s` later** by `8 HP/s` silent Ooze Venom for `10s` (`80` dmg, curable at a Detective's `Runic Healing Station`).
  - **Odin's Raven Horn (`TTT_OdinRavenHorn`, 1-CR Detective & Jackal Recon Gadget — 22 Total Shop Items, 8-Item Jackal Shop)**: 2-use horn granting **`6s` of tethered aerial Hugin flight** (`32m` radius, nameplates hidden beyond `6m`) while leaving your Viking body vulnerable (auto-cancels immediately if damaged).
  - **3 New Valheim Chaos `RoundMutator`s (8 Total Mutators)**: **`AshlandsCinderStorm`** (`10s` ember squalls singeing uncovered outdoor Vikings at `3 dmg/s` down to `10 HP`), **`ForsakenEikthyrRush`** (infinite sprint/jump stamina, `+20%` speed, `2.2x` Crowbar shove knockback), and **`DraugrValkyriePact`** (unconfirmed, unburned corpses left `>45s` rise as hostile emerald-rot Draugr Thralls, up to 4 active).
- **Animations, Ragdolls & VFX Polish**: Fixed magenta missing-shader corpse burn particles (`Particles/Standard Unlit` + 3D fire-ignition SFX), deterministic Viking gear on bot ragdolls, `2.5s` pelvis drift re-alignment, trapdoor corpse wake, smooth `60–144 Hz` bot interpolation with synced melee chop (`AttackPulse`), red hit-flinch (`HurtPulse`), frost-cyan `IsCryoSlowed` tint/stride, `"attach"` hand sockets, gadget deploy anims/SFX, exponential C4 beep/pitch/flash curve, Fenrir Eclipse initial lightning flash + `EnvMan.m_dirLight` sun dimming (ordered cleanly after Niflheim mist), and hovering 3D cyan Spirit Wisp orbs over unconfirmed corpses for the Medium.
- **Zero-GC Performance & Security Hardening**: Zero-alloc `50 Hz` `UdpVoiceClient` TX scratch buffer, cached 3D world-marker/nameplate/scoreboard/keybind strings, static `TttBotAvatar.ActiveAvatars` & `TttCorpseComponent.ActiveCorpses` registries, cached tester lights, idle server tick skips (`GetPeers().Count == 0`, 0 spectators, event-driven config sync), **fixed Swapper & Jester 8s disconnect exploit**, purged disconnected role rosters, mid-round late-joiner sync, grounded `LastSafeArena` floor checks, C4 defuse modal auto-close on death, vote dedupe + `0.25s` cooldown, `0.10s–0.35s` C→S RPC rate limits, `4096B` C→S packet guard, and `256 KB` GZip decompression cap.
- **Verified Release Quality**: **`0` build warnings**, **`0` errors** (`ILRepack` merge), **`0` unauthorized `zdo.Set(` writes**, and **`3,811 / 3,811`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection tests.

---

## Seamless Grounded, Open-World & Real-Village Valheim 1.0 Integration

ValheimTTT integrates directly into live Valheim 1.0 biomes, oceans, and generated villages without sacrificing survival safety or competitive fairness:

- **Grounded Citadels & Ocean Fleet (Default)**: Built citadels (`FjordKeep`, `DeepNorthBastion`, `SunkenCatacombs`, and the rest of the built-in roster) scout real biome clearings and anchor cleanly to terrain with procedural foundation skirts, exterior `stone_stair` entrance flights, and enclosed trapdoor shafts. `DrakkarSkyFleet` floats directly over real `Y = 30m` Valheim ocean waves, while legacy `SkyPlatform` placement remains selectable via `ArenaPlacementMode`.
- **Open-World & Real Valheim Villages**: Launch rounds anywhere in the world via 1-click **`Play Right Here (Open World)`** (`/ttt_here [radius]`) or **`Real Valheim Village`** (`OpenWorldRealVillage`) inside `[F6]`, complete with a live biome, ward, and nearest-village readiness preview, smart outdoor-square Runic Traitor Tester Shrine placement, 12 zero-ZDO Runic Boundary Ward Torches, and **Odin's Raven Fog Bank** (`/ttt_fog` or Traitor Buy Menu sabotage).
- **100% Survival-Safe World Sandbox**: Active TTT rounds suppress vanilla `RandEventSystem` raids, prevent death pins, skill drain, and tombstones, protect tamed pets alongside vanilla world structures, carts, and ships, and persist crash-safe inventory, food, Eitr, and status-effect backups to disk (restoring cleanly via `Player.Load`).
- **Grounded Bot AI 3.0 & Native Valheim 1.0 Voice**: `ObjectDB`-validated `VisEquipment` Viking bots navigate grounded terrain and multi-story citadels with dual-layer floor/stair snapping, 3-ray whisker obstacle steering, and automatic water recovery, paired with the PCL-retargeted `ILRepack` Opus voice codec verified clean on Valheim 1.0.32.

---

## Survival Safety & Dual-Mod Coexistence

ValheimTTT is **dormant by default** on non-`TTT*` worlds so you never have to uninstall or swap DLLs between survival worlds, Prop Hunt nights, and TTT sessions:

- **`WorldActivationMode = TttWorldNamesOnly`** *(default under `[General]` in `com.valheimttt.mod.cfg`; options: `TttWorldNamesOnly`, `TttWorldsOnly`, `DedicatedOnly`, `Always`)*:
  - **Normal survival & dual-mod worlds** (any world not named `TTT*`, even on a shared dedicated server): ValheimTTT stays completely dormant — zero sky-arena teleports, zero combat/HUD overrides, and **dormant-safe microphone** (zero mic capture or `2458/UDP` audio traffic while inactive).
  - **Automatic & On-Demand Activation**: Activates automatically on worlds whose name starts with **`TTT`** (e.g. `TTT_Arena`), when launched with **`--ttt`** (or `VALHEIMTTT_ENABLE=1` / `VALHEIM_TTT=1`), or live in-game via **`[F6]`** / **`/ttt enable`** (and cleanly deactivates with **`/ttt disable`**).
- **Zero Collisions with the 5-Mod Party Suite (`ValheimPropHunt`, `ValheimFlood`, `ValheimDeathrun`, `ValheimPartyHub`)**:
  - Sky arena origin **`(-4096, 5600, -4096)`** (Prop Hunt uses `(4096, 5600, 4096)`, Flood uses `(-4096, 5600, 4096)`, Deathrun uses `(4096, 5600, -4096)`).
  - Completely disjoint default hotkeys (`F6`, `F1`, `M`, `Y`, `Z`, `V`, `B`, `H`, `J`, `I` — zero overlap across all 31 suite hotkeys).
  - Pure-BCL `PartyHubBridge` registers `"TTT"` with `ValheimPartyHub` (`[F2]`) for seamless multi-mod playlist rotation and runtime `TttSessionGate` activation/deactivation on shared survival worlds.
- **`.fch` Character & World Save Protection**: While a TTT session is active (`BlockWorldSavesInTtt = true` by default), ValheimTTT blocks destructive `.fch` character profile and survival world overwrites so TTT arena loadouts never clobber your Viking's survival gear or skills.

---

## Installation & Dedicated Server Guides

### Windows 1-Click Installer (`scripts/install-windows.ps1`)

From the parent `valheim-mods` workspace root (PowerShell 5.1+ or 7), auto-discover your r2modman / Gale profile or Steam Valheim install:

```powershell
# Install/update ValheimTTT v3.6.0 alone:
.\scripts\install-windows.ps1 -Mods TTT

# Or install the full Valheim Party Suite together:
.\scripts\install-windows.ps1 -Mods All
```

### Client Installation (r2modman / Gale — Friend Groups)

1. Install **r2modman** or **Gale** and create a fresh **Valheim** profile.
2. Install the two required Thunderstore dependencies:
   - `denikson-BepInExPack_Valheim` (`5.4.2360+`)
   - `ValheimModding-Jotunn` (`2.30.3+`)
3. Import `dist/ValheimTTT-3.6.0.zip` via **Settings -> Import local mod** (or run `.\scripts\install-windows.ps1 -Mods TTT`).
4. **1-Click Friend Sharing (`.r2z` Profile File)**:
   > **Important:** r2modman/Gale **Profile Codes** do **not** include locally imported `.zip` mods! Instead, export your finished profile via **Settings -> Export profile as a file** (`.r2z`) and send that `.r2z` file to your friends so they import everything in 1 click — OR have everyone run `.\scripts\install-windows.ps1 -Mods All`.
5. Launch Valheim through the mod manager, join the server via IP/Steam, and check the **Voice HUD status indicator** (`HELLO_ACK`) to verify `2458/UDP` audio connectivity.

### Manual BepInEx Installation (Client or Server)

1. Install `BepInExPack_Valheim` (`5.4.2360+`) and `Jotunn` (`2.30.3+`) into your Valheim or Valheim Dedicated Server directory.
2. Extract **only `plugins/ValheimTTT.dll`** from `dist/ValheimTTT-3.6.0.zip` and place it at:
   ```text
   <ValheimRoot>/BepInEx/plugins/ValheimTTT/ValheimTTT.dll
   ```
   > **Warning:** Do **NOT** extract `ValheimTTT-3.6.0.zip` directly into the Valheim game root! Thunderstore archives package DLLs under `plugins/ValheimTTT.dll` (which mod managers map into `BepInEx/plugins/`), not `BepInEx/plugins/...`.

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

A ready-to-run Compose stack is included at [packaging/docker-compose.yml](packaging/docker-compose.yml) (or use the workspace root `docker-compose.yml` for a dual-mod Prop Hunt + TTT server) with `BEPINEX: "true"`, `-crossplay` omitted, `-world TTT_Arena`, and `2456–2458/UDP` mapped:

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

## Player Quick-Reference Controls (De-Conflicted Defaults)

All configurable hotkeys are bound under `[Controls]` and `[Voice]` in `BepInEx/config/com.valheimttt.mod.cfg`:

| Keybind | Action | Config Key (Default) |
| --- | --- | --- |
| **`F6`** | Open / Close **Host & Match Setup Wizard** (no `-console` needed) | `HostMenuKey` (`F6`) |
| **`F1`** | Open / Close **Role & Controls Guide** | `RoleGuideKey` (`F1`) |
| **`Z`** | Open **Tactical Quick-Callout Radial Wheel** (8 target-aware callouts) | `CalloutWheelKey` (`Z`) |
| **`M`** | Open / Close Traitor or Detective **Buy Menu** | `BuyMenuKey` (`M`) |
| **`Y`** | Traitor / Infected **Radio Push-to-Talk** | `TraitorRadioPushToTalkKey` (`Y`) |
| **`V`** | **Proximity Push-to-Talk** (3D spatialized, `<= 30m`) | `ProximityPushToTalkKey` (`V`) |
| **`B`** | Toggle **Rune Disguiser** / **Hunter Cloak** | `DisguiserKey` (`B`) |
| **`H`** *(hold)* | **Drag / Reposition** a nearby corpse (`<= 2.8m`) | `CorpseDragKey` (`H`) |
| **`J`** | **Hel's Shroud Body Bag** — conceal/carry or dump a corpse (`<= 4.5m`) | `CorpseBagKey` (`J`) |
| **`I`** | Open TTT **Inventory / Equipment** | `InventoryKey` (`I`) |
| **`Tab`** *(hold)* | Show **Live Scoreboard** (confirmed deaths, MIA, Karma) | Built-in (`Tab`) |
| **`E`** | Publicly Confirm Corpse / Activate Dvergr Tester / Interact | Valheim Use (`E`) |
| **`LeftAlt + E`** | Covert Corpse Search (inspect privately without confirming) | Built-in modifier + Use |
| **`LMB`** *(with DNA Scanner)* | Scan a corpse directly in-hand with `TTT_DnaScanner` | Built-in attack |
| **`1`–`4`** | Cast Post-Round **Map / Mode Vote** during `RoundPhase.Post` | Built-in (`Alpha1`–`Alpha4`) |
| **`/t <msg>`** | Private Adversary Team Text Chat (living Traitors & Infected `[HIVE]`) | Chat prefix `/t ` |

---

## 6 Game Modes & 8 Chaos Round Mutators

### Game Modes (`DefaultGameMode` / `[F6]` / `/ttt mode`)

Configure `DefaultGameMode`, `AllowedGameModes`, `EnableModeVote`, `EnableWaitWarmupDuels`, and `PostRoundPvpEnabled` under `[Rounds]`:

| Mode | Summary & Win Condition |
| --- | --- |
| **`ClassicTtt`** | Classic Trouble in Terrorist Town: Innocents, Traitors, Detectives, optional custom roles (`Jester`/`Glitch`/`Phantom`/`Swapper`/`Deputy`/`Jackal`/`Medium`), buy menus, corpses, DNA tracking, Dvergr Testers, Traitor traps, Mead Hall Feast tankards, and Eclipse sabotage. |
| **`JackalHunt`** *(Three-Way Jackal Hunt)* | Dedicated 3-faction mode guaranteeing a **Jackal** (with 8-item shop and kill credits) vs. **Traitors** vs. **Innocents/Detective**. Whichever faction stands last claims victory (`WinningTeam.Jackal` for a solo Jackal win). |
| **`Infection`** *(Draugr Outbreak)* | Patient-zero Infected (`TTT_DraugrClaws`) hunts Survivors. Slain Survivors respawn mid-round (`TTT_MidRoundRespawn`) as Infected sharing adversary radio (`Y`). Infected win by converting everyone; Survivors win by outlasting the clock. |
| **`Murder`** *(One-Knife-One-Crossbow)* | One Murderer (`TTT_MurderKnife`) vs. one armed Bystander (`TTT_MurderCrossbow`) and unarmed Bystanders who collect **5 Rune Shards** (`TTT_RuneShard`) around the arena to earn a crossbow. Shooting an innocent bystander triggers a temporary weapon penalty. |
| **`Hunter`** *(Niflheim Stalker 1vAll)* | A single empowered Hunter (with `[B]` cloak toggle) stalks the sky arena against cooperating Survivors (`1vAll`). Survivors must coordinate to bring the Hunter down before everyone is eliminated. |
| **`Duel`** *(Sudden Death + Warmup)* | High-tempo Sudden Death arena showdown (also supports optional `EnableWaitWarmupDuels = true` for casual skirmishes in the sky-arena `Wait` warmup lobby while waiting for `MinPlayers`). |

### Chaos Round Mutators (`ChaosRoundInterval` / `[F6]` / `/ttt mutator`)

Set `ChaosRoundInterval` (`0–10`, default `0` off) and `AllowedMutators` under `[Rounds]`, or toggle live via **`[F6]`** / `/ttt mutator`:

| Mutator | Effect |
| --- | --- |
| **`GoldenCrossbowsOnly`** | Grants every living player a 1-shot `TTT_InstagibCrossbow` (Valkyrie Instagib Crossbow, no Innocent backfire) for high-stakes arena chaos. |
| **`LowGravityValkyrieLeap`** | Reduced gravity and towering Valkyrie leaps across sky platforms and rooftops. |
| **`NiflheimDenseMist`** | Thick Niflheim fog cutting sightlines for tense close-quarters ambushes. |
| **`DoubleTraitorsParanoia`** | Increased Traitor ratio for maximum paranoia and chaotic crossfire. |
| **`SpeedHaste`** | Accelerated movement speed and faster round tempo. |
| **`AshlandsCinderStorm`** | Periodic `10s` ember squalls singeing uncovered outdoor Vikings (`3 dmg/s` down to `10 HP` floor unless sheltered under roof cover). |
| **`ForsakenEikthyrRush`** | Infinite sprint/jump stamina, `+20%` movement speed, and `2.2x` Viking Crowbar shove knockback. |
| **`DraugrValkyriePact`** | Unconfirmed, unburned corpses left `>45s` rise as hostile emerald-rot Draugr Thralls (up to 4 active), pressuring fast IDs and flare burns. |

---

## Server Presets, Live Hot-Reload & `TTT_ConfigSync`

All server-authoritative settings automatically replicate to connected clients via **`TTT_ConfigSync`** (`TttConfigSnapshotPacket`) — players never have to hand-edit client `.cfg` files to match server weapon scaling, timers, shop overrides, or HUD/voice rules.

### Turnkey Presets (`[F6]` / `/ttt preset <Preset>`)

| Preset | Profile |
| --- | --- |
| **`Classic`** *(default)* | Balanced classic TTT rules (`1.0x` weapon damage, `2.0x` headshot, Haste enabled, Detective halo on, classic 3 roles). |
| **`CasualParty`** | Forgiving friend-group defaults with custom roles (`Jester`/`Glitch`/`Phantom`/`Swapper`/`Deputy`/`Medium`), faster rounds, relaxed Karma penalties, and Prep All-Talk. |
| **`CompetitiveHardcore`** | Strict deduction settings (`CorpseConfirmMode = DetectiveOnly`, `EnableSabotageEvents = false`, `EnableMeadHallFeast = false`, tighter nameplate aim/range, sharper Karma accountability, zero fluff). |
| **`Chaos`** | Enables periodic Chaos mutator rounds, extra wild-card roles (including `EnableRoleJackal = true`), Post-Round PvP, and high-energy round pacing. |

---

## Weapon Arsenal (`1.0x` Exact Damage) & 25-Item Shop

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

### 25-Item Traitor, Detective & Jackal Buy Menu (`M`)

Detectives automatically receive a **free starter `TTT_DnaScanner`** at the start of every Active round — equip it and press **`LMB`** on any corpse to pull DNA, freeing their shop slots for **`TTT_FrostCrossbow`**, **`TTT_WardStone`**, and **`TTT_OdinRavenHorn`**. The independent **Jackal** role accesses a curated **8-item shop** (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`, `OdinRavenHorn`). Individual item costs, caps, or bans can be tuned live via `ShopOverridesCsv` under `[Combat]` (and Eclipse sabotage & banquet tankards via `EnableSabotageEvents`, `EclipseDurationSeconds`, `EclipseCooldownSeconds`, `EnableMeadHallFeast`, and **`[F6]`**).

#### Traitor-Only Equipment (13 Items)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_FramingVial` | Loki's Framing Vial | 1 | Silently tags a living Innocent (`<= 3m`, server RAM only — zero ZDO leaks); your next kill within `45s` spoofs the corpse's DNA to the framed Innocent for `40s` before decaying back to true killer DNA. |
| `TTT_EclipseBlackout` | Fenrir Eclipse Blackout | 1 | Environmental sabotage (max `1`/round): plunges the sky arena into a `20s` dark eclipse with initial lightning flash, `EnvMan.m_dirLight` sun dimming, thunder, and pulsing HUD banner/vignette (`60s` global cooldown). |
| `TTT_PoisonedMead` | Venom-Laced Banquet Mead | 1 | Covertly lace an existing Mead Hall Feast tankard (zero ZDO secret keys) or deploy an identical poisoned one: grants `+15 HP` alibi immediately, then `8s` later inflicts `8 HP/s` silent Ooze Venom for `10s` (`80` dmg, curable at a `Runic Healing Station`). |
| `TTT_AssassinDagger` | Runic Assassin Dagger | 1 | Single-use silent backstab (`999` pierce when `Dot < -0.35`). |
| `TTT_SilencedBow` | Silenced Bow | 1 | Suppressed draw/fire SFX, no glow/poison (`45` body / `90` headshot + `24` arrows). |
| `TTT_RunicC4` | Runic C4 | 2 | Deployable timed explosive (`30–60s` configurable fuse, `12m` blast, exponential beep/pitch/flash curve); defusable by cutting 1 of 4 server-random wires. |
| `TTT_Disguiser` | Rune Disguiser | 1 | Passive toggle (`B` key): hides nameplate and health bracket from other players. |
| `TTT_FlareGun` | Muspelheim Flare Gun | 1 | Single-use corpse incinerator (`<= 15m`) that erases body & DNA evidence. |
| `TTT_Decoy` | Loki Decoy Totem | 1 | Deployable rune totem that redirects Detective DNA Scanner & Radar pings. |
| `TTT_MisfireCrossbow` | Cursed Loki Misfire Arbalest | 1 | Spawns a genuine floor `TTT_Arbalest` ZDO trap (tracked strictly in server RAM) that explodes when an Innocent fires it. |
| `TTT_CorpseBag` | Hel's Shroud Body Bag | 1 | Passive sack (`J` key): conceal, carry, and dump an unconfirmed corpse. |
| `TTT_CorpseMine` | Draugr Corpse Booby-Trap | 1 | Rig an unconfirmed corpse (`<= 4.5m`) to detonate when searched. |
| `TTT_Harpoon` | Kraken Abyssal Harpoon | 1 | Single-use `250`-damage throwable heavy harpoon (`MMB` throw; `28` melee). |

#### Shared Traitor & Detective Equipment (5 Items)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_BifrostPortals` | Bifrost Pocket Portals | 1 | Deployable 2-way paired portals (`>= 4m` apart) warping players, thrown bombs, and dragged corpses (`25s` lifetime or `4` total transits, `1.5s` bounce cooldown). |
| `TTT_GjallTarFlask` | Gjall Tar Flask | 1 | Non-lethal `3.8m` sticky tar puddle (`0.65x` movement slow for `5s`); igniting with `FireBomb`, `FlareGun`, or Traitor fire jets triggers `45` burst fire damage + `12 DPS` burn. |
| `TTT_BodyArmor` | Body Armor Vest | 1 | Passive `+20` body armor (`BodyArmorValue`, ~30% non-headshot mitigation). |
| `TTT_Radar` | Odin's Raven Radar | 1 | Passive periodic pulse (`RadarIntervalSeconds`, default `30s`) revealing living player positions. |
| `TTT_Teleporter` | Bifrost Rune Teleporter | 1 | 3-charge mark (`RMB`) and recall (`LMB`) rune stone (`20s` cooldown). |

#### Detective Equipment (7 Shop Items + Free Starter DNA Scanner)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_DnaScanner` | Odin's Rune DNA Scanner | **Free Starter** | Granted automatically to every Detective on Active start; **`LMB`** scan corpses in-hand for periodic `5s` killer location pings. |
| `TTT_WardStone` | Hugin's Ward Stone | 1 | Deploys Valheim's `guard_stone` rune ward (`14m` radius); flashes and chimes on nearby PvP violence or corpse tampering, sending directional `[WARD TRIGGERED — Nm]` HUD pings to living Detectives (zero role leak). |
| `TTT_OdinRavenHorn` | Odin's Raven Horn *(Detective & Jackal)* | 1 | 2-use recon horn granting `6s` of tethered aerial Hugin flight (`32m` radius, nameplates hidden beyond `6m`) while leaving your Viking body vulnerable (auto-cancels immediately if damaged). |
| `TTT_FrostCrossbow` | Cryo-Taser Frost Crossbow | 1 | Detective shop crowd-control crossbow that freezes/slows suspects for non-lethal interrogation and containment. |
| `TTT_HealingStation` | Runic Healing Station | 1 | Deployable shared `200 HP` healing pool (`HealingStationPoolHp`, `+10 HP/s` on interact; also cures `TTT_PoisonedMead` Ooze Venom). |
| `TTT_Binoculars` | Watcher Binoculars | 1 | Long-range zoom (`RMB`) and remote corpse identification (`26m` LOS `E`). |
| `TTT_Defuser` | Runic Wire Defuser | 1 | Passive `100%` safe Runic C4 wire cutter that preserves planter DNA. |
| `TTT_GoldenCrossbow` | Odin's Golden Judgment | 1 | Single-shot judgment bolt: instant smite on a Traitor, fatal backfire if fired at an Innocent. |

---

## Custom Roles Pack (12 Total Roles — Individually Toggleable)

Classic 3-role TTT (**Innocent**, **Traitor**, **Detective**) is active by default (alongside mode-specific **Infected** and **Hunter** roles). Enable wild-card roles under `[Roles]` (`EnableExtraRoles = true`, `MinPlayersForExtraRole = 7`, `ExtraRoleChance = 1.0`), toggle **every custom role individually** under `[Roles]` or inside **`[F6]`**, or apply `/ttt preset casual` / `/ttt preset chaos`:

| Role | Team / Toggle (`[Roles]`) | Mechanics |
| --- | --- | --- |
| **`Jester`** | Neutral / Solo (`EnableRoleJester`) | Deals **`0` PvP damage** (enforced server-side). If killed during `Active` by an Innocent-team player, the round ends immediately in a **`WinningTeam.Jester` Solo Victory**! If killed by a Traitor or environment, the Jester dies silently with `0` Karma RDM penalty. |
| **`Glitch`** | Innocent Team (`EnableRoleGlitch`) | Appears inside every Traitor's `[T]` fellow-Traitor roster (shuffled to avoid position leaks) and triggers a **`[GLITCH MOLE WARNING]`** banner for Traitors. Strictly blocked from Traitor Shop, Traitor Buttons, Traitor Radio (`Y`), and Traitor Chat (`/t`). |
| **`Phantom`** | Innocent Team (`EnableRolePhantom`) | When killed during `Active`, haunts the killer with wispy black **`TTT_PhantomSmoke`** particles. If the haunted killer dies while the round is still active, the Phantom **revives at `50 HP`** back in the arena! |
| **`Swapper`** | Neutral / Wildcard (`EnableRoleSwapper`, default `true`) | Deals **`0` outgoing damage**. If slain by another player, steals their role and life while the attacker dies instead (`0` RDM penalty). Environmental and self deaths kill the Swapper normally. |
| **`Deputy`** | Innocent Team (`EnableRoleDeputy`, default `true`) | Innocent-team backup. Automatically promoted to **Detective** (`+1` credit, free `TTT_DnaScanner`, and public badge announcement) if the Detective falls. |
| **`Jackal`** | Independent 3rd Faction (`EnableRoleJackal`, default `false`; on in `Chaos` & `JackalHunt`) | Lone 3rd faction! Starts with `1` credit (`+1` per 2 kills), accesses a curated 8-item shop (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`, `OdinRavenHorn`), and wins with **`WinningTeam.Jackal`** when sole faction standing. |
| **`Medium`** | Innocent Team (`EnableRoleMedium`, default `true`) | Innocent-team seer. Receives unicast **`[SPIRIT ECHO]`** HUD markers every `10s` plus hovering 3D cyan Spirit Wisp orbs over unconfirmed corpses within `22m`, and sees how many living witnesses were within `14m` of the victim at death on corpse inspection. |

---

## Sky Arenas, Map Rotation & In-Game Arena Builder

ValheimTTT plays on isolated **`(-4096, 5600, -4096)`** sky arenas (`ArenaElevationY = 5600`) while dead player avatars are frozen in a horizontally offset holding room (`arenaX + 9600m, Y = 5200m, arenaZ + 9600m`) so living clients never receive dead-player ZDO updates.

### 6 Embedded Sky Arenas

| Arena Name | Dimensions & Theme | Key Tactical Features |
| --- | --- | --- |
| **`FjordKeep`** | `72×72m` Viking Sky Fortress | Great Mead Hall, East Smithy, West Barracks, void sky-bridge, North Watchtower, and Underground Tester Crypt. |
| **`MeadhallVillage`** | `80×68m` Viking Sky-Town | 6 enterable roofed buildings (Tavern, Apothecary, Jarl Longhouse, Bell Tower), Cellar Tunnels, Boathouse Sky-Pier, and Town-Square Cage Tester. |
| **`DvergrExcavation`** | `68×68×20m` 3-Tier Black-Marble Spire | Vertical quarry rings around a bottomless central void shaft with Marble Library, Eitr Refinery, Deep Vault, and Resonance Tester. |
| **`DrakkarSkyFleet`** | `84×56m` 3-Ship Sky-Fleet | Flagship, Cargo Hulk, and Dvergr Ironclad lashed together with Crow's-Nest, below-deck cabins, retracting gangplanks, and Brig Containment Tester. |
| **`AshlandsCitadel`** | `76×64m` Volcanic Grausten Fortress | Charred obsidian battlements, lava-lit courtyards, 4 Traitor traps, and `citadel_tester` Dvergr chamber. |
| **`MistlandsSanctum`** | `74×62m` Black-Marble Eitr Sanctum | Tiered Mistlands sanctum bridges, arcane alcoves, 5 Traitor traps, and `sanctum_tester` Dvergr chamber. |

- **Rotation & Dual Voting (`[Arena]` / `[Rounds]`)**: `ActiveArenaName`, `ArenaRotation`, `RoundsPerArena` (default `4`), `EnableMapVote` (default `true`), and `EnableModeVote` for dual Map + Mode voting during `RoundPhase.Post`.
- **Custom Arenas**: Drop paired `<MapName>.blueprint` (PlanBuild semicolon format) + `<MapName>.entities.json` files into `BepInEx/config/ValheimTTT/Arenas/`.

---

## In-Game Chat Commands (`/ttt ...`) & Console Commands (`ttt_*`)

Use **`[F6]`** for the visual Host Setup Wizard, or type **`/ttt <subcommand>` directly in Valheim chat** — no `-console` / `F5` required! (Classic `F5` `ttt_*` console commands also remain supported.) Every admin action is strictly authenticated **server-side** — only the listen-host peer or SteamIDs listed in `adminlist.txt` (`ZNet.m_adminList`) are authorized.

### Match, Config, Mode & Preset Controls

| Chat Command | Console Equivalent | Description |
| --- | --- | --- |
| `/ttt enable` | `ttt_enable` | Activate ValheimTTT on demand in the current world. |
| `/ttt disable` | `ttt_disable` | Deactivate ValheimTTT cleanly (restores survival mode / frees server for Prop Hunt). |
| `/ttt preset <classic\|casual\|hardcore\|chaos>` | `ttt_preset <Preset>` | Apply a turnkey server preset (`Classic`, `CasualParty`, `CompetitiveHardcore`, `Chaos`) and sync all clients. |
| `/ttt mode <ClassicTtt\|JackalHunt\|Infection\|Murder\|Hunter\|Duel>` | `ttt_mode <Mode>` | Switch the active game mode for the next (or restarted) round. |
| `/ttt mutator <MutatorName\|none>` | `ttt_mutator <Name\|none>` | Enable or clear Chaos round mutators (`GoldenCrossbowsOnly`, `LowGravityValkyrieLeap`, `NiflheimDenseMist`, `DoubleTraitorsParanoia`, `SpeedHaste`, `AshlandsCinderStorm`, `ForsakenEikthyrRush`, `DraugrValkyriePact`). |
| `/ttt round <restart\|end\|pause\|resume>` | `ttt_round <Action>` | Control the active round FSM immediately without restarting the server. |
| `/ttt map <ArenaName>` | `ttt_map <ArenaName>` | Switch the active arena and start a fresh `Prep` phase on `<ArenaName>`. |
| `/ttt config <list\|get\|set\|reload\|reset>` | `ttt_config ...` | Inspect, live hot-reload, or update server config keys on the fly and sync changes to clients. |

### Network-Replicated Bots, Roles & In-Game Arena Builder

| Chat Command | Console Equivalent | Description |
| --- | --- | --- |
| `/ttt bots <0–15>` | `ttt_bots <0–15>` | Spawn network-replicated Viking bots (visible & shootable on listen and dedicated servers, arena waypoint navigation, Dvergr Tester visits, real `TTT_Corpse` + DNA drops). Use `/ttt bots 0` to clear. |
| `/ttt clearbots` | `ttt_clearbots` | Immediately despawn all active bots and remove their sessions. |
| `/ttt forcerole <role> [target]` | `ttt_forcerole <role> [target]` | Force your own role (or `[target]`'s role) to `Innocent`, `Traitor`, `Detective`, `Jester`, `Glitch`, `Phantom`, `Swapper`, `Deputy`, `Jackal`, `Medium`, `Infected`, or `Hunter`. |
| `/ttt addcredits <amount> [target]` | `ttt_addcredits <amount> [target]` | Grant shop credits to yourself or `[target]` and sync the Buy Menu balance. |
| `/ttt edit <MapName\|off>` | `ttt_edit <MapName\|off>` | Enter or exit admin Arena Builder mode at `Y = 5600m` (Hammer + `NoCost`, `16×16m` starter platform for new maps, live gizmos). |
| — | `ttt_mark` / `ttt_unmark` / `ttt_tag` / `ttt_validate` / `ttt_save` | Place/remove entity markers (`spawn\|weapon\|ammo\|tester\|button`), tag trap `Piece` ZDOs, validate, and export `.blueprint` + `.entities.json`. |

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

The Release build automatically merges `Concentus.dll` into `ValheimTTT.dll` via `ILRepack`, producing a single drop-in plugin DLL (`0` build warnings/errors, `0` unauthorized `zdo.Set(` writes). The xUnit suite runs:
- **Mono.Cecil 0.11.6 Harmony & CIL Audit** (`HookCheckTests`) — verifies every `[HarmonyPatch]` target signature, `assembly_*` member reference, direct `GetServerPeerID()` guards on client RPC handlers, and static zero-leak ZDO enforcement against Valheim 1.0 Managed DLLs.
- **Core Logic, Modes, Combat, Voice & Security Suites** — role/karma math, custom roles, game modes & Chaos mutators, presets & config sync, combat/weapon stats, 3D voice routing matrix, RPC firewall & anti-exploit boundaries, arena builder export, and round FSM fuzzing.

### 3. Build & Verify POSIX Thunderstore Release Zip

```bash
./scripts/package.sh
```

`scripts/package.sh` reads `version_number` from [packaging/manifest.json](packaging/manifest.json), stages `manifest.json`, `icon.png`, `README.md`, and `plugins/ValheimTTT.dll`, writes `dist/ValheimTTT-3.6.0.zip` with strict POSIX forward slashes, and verifies all 4 entries, zero backslashes, and matching `SHA-256` against `src/ValheimTTT/bin/Release/net48/ValheimTTT.dll`.

### 4. Zero-Leak Static Audit

```bash
grep -rnE "ttt_role|ttt_credits|ttt_traitors|ttt_killer|ttt_button" src/ValheimTTT/
# Must return exit code 1 (zero matches).
```
