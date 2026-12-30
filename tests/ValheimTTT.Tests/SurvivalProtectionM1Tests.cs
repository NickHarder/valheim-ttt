using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ValheimTTT.Arena;
using ValheimTTT.Death;
using ValheimTTT.Spectator;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class SurvivalProtectionM1Tests
    {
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

        private static (AssemblyDefinition ModAssembly, AssemblyDefinition ValheimAssembly) LoadModAndValheim()
        {
            string repoRoot = FindRepoRoot();
            string modDll = LocateValheimTttDll(repoRoot);
            string managedDir = LocateManagedDir(repoRoot);

            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(managedDir);
            resolver.AddSearchDirectory(Path.GetDirectoryName(modDll)!);

            var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };
            AssemblyDefinition modAsm = AssemblyDefinition.ReadAssembly(modDll, readerParams);
            AssemblyDefinition valheimAsm = AssemblyDefinition.ReadAssembly(
                Path.Combine(managedDir, "assembly_valheim.dll"),
                readerParams);

            return (modAsm, valheimAsm);
        }

        private static IEnumerable<TypeDefinition> EnumerateAllTypes(IEnumerable<TypeDefinition> roots)
        {
            foreach (TypeDefinition t in roots)
            {
                yield return t;
                if (t.HasNestedTypes)
                {
                    foreach (TypeDefinition nested in EnumerateAllTypes(t.NestedTypes))
                    {
                        yield return nested;
                    }
                }
            }
        }

        private static bool HasHarmonyPatchTarget(
            AssemblyDefinition modAsm,
            string targetTypeFullName,
            string targetMethodName,
            params string[] expectedArgTypeFullNames)
        {
            foreach (TypeDefinition type in EnumerateAllTypes(modAsm.MainModule.Types))
            {
                if (MatchesHarmonyAttributes(type.CustomAttributes, targetTypeFullName, targetMethodName, expectedArgTypeFullNames))
                {
                    return true;
                }

                foreach (MethodDefinition method in type.Methods)
                {
                    if (MatchesHarmonyAttributes(method.CustomAttributes, targetTypeFullName, targetMethodName, expectedArgTypeFullNames))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool MatchesHarmonyAttributes(
            Mono.Collections.Generic.Collection<CustomAttribute> attrs,
            string targetTypeFullName,
            string targetMethodName,
            string[] expectedArgTypeFullNames)
        {
            foreach (CustomAttribute attr in attrs)
            {
                if (attr.AttributeType.FullName != "HarmonyLib.HarmonyPatch")
                {
                    continue;
                }

                string? declaringType = null;
                string? methodName = null;
                string[]? argTypes = null;

                foreach (CustomAttributeArgument arg in attr.ConstructorArguments)
                {
                    if (arg.Value is TypeReference tr)
                    {
                        declaringType = tr.FullName;
                    }
                    else if (arg.Value is string s)
                    {
                        methodName = s;
                    }
                    else if (arg.Value is CustomAttributeArgument[] arr)
                    {
                        argTypes = arr
                            .Select(e => e.Value is TypeReference et ? et.FullName : e.Value?.ToString() ?? string.Empty)
                            .ToArray();
                    }
                }

                if (!string.Equals(declaringType, targetTypeFullName, StringComparison.Ordinal) ||
                    !string.Equals(methodName, targetMethodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (expectedArgTypeFullNames.Length == 0)
                {
                    if (argTypes == null || argTypes.Length == 0)
                    {
                        return true;
                    }
                }
                else if (argTypes != null &&
                         argTypes.Length == expectedArgTypeFullNames.Length &&
                         argTypes.SequenceEqual(expectedArgTypeFullNames, StringComparer.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static MethodDefinition? ResolveValheimMethod(
            AssemblyDefinition valheimAsm,
            string typeFullName,
            string methodName,
            params string[] argTypeFullNames)
        {
            TypeDefinition? type = valheimAsm.MainModule.GetType(typeFullName);
            if (type == null)
            {
                return null;
            }

            return type.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, methodName, StringComparison.Ordinal) &&
                m.Parameters.Count == argTypeFullNames.Length &&
                m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(argTypeFullNames, StringComparer.Ordinal));
        }

        [Fact]
        public void M1HarmonyPatches_ResolveCleanlyAgainstValheim10Assembly()
        {
            var (modAsm, valheimAsm) = LoadModAndValheim();

            // 1. RandEventSystem.UpdateRandomEvent(float dt)
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "RandEventSystem", "UpdateRandomEvent", "System.Single"));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "RandEventSystem", "UpdateRandomEvent", "System.Single"),
                "Expected [HarmonyPatch(typeof(RandEventSystem), nameof(RandEventSystem.UpdateRandomEvent), new[] { typeof(float) })].");

            // 2. Minimap.AddPin 7-arg Valheim 1.0 signature
            string[] addPinArgs =
            {
                "UnityEngine.Vector3",
                "Minimap/PinType",
                "System.String",
                "System.Boolean",
                "System.Boolean",
                "System.Int64",
                "Splatform.PlatformUserID"
            };
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Minimap", "AddPin", addPinArgs));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "Minimap", "AddPin", addPinArgs),
                "Expected [HarmonyPatch] targeting exact 7-arg Valheim 1.0 Minimap.AddPin signature.");

            // 3. PlayerProfile.SetDeathPoint(Vector3)
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "PlayerProfile", "SetDeathPoint", "UnityEngine.Vector3"));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "PlayerProfile", "SetDeathPoint", "UnityEngine.Vector3"),
                "Expected [HarmonyPatch] targeting PlayerProfile.SetDeathPoint(Vector3).");

            // 4. Skills.OnDeath() and Skills.Clear()
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Skills", "OnDeath"));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "Skills", "OnDeath"),
                "Expected [HarmonyPatch] targeting Skills.OnDeath().");

            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Skills", "Clear"));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "Skills", "Clear"),
                "Expected [HarmonyPatch] targeting Skills.Clear().");

            // 5. Player.CreateTombStone()
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Player", "CreateTombStone"));
            Assert.True(
                HasHarmonyPatchTarget(modAsm, "Player", "CreateTombStone"),
                "Expected [HarmonyPatch] targeting Player.CreateTombStone().");

            // 6. Tamed pet protection on Character.Damage(HitData) & Character.RPC_Damage(long, HitData)
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Character", "Damage", "HitData"));
            Assert.NotNull(ResolveValheimMethod(valheimAsm, "Character", "RPC_Damage", "System.Int64", "HitData"));
            Assert.True(HasHarmonyPatchTarget(modAsm, "Character", "Damage", "HitData"));
            Assert.True(HasHarmonyPatchTarget(modAsm, "Character", "RPC_Damage", "System.Int64", "HitData"));

            // Verify GroundedWorldProtectionPatches actually invokes Character::IsTamed() and inspects Vagon/TombStone/Ship
            TypeDefinition? worldProt = modAsm.MainModule.GetType("ValheimTTT.Arena.GroundedWorldProtectionPatches");
            Assert.NotNull(worldProt);

            var calledMethods = worldProt!.Methods
                .Where(m => m.HasBody)
                .SelectMany(m => m.Body.Instructions)
                .Select(i => i.Operand)
                .OfType<MethodReference>()
                .ToList();

            Assert.Contains(calledMethods, mr => mr.DeclaringType.Name == "Character" && mr.Name == "IsTamed");
            Assert.Contains(calledMethods, mr => mr.FullName.Contains("Vagon", StringComparison.Ordinal));
            Assert.Contains(calledMethods, mr => mr.FullName.Contains("TombStone", StringComparison.Ordinal));
            Assert.Contains(calledMethods, mr => mr.FullName.Contains("Ship", StringComparison.Ordinal));

            // Verify HoldingRoomManager clears weather debuffs quietly via SEMan::RemoveStatusEffect(Int32, Boolean)
            TypeDefinition? holdingRoom = modAsm.MainModule.GetType("ValheimTTT.Spectator.HoldingRoomManager");
            Assert.NotNull(holdingRoom);
            MethodDefinition? clearWeather = holdingRoom!.Methods.FirstOrDefault(m => m.Name == "ClearSurvivalWeatherDebuffs");
            Assert.NotNull(clearWeather);
            Assert.True(clearWeather!.HasBody);
            Assert.Contains(
                clearWeather.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>(),
                mr => mr.DeclaringType.Name == "SEMan" &&
                      mr.Name == "RemoveStatusEffect" &&
                      mr.Parameters.Count == 2 &&
                      mr.Parameters[0].ParameterType.FullName == "System.Int32" &&
                      mr.Parameters[1].ParameterType.FullName == "System.Boolean");
        }

        [Fact]
        public void SurvivalCharacterBackupStore_PersistsFoodsEitrAndStatusEffectsAcrossDiskRoundTrip()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), $"ValheimTTT_M1BackupTest_{Guid.NewGuid():N}");
            try
            {
                byte[] fakePkg = { 1, 2, 3, 42, 99, 255 };
                var original = new SurvivalCharacterBackup
                {
                    SchemaVersion = 1,
                    PlayerId = 987654321L,
                    PlayerName = "Sigrid_Mistwalker",
                    CharacterZPackageBase64 = Convert.ToBase64String(fakePkg),
                    PosX = -1240.5f,
                    PosY = 38.25f,
                    PosZ = 910.75f,
                    RotX = 0f,
                    RotY = 0.70710677f,
                    RotZ = 0f,
                    RotW = 0.70710677f,
                    Health = 185.5f,
                    Stamina = 142.25f,
                    Eitr = 94.5f,
                    MaxEitr = 135.0f,
                    Foods = new List<SurvivalFoodSnapshot>
                    {
                        new SurvivalFoodSnapshot
                        {
                            PrefabName = "MisthareSupreme",
                            RemainingTime = 1420.5f,
                            Health = 85f,
                            Stamina = 28f,
                            Eitr = 0f
                        },
                        new SurvivalFoodSnapshot
                        {
                            PrefabName = "SeekerAspic",
                            RemainingTime = 1105.25f,
                            Health = 28f,
                            Stamina = 14f,
                            Eitr = 85f
                        },
                        new SurvivalFoodSnapshot
                        {
                            PrefabName = "YggdrasilPorridge",
                            RemainingTime = 980.0f,
                            Health = 27f,
                            Stamina = 13f,
                            Eitr = 80f
                        }
                    },
                    StatusEffects = new List<SurvivalStatusEffectSnapshot>
                    {
                        new SurvivalStatusEffectSnapshot
                        {
                            Name = "Rested",
                            NameHash = 123456,
                            ElapsedTime = 120.5f,
                            Ttl = 1200f
                        },
                        new SurvivalStatusEffectSnapshot
                        {
                            Name = "Wet",
                            NameHash = 654321,
                            ElapsedTime = 15.0f,
                            Ttl = 120f
                        }
                    }
                };

                Assert.True(SurvivalCharacterBackupStore.SaveToDisk(original, tempRoot));
                Assert.True(SurvivalCharacterBackupStore.TryLoadFromDisk(
                    original.PlayerId,
                    original.PlayerName,
                    out SurvivalCharacterBackup? loaded,
                    tempRoot));
                Assert.NotNull(loaded);

                Assert.Equal(original.PlayerId, loaded!.PlayerId);
                Assert.Equal(original.PlayerName, loaded.PlayerName);
                Assert.Equal(fakePkg, Convert.FromBase64String(loaded.CharacterZPackageBase64));
                Assert.Equal(original.PosX, loaded.PosX, precision: 3);
                Assert.Equal(original.PosY, loaded.PosY, precision: 3);
                Assert.Equal(original.PosZ, loaded.PosZ, precision: 3);
                Assert.Equal(original.Health, loaded.Health, precision: 3);
                Assert.Equal(original.Stamina, loaded.Stamina, precision: 3);
                Assert.Equal(original.Eitr, loaded.Eitr, precision: 3);
                Assert.Equal(original.MaxEitr, loaded.MaxEitr, precision: 3);

                Assert.Equal(3, loaded.Foods.Count);
                Assert.Equal("MisthareSupreme", loaded.Foods[0].PrefabName);
                Assert.Equal(1420.5f, loaded.Foods[0].RemainingTime, precision: 2);
                Assert.Equal(85f, loaded.Foods[0].Health, precision: 2);
                Assert.Equal(28f, loaded.Foods[0].Stamina, precision: 2);
                Assert.Equal(0f, loaded.Foods[0].Eitr, precision: 2);

                Assert.Equal("SeekerAspic", loaded.Foods[1].PrefabName);
                Assert.Equal(85f, loaded.Foods[1].Eitr, precision: 2);

                Assert.Equal("YggdrasilPorridge", loaded.Foods[2].PrefabName);
                Assert.Equal(80f, loaded.Foods[2].Eitr, precision: 2);

                Assert.Equal(2, loaded.StatusEffects.Count);
                Assert.Equal("Rested", loaded.StatusEffects[0].Name);
                Assert.Equal(123456, loaded.StatusEffects[0].NameHash);
                Assert.Equal(120.5f, loaded.StatusEffects[0].ElapsedTime, precision: 2);
                Assert.Equal(1200f, loaded.StatusEffects[0].Ttl, precision: 2);

                Assert.True(SurvivalCharacterBackupStore.DeleteFromDisk(original.PlayerId, original.PlayerName, tempRoot));
                Assert.False(SurvivalCharacterBackupStore.TryLoadFromDisk(original.PlayerId, original.PlayerName, out _, tempRoot));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, recursive: true);
                    }
                }
                catch
                {
                    // Ignore cleanup errors on temp folder.
                }
            }
        }

        [Fact]
        public void WeatherDebuffList_AndRaidTamedVehicleDeathPinPredicates_EnforceSurvivalShieldRules()
        {
            // Weather debuffs cleared on round prep spawn
            Assert.Contains("Wet", HoldingRoomManager.SurvivalWeatherDebuffNames);
            Assert.Contains("Cold", HoldingRoomManager.SurvivalWeatherDebuffNames);
            Assert.Contains("Freezing", HoldingRoomManager.SurvivalWeatherDebuffNames);

            // Vanilla raid suppression: server + active TTT only
            Assert.True(GroundedWorldProtectionPatches.ShouldSuppressRandomEvents(isTttSessionActive: true, isServer: true));
            Assert.False(GroundedWorldProtectionPatches.ShouldSuppressRandomEvents(isTttSessionActive: true, isServer: false));
            Assert.False(GroundedWorldProtectionPatches.ShouldSuppressRandomEvents(isTttSessionActive: false, isServer: true));

            // Tamed pet immunity (Boars, Wolves, Lox, Hens, Asksvin)
            Assert.True(GroundedWorldProtectionPatches.ShouldProtectTamedAnimalCore(isTttSessionActive: true, isPlayer: false, isTamed: true));
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectTamedAnimalCore(isTttSessionActive: true, isPlayer: false, isTamed: false));
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectTamedAnimalCore(isTttSessionActive: true, isPlayer: true, isTamed: true));
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectTamedAnimalCore(isTttSessionActive: false, isPlayer: false, isTamed: true));

            // Untagged Vagon, TombStone, and non-arena Ship immunity during TTT
            Assert.True(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true, hasVagon: true, hasTombStone: false, hasShip: false, isTaggedArenaPiece: false, isTaggedRoundDynamic: false));
            Assert.True(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true, hasVagon: false, hasTombStone: true, hasShip: false, isTaggedArenaPiece: false, isTaggedRoundDynamic: false));
            Assert.True(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true, hasVagon: false, hasTombStone: false, hasShip: true, isTaggedArenaPiece: false, isTaggedRoundDynamic: false));

            // Arena-tagged Ship or round-dynamic objects are not classified as survival vehicles
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true, hasVagon: false, hasTombStone: false, hasShip: true, isTaggedArenaPiece: true, isTaggedRoundDynamic: false));
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: true, hasVagon: true, hasTombStone: false, hasShip: false, isTaggedArenaPiece: false, isTaggedRoundDynamic: true));

            // Inactive TTT session leaves survival objects untouched
            Assert.False(GroundedWorldProtectionPatches.ShouldProtectSurvivalVehicleOrTombStoneCore(
                isTttSessionActive: false, hasVagon: true, hasTombStone: true, hasShip: true, isTaggedArenaPiece: false, isTaggedRoundDynamic: false));

            // Death pin shield predicate
            Assert.True(SilentDeathPatches.ShouldBlockDeathPin(shieldActive: true, isDeathPinType: true));
            Assert.False(SilentDeathPatches.ShouldBlockDeathPin(shieldActive: true, isDeathPinType: false));
            Assert.False(SilentDeathPatches.ShouldBlockDeathPin(shieldActive: false, isDeathPinType: true));
        }
    }
}
