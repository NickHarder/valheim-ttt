# Changelog

All notable changes to **ValheimTTT** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [3.6.0]

### Added
- **2 New Valheim 1.0 Sky Arenas (8 Total Built-In Arenas)**: Added **`DeepNorthBastion`** (`72×60m` Deep North frost citadel over an abyssal crevasse with a drop-bridge glacial span, central hearths, and frost-lantern Dvergr tester) and **`SunkenCatacombs`** (`72×60m` Swamp Sunken Crypt fortress with dual iron-grate poison-vent chambers, chasm bridge trapdoor, and central Meadhall sanctuary), wired into `BlueprintArenaLoader`, `MapRotationAndVoteManager`, and `[F6]` `TttHostMenuModal`.
- **Procedural `4×-SSAA` `64×64` SDF Icon Atlas (`TttIconAtlas`)**:
  - Generated **42 visually distinct `64×64` sprites** covering all `37` `WeaponStatRegistry` custom `TTT_*` prefabs plus all `5` passive shop upgrades (`TTT_BodyArmor`, `TTT_Disguiser`, `TTT_Radar`, `TTT_CorpseBag`, `TTT_Defuser`) with role-coded corner/frame accents (`TraitorOnly` `#FF4C4C`, `DetectiveOnly` `#3B9EFF`, `TraitorOrDetective` `#FFD24C`, floor/mode steel & violet) — eliminating all `30` vanilla `m_icons` collisions strictly on dedicated Jötunn `CustomItem` `TTT_*` prefabs (gated by `GUIManager.IsHeadless()`).
  - Upgraded **`BuyMenuModal`** rows with `44×44` item icons, colored left role-accent bars (`Traitor` / `Detective` / `Shared` / `Jackal`), and crisp `[PASSIVE]` / `[ACTIVE]` tag pills.
  - Added **8 `[Z]` Quick-Callout Wheel radial glyphs** (`20×20` icons with statically cached `GUIContent`), **`18×18` HUD passive status badge icons** (`Armor`, `Disguiser`, `Radar`, `Defuser`, `BodyBag`), and a **compact Tactical Radar Legend strip** below the minimap when `TttTacticalRadar` is active.
- **Distinct Gadget Animations, Zero-ZDO World VFX & Synced Bot Emotes**:
  - Added Valheim 1.0 gadget triggers and zero-ZDO client VFX for `TarFlask`, `PocketPortal` (counter-rotating Bifrost rings), `OdinRavenHorn` (swooping stripped `Hugin` puppet with `fireEvents = false`), `PoisonedMead`, `FramingVial`, `WardStone` (bobbing cyan rune), and `RunicC4` (accelerating fuse sparks + cyan/crimson wire-cut sparks).
  - Added 1-byte `EmoteCode` sync inside `TTT_BotSync` so AI 2.0 bots perform contextual verified Valheim 1.0 emotes (`point`, `wave`, `toast`, `sit`, `cower`, `cheer`, `dance`, `flex`, `laugh`) without adding RPC channels or ZDO keys.

### Fixed
- **Valheim 1.0 AI 2.0 Bot Animator Parameters (`VikingVisualCloneFactory`)**: Fixed case-sensitive `"onGround"` (previously lowercase `"onground"`) and chain-indexed `"swing_longsword0"` / `"knife_stab0"` / `"throw_bomb"` attack triggers plus upper-body weapon stance (`"statei"` / `"statef"`) so bots walk, swing, and hold ranged/melee weapons cleanly in Valheim 1.0.

## [3.5.2]

### Added
- **1440p / 4K / Steam Deck IMGUI Scaling (`TttUiScale` & `[UI] UiScale`)**: Added `TttUiScale` (`GUI.matrix` scaling from a `1080p` baseline multiplied by `[UI] UiScale`, clamped `0.75–2.0` user / `0.80–2.25` effective) across `TttHudOverlay`, `TttHostMenuModal`, `ScoreboardModal`, `TttQuickCalloutWheel`, `FgdEntityRuntime`, and `ArenaEditorController`, with properly scaled `Camera.WorldToScreenPoint` projections and scale-preserving rotated crosshair hitmarkers.

