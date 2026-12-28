using System;
using System.Collections.Generic;
using System.IO;
using ValheimTTT.Arena;
using ValheimTTT.Core;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class ArenaEditorExporterTests
    {
        public static IEnumerable<object[]> BuiltInArenas()
        {
            foreach (string name in BlueprintArenaLoader.BuiltInArenaNames)
            {
                yield return new object[] { name };
            }
        }

        [Theory]
        [MemberData(nameof(BuiltInArenas))]
        public void SerializeAndSaveArenaToTempDir_RoundTripsBuiltInArenaWithZeroValidationErrors(string arenaName)
        {
            ArenaDefinition original = BlueprintArenaLoader.LoadArena(arenaName);
            string tempDir = Path.Combine(Path.GetTempPath(), "ValheimTTT_ArenaExportTest_" + Guid.NewGuid().ToString("N"));

            try
            {
                (string blueprintPath, string entitiesPath) = BlueprintArenaLoader.SaveArenaToConfigDir(original, tempDir);

                Assert.True(File.Exists(blueprintPath), $"Expected blueprint file at {blueprintPath}");
                Assert.True(File.Exists(entitiesPath), $"Expected entities json file at {entitiesPath}");
                Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));

                string bpText = File.ReadAllText(blueprintPath);
                string entitiesText = File.ReadAllText(entitiesPath);

                Assert.Contains($"#Name:{arenaName}", bpText, StringComparison.Ordinal);
                Assert.Contains("#Creator:ValheimTTT", bpText, StringComparison.Ordinal);
                Assert.Contains("#Pieces", bpText, StringComparison.Ordinal);

                var reloaded = new ArenaDefinition { Name = arenaName };
                BlueprintArenaLoader.ParseBlueprint(bpText, reloaded);
                BlueprintArenaLoader.ParseEntitiesJson(entitiesText, reloaded);

                Assert.Equal(original.Pieces.Count, reloaded.Pieces.Count);
                Assert.Equal(original.PlayerSpawns.Count, reloaded.PlayerSpawns.Count);
                Assert.Equal(original.WeaponSpawns.Count, reloaded.WeaponSpawns.Count);
                Assert.Equal(original.AmmoSpawns.Count, reloaded.AmmoSpawns.Count);
                Assert.Equal(original.Testers.Count, reloaded.Testers.Count);
                Assert.Equal(original.TraitorButtons.Count, reloaded.TraitorButtons.Count);

                for (int i = 0; i < original.TraitorButtons.Count; i++)
                {
                    Assert.Equal(original.TraitorButtons[i].Action, reloaded.TraitorButtons[i].Action);
                    Assert.Equal(original.TraitorButtons[i].TargetTag, reloaded.TraitorButtons[i].TargetTag);
                    Assert.Equal(original.TraitorButtons[i].Label, reloaded.TraitorButtons[i].Label);
                }

                List<string> errors = BlueprintArenaLoader.ValidateArenaDefinition(reloaded);
                Assert.True(errors.Count == 0,
                    $"Round-tripped {arenaName} failed ValidateArenaDefinition:\n" + string.Join("\n", errors));

                Assert.True(BlueprintArenaLoader.ArenaExists(arenaName, tempDir));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Fact]
        public void SerializeBlueprintAndEntitiesJson_PreservesPieceTransformsAndEntityTargetTags()
        {
            var custom = new ArenaDefinition { Name = "CustomSkyKeep" };
            custom.Pieces.Add(new BlueprintPieceDef
            {
                Prefab = "stone_floor_2x2",
                Category = "Build",
                PosX = 1.5f,
                PosY = 0f,
                PosZ = -2.25f,
                RotX = 0f,
                RotY = 0.7071f,
                RotZ = 0f,
                RotW = 0.7071f,
                AdditionalInfo = "trapdoor_1",
                ScaleX = 1f,
                ScaleY = 1f,
                ScaleZ = 1f
            });
            custom.PlayerSpawns.Add(new ArenaSpawnDef { X = 1.5f, Y = 0.2f, Z = -2.25f, Yaw = 90f });
            custom.WeaponSpawns.Add(new LootMarkerDef { X = 2f, Y = 0.2f, Z = -2f, Weight = 1.5f });
            custom.AmmoSpawns.Add(new LootMarkerDef { X = 1f, Y = 0.2f, Z = -2f, Weight = 0.75f });
            custom.Testers.Add(new TesterEntityDef { Id = "tester_main", X = 0f, Y = 0f, Z = 0f, Yaw = 180f, Radius = 2.4f, CooldownSeconds = 25f });
            custom.TraitorButtons.Add(new TraitorButtonDef
            {
                ButtonId = 1,
                Label = "Drop Floor",
                Action = TraitorButtonAction.TrapdoorDrop,
                PosX = 3f,
                PosY = 1.2f,
                PosZ = -1f,
                CooldownSeconds = 30f,
                ActivationRange = 4.0f,
                TargetTag = "trapdoor_1"
            });

            string bp = BlueprintArenaLoader.SerializeBlueprint(custom.Name, custom.Pieces);
            string json = BlueprintArenaLoader.SerializeEntitiesJson(custom);

            var parsed = new ArenaDefinition { Name = custom.Name };
            BlueprintArenaLoader.ParseBlueprint(bp, parsed);
            BlueprintArenaLoader.ParseEntitiesJson(json, parsed);

            Assert.Single(parsed.Pieces);
            Assert.Equal("stone_floor_2x2", parsed.Pieces[0].Prefab);
            Assert.Equal(1.5f, parsed.Pieces[0].PosX, precision: 3);
            Assert.Equal(-2.25f, parsed.Pieces[0].PosZ, precision: 3);
            Assert.Equal("trapdoor_1", parsed.Pieces[0].AdditionalInfo);

            Assert.Single(parsed.PlayerSpawns);
            Assert.Equal(90f, parsed.PlayerSpawns[0].Yaw, precision: 2);
            Assert.Single(parsed.WeaponSpawns);
            Assert.Equal(1.5f, parsed.WeaponSpawns[0].Weight, precision: 2);
            Assert.Single(parsed.AmmoSpawns);
            Assert.Equal(0.75f, parsed.AmmoSpawns[0].Weight, precision: 2);
            Assert.Single(parsed.Testers);
            Assert.Equal("tester_main", parsed.Testers[0].Id);
            Assert.Single(parsed.TraitorButtons);
            Assert.Equal("trapdoor_1", parsed.TraitorButtons[0].TargetTag);
            Assert.Equal(TraitorButtonAction.TrapdoorDrop, parsed.TraitorButtons[0].Action);
        }

        [Theory]
        [InlineData(false, 100L, 100L, false, true)]  // Listen-host local peer allowed
        [InlineData(false, 200L, 100L, false, false)] // Non-host client without adminList rejected
        [InlineData(false, 200L, 100L, true, true)]   // Non-host client in adminList allowed
        [InlineData(true, 100L, 100L, false, false)]  // Dedicated server rejects even serverPeerId if not in adminList
        [InlineData(true, 200L, 100L, true, true)]    // Dedicated server allows adminList peer
        [InlineData(true, 200L, 100L, false, false)]  // Dedicated server rejects non-admin client
        public void ArenaEditorController_EvaluateAdminPermission_EnforcesStrictAuth(
            bool isDedicated,
            long senderPeerId,
            long serverPeerId,
            bool inAdminList,
            bool expected)
        {
            Assert.Equal(expected, ArenaEditorController.EvaluateAdminPermission(isDedicated, senderPeerId, serverPeerId, inAdminList));
        }

        [Theory]
        [InlineData("tester_gate", true)]
        [InlineData("tester_lantern", true)]
        [InlineData("trapdoor_1", true)]
        [InlineData("bridge-east", true)]
        [InlineData("", false)]
        [InlineData("   ", false)]
        [InlineData("bad tag with spaces", false)]
        [InlineData("ttt_role_leak", false)]
        [InlineData("ttt_credits_tag", false)]
        public void ArenaEditorController_IsValidPublicTrapTag_AcceptsStructuralTagsAndRejectsSecrets(string rawTag, bool expected)
        {
            bool actual = ArenaEditorController.IsValidPublicTrapTag(rawTag, out _, out _);
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void ArenaEditorController_ApplyMarkAndRemoveNearestMarker_ModifiesExpectedMarkers()
        {
            var arena = new ArenaDefinition { Name = "Sandbox" };

            Assert.True(ArenaEditorController.ApplyMarkCommand(arena, "spawn", "", 2f, 0f, 3f, 45f, out _));
            Assert.True(ArenaEditorController.ApplyMarkCommand(arena, "weapon", "1.5", 10f, 0f, 10f, 0f, out _));
            Assert.True(ArenaEditorController.ApplyMarkCommand(arena, "ammo", "0.8", 12f, 0f, 12f, 0f, out _));
            Assert.True(ArenaEditorController.ApplyMarkCommand(arena, "tester", "", 20f, 0f, 20f, 90f, out _));
            Assert.True(ArenaEditorController.ApplyMarkCommand(arena, "button", "TrapdoorDrop trapdoor_1", 30f, 1f, 30f, 0f, out _));

            Assert.Single(arena.PlayerSpawns);
            Assert.Single(arena.WeaponSpawns);
            Assert.Single(arena.AmmoSpawns);
            Assert.Single(arena.Testers);
            Assert.Single(arena.TraitorButtons);

            // Remove nearest to (2.5, 0, 3.0) -> removes the spawn, leaving weapon/ammo/tester/button intact
            Assert.True(ArenaEditorController.RemoveNearestMarker(arena, 2.5f, 0f, 3.0f, 4.5f, out _));
            Assert.Empty(arena.PlayerSpawns);
            Assert.Single(arena.WeaponSpawns);

            // Far away from all remaining markers -> returns false
            Assert.False(ArenaEditorController.RemoveNearestMarker(arena, -100f, 0f, -100f, 4.5f, out _));
            Assert.Single(arena.WeaponSpawns);
        }
    }
}
