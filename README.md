# ValheimTTT — Trouble in Terrorist Town for Valheim 1.0

Native **Trouble in Terrorist Town (TTT)** total-conversion multiplayer mod for **Valheim 1.0** featuring zero-leak two-plane networking, silent deaths with persistent inspectable corpses, Odin's Rune DNA tracking, zero-blackout 6-DOF spectator drones, embedded 3D spatialized `Concentus` Opus proximity/radio voice chat (`2458/UDP`), normalized first-person Viking combat, and `Y = 5600m` sky arenas.

## Documentation

- [PLAN.md](PLAN.md) — Complete file-by-file architecture, RPC tables, Harmony signatures, `.csproj` + `ILRepack` config, and phased roadmap.
- [AGENTS.md](AGENTS.md) — Always-on engineering rules, parallel subagent ownership, and non-negotiable Valheim 1.0 zero-leak invariants.
- [PROMPTS.md](PROMPTS.md) — Ready-to-run `/teamwork`, `/swarm`, and `/goal` autonomous build prompts.
- [../RESEARCH.md](../RESEARCH.md) — Deep Valheim 1.0 engine, networking, voice, and anti-leak research notes.

---

## Building & Testing Locally

### 1. Fetch Valheim 1.0 Managed DLLs
Populate `.valheim-server/valheim_server_Data/Managed` (or export `MANAGED_DIR` pointing to your Valheim installation's `valheim_Data/Managed` or `valheim_server_Data/Managed` folder):

```bash
# Option A: Use the workspace helper script (SteamRE DepotDownloader, anonymous app 896660 / depot 896662)
../scripts/fetch-valheim-managed.sh

# Option B: Point directly to an existing Valheim 1.0 Managed directory
export MANAGED_DIR="/path/to/Valheim/valheim_Data/Managed"
```

### 2. Build & Run Full Verification Suite

```bash
dotnet restore
dotnet build -c Release -p:ManagedDir="$MANAGED_DIR"
MANAGED_DIR="$MANAGED_DIR" dotnet test -c Release --no-build
```

The Release build automatically merges `Concentus.dll` into `ValheimTTT.dll` via `ILRepack`, producing a single drop-in plugin DLL. The test suite runs:
- **Mono.Cecil 0.11.6 Harmony & CIL Audit** (`HookCheckTests`) verifying every `[HarmonyPatch]` and `assembly_*` member reference against Valheim 1.0 Managed DLLs.
- **Zero-Leak ZDO Audit** ensuring roles, credits, traitor buttons, and killer IDs never enter `ZDOMan`.
- **Unit Test Suites**: `RoleAndKarmaTests`, `CombatMathTests`, and `VoiceRoutingMatrixTests`.

---

## Server & Network Setup (6–16 Player Steam Friend Groups)

1. **Disable Crossplay (`-crossplay` MUST be omitted)**:
   Run your Valheim 1.0 dedicated server over direct Steamworks UDP so peer SteamID64 resolution, low-jitter combat, and UDP voice pairing work deterministically:
   ```bash
   ./valheim_server.x86_64 -name "Viking TTT" -port 2456 -world "TTT_Arena" -password "secret"
   ```
2. **Open Required Firewall / Router Ports**:
   - **`2456–2457/UDP`** — Standard Valheim game & Steam query ports.
   - **`2458/UDP`** — Embedded **ValheimTTT Opus Voice Sidecar** (server star-relay enforcing `<= 30m` 3D proximity, Traitor radio, and strict 0-byte dead-to-living isolation).
3. **Optional Scaling & Hardening**:
   - For **10–16 players**, pair with `ValheimTune` or `Better Networking PC` to lift Valheim's default send-queue cap.
   - For optional client plugin attestation, pair with `Valheim Enforcer` *(do not install `ServerCharacters` alongside `Valheim Enforcer`)*.

---

## Friend-Group Client Installation (r2modman / Gale)

1. Install **r2modman** or **Gale** and create a fresh Valheim profile.
2. Install prerequisites:
   - `denikson-BepInExPack_Valheim`
   - `ValheimModding-Jotunn` (`2.30.3+`)
3. Import `dist/ValheimTTT-1.0.0.zip` via **Settings → Import local mod** (or share the exported profile code with your friend group).
4. Launch Valheim, join the server via Steam IP/Join Code, and verify Push-to-Talk keys (`V` Proximity, `G` Traitor Radio, `C` Buy Menu, `E` / `LShift+E` Corpse Search).