### Fixed
- **P0 Tactical Minimap Radar `_FogTex` Material & `uvRect` Lock (`TttTacticalRadar`)**: Saved and restored `m_mapImageSmall.material` and `m_mapImageSmall.uvRect` across radar swaps, cleared the fog-of-war minimap material (`material = null`) and locked `uvRect` to `(0, 0, 1, 1)` on swap, per-frame radar updates, and via a nested `[HarmonyPatch(typeof(Minimap), nameof(Minimap.CenterMap))]` postfix so the `128×128` tactical radar renders crisp and uncropped at `Y = 5600m`.

## [3.5.1]

### Added
- **PartyHub Friendly Mutator Aliases & Compound Presets**: Extended `RoundStateMachine.TryParsePartyHubMutator` to parse compound mutators separated by `|`, `+`, or `,` and added friendly `ValheimPartyHub` twist aliases (`ChaosMode` / `PartyChaos`, `NightHunt` / `Mist`, `Hardcore`, `CinderStorm`, and `EikthyrRush`).

### Fixed
- **Solo / 1-Human `ValheimPartyHub` Playlist Auto-Bot Fill**: `StartLegFromPartyHub` now auto-spawns enough AI bots (`Math.Max(2 - _sessions.Count, 3)`) via `TttBotManager.Instance.SpawnBots(...)` when fewer than 2 sessions are active after applying `requestedBots`, so solo host or 1-human playlist legs launch directly into `Prep` instead of stalling in `Wait`.

## [3.5.0]

### Added
- **AI 2.0 Overhaul (`VisEquipment` Avatars, `Y = 5600m` Sky NavMesh & Zero-RDM Brains)**:
  - **`VikingVisualCloneFactory` & `TttBotOutfitCatalog`**: Upgraded bot avatars from primitive mannequins to zero-ZDO skinned Valheim 1.0 Viking models with `VisEquipment` armor, helmets, capes, beards, hair, live equipped weapons, and real `Animator` locomotion/combat triggers — matching `TttCorpsePrefab` ragdolls 1:1 on death.
  - **`SkyArenaPathfindingPatches`**: Guarded 12-line Harmony postfix on `Pathfinding.GetTilePos` and `Pathfinding.IsUnderTerrain` unlocking Valheim Recast NavMesh baking at `Y = 5600m` strictly inside the active SW sky arena quadrant (zero impact on survival-world pathfinding).
  - **Zero-RDM Evidence-Driven `TttBotSuspicionEngine`**: Replaced omniscient role peeking with a per-observer suspicion matrix (`HostileThreshold = 80`). Innocent and Detective bots never engage unrevealed Traitors without evidence; witnessed unprovoked violence (`+100`), openly held contraband (`+85`), C4 planting / corpse tampering (`+95`), Dvergr Tester red flash (`+100`), Detective radio callouts (`+70`), DNA confirmation (`+100`), and self-defense (`+100`) authorize engagement, while Dvergr Tester green flash (`-100`) clears suspicion.
  - **Detective & Traitor Playbooks, `[Z]` Callouts & Ranged Combat**: Bots investigate corpses/sample DNA, operate Dvergr Testers, deploy Healing Stations/Ward Stones/Defusers, covertly plant Runic C4/lace Banquet Mead/trigger Traitor Buttons & Fenrir Eclipse, issue cooldown-gated `[Z]` quick-callouts, seek roof cover during `AshlandsCinderStorm`, fall with gravity through open trapdoors, and fire `TTT_HuntsmanBow` / `TTT_Arbalest` / `TTT_DvergrRepeater` at up to `18m` with LOS raycasts.
- **4 Authentic Valheim 1.0 Signature Twists (Toggleable in `WeaponAndGadgetBalance.json` & `[F6]`, 25-Item Shop)**:
  - **Paired 2-Way Bifrost Pocket Portals (`TTT_BifrostPortals`, 1 CR Traitor & Detective)**: Place Ring A and Ring B (`>= 4m` apart) for instant 2-way warp of players, thrown bombs, and dragged corpses (`25s` lifetime or `4` total transits, `1.5s` bounce cooldown, custom 3-method `Hoverable`).
  - **Gjall Tar Flask (`TTT_GjallTarFlask`, 1 CR Traitor & Detective)**: Non-lethal `3.8m` sticky tar puddle (`0.65x` speed slow for `5s`); igniting the puddle with `FireBomb`, `FlareGun`, or Traitor fire jets detonates for `45` burst fire damage + `12 DPS` burn.
  - **Loki's Framing Vial (`TTT_FramingVial`, 1 CR Traitor)**: Silently tags a living Innocent within `3m` in server RAM (zero ZDO secret writes); the Traitor's next kill within `45s` plants the framed Innocent's DNA on the corpse for `40s` before decaying back to the true killer's DNA.
  - **Meadhall Hearth Rested Social Hub**: Peaceful gathering within `4.5m` of a lit arena hearth with `>= 1` other living Viking for `6s` grants a `Rested` social-hub buff (`+15%` stamina regen and `+4m` fog piercing in `NiflheimDenseMist`).
