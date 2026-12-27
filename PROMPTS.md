# ValheimTTT — Autonomous Execution Prompts

Copy-paste-ready autonomous build prompts scoped strictly to `/Users/nharder/Desktop/Games/valheim-mods/valheim-ttt`. Read [PLAN.md](PLAN.md) and [AGENTS.md](AGENTS.md) before executing.

---

## 1. `/teamwork` Prompt (Parallel Subagent Build)

```text
/teamwork Build the complete Valheim 1.0 Trouble in Terrorist Town (TTT) mod in /Users/nharder/Desktop/Games/valheim-mods/valheim-ttt strictly following PLAN.md and AGENTS.md.

First, ensure Valheim 1.0 Managed DLLs are available locally by checking .valheim-server/valheim_server_Data/Managed (or running ../scripts/fetch-valheim-managed.sh if present and missing).

Fan out 6 parallel subagents with STRICT non-overlapping file ownership:

1. Worker 1 — Build, CI, Concentus Packaging & Cecil Harness:
   - Owns: ValheimTTT.sln, src/ValheimTTT/ValheimTTT.csproj, src/ValheimTTT/Core/**, src/ValheimTTT/Config/**, packaging/**, .github/workflows/**, tests/ValheimTTT.Tests/ValheimTTT.Tests.csproj, tests/ValheimTTT.Tests/HookCheckTests.cs
   - Implement exact net48 csproj (JotunnLib 2.30.3 ExcludeAssets="build;buildTransitive", BepInEx.Core 5.4.21, HarmonyX 2.10.2, BepInEx.AssemblyPublicizer.MSBuild 0.4.3, Concentus 1.1.7 + ILRepack.Lib.MSBuild.Task 2.0.34.2 merging Concentus into ValheimTTT.dll).
   - Implement Core/TttEnums.cs, Core/TttModels.cs, Config/TttConfig.cs (shared contracts for all workers).
   - Implement Mono.Cecil 0.11.6 HookCheckTests.cs verifying every [HarmonyPatch] target, full CIL assembly_* member references against Valheim 1.0 Managed DLLs, and zero-leak ZDO static IL audit.
   - Author ci.yml, daily-depot-check.yml (DepotDownloader -app 896660 -depot 896662), packaging/manifest.json, packaging/thunderstore.toml, and valid 256x256 packaging/icon.png.

2. Worker 2 — Zero-Leak Server FSM, Firewall & Ledger:
   - Owns: src/ValheimTTT/Network/**, src/ValheimTTT/Server/**, tests/ValheimTTT.Tests/RoleAndKarmaTests.cs
   - Implement SteamIdResolver.cs ("Steam_" prefix stripping + listen-host fallback), UnicastRpcBus.cs (with client GetServerPeerID() guard), and HandleRoutedRpcFirewall.cs (ZPackage GetPos/SetPos cursor safety, RPC_DamageText=15349388, ChatMessage=-1182660091, OnDeath, Damage, Say, SpawnObject, ZNet.SendPlayerList m_publicPosition=false).
   - Implement RoundStateMachine.cs (WAIT/PREP/ACTIVE+Haste/POST), RoleAssigner.cs (25% Traitor / 13% Detective Karma>=600 + anti-repeat weighting), KarmaManager.cs (0.5x–1.0x scaling), ShadowHpAuditor.cs, DnaTracker.cs (ExpireAt = max(30s, 120s - dist*2.5f), 5s TTT_DnaPing), and TrapAndTesterController.cs (zero-ZDO server-RAM traitor buttons + Dvergr tester).
   - Implement full xUnit RoleAndKarmaTests.cs.

3. Worker 3 — Silent Death, Corpse, DNA & Spectator Drone:
   - Owns: src/ValheimTTT/Death/**, src/ValheimTTT/Spectator/**
   - Implement SilentDeathPatches.cs (CreateTombStone, Skills.OnDeath, Player.OnDeath, Game.RequestRespawn, Hud.UpdateBlackScreen alpha=0f, Player.TakeInput).
   - Implement TttCorpsePrefab.cs (clone Player_ragdoll + DestroyImmediate(Ragdoll) to remove m_ttl=8f trap + ZDOVars appearance copy), TttCorpseComponent.cs (all 3 Valheim 1.0 Hoverable methods including GetHoverOffset(), covert LShift+E vs public E), and CorpseInspectModal.cs.
   - Implement HoldingRoomManager.cs (distantTeleport: false to (arenaX+9600f, 5200f, arenaZ+9600f), isKinematic=true, useGravity=false) and SpectatorDronePatches.cs (GameCamera.UpdateCamera 6-DOF drone + living-player orbit).

4. Worker 4 — 2458/UDP Opus Voice Engine & Chat Isolation:
   - Owns: src/ValheimTTT/Voice/**, tests/ValheimTTT.Tests/VoiceRoutingMatrixTests.cs
   - Implement OpusCodecWrapper.cs (Concentus 1.1.7 48kHz mono 960-sample 20ms 24kbps VBR+FEC), MicCaptureService.cs, SpatialSpeakerProxy.cs (looping non-streaming 1.0f dummy AudioClip + OnAudioFilterRead multiplication + 60ms jitter ring buffer + PLC), UdpVoiceServer.cs (async 2458/UDP star relay enforcing <=30m proximity, Traitor radio, and 0-byte dead-to-living isolation), UdpVoiceClient.cs (5s HELLO keepalive), and ChatIsolationPatches.cs (BOTH Talker.Say and Chat.SendText + /t Traitor chat).
   - Implement exhaustive VoiceRoutingMatrixTests.cs proving zero leak from dead speakers or >30m proximity.

5. Worker 5 — Combat Overhaul, First-Person, Arsenal & HUD:
   - Owns: src/ValheimTTT/Combat/**, src/ValheimTTT/UI/**, tests/ValheimTTT.Tests/CombatMathTests.cs
   - Implement VitalsNormalizationPatches.cs (GetTotalFoodValue 100/100, GetBodyArmor 0/+20, ApplyArmor), HeadshotBackstabPatches.cs (Character.GetHeadPoint()<=0.28f 2.0x ranged HS; Vector3.Dot(victimFwd, toAttacker)<-0.35f 999 pierce Assassin Dagger), FirstPersonEnforcerPatches.cs (eye lock + ShadowCastingMode.ShadowsOnly head culling), VikingArsenalFactory.cs, and ShopTransactionService.cs.
   - Implement AnonymityHudPatches.cs, ReticleHealthBracketPatches.cs (EnemyHud.TestShow <=10m LOS + EnemyHud.UpdateHuds(Player, Sadle, float) TMPro.TMP_Text brackets), TttHudOverlay.cs, BuyMenuModal.cs (C-key), and ScoreboardModal.cs.
   - Implement CombatMathTests.cs.

6. Worker 6 — Sky Arenas, ZDO Reset & Zero-Leak .fgd Entities:
   - Owns: src/ValheimTTT/Arena/**
   - Implement SkyArenaManager.cs (Y=5600m arena lifecycle + WearNTear lock), BlueprintArenaLoader.cs (PlanBuild .blueprint + .entities.json parser), ZdoRoundCleaner.cs (UpgradeWorld SetOwnerInternal -> m_deadZDOs -> DestroyZDO), FgdEntityRuntime.cs (info_player_deathmatch, ttt_random_weapon/ammo, ttt_traitor_check, zero-ZDO WorldToScreenPoint ttt_traitor_button overlay), and embedded DefaultArenas/FjordKeep.blueprint + FjordKeep.entities.json.

Coordinator responsibilities after workers finish:
- Wire src/ValheimTTT/Plugin.cs cleanly across all subsystems and ensure ValheimTTT.sln references both projects.
- Run dotnet build -c Release (verify ILRepack merges Concentus.dll into ValheimTTT.dll).
- Run dotnet test -c Release (assert 0 Cecil hook/CIL failures and 100% pass across all 4 xUnit test suites).
- Run a static grep security audit confirming zero secret keys (ttt_role, ttt_credits, ttt_traitors, ttt_killer, ttt_button) are written to any ZDO.
- Build and verify a forward-slash POSIX Thunderstore archive at dist/ValheimTTT-1.0.0.zip.
```

