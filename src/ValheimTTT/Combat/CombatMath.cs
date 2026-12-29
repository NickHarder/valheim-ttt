using System;
using ValheimTTT.Core;

namespace ValheimTTT.Combat
{
    /// <summary>
    /// Pure-C# combat math helpers with zero Unity or Valheim assembly dependencies
    /// so xUnit tests execute directly on net8.0 / net11.0.
    /// </summary>
    public static class CombatMath
    {
        public const float NormalizedHp = 100f;
        public const float NormalizedStamina = 100f;
        public const float NormalizedEitr = 0f;
        public const float BaseArmorValue = 0f;
        public const float BodyArmorValue = 20f;
        public const float HeadshotRadiusMeters = 0.28f;
        public const float HeadshotMultiplier = 2.0f;
        public const float BackstabDotThreshold = -0.35f;
        public const float BackstabPierceDamage = 999f;

        public static bool IsHeadshot(
            float hitX, float hitY, float hitZ,
            float headX, float headY, float headZ,
            float radius = HeadshotRadiusMeters)
        {
            if (radius < 0f || float.IsNaN(radius) ||
                float.IsNaN(hitX) || float.IsNaN(hitY) || float.IsNaN(hitZ) ||
                float.IsNaN(headX) || float.IsNaN(headY) || float.IsNaN(headZ))
            {
                return false;
            }

            double dx = (double)hitX - headX;
            double dy = (double)hitY - headY;
            double dz = (double)hitZ - headZ;
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            return dist <= radius + 1e-6;
        }

        public static bool IsHeadshotAlongRay(
            float hitX, float hitY, float hitZ,
            float dirX, float dirY, float dirZ,
            float headX, float headY, float headZ,
            float halfSegmentLength = 0.85f,
            float radius = TttConstants.HeadshotRadiusMeters)
        {
            if (radius < 0f || halfSegmentLength < 0f ||
                float.IsNaN(radius) || float.IsNaN(halfSegmentLength) ||
                float.IsNaN(hitX) || float.IsNaN(hitY) || float.IsNaN(hitZ) ||
                float.IsNaN(dirX) || float.IsNaN(dirY) || float.IsNaN(dirZ) ||
                float.IsNaN(headX) || float.IsNaN(headY) || float.IsNaN(headZ))
            {
                return false;
            }

            double dirLenSq = (double)dirX * dirX + (double)dirY * dirY + (double)dirZ * dirZ;
            if (dirLenSq < 1e-10)
            {
                return IsHeadshot(hitX, hitY, hitZ, headX, headY, headZ, radius);
            }

            double invLen = 1.0 / Math.Sqrt(dirLenSq);
            double ux = dirX * invLen;
            double uy = dirY * invLen;
            double uz = dirZ * invLen;

            double vx = (double)headX - hitX;
            double vy = (double)headY - hitY;
            double vz = (double)headZ - hitZ;

            double t = vx * ux + vy * uy + vz * uz;
            double maxT = halfSegmentLength;
            if (t < -maxT)
            {
                t = -maxT;
            }
            else if (t > maxT)
            {
                t = maxT;
            }

            double cx = hitX + ux * t;
            double cy = hitY + uy * t;
            double cz = hitZ + uz * t;

            double dx = headX - cx;
            double dy = headY - cy;
            double dz = headZ - cz;
            double distSq = dx * dx + dy * dy + dz * dz;
            double r = radius + 1e-6;
            return distSq <= r * r;
        }