- **Atmosphere Polish & Zero-Leak `128×128` Tactical Minimap Radar**:
  - Added `MusicMan` tension cues during final `30s` Haste / Duel / JackalHunt showdowns and `AudioMan.SetIndoor(true)` sky-wind suppression inside enclosed arenas with clean exit restore (`EnableDynamicMusicAndIndoorAudio`).
  - Added a `4 Hz` zero-allocation `128×128` Tactical Minimap Radar (`EnableTacticalMinimapRadar`) displaying strictly client-known tactical info (confirmed corpses, Detective Ward Stone sonar rings, DNA/Radar blips, lit hearths, and known Pocket Portals) with zero role leaks.
- **`ValheimPartyHub` Coordinator Bridge (`PartyHubBridge`)**:
  - Pure-BCL zero-dependency `AppDomain` bus adapter registering `"TTT"` under `ValheimPartyMods.Providers`, supporting runtime activation/deactivation via `TttSessionGate` on shared survival worlds and publishing human-only round summaries to `ValheimPartyMods.OnRoundCompleted`.

### Fixed
- **P0 `[Z]` Quick-Callout Wheel ID Scramble (`TttCalloutCatalog`)**: Unified `TttQuickCalloutWheel` and `RoundStateMachine` onto a single canonical `TttCalloutCatalog` for IDs `1..8`, fixing the severe mismatch where clicking `[2] PROVEN INNOCENT` broadcast `"{target} is a Traitor!"` and `[3] TRAITOR!` broadcast `"{target} is Innocent!"`.
- **P1 `JackalHunt` Traitor Buttons & Dvergr Testers**: Added `FgdEntityRuntime.IsClassicTttFamily` (`ClassicTtt` + `JackalHunt`) across all arena entity checks so Traitor Buttons and Dvergr Testers work identically in `JackalHunt`.
- **P1 `/ttt config reload` & Remote `[F6]` Sync**: `/ttt config reload` now reloads `WeaponAndGadgetBalance.json` from disk and broadcasts `TTT_BalanceSync`; `TttConfigSnapshotPacket` now syncs `BotCombatInClassic`, `SpectatorsSeeAllRoles`, and server `ProfileNames[]` to remote `[F6]` admins.
- **P1 Survival Map Fog-of-War Protection**: Patched `Minimap.UpdateExplore(float, Player)` to suppress map exploration while a TTT session is active so SW sky arena `(-4096, -4096)` and NE Holding Cell `(5504, 5504)` visits never paint permanent fog-of-war onto survival maps.

## [3.4.0]

### Added
- **Live Balance Studio (`WeaponAndGadgetBalance.json` & Named Profiles)**:
  - Auto-generated, comment-tolerant `BepInEx/config/ValheimTTT/WeaponAndGadgetBalance.json` (`TttBalanceConfig`) with `350ms` debounced `FileSystemWatcher` hot-reload and `DeflateStream`-compressed `TTT_BalanceSync` server→client sync covering per-weapon overrides for all 31 `WeaponStatProfile`s plus gadget, role, and mutator tunables.
  - Named profile manager (`TttProfileManager`) with `/ttt profile <save|load|list|reset> [name]` and `ttt_profile` console command saving/loading both `.cfg` gameplay rules and balance overrides under `BepInEx/config/ValheimTTT/Profiles/`.
  - Upgraded `[F6]` Host Setup Wizard with live `[-]`/`[+]` stepper controls (`PrepSeconds`, `RoundSeconds`, `TraitorRatio`, starting credits, `WeaponDamageMultiplier`, `HeadshotMultiplier`, `BodyArmorValue`, `CorpseConfirmMode`, `Haste`, `PostRoundPvp`, `PrepAllTalk`, `SpectatorsSeeAllRoles`), multi-flag Chaos mutator XOR toggles + `[Clear Mutators]`, automatic discovery of custom `.blueprint` arenas in `BepInEx/config/ValheimTTT/Arenas/`, synced server `RoundPaused` state, and an inline Profile Save/Load bar.
