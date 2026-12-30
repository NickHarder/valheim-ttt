using System;
using System.Collections.Generic;
using System.Linq;
using ValheimTTT.Arena;
using ValheimTTT.Core;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class MultiMapIntegrityTests
    {
        private static readonly HashSet<string> DisallowedSmokyOrInvalidPrefabs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "piece_dvergr_lantern",
                "piece_brazierfloor01"
            };

        private static readonly Dictionary<string, (float HalfW, float HalfD)> SolidFloorHalfExtents =
            new Dictionary<string, (float, float)>(StringComparer.OrdinalIgnoreCase)
            {
                { "stone_floor_2x2", (1.05f, 1.05f) },
                { "stone_floor", (1.05f, 1.05f) },
                { "wood_floor", (1.05f, 1.05f) },
                { "wood_floor_1x1", (0.55f, 0.55f) },
                { "blackmarble_floor", (1.05f, 1.05f) },
                { "blackmarble_floor_large", (2.05f, 2.05f) },
                { "grausten_floor_2x2", (1.05f, 1.05f) },
                { "Piece_grausten_floor_2x2", (1.05f, 1.05f) },
                { "grausten_floor_4x4", (2.05f, 2.05f) },
                { "Piece_grausten_floor_4x4", (2.05f, 2.05f) },
                { "ashwood_floor", (1.05f, 1.05f) },
                { "iron_grate", (1.05f, 1.05f) },
                { "piece_icecube", (1.05f, 1.05f) }
            };

        public static IEnumerable<object[]> BuiltInArenaData()
        {
            foreach (string mapName in BlueprintArenaLoader.BuiltInArenaNames)
            {
                yield return new object[] { mapName };
            }
        }

        [Fact]
        public void BuiltInArenaNames_ContainsAllEightExpectedMaps()
        {
            Assert.Equal(8, BlueprintArenaLoader.BuiltInArenaNames.Length);
            Assert.Contains("FjordKeep", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("MeadhallVillage", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("DvergrExcavation", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("DrakkarSkyFleet", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("AshlandsCitadel", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("MistlandsSanctum", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("DeepNorthBastion", BlueprintArenaLoader.BuiltInArenaNames);
            Assert.Contains("SunkenCatacombs", BlueprintArenaLoader.BuiltInArenaNames);
        }

        [Theory]
        [MemberData(nameof(BuiltInArenaData))]
        public void EmbeddedMap_PassesFullStructuralPrefabSpawnLootTesterAndTrapAudit(string mapName)
        {
            ArenaDefinition arena = BlueprintArenaLoader.LoadArena(mapName);
            Assert.Equal(mapName, arena.Name);

            // 1. Zero validation errors from BlueprintArenaLoader.ValidateArenaDefinition
            List<string> validationErrors = BlueprintArenaLoader.ValidateArenaDefinition(arena);
            Assert.True(validationErrors.Count == 0,
                $"{mapName} failed ValidateArenaDefinition:\n" + string.Join("\n", validationErrors));

            // 2. Zero disallowed or smoky prefabs
            foreach (BlueprintPieceDef piece in arena.Pieces)
            {
                Assert.False(DisallowedSmokyOrInvalidPrefabs.Contains(piece.Prefab),
                    $"{mapName} contains disallowed prefab '{piece.Prefab}'.");
            }

            // 3. Footprint >= 64m X and >= 54m Z (>= 30m voice separation)
            float spanX = arena.Pieces.Max(p => p.PosX) - arena.Pieces.Min(p => p.PosX);
            float spanZ = arena.Pieces.Max(p => p.PosZ) - arena.Pieces.Min(p => p.PosZ);
            Assert.True(spanX >= 64.0f || spanZ >= 54.0f,
                $"{mapName} footprint ({spanX:F1}m x {spanZ:F1}m) is too small.");
            Assert.True(spanX >= 64.0f, $"{mapName} X span {spanX:F1}m < 64m.");
            Assert.True(spanZ >= 54.0f, $"{mapName} Z span {spanZ:F1}m < 54m.");

            // 4. >= 18 player spawns, every pair >= 2.5m apart, every spawn over solid floor geometry
            Assert.True(arena.PlayerSpawns.Count >= 18,
                $"{mapName}: Expected >= 18 player spawns, found {arena.PlayerSpawns.Count}.");

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef a = arena.PlayerSpawns[i];
                Assert.True(HasSolidFloorSupport(arena.Pieces, a.X, a.Y, a.Z),
                    $"{mapName}: Spawn #{i} at ({a.X:F1},{a.Y:F1},{a.Z:F1}) has no solid floor support.");

                for (int j = i + 1; j < arena.PlayerSpawns.Count; j++)
                {
                    ArenaSpawnDef b = arena.PlayerSpawns[j];
                    float dx = a.X - b.X;
                    float dy = a.Y - b.Y;
                    float dz = a.Z - b.Z;
                    float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    Assert.True(dist >= 2.5f,
                        $"{mapName}: Spawns #{i} and #{j} are too close ({dist:F2}m < 2.5m).");
                }
            }

            // 5. >= 30 total weighted weapon + ammo markers (>= 18 weapons, >= 14 ammo)
            Assert.True(arena.WeaponSpawns.Count >= 18,
                $"{mapName}: Expected >= 18 weapons, found {arena.WeaponSpawns.Count}.");
            Assert.True(arena.AmmoSpawns.Count >= 14,
                $"{mapName}: Expected >= 14 ammo markers, found {arena.AmmoSpawns.Count}.");
            Assert.True(arena.WeaponSpawns.Count + arena.AmmoSpawns.Count >= 30,
                $"{mapName}: Expected >= 30 total loot markers.");
            Assert.All(arena.WeaponSpawns, w => Assert.True(w.Weight > 0f));
            Assert.All(arena.AmmoSpawns, a => Assert.True(a.Weight > 0f));

            // 6. >= 1 ttt_traitor_check with matching "tester_gate" and "tester_lantern" pieces
            Assert.True(arena.Testers.Count >= 1, $"{mapName}: Missing ttt_traitor_check.");
            var tags = new HashSet<string>(
                arena.Pieces
                    .Where(p => !string.IsNullOrWhiteSpace(p.AdditionalInfo))
                    .Select(p => p.AdditionalInfo.Trim()),
                StringComparer.OrdinalIgnoreCase);
            Assert.Contains("tester_gate", tags);
            Assert.Contains("tester_lantern", tags);

            // 7. >= 4 ttt_traitor_button traps including TrapdoorDrop (matching tagged floor pieces) & SabotageTester
            Assert.True(arena.TraitorButtons.Count >= 4,
                $"{mapName}: Expected >= 4 traitor buttons, found {arena.TraitorButtons.Count}.");

            TraitorButtonDef? trapdoorBtn = arena.TraitorButtons.FirstOrDefault(b => b.Action == TraitorButtonAction.TrapdoorDrop);
            Assert.NotNull(trapdoorBtn);
            Assert.False(string.IsNullOrWhiteSpace(trapdoorBtn!.TargetTag));
            Assert.Contains(trapdoorBtn.TargetTag, tags);
            Assert.Contains(arena.Pieces, p =>
                string.Equals(p.AdditionalInfo, trapdoorBtn.TargetTag, StringComparison.OrdinalIgnoreCase) &&
                SolidFloorHalfExtents.ContainsKey(p.Prefab));

            Assert.Contains(arena.TraitorButtons, b => b.Action == TraitorButtonAction.SabotageTester);

            var testerIds = new HashSet<string>(arena.Testers.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
            foreach (TraitorButtonDef sabotageBtn in arena.TraitorButtons.Where(b => b.Action == TraitorButtonAction.SabotageTester))
            {
                Assert.False(string.IsNullOrWhiteSpace(sabotageBtn.TargetTag),
                    $"{mapName}: SabotageTester button {sabotageBtn.ButtonId} must specify an exact tester-ID TargetTag.");
                Assert.Contains(sabotageBtn.TargetTag, testerIds);
            }
        }

        [Fact]
        public void AllEightBuiltInArenas_PassValidateArenaDefinitionWithZeroErrors()
        {
            string[] expectedArenas =
            {
                "FjordKeep",
                "MeadhallVillage",
                "DvergrExcavation",
                "DrakkarSkyFleet",
                "AshlandsCitadel",
                "MistlandsSanctum",
                "DeepNorthBastion",
                "SunkenCatacombs"
            };

            foreach (string mapName in expectedArenas)
            {
                ArenaDefinition arena = BlueprintArenaLoader.LoadArena(mapName);
                Assert.Equal(mapName, arena.Name);

                List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(arena);
                Assert.True(errors.Count == 0,
                    $"{mapName} failed ValidateArenaDefinition ({errors.Count} error(s)):\n" + string.Join("\n", errors));
            }
        }

        private static bool HasSolidFloorSupport(IReadOnlyList<BlueprintPieceDef> pieces, float x, float y, float z)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                BlueprintPieceDef p = pieces[i];
                if (!SolidFloorHalfExtents.TryGetValue(p.Prefab, out var ext))
                {
                    continue;
                }

                float dy = y - p.PosY;
                float hw = ext.HalfW * Math.Max(0.1f, Math.Abs(p.ScaleX));
                float hd = ext.HalfD * Math.Max(0.1f, Math.Abs(p.ScaleZ));
                if (dy >= 0f && dy <= 1.5f &&
                    Math.Abs(x - p.PosX) <= hw &&
                    Math.Abs(z - p.PosZ) <= hd)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