        public static bool IsBackstab(
            float victimFwdX, float victimFwdY, float victimFwdZ,
            float victimPosX, float victimPosY, float victimPosZ,
            float attackerPosX, float attackerPosY, float attackerPosZ,
            float dotThreshold = BackstabDotThreshold)
        {
            double fwdLenSq = (double)victimFwdX * victimFwdX +
                              (double)victimFwdY * victimFwdY +
                              (double)victimFwdZ * victimFwdZ;
            if (fwdLenSq <= 1e-10 || double.IsNaN(fwdLenSq))
            {
                return false;
            }

            double toAttX = (double)attackerPosX - victimPosX;
            double toAttY = (double)attackerPosY - victimPosY;
            double toAttZ = (double)attackerPosZ - victimPosZ;
            double toAttLenSq = toAttX * toAttX + toAttY * toAttY + toAttZ * toAttZ;
            if (toAttLenSq <= 1e-10 || double.IsNaN(toAttLenSq))
            {
                return false;
            }

            double fwdInv = 1.0 / Math.Sqrt(fwdLenSq);
            double attInv = 1.0 / Math.Sqrt(toAttLenSq);
            double dot = ((victimFwdX * fwdInv) * (toAttX * attInv)) +
                         ((victimFwdY * fwdInv) * (toAttY * attInv)) +
                         ((victimFwdZ * fwdInv) * (toAttZ * attInv));

            return dot < dotThreshold;
        }

        public static (float vx, float vy, float vz) ComputeFirstPersonAimVelocity(
            float camPosX, float camPosY, float camPosZ,
            float camFwdX, float camFwdY, float camFwdZ,
            float spawnPosX, float spawnPosY, float spawnPosZ,
            float targetDistMeters,
            float speed)
        {
            if (speed <= 0f || float.IsNaN(speed) || float.IsInfinity(speed) ||
                float.IsNaN(camPosX) || float.IsNaN(camPosY) || float.IsNaN(camPosZ) ||
                float.IsNaN(camFwdX) || float.IsNaN(camFwdY) || float.IsNaN(camFwdZ) ||
                float.IsNaN(spawnPosX) || float.IsNaN(spawnPosY) || float.IsNaN(spawnPosZ) ||
                float.IsInfinity(camPosX) || float.IsInfinity(camPosY) || float.IsInfinity(camPosZ) ||
                float.IsInfinity(camFwdX) || float.IsInfinity(camFwdY) || float.IsInfinity(camFwdZ) ||
                float.IsInfinity(spawnPosX) || float.IsInfinity(spawnPosY) || float.IsInfinity(spawnPosZ))
            {
                return (0f, 0f, 0f);
            }

            double fwdLenSq = (double)camFwdX * camFwdX +
                              (double)camFwdY * camFwdY +
                              (double)camFwdZ * camFwdZ;
            if (fwdLenSq <= 1e-12 || double.IsNaN(fwdLenSq))
            {
                return (0f, 0f, 0f);
            }

            double invFwd = 1.0 / Math.Sqrt(fwdLenSq);
            double fx = camFwdX * invFwd;
            double fy = camFwdY * invFwd;
            double fz = camFwdZ * invFwd;

            double dist = (float.IsNaN(targetDistMeters) || float.IsInfinity(targetDistMeters))
                ? 2.5
                : Math.Max(2.5, (double)targetDistMeters);

            double targetX = camPosX + fx * dist;
            double targetY = camPosY + fy * dist;
            double targetZ = camPosZ + fz * dist;

            double dx = targetX - spawnPosX;
            double dy = targetY - spawnPosY;
            double dz = targetZ - spawnPosZ;
            double aimLenSq = dx * dx + dy * dy + dz * dz;
            if (aimLenSq <= 1e-10 || double.IsNaN(aimLenSq))
            {
                return ((float)(fx * speed), (float)(fy * speed), (float)(fz * speed));
            }

            double invAim = 1.0 / Math.Sqrt(aimLenSq);
            return ((float)(dx * invAim * speed), (float)(dy * invAim * speed), (float)(dz * invAim * speed));
        }

        public static float ComputeArmorDamageMultiplier(float armorValue)
        {
            if (armorValue <= 0f || float.IsNaN(armorValue))
            {
                return 1.0f;
            }

            // Deterministic TTT curve: 0 armor => 1.00x, 20 armor => 0.70x (~30% mitigation).
            float multiplier = 1.0f - (armorValue * 0.015f);
            if (multiplier < 0.25f)
            {
                multiplier = 0.25f;
            }
            else if (multiplier > 1.0f)
            {
                multiplier = 1.0f;
            }

            return multiplier;
        }

