using System;
using System.Collections.Generic;
using ValheimTTT.Combat;
using ValheimTTT.Core;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class MisfireZdoAndBowParallaxTests
    {
        [Fact]
        public void TryClaimRiggedArbalest_InnocentWithinRange_AttributesPlanterAndConsumesEntry()
        {
            ShopTransactionService.ClearRiggedArbalestsForTest();
            try
            {
                const uint zdoUserId = 1001U;
                const uint zdoId = 42U;
                const ulong traitorSteamId = 76561198000001001UL;

                ShopTransactionService.RegisterRiggedArbalestForTest(zdoUserId, zdoId, traitorSteamId, 10f, 5600f, 20f);

                var innocent = new PlayerSessionState
                {
                    SteamId = 76561198000001002UL,
                    PlayerName = "Astrid",
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    LastX = 11.5f,
                    LastY = 5600f,
                    LastZ = 20.5f
                };

                bool claimed = ShopTransactionService.TryClaimRiggedArbalestForTest(innocent, zdoUserId, zdoId);
                Assert.True(claimed);
                Assert.Equal(traitorSteamId, innocent.HoldingRiggedArbalestFromTraitor);

                // Second claim for same ZDOID must fail (single consumption)
                var secondInnocent = new PlayerSessionState
                {
                    SteamId = 76561198000001003UL,
                    PlayerName = "Leif",
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    LastX = 10.5f,
                    LastY = 5600f,
                    LastZ = 20.0f
                };
                Assert.False(ShopTransactionService.TryClaimRiggedArbalestForTest(secondInnocent, zdoUserId, zdoId));
                Assert.Equal(0UL, secondInnocent.HoldingRiggedArbalestFromTraitor);
            }
            finally
            {
                ShopTransactionService.ClearRiggedArbalestsForTest();
            }
        }

        [Fact]
        public void TryClaimRiggedArbalest_TraitorPicker_DoesNotArmSelfKill()
        {
            ShopTransactionService.ClearRiggedArbalestsForTest();
            try
            {
                const uint zdoUserId = 1002U;
                const uint zdoId = 77U;
                const ulong planterSteamId = 76561198000001010UL;

                ShopTransactionService.RegisterRiggedArbalestForTest(zdoUserId, zdoId, planterSteamId, 0f, 5600f, 0f);

                var traitor = new PlayerSessionState
                {
                    SteamId = 76561198000001011UL,
                    PlayerName = "Loki",
                    Role = TttRole.Traitor,
                    IsAlive = true,
                    LastX = 1.0f,
                    LastY = 5600f,
                    LastZ = 0.0f
                };

                bool claimed = ShopTransactionService.TryClaimRiggedArbalestForTest(traitor, zdoUserId, zdoId);
                Assert.True(claimed);
                Assert.Equal(0UL, traitor.HoldingRiggedArbalestFromTraitor);
            }
            finally
            {
                ShopTransactionService.ClearRiggedArbalestsForTest();
            }
        }

        [Fact]
        public void TryClaimRiggedArbalest_RejectsDeadOrOutOfRangePicker()
        {
            ShopTransactionService.ClearRiggedArbalestsForTest();
            try
            {
                const uint zdoUserId = 1003U;
                const uint zdoId = 88U;
                const ulong planterSteamId = 76561198000001020UL;

                ShopTransactionService.RegisterRiggedArbalestForTest(zdoUserId, zdoId, planterSteamId, 0f, 5600f, 0f);

                var farInnocent = new PlayerSessionState
                {
                    SteamId = 76561198000001021UL,
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    LastX = 25f,
                    LastY = 5600f,
                    LastZ = 0f
                };
                Assert.False(ShopTransactionService.TryClaimRiggedArbalestForTest(farInnocent, zdoUserId, zdoId));
                Assert.Equal(0UL, farInnocent.HoldingRiggedArbalestFromTraitor);

                var deadInnocent = new PlayerSessionState
                {
                    SteamId = 76561198000001022UL,
                    Role = TttRole.Innocent,
                    IsAlive = false,
                    LastX = 0.5f,
                    LastY = 5600f,
                    LastZ = 0f
                };
                Assert.False(ShopTransactionService.TryClaimRiggedArbalestForTest(deadInnocent, zdoUserId, zdoId));
                Assert.Equal(0UL, deadInnocent.HoldingRiggedArbalestFromTraitor);
            }
            finally
            {
                ShopTransactionService.ClearRiggedArbalestsForTest();
            }
        }

        [Fact]
        public void ResolveMissingRiggedDropByProximity_AttributesNearestLivingNonTraitorAndIgnoresDeadOrFar()
        {
            ShopTransactionService.ClearRiggedArbalestsForTest();
            try
            {
                const uint zdoUserId = 2001U;
                const uint zdoId = 99U;
                const ulong planterSteamId = 76561198000002001UL;

                ShopTransactionService.RegisterRiggedArbalestForTest(zdoUserId, zdoId, planterSteamId, 5f, 5600f, 5f);

                var deadClosest = new PlayerSessionState
                {
                    SteamId = 76561198000002002UL,
                    Role = TttRole.Innocent,
                    IsAlive = false,
                    LastX = 5.1f,
                    LastY = 5600f,
                    LastZ = 5.0f
                };
                var livingNearest = new PlayerSessionState
                {
                    SteamId = 76561198000002003UL,
                    Role = TttRole.Detective,
                    IsAlive = true,
                    LastX = 6.2f,
                    LastY = 5600f,
                    LastZ = 5.0f
                };
                var livingFarther = new PlayerSessionState
                {
                    SteamId = 76561198000002004UL,
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    LastX = 8.5f,
                    LastY = 5600f,
                    LastZ = 5.0f
                };

                bool resolved = ShopTransactionService.ResolveMissingRiggedDropByProximityForTest(
                    zdoUserId,
                    zdoId,
                    new[] { deadClosest, livingFarther, livingNearest });

                Assert.True(resolved);
                Assert.Equal(0UL, deadClosest.HoldingRiggedArbalestFromTraitor);
                Assert.Equal(planterSteamId, livingNearest.HoldingRiggedArbalestFromTraitor);
                Assert.Equal(0UL, livingFarther.HoldingRiggedArbalestFromTraitor);
            }
            finally
            {
                ShopTransactionService.ClearRiggedArbalestsForTest();
            }
        }

        [Fact]
        public void ResolveMissingRiggedDropByProximity_NoPlayerWithinRadius_ReturnsFalse()
        {
            ShopTransactionService.ClearRiggedArbalestsForTest();
            try
            {
                const uint zdoUserId = 2002U;
                const uint zdoId = 100U;
                ShopTransactionService.RegisterRiggedArbalestForTest(zdoUserId, zdoId, 76561198000002010UL, 0f, 5600f, 0f);

                var far = new PlayerSessionState
                {
                    SteamId = 76561198000002011UL,
                    Role = TttRole.Innocent,
                    IsAlive = true,
                    LastX = 12f,
                    LastY = 5600f,
                    LastZ = 0f
                };

                bool resolved = ShopTransactionService.ResolveMissingRiggedDropByProximityForTest(
                    zdoUserId,
                    zdoId,
                    new[] { far });

                Assert.False(resolved);
                Assert.Equal(0UL, far.HoldingRiggedArbalestFromTraitor);
            }
            finally
            {
                ShopTransactionService.ClearRiggedArbalestsForTest();
            }
        }

        [Theory]
        [InlineData(3.0f)]
        [InlineData(10.0f)]
        [InlineData(30.0f)]
        public void ComputeFirstPersonAimVelocity_ConvergesOntoCrosshairRayAt3m10m30m(float targetDistMeters)
        {
            // Camera at eye level (0, 1.65, 0) aiming slightly up-right-forward
            float camX = 0f, camY = 1.65f, camZ = 0f;
            float fwdX = 0.25f, fwdY = 0.12f, fwdZ = 0.96f;
            float fwdLen = (float)Math.Sqrt(fwdX * fwdX + fwdY * fwdY + fwdZ * fwdZ);
            float nfx = fwdX / fwdLen;
            float nfy = fwdY / fwdLen;
            float nfz = fwdZ / fwdLen;

            // Offset weapon muzzle/spawn point (e.g., right-handed hip/shoulder offset)
            float spawnX = camX + 0.22f;
            float spawnY = camY - 0.18f;
            float spawnZ = camZ + 0.38f;
            float speed = 60f;

            (float vx, float vy, float vz) = CombatMath.ComputeFirstPersonAimVelocity(
                camX, camY, camZ,
                fwdX, fwdY, fwdZ,
                spawnX, spawnY, spawnZ,
                targetDistMeters,
                speed);

            // Speed magnitude preserved
            float actualSpeed = (float)Math.Sqrt(vx * vx + vy * vy + vz * vz);
            Assert.Equal(speed, actualSpeed, precision: 3);

            // Exact target point along camera crosshair ray
            float tx = camX + nfx * targetDistMeters;
            float ty = camY + nfy * targetDistMeters;
            float tz = camZ + nfz * targetDistMeters;

            // Time for linear projectile from spawn to reach distance to target
            float distToTarget = (float)Math.Sqrt(
                (tx - spawnX) * (tx - spawnX) +
                (ty - spawnY) * (ty - spawnY) +
                (tz - spawnZ) * (tz - spawnZ));
            float t = distToTarget / speed;

            float hitX = spawnX + vx * t;
            float hitY = spawnY + vy * t;
            float hitZ = spawnZ + vz * t;

            float err = (float)Math.Sqrt(
                (hitX - tx) * (hitX - tx) +
                (hitY - ty) * (hitY - ty) +
                (hitZ - tz) * (hitZ - tz));

            Assert.True(err < 0.005f, $"Expected crosshair convergence error < 5mm at {targetDistMeters}m, got {err:F5}m");
        }

        [Fact]
        public void ComputeFirstPersonAimVelocity_ClampsCloseTargetsTo2Point5mAndHandlesDegenerateInputs()
        {
            // Target distance < 2.5m clamps to 2.5m
            (float vx1, float vy1, float vz1) = CombatMath.ComputeFirstPersonAimVelocity(
                0f, 1.65f, 0f,
                0f, 0f, 1f,
                0.2f, 1.5f, 0.38f,
                0.5f,
                50f);
            (float vx2, float vy2, float vz2) = CombatMath.ComputeFirstPersonAimVelocity(
                0f, 1.65f, 0f,
                0f, 0f, 1f,
                0.2f, 1.5f, 0.38f,
                2.5f,
                50f);
            Assert.Equal(vx2, vx1, precision: 4);
            Assert.Equal(vy2, vy1, precision: 4);
            Assert.Equal(vz2, vz1, precision: 4);

            // Invalid speed / NaN / zero forward vector returns zero vector safely
            Assert.Equal((0f, 0f, 0f), CombatMath.ComputeFirstPersonAimVelocity(0, 0, 0, 0, 0, 1, 0, 0, 0, 10f, 0f));
            Assert.Equal((0f, 0f, 0f), CombatMath.ComputeFirstPersonAimVelocity(float.NaN, 0, 0, 0, 0, 1, 0, 0, 0, 10f, 50f));
            Assert.Equal((0f, 0f, 0f), CombatMath.ComputeFirstPersonAimVelocity(0, 0, 0, 0, 0, 0, 0, 0, 0, 10f, 50f));
        }
    }
}