---

## 2. `/swarm` Prompt (Native Swarm with Shared Workspaces)

```text
/swarm Build and verify the complete Valheim 1.0 Trouble in Terrorist Town (TTT) mod in /Users/nharder/Desktop/Games/valheim-mods/valheim-ttt per PLAN.md and AGENTS.md.

Spawn 7 roster workers on the board:
- builder-infra (workspace: "share"): Owns ValheimTTT.sln, src/ValheimTTT/ValheimTTT.csproj, src/ValheimTTT/Core/**, src/ValheimTTT/Config/**, packaging/**, .github/workflows/**. Must post the finalized Core/TttEnums.cs and Core/TttModels.cs contract summary on the board first so peer builders align seamlessly.
- builder-server-net (workspace: "share"): Owns src/ValheimTTT/Network/**, src/ValheimTTT/Server/**, tests/ValheimTTT.Tests/RoleAndKarmaTests.cs. Enforces Zero-Leak Two-Plane separation, Steam_ prefix resolution, ZPackage cursor save/restore, and Haste/Karma/DNA/ShadowHP logic.
- builder-death-spec (workspace: "share"): Owns src/ValheimTTT/Death/**, src/ValheimTTT/Spectator/**. Enforces DestroyImmediate(Ragdoll), 3-method Hoverable (GetHoverOffset()), zero-blackout Hud.UpdateBlackScreen, horizontally-offset (+9600m X/Z) holding room with distantTeleport: false and isKinematic=true, and 6-DOF spectator drone.
- builder-voice-chat (workspace: "share"): Owns src/ValheimTTT/Voice/**, tests/ValheimTTT.Tests/VoiceRoutingMatrixTests.cs. Enforces Concentus 1.1.7 48kHz/20ms Opus, looping non-streaming 1.0f dummy AudioClip + OnAudioFilterRead spatialization, async 2458/UDP star relay with 0-byte dead/out-of-range isolation, and dual Talker.Say + Chat.SendText interception.
- builder-combat-ui (workspace: "share"): Owns src/ValheimTTT/Combat/**, src/ValheimTTT/UI/**, tests/ValheimTTT.Tests/CombatMathTests.cs. Enforces 100/100 vitals, 0/+20 armor, GetHeadPoint()<=0.28f HS, Dot<-0.35f backstab, ShadowsOnly first-person culling, EnemyHud.UpdateHuds(Player, Sadle, float) TMP_Text health brackets, Viking arsenal, and C-key Buy Menu.
- builder-arena (workspace: "share"): Owns src/ValheimTTT/Arena/** including DefaultArenas/FjordKeep.blueprint and FjordKeep.entities.json. Enforces Y=5600m sky arena, WearNTear lock, UpgradeWorld ownership-claiming ZDO reset, Dvergr tester, and zero-ZDO WorldToScreenPoint traitor buttons.
- verifier-security-cecil (workspace: "inherit"): Owns tests/ValheimTTT.Tests/ValheimTTT.Tests.csproj and tests/ValheimTTT.Tests/HookCheckTests.cs. Audits merged branches against Valheim 1.0 Managed DLLs with Mono.Cecil 0.11.6, executes the zero-leak ZDO audit, runs dotnet build -c Release and dotnet test, and verifies the POSIX dist/ValheimTTT-1.0.0.zip artifact.

Board Handoff & Merge Gates:
1. builder-infra publishes Core/Config contracts and builds the empty solution baseline; coordinator merges builder-infra first.
2. All 5 domain builders rebase/implement in parallel against Core/Config contracts and announce completion with exact file lists on the board.
3. Coordinator merges all 5 share workspaces cleanly, wires src/ValheimTTT/Plugin.cs, and hands off to verifier-security-cecil.
4. verifier-security-cecil runs dotnet build -c Release, dotnet test (Cecil hook + full CIL assembly_* audit + all 4 xUnit suites), static ZDO zero-leak check, and dist/ValheimTTT-1.0.0.zip POSIX validation; any defect is bounced back to the owning builder until 100% green.
```

