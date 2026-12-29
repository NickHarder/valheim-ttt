# ValheimTTT (`v3.2.0`) — Trouble in Terrorist Town for Valheim 1.0

Native **Trouble in Terrorist Town (TTT)** total-conversion multiplayer mod for **Valheim 1.0** featuring **zero-console `[F6]` host setup & `[Z]` social-deduction quick-callouts**, zero-leak two-plane networking, silent deaths with persistent inspectable corpses, in-hand Odin's Rune DNA scanning, zero-blackout 6-DOF spectator drones, embedded 3D spatialized `Concentus` Opus proximity/radio voice chat (`2458/UDP`), normalized first-person Viking combat, **6 built-in `Y = 5600m` sky arenas** with a **`Wait` warmup lobby** and in-game Arena Builder, **6 playable game modes**, **5 Chaos round mutators**, **4 turnkey server presets** with live hot-reload & config sync, **12 total roles** (all individually toggleable), a **19-item equipment shop** with environmental Traitor sabotage, and **network-replicated multiplayer bots**.

## Documentation

- [PLAN.md](PLAN.md) — File-by-file architecture, RPC tables, Harmony signatures, `.csproj` + `ILRepack` config, and phased roadmap.
- [AGENTS.md](AGENTS.md) — Always-on engineering rules, parallel subagent ownership, and non-negotiable Valheim 1.0 zero-leak invariants.
- [PROMPTS.md](PROMPTS.md) — Autonomous build & verification prompts.

---

## What's New in `v3.2.0` — Custom Roles Pack #2, Jackal Hunt, Eclipse Sabotage & 2 New Arenas

- **Custom Roles Pack #2 (12 Total Roles, All Individually Toggleable)**: Introduces **Swapper**, **Deputy**, **Jackal** (independent 3rd faction with a curated 7-item shop and `WinningTeam.Jackal` victory), and **Medium** (unicast `[SPIRIT ECHO]` corpse markers and witness-count forensics), plus individual `[Roles]` & `[F6]` toggles for every custom role (`Jester`, `Glitch`, `Phantom`, `Swapper`, `Deputy`, `Jackal`, `Medium`).
- **6th Game Mode — `JackalHunt` (*Three-Way Jackal Hunt*)**: Dedicated 3-faction showdown pitting a guaranteed Jackal against Traitors and Innocents/Detective — selectable in **`[F6]`**, `/ttt mode jackalhunt`, and Post-Round Mode Vote.
- **Environmental Traitor Sabotage — `TTT_EclipseBlackout` (*Fenrir Eclipse Blackout*)**: 19th shop item (`1` credit, Traitor-only, max `1`/round) plunging the sky arena into a `20s` dark eclipse with thunder and a pulsing HUD banner/vignette (`60s` global cooldown), tunable via `[Combat]` (`EnableSabotageEvents`, `EclipseDurationSeconds`, `EclipseCooldownSeconds`), `ShopOverridesCsv`, and **`[F6]`**.
- **2 New Built-In Sky Arenas (6 Total)**: Added **`AshlandsCitadel`** (`76×64m`, 4 Traitor traps + `citadel_tester`) and **`MistlandsSanctum`** (`74×62m`, 5 Traitor traps + `sanctum_tester`) alongside `FjordKeep`, `MeadhallVillage`, `DvergrExcavation`, and `DrakkarSkyFleet`.
- **Zero-Console UX & Verified Quality**: Built on `v3.1.0`'s `[F6]` Host Wizard, `[F1]` Guide, `[Z]` Quick-Callout Wheel, `/ttt` chat commands, sky-arena `Wait` warmup lobby, and networked bots — verified with **`0` build warnings/errors** (`ILRepack` merge) and **`3802 / 3802`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection + zero-leak ZDO audit tests.

---

## Survival Safety & Dual-Mod Coexistence

ValheimTTT is **dormant by default** on non-`TTT*` worlds so you never have to uninstall or swap DLLs between survival worlds, Prop Hunt nights, and TTT sessions:

- **`WorldActivationMode = TttWorldNamesOnly`** *(default under `[General]` in `com.valheimttt.mod.cfg`; options: `TttWorldNamesOnly`, `TttWorldsOnly`, `DedicatedOnly`, `Always`)*:
  - **Normal survival & dual-mod worlds** (any world not named `TTT*`, even on a shared dedicated server): ValheimTTT stays completely dormant — zero sky-arena teleports, zero combat/HUD overrides, and **dormant-safe microphone** (zero mic capture or `2458/UDP` audio traffic while inactive).
  - **Automatic & On-Demand Activation**: Activates automatically on worlds whose name starts with **`TTT`** (e.g. `TTT_Arena`), when launched with **`--ttt`** (or `VALHEIMTTT_ENABLE=1` / `VALHEIM_TTT=1`), or live in-game via **`[F6]`** / **`/ttt enable`** (and cleanly deactivates with **`/ttt disable`**).