        public static float ComputeArmorDamageMultiplier(float armorValue, bool isHeadshot)
        {
            return isHeadshot ? 1.0f : ComputeArmorDamageMultiplier(armorValue);
        }

        public static float ComputeArmorMitigatedDamage(float rawDamage, float armorValue)
        {
            if (rawDamage <= 0f || float.IsNaN(rawDamage))
            {
                return 0f;
            }

            return rawDamage * ComputeArmorDamageMultiplier(armorValue);
        }

        public static float ComputeRandomSkillDamageFactor(float weaponDamageMultiplier)
        {
            if (float.IsNaN(weaponDamageMultiplier) ||
                float.IsInfinity(weaponDamageMultiplier) ||
                weaponDamageMultiplier <= 0f)
            {
                return 1.0f;
            }

            if (weaponDamageMultiplier < 0.25f)
            {
                return 0.25f;
            }

            if (weaponDamageMultiplier > 3.0f)
            {
                return 3.0f;
            }

            return weaponDamageMultiplier;
        }

        public static float ComputeMovementSpeedMultiplier(
            RoundMutator activeMutators,
            TttRole role,
            bool isCryoSlowed)
        {
            float mult = 1.0f;

            if ((activeMutators & RoundMutator.SpeedHaste) != 0)
            {
                mult *= 1.40f;
            }

            if ((activeMutators & RoundMutator.ForsakenEikthyrRush) != 0)
            {
                mult *= 1.20f;
            }

            if (role == TttRole.Infected)
            {
                mult *= 1.25f;
            }
            else if (role == TttRole.Hunter)
            {
                mult *= 1.20f;
            }

            if (isCryoSlowed)
            {
                mult *= 0.40f;
            }

            return mult;
        }

        public static float ComputeCrowbarShoveForceMultiplier(RoundMutator mutators) =>
            (mutators & RoundMutator.ForsakenEikthyrRush) != 0 ? 2.2f : 1.0f;

        public static bool ShouldApplyLowGravityLeap(RoundMutator activeMutators, TttRole role)
        {
            return (activeMutators & RoundMutator.LowGravityValkyrieLeap) != 0 ||
                   role == TttRole.Hunter;
        }

        public static HealthBracket GetHealthBracket(float currentHp, float maxHp = NormalizedHp)
        {
            if (maxHp <= 0f || float.IsNaN(currentHp) || float.IsNaN(maxHp))
            {
                return HealthBracket.NearDeath;
            }

            float pct = (currentHp / maxHp) * 100f;
            if (pct >= 90f)
            {
                return HealthBracket.Healthy;
            }

            if (pct >= 70f)
            {
                return HealthBracket.Hurt;
            }

            if (pct >= 45f)
            {
                return HealthBracket.Wounded;
            }

            if (pct >= 20f)
            {
                return HealthBracket.BadlyWounded;
            }

            return HealthBracket.NearDeath;
        }

        public static string GetHealthBracketLabel(HealthBracket bracket)
        {
            return bracket switch
            {
                HealthBracket.Healthy => "Healthy",
                HealthBracket.Hurt => "Hurt",
                HealthBracket.Wounded => "Wounded",
                HealthBracket.BadlyWounded => "Badly Wounded",
                _ => "Near Death"
            };
        }

        public static string GetHealthBracketHexColor(HealthBracket bracket)
        {
            return bracket switch
            {
                HealthBracket.Healthy => "#4CFF4C",
                HealthBracket.Hurt => "#B6FF4C",
                HealthBracket.Wounded => "#FFD24C",
                HealthBracket.BadlyWounded => "#FF7A33",
                _ => "#FF3333"
            };
        }
    }
}