---

## 3. `/goal` Prompt (Overnight Autonomous End-to-End Execution)

```text
/goal Autonomously build, integrate, verify, and package ValheimTTT (Valheim 1.0 Trouble in Terrorist Town) in /Users/nharder/Desktop/Games/valheim-mods/valheim-ttt through Phases 1–4 of PLAN.md, strictly upholding every invariant in AGENTS.md.

Do NOT stop or pause for check-ins until ALL of the following exit criteria pass cleanly:

1. Managed DLL Provisioning:
   - Ensure Valheim 1.0 Managed DLLs exist in .valheim-server/valheim_server_Data/Managed (or via ../scripts/fetch-valheim-managed.sh / MANAGED_DIR).
2. Full Phase 1–4 Implementation:
   - Phase 1: ValheimTTT.sln, ValheimTTT.csproj (net48, JotunnLib 2.30.3, Concentus 1.1.7 + ILRepack), Core/, Config/, Network/ (SteamIdResolver, UnicastRpcBus, HandleRoutedRpcFirewall with ZPackage cursor save/restore), Server/ (RoundStateMachine, RoleAssigner, KarmaManager, ShadowHpAuditor), .github/workflows/{ci.yml,daily-depot-check.yml}.
   - Phase 2: Death/ (SilentDeathPatches, TttCorpsePrefab with DestroyImmediate(Ragdoll), 3-method Hoverable TttCorpseComponent, CorpseInspectModal), Server/DnaTracker, Spectator/ (HoldingRoomManager at +9600m X/Z with distantTeleport:false & isKinematic:true, SpectatorDronePatches).
   - Phase 3: Voice/ (OpusCodecWrapper, MicCaptureService, SpatialSpeakerProxy dummy 1.0f clip + OnAudioFilterRead, UdpVoiceServer 2458/UDP star relay, UdpVoiceClient + 5s HELLO, ChatIsolationPatches for Talker.Say + Chat.SendText).
   - Phase 4: Combat/ (VitalsNormalizationPatches, HeadshotBackstabPatches, FirstPersonEnforcerPatches, VikingArsenalFactory, ShopTransactionService), UI/ (AnonymityHudPatches, ReticleHealthBracketPatches with Sadle + TMP_Text, TttHudOverlay, BuyMenuModal, ScoreboardModal), Arena/ (SkyArenaManager Y=5600m, BlueprintArenaLoader, ZdoRoundCleaner, FgdEntityRuntime, Server/TrapAndTesterController, embedded FjordKeep.blueprint + FjordKeep.entities.json), and Plugin.cs full wiring.
3. Verification Gates (ALL MUST PASS WITH 0 ERRORS):
   - dotnet build -c Release succeeds cleanly and ILRepack merges Concentus.dll into ValheimTTT.dll (verify single-DLL output).
   - dotnet test -c Release passes 100% across all 4 xUnit suites:
     * HookCheckTests (Mono.Cecil 0.11.6 Harmony target check + full CIL assembly_* member audit + ZDO secret IL audit)
     * RoleAndKarmaTests
     * CombatMathTests
     * VoiceRoutingMatrixTests
   - Zero-leak security grep confirms no secret key (roles, traitor roster, credits, unconfirmed deaths, DNA killer IDs, traitor buttons) is written to any ZDO.
   - GitHub Actions workflows (.github/workflows/ci.yml and daily-depot-check.yml) pass YAML syntax validation.
   - Thunderstore package dist/ValheimTTT-1.0.0.zip builds cleanly with forward-slash POSIX paths and contains manifest.json, icon.png, README.md, and plugins/ValheimTTT.dll.

Use parallel subagents with non-overlapping directory ownership for each phase to maximize velocity, fix every compiler/Cecil/test failure iteratively, and deliver a concise final report with test outputs and artifact paths.
```