- **Zero Collisions with `ValheimPropHunt v1.2.0`**:
  - Sky arena origin **`(-4096, 5600, -4096)`** (Prop Hunt uses `(4096, 5600, 4096)`).
  - Completely disjoint default hotkeys (`F6`, `F1`, `M`, `Y`, `Z`, `V`, `B`, `H`, `J`, `I` vs Prop Hunt's `F4`, `F3`, `G`, `C`, `Q`, `E`, `F`, `T`, `X`, `R`).
- **`.fch` Character & World Save Protection**: While a TTT session is active (`BlockWorldSavesInTtt = true` by default), ValheimTTT blocks destructive `.fch` character profile and survival world overwrites so TTT arena loadouts never clobber your Viking's survival gear or skills.

---

## Installation & Dedicated Server Guides

### Windows 1-Click Installer (`scripts/install-windows.ps1`)

From the parent `valheim-mods` workspace root (PowerShell 5.1+ or 7), auto-discover your r2modman / Gale profile or Steam Valheim install:

```powershell
# Install/update ValheimTTT v3.2.0 alone:
.\scripts\install-windows.ps1 -Mods TTT

# Or install BOTH ValheimTTT v3.2.0 + ValheimPropHunt v1.2.0 together:
.\scripts\install-windows.ps1 -Mods All
```

### Client Installation (r2modman / Gale — Friend Groups)

1. Install **r2modman** or **Gale** and create a fresh **Valheim** profile.
2. Install the two required Thunderstore dependencies:
   - `denikson-BepInExPack_Valheim` (`5.4.2360+`)
   - `ValheimModding-Jotunn` (`2.30.3+`)
3. Import `dist/ValheimTTT-3.2.0.zip` via **Settings -> Import local mod** (or run `.\scripts\install-windows.ps1 -Mods TTT`).
4. **1-Click Friend Sharing (`.r2z` Profile File)**:
   > **Important:** r2modman/Gale **Profile Codes** do **not** include locally imported `.zip` mods! Instead, export your finished profile via **Settings -> Export profile as a file** (`.r2z`) and send that `.r2z` file to your friends so they import everything in 1 click — OR have everyone run `.\scripts\install-windows.ps1 -Mods All`.
5. Launch Valheim through the mod manager, join the server via IP/Steam, and check the **Voice HUD status indicator** (`HELLO_ACK`) to verify `2458/UDP` audio connectivity.

### Manual BepInEx Installation (Client or Server)

1. Install `BepInExPack_Valheim` (`5.4.2360+`) and `Jotunn` (`2.30.3+`) into your Valheim or Valheim Dedicated Server directory.
2. Extract **only `plugins/ValheimTTT.dll`** from `dist/ValheimTTT-3.2.0.zip` and place it at:
   ```text
   <ValheimRoot>/BepInEx/plugins/ValheimTTT/ValheimTTT.dll
   ```
   > **Warning:** Do **NOT** extract `ValheimTTT-3.2.0.zip` directly into the Valheim game root! Thunderstore archives package DLLs under `plugins/ValheimTTT.dll` (which mod managers map into `BepInEx/plugins/`), not `BepInEx/plugins/...`.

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

## 6 Game Modes & 5 Chaos Round Mutators

### Game Modes (`DefaultGameMode` / `[F6]` / `/ttt mode`)

Configure `DefaultGameMode`, `AllowedGameModes`, `EnableModeVote`, `EnableWaitWarmupDuels`, and `PostRoundPvpEnabled` under `[Rounds]`:

| Mode | Summary & Win Condition |
| --- | --- |
| **`ClassicTtt`** | Classic Trouble in Terrorist Town: Innocents, Traitors, Detectives, optional custom roles (`Jester`/`Glitch`/`Phantom`/`Swapper`/`Deputy`/`Jackal`/`Medium`), buy menus, corpses, DNA tracking, Dvergr Testers, Traitor traps, and Eclipse sabotage. |
| **`JackalHunt`** *(Three-Way Jackal Hunt)* | Dedicated 3-faction mode guaranteeing a **Jackal** (with 7-item shop and kill credits) vs. **Traitors** vs. **Innocents/Detective**. Whichever faction stands last claims victory (`WinningTeam.Jackal` for a solo Jackal win). |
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

---

## Server Presets, Live Hot-Reload & `TTT_ConfigSync`

All server-authoritative settings automatically replicate to connected clients via **`TTT_ConfigSync`** (`TttConfigSnapshotPacket`) — players never have to hand-edit client `.cfg` files to match server weapon scaling, timers, shop overrides, or HUD/voice rules.

### Turnkey Presets (`[F6]` / `/ttt preset <Preset>`)

| Preset | Profile |
| --- | --- |
| **`Classic`** *(default)* | Balanced classic TTT rules (`1.0x` weapon damage, `2.0x` headshot, Haste enabled, Detective halo on, classic 3 roles). |
| **`CasualParty`** | Forgiving friend-group defaults with custom roles (`Jester`/`Glitch`/`Phantom`/`Swapper`/`Deputy`/`Medium`), faster rounds, relaxed Karma penalties, and Prep All-Talk. |
| **`CompetitiveHardcore`** | Strict deduction settings (`CorpseConfirmMode = DetectiveOnly`, `EnableSabotageEvents = false`, tighter nameplate aim/range, sharper Karma accountability, zero fluff). |
| **`Chaos`** | Enables periodic Chaos mutator rounds, extra wild-card roles (including `EnableRoleJackal = true`), Post-Round PvP, and high-energy round pacing. |

---

## Weapon Arsenal (`1.0x` Exact Damage) & 19-Item Shop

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

### 19-Item Traitor, Detective & Jackal Buy Menu (`M`)

Detectives automatically receive a **free starter `TTT_DnaScanner`** at the start of every Active round — equip it and press **`LMB`** on any corpse to pull DNA, freeing their shop slot for **`TTT_FrostCrossbow` (Cryo-Taser)**. The independent **Jackal** role accesses a curated **7-item shop** (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`). Individual item costs, caps, or bans can be tuned live via `ShopOverridesCsv` under `[Combat]` (and Eclipse sabotage via `EnableSabotageEvents`, `EclipseDurationSeconds`, `EclipseCooldownSeconds`, and **`[F6]`**).

#### Traitor-Only Equipment (11 Items)

| Item ID | Display Name | Cost | Effect |
| --- | --- | --- | --- |
| `TTT_EclipseBlackout` | Fenrir Eclipse Blackout | 1 | Environmental sabotage (max `1`/round): plunges the sky arena into a `20s` dark eclipse with thunder and pulsing HUD banner/vignette (`60s` global cooldown). |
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
| `TTT_DnaScanner` | Odin's Rune DNA Scanner | **Free Starter** | Granted automatically to every Detective on Active start; **`LMB`** scan corpses in-hand for periodic `5s` killer location pings. |
| `TTT_FrostCrossbow` | Cryo-Taser Frost Crossbow | 1 | Detective shop crowd-control crossbow that freezes/slows suspects for non-lethal interrogation and containment. |
| `TTT_HealingStation` | Runic Healing Station | 1 | Deployable shared `200 HP` healing pool (`HealingStationPoolHp`, `+10 HP/s` on interact). |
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
| **`Jackal`** | Independent 3rd Faction (`EnableRoleJackal`, default `false`; on in `Chaos` & `JackalHunt`) | Lone 3rd faction! Starts with `1` credit (`+1` per 2 kills), accesses a curated 7-item shop (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`), and wins with **`WinningTeam.Jackal`** when sole faction standing. |
| **`Medium`** | Innocent Team (`EnableRoleMedium`, default `true`) | Innocent-team seer. Receives unicast **`[SPIRIT ECHO]`** HUD markers every `10s` for unconfirmed corpses within `22m`, and sees how many living witnesses were within `14m` of the victim at death on corpse inspection. |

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
| `/ttt mutator <MutatorName\|none>` | `ttt_mutator <Name\|none>` | Enable or clear Chaos round mutators (`GoldenCrossbowsOnly`, `LowGravityValkyrieLeap`, `NiflheimDenseMist`, `DoubleTraitorsParanoia`, `SpeedHaste`). |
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

The Release build automatically merges `Concentus.dll` into `ValheimTTT.dll` via `ILRepack`, producing a single drop-in plugin DLL (`0` build warnings/errors). The xUnit suite (`3802 / 3802` passing tests) runs:
- **Mono.Cecil 0.11.6 Harmony & CIL Audit** (`HookCheckTests`) — verifies every `[HarmonyPatch]` target signature, `assembly_*` member reference, direct `GetServerPeerID()` guards on client RPC handlers, and static zero-leak ZDO enforcement against Valheim 1.0 Managed DLLs.
- **Core Logic, Modes, Combat, Voice & Security Suites** — role/karma math, custom roles, game modes & Chaos mutators, presets & config sync, combat/weapon stats, 3D voice routing matrix, RPC firewall & anti-exploit boundaries, arena builder export, and round FSM fuzzing.

### 3. Build & Verify POSIX Thunderstore Release Zip

```bash
./scripts/package.sh
```

`scripts/package.sh` reads `version_number` from [packaging/manifest.json](packaging/manifest.json), stages `manifest.json`, `icon.png`, `README.md`, and `plugins/ValheimTTT.dll`, writes `dist/ValheimTTT-3.2.0.zip` with strict POSIX forward slashes, and verifies all 4 entries, zero backslashes, and matching `SHA-256` against `src/ValheimTTT/bin/Release/net48/ValheimTTT.dll`.

### 4. Zero-Leak Static Audit

```bash
grep -rnE "ttt_role|ttt_credits|ttt_traitors|ttt_killer|ttt_button" src/ValheimTTT/
# Must return exit code 1 (zero matches).
```