- **Shatterable Hugin's Ward Stone & Enhanced Ward Feedback**:
  - `TttWardStoneBehaviour` now implements `Interactable` (`[E] Shatter Ward Stone` for Traitors and Jackals, notifying living Detectives `"Your Ward Stone was shattered!"`), while `TttHudOverlay` renders `WardPingPacket.Reason` and plays a subtle 2D UI chime when Detectives are beyond `36m`.
- **Newly Bound Config Entries**: Bound `HealingStationTickHp`, `NameplateMaxDistance`, and `NameplateMinAimDot` in `TttConfig` and synced them in `TttConfigSnapshotPacket`.

### Changed
- **Dynamic Anti-Cheat Envelopes (`WeaponStatRegistry`, `HandleRoutedRpcFirewall`, `TttBotManager`)**: Computed melee, ranged, Harpoon (`ComputeMaxAllowedHarpoonDamage`), and `TTT_BotHit` damage & range ceilings dynamically from live `WeaponStatRegistry` profiles so `CompetitiveHardcore` (`646.9`) and `Chaos` (`625.0`) Harpoon headshots and custom JSON weapon overrides never false-clamp or drop.
- **Lethal Venom-Laced Mead**: Raised default `MeadPoisonDps` to `10.5 HP/s × 10s = 105 HP` so full-HP drinkers must reach a `Runic Healing Station` to survive, cached `PoisonedByMeadBrewerName` across brewer disconnects, cleared poison on Swapper soul-trade, and deduplicated the Healing Station cure chat notice.
- **Release Verification**: Verified `0` build warnings, `0` errors (`ILRepack` merge), `0` unauthorized `zdo.Set(` writes, and **`3,820 / 3,820`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection tests.

### Fixed
- **Non-Lethal PvP Damage Forwarding**: `HandleRoutedRpcFirewall.ProcessDamageRpc` now calls `RoundStateMachine.RecordDamage(...)` on validated PvP hits so non-lethal damage immediately cancels `OdinRavenScout` and triggers `Hugin's Ward Stone` within `14m`.
- **Complete Config Snapshot & Preset Sync**: Populated `BotCount` (`ActiveRegularBotCount`), `EnableModeVote`, `ActiveGameMode`, `ActiveMutator`, `ActiveArenaName`, `RoundPaused`, `TraitorRatio`, and starting credits in `BuildCurrentConfigSnapshot()`, fixing `[F6]` `+1 Bot` and Post-Round Mode Vote visibility, and synced all 7 role booleans + sabotage + feast flags in `ApplyPresetToSettings` & `DetectPresetLabel`.
- **Ashlands Cinder Storm Roof Shelter**: Expanded blueprint roof coverage to `2.6m` half-extents + live upward `Physics.RaycastAll` while excluding porous `iron_grate` and `trapdoor*` pieces.
- **Draugr Thrall Isolation & Bot Defense**: Excluded Draugr Thralls from Spectator targets, Radar blips, Medium witness counts, and Traitor Testers, enabled regular bots to fight back against Thralls, and despawned active Thralls if `DraugrValkyriePact` is cleared mid-round.
- **Phantom Haunt, Corpse Badges, Camera Guards & `[F1]` Guide**: Cleared Phantom haunt on corpse burn/consume/destroy, added `Swapper`/`Deputy`/`Jackal`/`Medium` labels to `TttCorpseComponent.FormatRoleBadge`, gated Spectator/Raven mouse input behind open UI modals + sent `CancelRavenScout` on manual Esc/RMB exit, played Raven Horn audio strictly after server validation, and corrected `[F1]` Role Guide descriptions & `"Y"` radio PTT fallback.

## [3.3.0]

