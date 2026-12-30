#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimTTT.Arena;
using ValheimTTT.Server;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class BotAi3NavigationTests
    {
        // ------------------------------------------------------------------
        // 1. Dual-Layer Ground & Stair Snapping (ComputeSmoothedVerticalSnap)
        // ------------------------------------------------------------------

        [Fact]
        public void ComputeSmoothedVerticalSnap_ClimbsPorchStepsUpTo1_4m_AndRejectsOverheadCeilings()
        {
            // Porch step / stair rise of 1.35m (<= 1.4m) above terrain at 36.0m: smoothly climbs upward.
            float y = 36.0f;
            float firstStep = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: y,
                hasSolidStructureHit: true,
                solidStructureY: 37.35f,
                hasTerrainGroundHeight: true,
                terrainGroundY: 36.0f,
                dt: 0.05f);

            Assert.True(firstStep > 36.0f && firstStep < 37.35f, $"Expected smooth intermediate step, got {firstStep}");

            for (int i = 0; i < 20; i++)
            {
                y = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                    currentY: y,
                    hasSolidStructureHit: true,
                    solidStructureY: 37.35f,
                    hasTerrainGroundHeight: true,
                    terrainGroundY: 36.0f,
                    dt: 0.05f);
            }
            Assert.InRange(y, 37.30f, 37.36f);

            // Overhead ceiling at +2.2m (> 1.8m): MUST be rejected; follows terrain height instead.
            float underCeiling = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 36.0f,
                hasSolidStructureHit: true,
                solidStructureY: 38.2f,
                hasTerrainGroundHeight: true,
                terrainGroundY: 36.15f,
                dt: 0.1f);
            Assert.True(underCeiling > 36.0f && underCeiling <= 36.16f,
                $"Overhead ceiling should be rejected in favor of terrain; got {underCeiling}");

            // Unsteppable ledge at +1.55m (> 1.4m): rejected; falls back cleanly to terrain.
            float highLedge = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 36.0f,
                hasSolidStructureHit: true,
                solidStructureY: 37.55f,
                hasTerrainGroundHeight: true,
                terrainGroundY: 35.9f,
                dt: 0.1f);
            Assert.True(highLedge < 36.0f && highLedge >= 35.9f,
                $"Ledge > 1.4m should be rejected; got {highLedge}");

            // Underground cellar floor at 33.0m with surface terrain far overhead at 39.0m: stays on cellar floor.
            float cellar = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 33.0f,
                hasSolidStructureHit: true,
                solidStructureY: 33.2f,
                hasTerrainGroundHeight: true,
                terrainGroundY: 39.0f,
                dt: 0.1f);
            Assert.InRange(cellar, 33.05f, 33.21f);

            // Terrain-only natural hillside without structure hit: smoothly tracks ZoneSystem ground height.
            float hill = TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(
                currentY: 40.0f,
                hasSolidStructureHit: false,
                solidStructureY: 0f,
                hasTerrainGroundHeight: true,
                terrainGroundY: 40.8f,
                dt: 0.08f);
            Assert.True(hill > 40.0f && hill < 40.8f);

            // Zero dt and invalid inputs remain safe.
            Assert.Equal(36.0f, TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(36.0f, true, 37.0f, true, 36.0f, dt: 0f));
            Assert.Equal(36.0f, TttGroundedBotNavMath.ComputeSmoothedVerticalSnap(36.0f, false, float.NaN, false, float.PositiveInfinity, dt: 0.05f));
        }

        // ------------------------------------------------------------------
        // 2. 3-Ray Whisker Obstacle Avoidance (ComputeWhiskerSteerDirection)
        // ------------------------------------------------------------------

        [Fact]
        public void ComputeWhiskerSteerDirection_SteersToOpenWhisker_ThreadsDoorways_AndEscapesWhenBoxedIn()
        {
            // All clear -> straight ahead, no avoidance.
            var clear = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f,
                centerBlocked: false, centerHitDistance: 1.5f,
                leftBlocked: false, leftHitDistance: 1.5f,
                rightBlocked: false, rightHitDistance: 1.5f);
            Assert.False(clear.AvoidedObstacle);
            Assert.InRange(clear.DirX, -0.001f, 0.001f);
            Assert.InRange(clear.DirZ, 0.999f, 1.001f);

            // Narrow cabin doorway (center clear, both side whiskers graze frame) -> keep going straight.
            var doorway = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f,
                centerBlocked: false, centerHitDistance: 1.5f,
                leftBlocked: true, leftHitDistance: 0.9f,
                rightBlocked: true, rightHitDistance: 0.9f);
            Assert.False(doorway.AvoidedObstacle);
            Assert.InRange(doorway.DirZ, 0.999f, 1.001f);

            // Forward blocked, left open, right blocked -> steers cleanly left (negative X for +Z heading).
            var openLeft = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f,
                centerBlocked: true, centerHitDistance: 0.8f,
                leftBlocked: false, leftHitDistance: 1.5f,
                rightBlocked: true, rightHitDistance: 0.7f);
            Assert.True(openLeft.AvoidedObstacle);
            Assert.True(openLeft.DirX < -0.5f, $"Expected left steer, got ({openLeft.DirX}, {openLeft.DirZ})");
            Assert.InRange(openLeft.DirX * openLeft.DirX + openLeft.DirZ * openLeft.DirZ, 0.99f, 1.01f);

            // Forward blocked, right open, left blocked -> steers cleanly right (positive X for +Z heading).
            var openRight = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f,
                centerBlocked: true, centerHitDistance: 0.8f,
                leftBlocked: true, leftHitDistance: 0.7f,
                rightBlocked: false, rightHitDistance: 1.5f);
            Assert.True(openRight.AvoidedObstacle);
            Assert.True(openRight.DirX > 0.5f, $"Expected right steer, got ({openRight.DirX}, {openRight.DirZ})");

            // Forward blocked, both sides open -> deterministic turnBiasSign breaks symmetry cleanly.
            var biasPos = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f, true, 0.9f, false, 1.5f, false, 1.5f, turnBiasSign: 1);
            var biasNeg = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f, true, 0.9f, false, 1.5f, false, 1.5f, turnBiasSign: -1);
            Assert.True(biasPos.DirX > 0.5f);
            Assert.True(biasNeg.DirX < -0.5f);

            // Boxed in (all 3 rays blocked) -> turns cleanly away (dot with forward < 0) toward wider side.
            var boxedIn = TttGroundedBotNavMath.ComputeWhiskerSteerDirection(
                0f, 1f,
                centerBlocked: true, centerHitDistance: 0.5f,
                leftBlocked: true, leftHitDistance: 1.2f,
                rightBlocked: true, rightHitDistance: 0.4f);
            Assert.True(boxedIn.AvoidedObstacle);
            Assert.True(boxedIn.DirZ < 0f, $"Boxed-in turn should reverse away from forward; got ({boxedIn.DirX}, {boxedIn.DirZ})");
            Assert.True(boxedIn.DirX < 0f, "Should favor wider left clearance when boxed in.");
            Assert.InRange(boxedIn.DirX * boxedIn.DirX + boxedIn.DirZ * boxedIn.DirZ, 0.99f, 1.01f);
        }

        // ------------------------------------------------------------------
        // 3. Stuck-Unwedge Rotation (ComputeUnwedgeHeading)
        // ------------------------------------------------------------------

        [Fact]
        public void ComputeUnwedgeHeading_Rotates80To115DegreesOnlyWhenStuckOver1_1Seconds()
        {
            // Moving normally (>= 0.35m over 1.1s) -> no unwedge.
            var moving = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                0f, 1f,
                horizontalDisplacementMeters: 1.8f,
                elapsedWindowSeconds: 1.15f,
                isAttemptingWalk: true,
                attemptCount: 0,
                botIndex: 1);
            Assert.False(moving.TriggeredUnwedge);
            Assert.Equal(0f, moving.TurnAngleDegrees);

            // Window not yet elapsed (< 1.1s) -> no unwedge.
            var tooSoon = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                0f, 1f,
                horizontalDisplacementMeters: 0.05f,
                elapsedWindowSeconds: 0.8f,
                isAttemptingWalk: true,
                attemptCount: 0,
                botIndex: 1);
            Assert.False(tooSoon.TriggeredUnwedge);

            // Idle / waiting -> no unwedge.
            var idle = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                0f, 1f,
                horizontalDisplacementMeters: 0.0f,
                elapsedWindowSeconds: 2.0f,
                isAttemptingWalk: false,
                attemptCount: 0,
                botIndex: 1);
            Assert.False(idle.TriggeredUnwedge);

            // Stuck (< 0.35m over >= 1.1s while trying to walk): rotates 80°-115° and alternates sign across attempts.
            float? prevSign = null;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                var unwedge = TttGroundedBotNavMath.ComputeUnwedgeHeading(
                    0f, 1f,
                    horizontalDisplacementMeters: 0.12f,
                    elapsedWindowSeconds: 1.12f,
                    isAttemptingWalk: true,
                    attemptCount: attempt,
                    botIndex: 2);

                Assert.True(unwedge.TriggeredUnwedge);
                float absAngle = Math.Abs(unwedge.TurnAngleDegrees);
                Assert.InRange(absAngle, 80.0f, 115.0f);
                Assert.InRange(unwedge.DirX * unwedge.DirX + unwedge.DirZ * unwedge.DirZ, 0.99f, 1.01f);

                float sign = Math.Sign(unwedge.TurnAngleDegrees);
                if (prevSign.HasValue)
                {
                    Assert.Equal(-prevSign.Value, sign);
                }
                prevSign = sign;
            }
        }

        // ------------------------------------------------------------------
        // 4. Water Recovery (ComputeWaterRecoverySteer) + Grounded Venue Wiring
        // ------------------------------------------------------------------

        [Fact]
        public void ComputeWaterRecoverySteer_ClampsSwimSurfaceAndSteersToDryCenter_OnlyOnGroundedNonDrakkarVenues()
        {
            // Grounded village bot steps into shallow water (Y = 29.7m < 29.8m) east of dry center (-2400, -2800).
            var shallow = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                posX: -2380f, posY: 29.7f, posZ: -2800f,
                dryCenterX: -2400f, dryCenterZ: -2800f,
                isGroundedVenue: true,
                isOceanFjordArena: false);
            Assert.True(shallow.IsInWater);
            Assert.Equal(29.6f, shallow.ClampedY, precision: 3);
            Assert.InRange(shallow.SteerDirX, -1.001f, -0.999f);
            Assert.InRange(shallow.SteerDirZ, -0.001f, 0.001f);

            // Grounded village bot drops into deep water (Y = 25.0m) -> clamped to 29.6m swim surface.
            var deep = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                posX: -2400f, posY: 25.0f, posZ: -2770f,
                dryCenterX: -2400f, dryCenterZ: -2800f,
                isGroundedVenue: true,
                isOceanFjordArena: false);
            Assert.True(deep.IsInWater);
            Assert.Equal(29.6f, deep.ClampedY, precision: 3);
            Assert.InRange(deep.SteerDirZ, -1.001f, -0.999f);

            // Dry ground (Y = 29.8m and 36.0m) -> no water recovery.
            var dry = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                -2380f, 29.8f, -2800f, -2400f, -2800f, isGroundedVenue: true, isOceanFjordArena: false);
            Assert.False(dry.IsInWater);
            Assert.Equal(29.8f, dry.ClampedY, precision: 3);

            // DrakkarSkyFleet ocean fjord MUST NOT trigger grounded water recovery.
            var drakkar = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                -4200f, 28.0f, -4200f, -4220f, -4200f, isGroundedVenue: true, isOceanFjordArena: true);
            Assert.False(drakkar.IsInWater);
            Assert.Equal(28.0f, drakkar.ClampedY, precision: 3);

            // SkyPlatform MUST NOT trigger grounded water recovery.
            var sky = TttGroundedBotNavMath.ComputeWaterRecoverySteer(
                0f, 28.0f, 0f, 10f, 0f, isGroundedVenue: false, isOceanFjordArena: false);
            Assert.False(sky.IsInWater);
        }

        [Fact]
        public void TttBotManager_GroundedVenueDetectionAndWaterRecoveryWiring_PreservesDrakkarAndSkyArenas()
        {
            var fsm = new RoundStateMachine { SuppressNetworkCalls = true };
            fsm.Settings.PersistKarmaJson = false;

            // Grounded real-village arena -> grounded nav active.
            fsm.Settings.ActiveArenaName = TttGroundedSiteLocator.OpenWorldRealVillage;
            fsm.Settings.ArenaPlacementMode = TttGroundedSiteLocator.PlacementModeOpenWorld;
            fsm.Settings.ArenaCenterX = -2400f;
            fsm.Settings.ArenaElevationY = 36.0f;
            fsm.Settings.ArenaCenterZ = -2800f;
            Assert.True(TttBotManager.IsGroundedNavigationVenue(fsm));

            // DrakkarSkyFleet -> grounded nav disabled so ship-deck logic stays untouched.
            fsm.Settings.ActiveArenaName = "DrakkarSkyFleet";
            fsm.Settings.ArenaPlacementMode = TttGroundedSiteLocator.PlacementModeGrounded;
            fsm.Settings.ArenaElevationY = 34.8f;
            Assert.False(TttBotManager.IsGroundedNavigationVenue(fsm));

            // SkyPlatform -> grounded nav disabled so sky-arena logic stays untouched.
            fsm.Settings.ActiveArenaName = "FjordKeep";
            fsm.Settings.ArenaPlacementMode = TttGroundedSiteLocator.PlacementModeSkyPlatform;
            fsm.Settings.ArenaElevationY = 5600f;
            Assert.False(TttBotManager.IsGroundedNavigationVenue(fsm));

            // Live tick test: grounded village bot placed in deep water east of center clamps to 29.6m and steers west toward center.
            fsm.Settings.ActiveArenaName = TttGroundedSiteLocator.OpenWorldRealVillage;
            fsm.Settings.ArenaPlacementMode = TttGroundedSiteLocator.PlacementModeOpenWorld;
            fsm.Settings.ArenaCenterX = -2400f;
            fsm.Settings.ArenaElevationY = 36.0f;
            fsm.Settings.ArenaCenterZ = -2800f;

            var bots = new TttBotManager();
            Assert.Equal(1, bots.SpawnBotSessionsForTest(fsm, 1));
            ulong botSid = TttBotManager.ComputeBotSteamId(1);
            Assert.True(fsm.TryGetSession(botSid, out var session));

            // Move bot into deep water 25m east of dry arena center.
            session.LastX = -2375f;
            session.LastY = 27.2f;
            session.LastZ = -2800f;

            bots.StepBotWaypointsForTest(fsm, 0.5f, new List<(float x, float y, float z)>
            {
                (-2360f, 36.0f, -2800f),
                (-2420f, 36.0f, -2800f)
            });

            Assert.Equal(29.6f, session.LastY, precision: 2);
            Assert.True(session.LastX < -2375.5f,
                $"Water-logged village bot should steer west toward dry center (-2400); got X={session.LastX}");
        }

        // ------------------------------------------------------------------
        // 5. VikingVisualCloneFactory VisEquipment Validation & Static CIL Audit
        // ------------------------------------------------------------------

        [Fact]
        public void VikingVisualCloneFactory_ResolveSafeVisItemNameCore_NeverReturnsMissingItem()
        {
            var registeredItems = new HashSet<string>(StringComparer.Ordinal)
            {
                "ArmorLeatherChest",
                "HelmetLeather",
                "MaceIron",
                "BowHuntsman",
                "Hair1",
                "Beard1"
            };

            Assert.Equal(
                "HelmetLeather",
                VikingVisualCloneFactory.ResolveSafeVisItemNameCore("  HelmetLeather ", "ArmorLeatherChest", registeredItems.Contains));

            Assert.Equal(
                "MaceIron",
                VikingVisualCloneFactory.ResolveSafeVisItemNameCore("TTT_MissingCustomSword", "MaceIron", registeredItems.Contains));

            Assert.Equal(
                string.Empty,
                VikingVisualCloneFactory.ResolveSafeVisItemNameCore("TTT_MissingCustomSword", "AlsoMissing", registeredItems.Contains));

            Assert.Equal(
                string.Empty,
                VikingVisualCloneFactory.ResolveSafeVisItemNameCore("HelmetLeather", "MaceIron", itemExistsInObjectDb: null));

            Assert.Equal("BowHuntsman", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_HuntsmanBow"));
            Assert.Equal("CrossbowArbalest", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_DvergrRepeater"));
            Assert.Equal("SpearBronze", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_SkirmishSpear"));
            Assert.Equal("MaceIron", VikingVisualCloneFactory.SelectVanillaWeaponFallback("TTT_Crowbar"));
        }

        [Fact]
        public void MonoCecilAudit_VikingVisualCloneFactoryValidatesViaObjectDb_ZeroUnauthorizedZdoSet_AndNoClapEmote()
        {
            AssemblyDefinition modAsm = LoadModAssembly();

            TypeDefinition? visualFactory = modAsm.MainModule.GetType("ValheimTTT.Server.VikingVisualCloneFactory");
            Assert.NotNull(visualFactory);

            // 1. ResolveSafeVisItemName exists and directly calls ObjectDB::GetItemPrefab.
            MethodDefinition? resolveSafe = visualFactory!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "ResolveSafeVisItemName", StringComparison.Ordinal));
            Assert.NotNull(resolveSafe);
            Assert.True(resolveSafe!.HasBody);

            bool callsGetItemPrefab = resolveSafe.Body.Instructions.Any(i =>
                i.Operand is MethodReference mr &&
                string.Equals(mr.DeclaringType.Name, "ObjectDB", StringComparison.Ordinal) &&
                string.Equals(mr.Name, "GetItemPrefab", StringComparison.Ordinal));
            Assert.True(callsGetItemPrefab, "VikingVisualCloneFactory.ResolveSafeVisItemName must validate via ObjectDB::GetItemPrefab.");

            // 2. Every method in VikingVisualCloneFactory calling VisEquipment.Set*Item must validate through ResolveSafeVisItemName.
            var visSetItemNames = new HashSet<string>(StringComparer.Ordinal)
            {
                "SetHelmetItem",
                "SetChestItem",
                "SetLegItem",
                "SetShoulderItem",
                "SetLeftItem",
                "SetRightItem",
                "SetUtilityItem",
                "SetHairItem",
                "SetBeardItem"
            };

            int methodsSettingVisItems = 0;
            foreach (MethodDefinition method in visualFactory.Methods)
            {
                if (!method.HasBody)
                {
                    continue;
                }

                bool callsVisSetItem = method.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType.Name, "VisEquipment", StringComparison.Ordinal) &&
                    visSetItemNames.Contains(mr.Name));

                if (!callsVisSetItem)
                {
                    continue;
                }

                methodsSettingVisItems++;
                bool callsValidator = method.Body.Instructions.Any(i =>
                    i.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType.Name, "VikingVisualCloneFactory", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "ResolveSafeVisItemName", StringComparison.Ordinal));
                Assert.True(
                    callsValidator,
                    $"{method.FullName} calls VisEquipment.Set*Item without validating via ResolveSafeVisItemName.");
            }
            Assert.True(methodsSettingVisItems >= 3, $"Expected >= 3 methods setting VisEquipment slots, found {methodsSettingVisItems}.");

            // 3. EnsureDummyZeroZdoNetView and animator.fireEvents = false remain intact.
            Assert.NotNull(visualFactory.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "EnsureDummyZeroZdoNetView", StringComparison.Ordinal)));

            bool setsFireEventsFalse = visualFactory.Methods
                .Where(m => m.HasBody)
                .Any(m =>
                {
                    var ins = m.Body.Instructions;
                    for (int i = 1; i < ins.Count; i++)
                    {
                        if (ins[i].Operand is MethodReference mr &&
                            string.Equals(mr.DeclaringType.Name, "Animator", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "set_fireEvents", StringComparison.Ordinal) &&
                            ins[i - 1].OpCode == OpCodes.Ldc_I4_0)
                        {
                            return true;
                        }
                    }
                    return false;
                });
            Assert.True(setsFireEventsFalse, "VikingVisualCloneFactory must keep animator.fireEvents = false.");

            // 4. Zero ZDO::Set* calls and zero "clap" emote strings in VikingVisualCloneFactory, TttBotManager, and TttGroundedBotNavMath.
            TypeDefinition? botMgr = modAsm.MainModule.GetType("ValheimTTT.Server.TttBotManager");
            TypeDefinition? navMath = modAsm.MainModule.GetType("ValheimTTT.Server.TttGroundedBotNavMath");
            Assert.NotNull(botMgr);
            Assert.NotNull(navMath);

            foreach (TypeDefinition targetType in new[] { visualFactory, botMgr!, navMath! })
            {
                foreach (TypeDefinition t in EnumerateNested(targetType))
                {
                    foreach (MethodDefinition m in t.Methods)
                    {
                        if (!m.HasBody)
                        {
                            continue;
                        }

                        foreach (Instruction instr in m.Body.Instructions)
                        {
                            if (instr.Operand is MethodReference mr &&
                                string.Equals(mr.DeclaringType.Name, "ZDO", StringComparison.Ordinal) &&
                                mr.Name.StartsWith("Set", StringComparison.Ordinal))
                            {
                                Assert.Fail($"Unauthorized ZDO.Set call detected in {t.FullName}::{m.Name}: {mr.FullName}");
                            }

                            if (instr.OpCode == OpCodes.Ldstr &&
                                instr.Operand is string s &&
                                (string.Equals(s, "clap", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(s, "emote_clap", StringComparison.OrdinalIgnoreCase)))
                            {
                                Assert.Fail($"Unverified 'clap' emote literal detected in {t.FullName}::{m.Name}.");
                            }
                        }
                    }
                }
            }

            // 5. Verify TttBotManager wires all 4 TttGroundedBotNavMath helpers + ZoneSystem.GetGroundHeight.
            var calledNavHelpers = new HashSet<string>(StringComparer.Ordinal);
            bool callsZoneGroundHeight = false;
            foreach (MethodDefinition m in botMgr!.Methods)
            {
                if (!m.HasBody) continue;
                foreach (Instruction instr in m.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr)
                    {
                        if (string.Equals(mr.DeclaringType.Name, "TttGroundedBotNavMath", StringComparison.Ordinal))
                        {
                            calledNavHelpers.Add(mr.Name);
                        }
                        if (string.Equals(mr.DeclaringType.Name, "ZoneSystem", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "GetGroundHeight", StringComparison.Ordinal))
                        {
                            callsZoneGroundHeight = true;
                        }
                    }
                }
            }

            Assert.Contains("ComputeSmoothedVerticalSnap", calledNavHelpers);
            Assert.Contains("ComputeWhiskerSteerDirection", calledNavHelpers);
            Assert.Contains("ComputeUnwedgeHeading", calledNavHelpers);
            Assert.Contains("ComputeWaterRecoverySteer", calledNavHelpers);
            Assert.True(callsZoneGroundHeight, "TttBotManager must query ZoneSystem::GetGroundHeight for dual-layer grounded navigation.");
        }

        private static IEnumerable<TypeDefinition> EnumerateNested(TypeDefinition root)
        {
            yield return root;
            if (root.HasNestedTypes)
            {
                foreach (TypeDefinition nested in root.NestedTypes)
                {
                    foreach (TypeDefinition child in EnumerateNested(nested))
                    {
                        yield return child;
                    }
                }
            }
        }

        private static AssemblyDefinition LoadModAssembly()
        {
            string repoRoot = FindRepoRoot();
            string modDll = LocateValheimTttDll(repoRoot);
            string managedDir = LocateManagedDir(repoRoot);

            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(managedDir);
            resolver.AddSearchDirectory(Path.GetDirectoryName(modDll)!);

            return AssemblyDefinition.ReadAssembly(
                modDll,
                new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false });
        }

        private static string FindRepoRoot()
        {
            var candidates = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string start in candidates)
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ValheimTTT.sln")))
                    {
                        return dir.FullName;
                    }
                    dir = dir.Parent;
                }
            }

            throw new DirectoryNotFoundException("Could not locate repository root containing ValheimTTT.sln.");
        }

        private static string LocateValheimTttDll(string repoRoot)
        {
            bool preferRelease = AppContext.BaseDirectory.Contains(
                Path.DirectorySeparatorChar + "Release" + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);

            string[] configs = preferRelease
                ? new[] { "Release", "Debug" }
                : new[] { "Debug", "Release" };

            foreach (string cfg in configs)
            {
                string path = Path.Combine(repoRoot, "src", "ValheimTTT", "bin", cfg, "net48", "ValheimTTT.dll");
                if (File.Exists(path))
                {
                    return path;
                }
            }

            throw new FileNotFoundException("Could not locate compiled net48 ValheimTTT.dll.");
        }

        private static string LocateManagedDir(string repoRoot)
        {
            string? envDir = Environment.GetEnvironmentVariable("MANAGED_DIR");
            if (!string.IsNullOrWhiteSpace(envDir) && File.Exists(Path.Combine(envDir, "assembly_valheim.dll")))
            {
                return envDir;
            }

            string[] candidates =
            {
                Path.Combine(repoRoot, ".valheim-server", "valheim_server_Data", "Managed"),
                Path.Combine(repoRoot, "..", ".valheim-server", "valheim_server_Data", "Managed"),
                Path.Combine(repoRoot, "valheim_server_Data", "Managed")
            };

            foreach (string candidate in candidates)
            {
                string full = Path.GetFullPath(candidate);
                if (File.Exists(Path.Combine(full, "assembly_valheim.dll")))
                {
                    return full;
                }
            }

            throw new DirectoryNotFoundException("Could not locate Valheim 1.0 Managed DLLs (assembly_valheim.dll).");
        }
    }
}
