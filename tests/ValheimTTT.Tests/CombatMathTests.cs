using ValheimTTT.Combat;
using ValheimTTT.Core;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class CombatMathTests
    {
        [Fact]
        public void NormalizedVitalsConstants_MatchSpec()
        {
            Assert.Equal(100f, CombatMath.NormalizedHp);
            Assert.Equal(100f, CombatMath.NormalizedStamina);
            Assert.Equal(0f, CombatMath.NormalizedEitr);
            Assert.Equal(0f, CombatMath.BaseArmorValue);
            Assert.Equal(20f, CombatMath.BodyArmorValue);
            Assert.Equal(0.28f, CombatMath.HeadshotRadiusMeters);
            Assert.Equal(2.0f, CombatMath.HeadshotMultiplier);
            Assert.Equal(-0.35f, CombatMath.BackstabDotThreshold);
            Assert.Equal(999f, CombatMath.BackstabPierceDamage);
        }

        [Theory]
        [InlineData(0f, 1.70f, 0f, true)]       // exact head center
        [InlineData(0.28f, 1.70f, 0f, true)]    // exact 0.28m boundary
        [InlineData(0f, 1.98f, 0f, true)]       // exact vertical 0.28m boundary
        [InlineData(0.16f, 1.86f, 0.14f, true)] // 3D distance ~0.266m <= 0.28m
        [InlineData(0.285f, 1.70f, 0f, false)]  // just outside 0.28m
        [InlineData(0f, 1.20f, 0f, false)]      // torso shot
        public void IsHeadshot_RespectsExactRadiusBoundary(float hitX, float hitY, float hitZ, bool expected)
        {
            bool actual = CombatMath.IsHeadshot(hitX, hitY, hitZ, 0f, 1.70f, 0f);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void IsHeadshot_HandlesInvalidInputsGracefully()
        {
            Assert.False(CombatMath.IsHeadshot(float.NaN, 0f, 0f, 0f, 0f, 0f));
            Assert.False(CombatMath.IsHeadshot(0f, 0f, 0f, 0f, 0f, 0f, -0.1f));
        }

        [Theory]
        // Front 0.50m outer capsule hit aimed straight through head center (raw point dist 0.50m > 0.28m)
        [InlineData(0f, 1.70f, 0.50f, 0f, 0f, -1f, 0f, 1.70f, 0f, true)]
        // Side 0.50m outer capsule hit aimed horizontally through head center
        [InlineData(0.50f, 1.70f, 0f, -1f, 0f, 0f, 0f, 1.70f, 0f, true)]
        // Rear 0.50m outer capsule hit aimed forward through head center
        [InlineData(0f, 1.70f, -0.50f, 0f, 0f, 1f, 0f, 1.70f, 0f, true)]
        // Crouched target (head at y=1.15m), diagonal downward ray from 0.50m capsule front
        [InlineData(0f, 1.30f, 0.50f, 0f, -0.30f, -1f, 0f, 1.15f, 0f, true)]
        // Chest/torso ray at y=1.20m passes 0.50m below standing head (y=1.70m) -> false
        [InlineData(0f, 1.20f, 0.50f, 0f, 0f, -1f, 0f, 1.70f, 0f, false)]
        // Lateral miss passing 0.35m beside head -> false
        [InlineData(0.35f, 1.70f, 0.50f, 0f, 0f, -1f, 0f, 1.70f, 0f, false)]
        // Ray beyond halfSegmentLength (hit 1.20m away, halfSegment=0.85m -> closest point 0.35m > 0.28m) -> false
        [InlineData(0f, 1.70f, 1.20f, 0f, 0f, -1f, 0f, 1.70f, 0f, false)]
        public void IsHeadshotAlongRay_RegistersOuterCapsuleAnglesAndRejectsTorsoOrMisses(
            float hitX, float hitY, float hitZ,
            float dirX, float dirY, float dirZ,
            float headX, float headY, float headZ,
            bool expected)
        {
            if (expected)
            {
                // Prove raw point-to-point check would have failed on the 0.50m outer capsule surface!
                Assert.False(CombatMath.IsHeadshot(hitX, hitY, hitZ, headX, headY, headZ));
            }

            bool actual = CombatMath.IsHeadshotAlongRay(
                hitX, hitY, hitZ,
                dirX, dirY, dirZ,
                headX, headY, headZ);
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData(0f, 0f, -1f, true)]    // directly behind (dot = -1.0)
        [InlineData(0.8f, 0f, -0.6f, true)] // rear diagonal (dot = -0.6 < -0.35)
        [InlineData(0.93f, 0f, -0.36f, true)] // inside rear cone (dot ~ -0.361 < -0.35)
        [InlineData(0.94f, 0f, -0.34f, false)] // just outside rear cone (dot ~ -0.340 > -0.35)
        [InlineData(1f, 0f, 0f, false)]    // direct side (dot = 0)
        [InlineData(0f, 0f, 1f, false)]    // directly in front (dot = +1.0)
        public void IsBackstab_ChecksRearConeDotProduct(float attackerX, float attackerY, float attackerZ, bool expected)
        {
            // Victim at origin facing +Z (0, 0, 1)
            bool actual = CombatMath.IsBackstab(
                0f, 0f, 1f,
                0f, 0f, 0f,
                attackerX, attackerY, attackerZ);

            Assert.Equal(expected, actual);
        }

        [Fact]
        public void IsBackstab_ZeroLengthVectors_ReturnFalse()
        {
            Assert.False(CombatMath.IsBackstab(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, -1f));
            Assert.False(CombatMath.IsBackstab(0f, 0f, 1f, 1f, 2f, 3f, 1f, 2f, 3f));
        }

        [Theory]
        [InlineData(100f, 0f, 100f)]
        [InlineData(100f, 20f, 70f)]
        [InlineData(55f, 0f, 55f)]
        [InlineData(55f, 20f, 38.5f)]
        [InlineData(40f, -5f, 40f)]
        [InlineData(0f, 20f, 0f)]
        [InlineData(-10f, 20f, 0f)]
        [InlineData(100f, 100f, 25f)] // clamped at 0.25x floor
        public void ComputeArmorMitigatedDamage_MatchesDeterministicCurve(float raw, float armor, float expected)
        {
            float actual = CombatMath.ComputeArmorMitigatedDamage(raw, armor);
            Assert.Equal(expected, actual, precision: 3);
        }

        [Fact]
        public void ComputeArmorDamageMultiplier_HeadshotBypassesBodyArmor()
        {
            Assert.Equal(1.0f, CombatMath.ComputeArmorDamageMultiplier(20f, isHeadshot: true), precision: 4);
            Assert.Equal(0.70f, CombatMath.ComputeArmorDamageMultiplier(20f, isHeadshot: false), precision: 4);
            Assert.Equal(1.0f, CombatMath.ComputeArmorDamageMultiplier(0f, isHeadshot: false), precision: 4);
        }

        [Theory]
        [InlineData(100f, 100f, HealthBracket.Healthy)]
        [InlineData(90f, 100f, HealthBracket.Healthy)]
        [InlineData(89.9f, 100f, HealthBracket.Hurt)]
        [InlineData(70f, 100f, HealthBracket.Hurt)]
        [InlineData(69.9f, 100f, HealthBracket.Wounded)]
        [InlineData(45f, 100f, HealthBracket.Wounded)]
        [InlineData(44.9f, 100f, HealthBracket.BadlyWounded)]
        [InlineData(20f, 100f, HealthBracket.BadlyWounded)]
        [InlineData(19.9f, 100f, HealthBracket.NearDeath)]
        [InlineData(1f, 100f, HealthBracket.NearDeath)]
        [InlineData(0f, 100f, HealthBracket.NearDeath)]
        [InlineData(180f, 200f, HealthBracket.Healthy)]
        [InlineData(50f, 200f, HealthBracket.BadlyWounded)]
        public void GetHealthBracket_MapsAllFiveThresholds(float hp, float maxHp, HealthBracket expected)
        {
            Assert.Equal(expected, CombatMath.GetHealthBracket(hp, maxHp));
        }
    }
}