### Added
- **4 Authentic Valheim-Themed Twists (All Configurable & Toggleable)**:
  - **Hugin's Ward Stone (`TTT_WardStone`, 1-CR Detective Deployable)**: Deploys Valheim's `guard_stone` rune ward (`14m` radius); flashes and chimes on nearby PvP violence or corpse tampering, sending directional `[WARD TRIGGERED — Nm]` HUD pings to living Detectives with zero role leak.
  - **Venom-Laced Banquet Mead (`TTT_PoisonedMead`, 1-CR Traitor Item + `EnableMeadHallFeast`)**: Spawns 2 wholesome banquet tankards (`+15 HP`, 1/round) when `EnableMeadHallFeast` is enabled (`false` in `CompetitiveHardcore`). Traitors can covertly lace an existing tankard (zero ZDO secret keys) or deploy an identical poisoned one: victims receive an immediate `+15 HP` alibi, followed `8s` later by `8 HP/s` silent Ooze Venom for `10s` (`80` dmg, curable at a Detective's `Runic Healing Station`).
  - **Odin's Raven Horn (`TTT_OdinRavenHorn`, 1-CR Detective & Jackal Recon Gadget — 22 Total Shop Items, 8-Item Jackal Shop)**: 2-use horn granting `6s` of tethered aerial Hugin flight (`32m` radius, nameplates hidden beyond `6m`) while leaving your Viking body vulnerable (auto-cancels immediately if damaged).
  - **3 New Valheim Chaos `RoundMutator`s (8 Total Mutators)**:
    - **`AshlandsCinderStorm`**: Periodic `10s` ember squalls singeing uncovered outdoor Vikings (`3 dmg/s` down to `10 HP` floor unless under roof cover).
    - **`ForsakenEikthyrRush`**: Infinite sprint/jump stamina, `+20%` movement speed, and `2.2x` Viking Crowbar shove knockback.
    - **`DraugrValkyriePact`**: Unconfirmed, unburned corpses left `>45s` rise as hostile emerald-rot Draugr Thralls (up to 4 active), pressuring fast IDs and flare burns.
- **Animations, Ragdolls & VFX Polish**:
  - Smooth `60–144 Hz` bot position/rotation interpolation, synced melee chop (`AttackPulse`), red hit-flinch (`HurtPulse`), frost-cyan tint and slowed stride when `IsCryoSlowed`, and `"attach"` weapon hand sockets.
  - Deterministic Viking gear on bot ragdolls, pelvis drift re-alignment at `2.5s` settle, and trapdoor corpse wake.
  - Gadget deploy animations and SFX, exponential Runic C4 beep/pitch/flash curve, Fenrir Eclipse initial lightning flash + `EnvMan.m_dirLight` sun dimming (ordered cleanly after Niflheim mist), and hovering 3D cyan Spirit Wisp orbs over unconfirmed corpses for the Medium.

### Changed
- **Zero-GC Performance & Idle Optimization**:
  - Added a zero-alloc `50 Hz` `UdpVoiceClient` TX scratch buffer, cached 3D world-marker/nameplate/scoreboard/keybind strings, static `TttBotAvatar.ActiveAvatars` & `TttCorpseComponent.ActiveCorpses` registries, cached Dvergr tester lights, and idle server tick skips (`GetPeers().Count == 0`, 0 spectators, event-driven config sync).
- **Release Verification & Test Suite**: Verified `0` build warnings, `0` errors + `ILRepack` merge, `0` unauthorized `zdo.Set(` writes, and **`3,811 / 3,811`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection tests.

### Fixed
- **Corpse Burn Shader**: Fixed magenta missing-shader particles on corpse burns (`Particles/Standard Unlit` + 3D fire-ignition SFX).
- **Round & Gameplay Edge Cases**: Purged disconnected players from role rosters, added mid-round late-joiner sync, added grounded arena floor checks for `LastSafeArena`, and auto-closed the C4 defuse modal on death.

### Security
- **Disconnect Exploit & RPC Flood Hardening**:
  - **Fixed Swapper & Jester 8s disconnect exploit**: Disconnecting after taking non-lethal damage never triggers Swapper Soul-Trade or Jester Solo Victory.
  - Added post-round vote deduplication + `0.25s` cooldown, `0.10s–0.35s` C→S RPC rate limits, a `4096B` C→S packet size guard, and a `256 KB` GZip decompression cap.

## [3.2.0]

### Added
- **Custom Roles Pack #2 (4 New Roles — 12 Total Roles, All Individually Toggleable under `[Roles]` & `[F6]`)**:
  - **Swapper** (`EnableRoleSwapper`, default `true` when `EnableExtraRoles` is on): Deals `0` outgoing damage; if slain by another player, steals their role and life while the attacker dies instead (`0` RDM penalty). Environmental and self deaths kill the Swapper normally.
  - **Deputy** (`EnableRoleDeputy`, default `true`): Innocent-team backup who is automatically promoted to Detective (`+1` credit, free `TTT_DnaScanner`, and public badge announcement) if the Detective falls.
  - **Jackal** (`EnableRoleJackal`, default `false`; enabled in `Chaos` preset & guaranteed in `JackalHunt` mode): Independent 3rd faction starting with `1` credit (`+1` per 2 kills), access to a curated 7-item shop (`BodyArmor`, `Radar`, `Teleporter`, `AssassinDagger`, `SilencedBow`, `FlareGun`, `Disguiser`), and a dedicated `WinningTeam.Jackal` victory when sole faction standing.
  - **Medium** (`EnableRoleMedium`, default `true`): Innocent-team seer receiving unicast `[SPIRIT ECHO]` HUD markers every `10s` for unconfirmed corpses within `22m` and seeing how many living witnesses were within `14m` of the victim at death upon corpse inspection.
  - Individual per-role toggles added for existing wild-card roles as well (`EnableRoleJester`, `EnableRoleGlitch`, `EnableRolePhantom`).
- **6th Game Mode — `JackalHunt` (*Three-Way Jackal Hunt*)**:
  - Dedicated 3-faction mode guaranteeing a Jackal vs. Traitors vs. Innocents/Detective, selectable in the `[F6]` Host Wizard, `/ttt mode jackalhunt`, and Post-Round Mode Vote.
- **Environmental Traitor Sabotage — `TTT_EclipseBlackout` (*Fenrir Eclipse Blackout*)**:
  - 19th shop item (`1` credit, Traitor-only, max `1`/round): plunges the sky arena into a `20s` dark eclipse with thunder and a pulsing HUD banner/vignette (`60s` global cooldown).
  - Configurable under `[Combat]` via `EnableSabotageEvents` (default `true`, disabled in `CompetitiveHardcore`), `EclipseDurationSeconds` (`20s`), `EclipseCooldownSeconds` (`60s`), `ShopOverridesCsv`, and the `[F6]` Host Menu.
- **2 New Built-In TTT Sky Arenas (6 Total)**:
  - **`AshlandsCitadel`** (`76×64m`, 4 Traitor traps + `citadel_tester`) and **`MistlandsSanctum`** (`74×62m`, 5 Traitor traps + `sanctum_tester`), joining `FjordKeep`, `MeadhallVillage`, `DvergrExcavation`, and `DrakkarSkyFleet`.

### Changed
- **Release Verification & Test Suite**: Verified `0` build warnings/errors with `ILRepack` merge and **`3802 / 3802`** passing xUnit + Valheim 1.0 `Mono.Cecil` + zero-reflection + zero-leak ZDO audit tests.

## [3.1.0]

### Added
- **Zero-Console Host & Player UX**:
  - `[F6]` **Host & Match Setup Wizard** for configuring game mode, arena, mutators, player minimums, bots, and starting/stopping matches directly in-game—zero `-console` / `F5` required.
  - `[F1]` **Role & Controls Guide** overlay summarizing every role, objective, shop item, and keybind.
  - `/ttt ...` in-game chat commands for match control, bot management, arena switching, and toggling mod dormancy.
- **Tactical Quick-Callouts & Onboarding**:
  - `[Z]` **8-slice Tactical Quick-Callout Radial Wheel** with crosshair target auto-fill and 28m earshot world pings (`TTT_QuickCallout` / `TTT_ReceiveQuickCallout`).
  - **4.5s Role Reveal Objective Splash** at round start clearly communicating team alignment and win condition.
  - In-hand `TTT_DnaScanner` **LMB corpse scan** for immediate field DNA sampling.
- **Network-Replicated Multiplayer Bots**:
  - Authoritative server-driven multiplayer bots synced via `TTT_BotSync` and `TTT_BotHit` with `BotWaypointGraph` arena navigation.
  - Full combat & rule parity including ray-headshots, Karma accounting, Assassin Dagger backstabs, Frost Cryo hits, and Traitor-only `[T]` bot markers.
- **Post-Round Timeline & Dual Voting**:
  - Chronological **post-round event timeline** detailing kills, identifications, traps, and role outcomes.
  - Dual **Next Arena & Next Game Mode** voting controlled via `EnableModeVote` and `AllowedGameModes` (`TTT_ModeVote`).
- **Dual-Mod Coexistence (`ValheimPropHunt`)**:
  - Relocated default sky-arena origin to `(-4096, 5600, -4096)` so ValheimTTT arenas never collide with Prop Hunt sky spaces.
  - De-conflicted `M` and `Y` hotkeys, added `WorldActivationMode.TttWorldNamesOnly`, and added `/ttt disable` for clean dormancy in non-TTT worlds.
  - **Dormant-safe OS microphone** lifecycle so the microphone is never captured while TTT is inactive/dormant.

### Changed
- **Voice HUD Accuracy**: Updated voice status indicator to accurately reflect `HANDSHAKING...`, `CONNECTED (UDP)`, and `NO MIC` states.
- **Hunter Kit**: Added Hunter cloak visual identity and recharging dagger/smoke utility kit.
- **Static Verification & Test Suite**: Expanded `Mono.Cecil` static Harmony patch audit to validate convention-named patch methods and verified zero reflection-loaded game assemblies across all unit tests.

### Fixed
- **`Wait`-Phase Warmup Lobby**: Players waiting with `< MinPlayers` now spawn inside the sky-arena warmup lobby instead of being stranded in survival Meadows.
- **Corpse Void Disposal**: Restored ledge gravity on `TTT_Corpse` bodies so corpses knocked off ledges fall cleanly into the void.
- **Murder Mode Crossbow**: Fixed dropped crossbow spawn offset, ammo replenishment, and blind-pickup reliability (`TTT_WeaponPickup` / `TTT_StripWeapon`).
- **Inventory & Golden Crossbow Edge Cases**: Added inventory-full protection when granting round/shop weapons and fixed `GoldenCrossbowsOnly` kill-ammo refills.

### Security
- **Server-Authoritative Anti-Cheat & Zero-Leak Hardening**:
  - Hardened server validation on `TTT_FireBombDeploy`, `TTT_DiscombobulatorBlast`, `HasRangedWeapon` firewall enforcement, and `TTT_FrostCryoHit` line-of-sight/proximity checks.
  - Enforced zero-leak Traitor-only synchronization for `TTT_Decoy`.
  - Added `GUIManager.IsHeadless()` guards alongside every `ZNet.IsDedicated()` check to avoid Valheim 1.0 headless/listen authority traps.

## [3.0.0]

### Added
- **Initial Valheim 1.0 TTT Release**:
  - **Zero-Leak Two-Plane Networking**: Server-RAM secrets isolated from `ZDOMan` and transmitted strictly via targeted unicast `ZRoutedRpc` with server-side `HandleRoutedRPC` firewalling and stream-cursor safety.
  - **5 Game Modes & 5 Chaos Mutators**: Classic TTT plus alternate modes and Chaos mutators for high-replay friend-group sessions.
  - **Optional Custom Roles**: `Jester`, `Glitch`, and `Phantom` roles alongside Classic Innocent, Detective, and Traitor rosters with anti-repeat weighting and Karma damage scaling.
  - **18-Item Traitor & Detective Equipment Shop**: Full Viking TTT arsenal and credit economy accessible via the Buy Menu.
  - **4 Sky Arenas & Arena Builder**: Floating `Y = 5600m` sky arenas with `.fgd` entity support (`info_player_deathmatch`, weapon/ammo spawners, Dvergr Traitor Tester, zero-ZDO Traitor Buttons), fast ownership-claiming ZDO round cleanup, and built-in Arena Builder tooling.
  - **Persistent Corpses, DNA Tracking & 6-DOF Spectator Drones**: Vanilla `Ragdoll` despawn stripped (`TTT_Corpse`), 3-method Valheim 1.0 `Hoverable` corpse inspection, decaying Detective DNA tracking pings, horizontally offset holding room (`+9600m X, +9600m Z`), zero-blackout transitions, and 6-DOF/orbit spectator drones.
  - **Embedded 3D Opus Voice (`2458/UDP`)**: Single-DLL `ILRepack`-merged `Concentus` VoIP star relay with low-latency 3D spatial audio (`OnAudioFilterRead`), `30m` server-enforced proximity isolation, Traitor Radio, Spectator Voice, and dual chat (`Talker.Say` + `Chat.SendText`) isolation.
