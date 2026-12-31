using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace ValheimTTT.Tests
{
    public sealed class HookCheckTests
    {
        private static readonly string[] TargetValheimAssemblyNames =
        {
            "assembly_valheim",
            "assembly_utils",
            "assembly_guiutils",
            "assembly_lux",
            "gui_framework",
            "Splatform",
            "Unity.TextMeshPro",
            "com.rlabrecque.steamworks.net"
        };

        private static readonly HashSet<string> HarmonyConventionHandlerNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Prefix",
            "Postfix",
            "Transpiler",
            "Finalizer",
            "Prepare",
            "TargetMethod",
            "TargetMethods"
        };

        // Strict allowlist of public-plane ZDO.Set(string, ...) keys permitted to be written.
        private static readonly HashSet<string> AllowedCustomZdoSetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ttt_corpse_uid",
            "ttt_id",
            "ttt_id_name",
            "ttt_id_role",
            "ttt_id_cause",
            "ttt_arena_piece",
            "ttt_round_dyn",
            "ttt_trap_tag",
            "state"
        };

        // Forbidden secret literal keys live strictly in this test assembly so src/ValheimTTT/ has zero occurrences.
        private static readonly string[] ForbiddenZdoSecretKeys =
        {
            "ttt_role",
            "ttt_credits",
            "ttt_traitors",
            "ttt_killer",
            "ttt_button",
            "ttt_dna",
            "ttt_mine",
            "ttt_disguise",
            "ttt_rigged",
            "ttt_c4",
            "ttt_decoy"
        };

        private static string FindRepoRoot()
        {
            var candidates = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in candidates)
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

            foreach (var cfg in configs)
            {
                string path = Path.Combine(repoRoot, "src", "ValheimTTT", "bin", cfg, "net48", "ValheimTTT.dll");
                if (File.Exists(path))
                {
                    return path;
                }
            }

            throw new FileNotFoundException(
                $"Could not locate compiled net48 ValheimTTT.dll under src/ValheimTTT/bin/{{Release,Debug}}/net48/.");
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

            foreach (var candidate in candidates)
            {
                string full = Path.GetFullPath(candidate);
                if (File.Exists(Path.Combine(full, "assembly_valheim.dll")))
                {
                    return full;
                }
            }

            throw new DirectoryNotFoundException(
                "Could not locate Valheim 1.0 Managed DLLs (assembly_valheim.dll). Set MANAGED_DIR or populate .valheim-server/valheim_server_Data/Managed.");
        }

        private static (AssemblyDefinition ModAssembly, Dictionary<string, AssemblyDefinition> ValheimAssemblies) LoadAssemblies()
        {
            string repoRoot = FindRepoRoot();
            string modDllPath = LocateValheimTttDll(repoRoot);
            string managedDir = LocateManagedDir(repoRoot);

            var resolver = new DefaultAssemblyResolver();
            resolver.AddSearchDirectory(managedDir);
            resolver.AddSearchDirectory(Path.GetDirectoryName(modDllPath)!);

            var readerParams = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };
            var modAssembly = AssemblyDefinition.ReadAssembly(modDllPath, readerParams);

            var valheimAssemblies = new Dictionary<string, AssemblyDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var asmName in TargetValheimAssemblyNames)
            {
                string dllPath = Path.Combine(managedDir, asmName + ".dll");
                if (File.Exists(dllPath))
                {
                    valheimAssemblies[asmName] = AssemblyDefinition.ReadAssembly(dllPath, readerParams);
                }
            }

            foreach (string dllPath in Directory.GetFiles(managedDir, "UnityEngine*.dll", SearchOption.TopDirectoryOnly))
            {
                string asmName = Path.GetFileNameWithoutExtension(dllPath);
                if (!valheimAssemblies.ContainsKey(asmName))
                {
                    valheimAssemblies[asmName] = AssemblyDefinition.ReadAssembly(dllPath, readerParams);
                }
            }

            Assert.True(valheimAssemblies.ContainsKey("assembly_valheim"), "assembly_valheim.dll must be loaded.");
            return (modAssembly, valheimAssemblies);
        }

        [Fact]
        public void AllHarmonyPatches_ResolveAgainstValheim10ManagedAssemblies()
        {
            var (modAssembly, valheimAssemblies) = LoadAssemblies();
            var errors = new List<string>();
            int verifiedPatches = 0;

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                var classPatches = ExtractHarmonyPatchInfos(type);
                bool hasTargetMethodProvider = type.Methods.Any(m =>
                    HasCustomAttribute(m, "HarmonyLib.HarmonyTargetMethod") ||
                    HasCustomAttribute(m, "HarmonyLib.HarmonyTargetMethods") ||
                    (classPatches.Count > 0 &&
                     (string.Equals(m.Name, "TargetMethod", StringComparison.Ordinal) ||
                      string.Equals(m.Name, "TargetMethods", StringComparison.Ordinal))));

                int classHandlerCount = 0;

                foreach (var method in type.Methods)
                {
                    var methodPatches = ExtractHarmonyPatchInfos(method);
                    bool hasExplicitHandlerAttr =
                        HasCustomAttribute(method, "HarmonyLib.HarmonyPrefix") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyPostfix") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyTranspiler") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyFinalizer") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyReversePatch") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyPrepare") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyTargetMethod") ||
                        HasCustomAttribute(method, "HarmonyLib.HarmonyTargetMethods");

                    bool isConventionHandler =
                        classPatches.Count > 0 &&
                        HarmonyConventionHandlerNames.Contains(method.Name);

                    bool isPatchHandler =
                        hasExplicitHandlerAttr ||
                        isConventionHandler ||
                        methodPatches.Count > 0;

                    if (!isPatchHandler)
                    {
                        continue;
                    }

                    classHandlerCount++;

                    if (hasTargetMethodProvider && methodPatches.Count == 0 && classPatches.All(p => string.IsNullOrEmpty(p.MethodName) && p.MethodType == null))
                    {
                        // Target method is dynamically supplied via [HarmonyTargetMethod] / [HarmonyTargetMethods] (or convention method).
                        foreach (var cp in classPatches)
                        {
                            if (!string.IsNullOrEmpty(cp.DeclaringTypeFullName) &&
                                ResolveValheimType(cp.DeclaringTypeFullName!, valheimAssemblies) == null)
                            {
                                errors.Add($"{type.FullName}.{method.Name}: Target type '{cp.DeclaringTypeFullName}' not found in Valheim 1.0 assemblies.");
                            }
                        }
                        verifiedPatches++;
                        continue;
                    }

                    var effectivePatches = CombinePatchInfos(classPatches, methodPatches);
                    if (effectivePatches.Count == 0)
                    {
                        continue;
                    }

                    foreach (var patch in effectivePatches)
                    {
                        if (string.IsNullOrEmpty(patch.DeclaringTypeFullName))
                        {
                            errors.Add($"{type.FullName}.{method.Name}: [HarmonyPatch] missing target declaring type.");
                            continue;
                        }

                        var targetType = ResolveValheimType(patch.DeclaringTypeFullName!, valheimAssemblies);
                        if (targetType == null)
                        {
                            errors.Add($"{type.FullName}.{method.Name}: Target type '{patch.DeclaringTypeFullName}' not found in Valheim 1.0 assemblies.");
                            continue;
                        }

                        string? expectedMethodName = patch.MethodType switch
                        {
                            1 => patch.MethodName != null ? "get_" + patch.MethodName : null,
                            2 => patch.MethodName != null ? "set_" + patch.MethodName : null,
                            3 => ".ctor",
                            4 => ".cctor",
                            _ => patch.MethodName
                        };

                        if (string.IsNullOrEmpty(expectedMethodName))
                        {
                            errors.Add($"{type.FullName}.{method.Name}: [HarmonyPatch] on '{targetType.FullName}' is missing target method name.");
                            continue;
                        }

                        var matched = FindMatchingMethods(targetType, expectedMethodName!, patch.ArgumentTypes, patch.ArgumentVariations);
                        if (matched.Count == 0)
                        {
                            string sig = patch.ArgumentTypes == null
                                ? "(any overload)"
                                : $"({string.Join(", ", patch.ArgumentTypes)})";
                            errors.Add($"{type.FullName}.{method.Name}: Method '{targetType.FullName}::{expectedMethodName}{sig}' not found in Valheim 1.0.");
                        }
                        else if (matched.Count > 1 && patch.ArgumentTypes == null)
                        {
                            string overloads = string.Join("; ", matched.Select(m =>
                                $"{m.DeclaringType.FullName}::{m.Name}({string.Join(", ", m.Parameters.Select(p => NormalizeCecilTypeName(p.ParameterType)))})"));
                            errors.Add($"{type.FullName}.{method.Name}: Ambiguous [HarmonyPatch] on '{targetType.FullName}::{expectedMethodName}' matched {matched.Count} overloads without explicit Type[] ArgumentTypes disambiguation: [{overloads}].");
                        }
                        else
                        {
                            verifiedPatches++;
                        }
                    }
                }

                if (classPatches.Count > 0 && classHandlerCount == 0)
                {
                    errors.Add($"{type.FullName}: Type carries [HarmonyPatch] but defines zero Harmony patch handlers.");
                }
            }

            Assert.True(verifiedPatches > 0, "Expected at least one [HarmonyPatch] in ValheimTTT.dll.");
            Assert.True(errors.Count == 0, "Unresolved Harmony patches:\n" + string.Join("\n", errors));
        }

        [Fact]
        public void AllValheimCilMemberReferences_ResolveCleanly()
        {
            var (modAssembly, valheimAssemblies) = LoadAssemblies();
            var unresolved = new List<string>();

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                if (type.BaseType != null)
                {
                    ValidateTypeReference(type.BaseType, type.FullName + " (BaseType)", valheimAssemblies, unresolved);
                }

                foreach (var iface in type.Interfaces)
                {
                    ValidateTypeReference(iface.InterfaceType, type.FullName + " (Interface)", valheimAssemblies, unresolved);
                }

                foreach (var field in type.Fields)
                {
                    ValidateTypeReference(field.FieldType, $"{type.FullName}.{field.Name}", valheimAssemblies, unresolved);
                }

                foreach (var method in type.Methods)
                {
                    string context = $"{type.FullName}::{method.Name}";
                    ValidateTypeReference(method.ReturnType, context + " (ReturnType)", valheimAssemblies, unresolved);

                    foreach (var param in method.Parameters)
                    {
                        ValidateTypeReference(param.ParameterType, $"{context} (Param {param.Name})", valheimAssemblies, unresolved);
                    }

                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (var variable in method.Body.Variables)
                    {
                        ValidateTypeReference(variable.VariableType, context + " (LocalVar)", valheimAssemblies, unresolved);
                    }

                    foreach (var handler in method.Body.ExceptionHandlers)
                    {
                        if (handler.CatchType != null)
                        {
                            ValidateTypeReference(handler.CatchType, context + " (CatchType)", valheimAssemblies, unresolved);
                        }
                    }

                    foreach (var instr in method.Body.Instructions)
                    {
                        switch (instr.Operand)
                        {
                            case TypeReference tr:
                                ValidateTypeReference(tr, context, valheimAssemblies, unresolved);
                                break;
                            case FieldReference fr:
                                ValidateFieldReference(fr, context, valheimAssemblies, unresolved);
                                break;
                            case MethodReference mr:
                                ValidateMethodReference(mr, context, valheimAssemblies, unresolved);
                                break;
                        }
                    }
                }
            }

            Assert.True(unresolved.Count == 0, "Unresolved Valheim 1.0 CIL references:\n" + string.Join("\n", unresolved.Distinct()));
        }

        [Fact]
        public void ZeroLeakStaticIlAudit_NoForbiddenSecretKeysInValheimTtt()
        {
            var (modAssembly, _) = LoadAssemblies();
            var violations = new List<string>();

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    bool callsZdoSet = method.Body.Instructions.Any(i =>
                        i.Operand is MethodReference mr &&
                        mr.DeclaringType.Name == "ZDO" &&
                        mr.Name.StartsWith("Set", StringComparison.Ordinal));

                    foreach (var instr in method.Body.Instructions)
                    {
                        if (instr.OpCode == OpCodes.Ldstr && instr.Operand is string literal)
                        {
                            foreach (var secretKey in ForbiddenZdoSecretKeys)
                            {
                                if (string.Equals(literal, secretKey, StringComparison.Ordinal) ||
                                    (callsZdoSet && literal.Contains(secretKey, StringComparison.OrdinalIgnoreCase)))
                                {
                                    violations.Add($"{type.FullName}::{method.Name} contains forbidden key literal '{literal}' (callsZdoSet={callsZdoSet}).");
                                }
                            }
                        }
                    }
                }
            }

            Assert.True(violations.Count == 0, "Zero-Leak ZDO violations detected:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void ConcentusIsMergedAndInternalized_ByIlRepack()
        {
            var (modAssembly, _) = LoadAssemblies();

            bool hasExternalConcentusRef = modAssembly.MainModule.AssemblyReferences
                .Any(r => string.Equals(r.Name, "Concentus", StringComparison.OrdinalIgnoreCase));
            Assert.False(hasExternalConcentusRef, "ValheimTTT.dll must not retain an external AssemblyReference to Concentus after ILRepack.");

            var opusEncoder = modAssembly.MainModule.Types
                .FirstOrDefault(t => t.FullName == "Concentus.Structs.OpusEncoder");
            Assert.NotNull(opusEncoder);
            Assert.False(opusEncoder!.IsPublic, "Merged Concentus types should be internalized by ILRepack.");
        }

        [Fact]
        public void ZeroLeakStaticIlAudit_AllCustomZdoSetKeysAreAllowlisted()
        {
            var (modAssembly, _) = LoadAssemblies();
            var violations = new List<string>();
            int methodsCallingZdoSet = 0;
            int verifiedZdoStringSetCalls = 0;

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    bool callsZdoSet = method.Body.Instructions.Any(i =>
                        i.Operand is MethodReference mr &&
                        mr.DeclaringType.Name == "ZDO" &&
                        mr.Name.StartsWith("Set", StringComparison.Ordinal));

                    if (!callsZdoSet)
                    {
                        continue;
                    }

                    methodsCallingZdoSet++;

                    // 1. Inspect every ZDO.Set(string, ...) call site's exact string key argument on the evaluation stack.
                    foreach (var (callInstr, keyLiteral) in ResolveZdoStringSetCallKeys(method))
                    {
                        verifiedZdoStringSetCalls++;
                        if (keyLiteral == null)
                        {
                            violations.Add($"{type.FullName}::{method.Name} (IL_{callInstr.Offset:X4}) calls ZDO.Set(string, ...) with a non-literal key.");
                        }
                        else if (!AllowedCustomZdoSetKeys.Contains(keyLiteral))
                        {
                            violations.Add($"{type.FullName}::{method.Name} (IL_{callInstr.Offset:X4}) calls ZDO.Set(\"{keyLiteral}\", ...) which is not allowlisted.");
                        }
                    }

                    // 2. Also scan all lowercase "ttt_*" string literals (Ordinal) in methods calling ZDO.Set*
                    //    so prefab names like "TTT_Corpse" passed to GetPrefab/GetStableHashCode are never false positives.
                    var instructions = method.Body.Instructions;
                    for (int idx = 0; idx < instructions.Count; idx++)
                    {
                        var instr = instructions[idx];
                        if (instr.OpCode != OpCodes.Ldstr || !(instr.Operand is string literal))
                        {
                            continue;
                        }

                        if (!literal.StartsWith("ttt_", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (idx + 1 < instructions.Count &&
                            instructions[idx + 1].Operand is MethodReference nextMethod &&
                            (string.Equals(nextMethod.Name, "GetPrefab", StringComparison.Ordinal) ||
                             string.Equals(nextMethod.Name, "GetStableHashCode", StringComparison.Ordinal)))
                        {
                            continue;
                        }

                        if (!AllowedCustomZdoSetKeys.Contains(literal))
                        {
                            violations.Add($"{type.FullName}::{method.Name} references non-allowlisted ttt_* literal '{literal}' in a method calling ZDO.Set*.");
                        }
                    }
                }
            }

            Assert.True(methodsCallingZdoSet > 0, "Expected at least one method calling ZDO.Set* in ValheimTTT.dll.");
            Assert.True(verifiedZdoStringSetCalls > 0, "Expected at least one ZDO.Set(string, ...) call in ValheimTTT.dll.");
            Assert.True(violations.Count == 0, "Non-allowlisted ZDO.Set* keys detected:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void AllClientRpcHandlers_EnforceGetServerPeerIdGuard()
        {
            var (modAssembly, _) = LoadAssemblies();
            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimTTT.Network.UnicastRpcBus");
            Assert.NotNull(rpcBus);

            // Ensure IsFromServer helper itself invokes ZRoutedRpc::GetServerPeerID before accepting it as a guard.
            MethodDefinition? isFromServerMethod = rpcBus!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "IsFromServer", StringComparison.Ordinal));
            bool isFromServerValid = isFromServerMethod != null && MethodInvokesGetServerPeerId(isFromServerMethod);

            var clientHandlers = new HashSet<MethodDefinition>();
            foreach (var method in rpcBus.Methods)
            {
                if (!method.IsPrivate && !method.IsAssembly)
                {
                    continue;
                }

                bool isClientHandleMethod =
                    method.Name.StartsWith("Handle", StringComparison.Ordinal) &&
                    !method.Name.StartsWith("HandleServer", StringComparison.Ordinal);
                bool isRoundSummaryClient = string.Equals(
                    method.Name,
                    "OnRoundSummaryClientReceive",
                    StringComparison.Ordinal);

                if (isClientHandleMethod || isRoundSummaryClient)
                {
                    clientHandlers.Add(method);
                }
            }

            // Also include any non-server handler registered via ZRoutedRpc.Register in RegisterAll (e.g. TTT_BotSync, TTT_QuickCallout).
            MethodDefinition? registerAll = rpcBus.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "RegisterAll", StringComparison.Ordinal));
            if (registerAll != null && registerAll.HasBody)
            {
                foreach (var instr in registerAll.Body.Instructions)
                {
                    if (instr.OpCode == OpCodes.Ldftn && instr.Operand is MethodReference mr)
                    {
                        MethodDefinition? resolved = TryResolveIntraModuleMethod(mr, modAssembly.MainModule);
                        if (resolved != null &&
                            resolved.DeclaringType == rpcBus &&
                            !resolved.Name.StartsWith("HandleServer", StringComparison.Ordinal) &&
                            !string.Equals(resolved.Name, "OnRoundSummaryServerReceive", StringComparison.Ordinal))
                        {
                            clientHandlers.Add(resolved);
                        }
                    }
                }
            }

            var violations = new List<string>();
            int checkedHandlers = 0;
            bool checkedRoundSummaryClient = false;

            foreach (var method in clientHandlers)
            {
                checkedHandlers++;
                if (string.Equals(method.Name, "OnRoundSummaryClientReceive", StringComparison.Ordinal))
                {
                    checkedRoundSummaryClient = true;
                }

                bool callsGuard = MethodInvokesServerPeerAuthGuard(method, isFromServerValid);
                if (!callsGuard)
                {
                    foreach (var moveNext in FindStateMachineMoveNextMethods(rpcBus, method))
                    {
                        if (MethodInvokesServerPeerAuthGuard(moveNext, isFromServerValid))
                        {
                            callsGuard = true;
                            break;
                        }
                    }
                }

                if (!callsGuard)
                {
                    violations.Add($"{rpcBus.FullName}::{method.Name} does not invoke ZRoutedRpc::GetServerPeerID.");
                }
            }

            Assert.True(checkedHandlers >= 20, $"Expected at least 20 client RPC handlers on UnicastRpcBus, found {checkedHandlers}.");
            Assert.True(checkedRoundSummaryClient, "Expected OnRoundSummaryClientReceive to be audited on UnicastRpcBus.");
            Assert.True(violations.Count == 0, "Client RPC handlers missing GetServerPeerID server authentication guard:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void AllServerRpcHandlers_EnforceTryAuthenticateServerSender()
        {
            var (modAssembly, _) = LoadAssemblies();
            TypeDefinition? rpcBus = modAssembly.MainModule.GetType("ValheimTTT.Network.UnicastRpcBus");
            Assert.NotNull(rpcBus);

            MethodDefinition? authHelper = rpcBus!.Methods.FirstOrDefault(m =>
                string.Equals(m.Name, "TryAuthenticateServerSender", StringComparison.Ordinal));
            Assert.NotNull(authHelper);
            Assert.True(
                MethodInvokesMethod(authHelper!, "ZNet", "IsServer"),
                "UnicastRpcBus::TryAuthenticateServerSender must check ZNet::IsServer.");
            Assert.True(
                MethodInvokesMethod(authHelper!, "SteamIdResolver", "TryResolveFromPeerId"),
                "UnicastRpcBus::TryAuthenticateServerSender must resolve sender via SteamIdResolver::TryResolveFromPeerId.");

            var violations = new List<string>();
            int checkedHandlers = 0;

            foreach (var method in rpcBus.Methods)
            {
                if (!method.Name.StartsWith("HandleServer", StringComparison.Ordinal))
                {
                    continue;
                }

                checkedHandlers++;

                bool callsAuth = MethodInvokesMethod(method, "UnicastRpcBus", "TryAuthenticateServerSender");
                if (!callsAuth)
                {
                    foreach (var moveNext in FindStateMachineMoveNextMethods(rpcBus, method))
                    {
                        if (MethodInvokesMethod(moveNext, "UnicastRpcBus", "TryAuthenticateServerSender"))
                        {
                            callsAuth = true;
                            break;
                        }
                    }
                }

                if (!callsAuth)
                {
                    violations.Add($"{rpcBus.FullName}::{method.Name} does not invoke UnicastRpcBus::TryAuthenticateServerSender.");
                }
            }

            Assert.True(checkedHandlers >= 15, $"Expected at least 15 HandleServer* RPC handlers on UnicastRpcBus, found {checkedHandlers}.");
            Assert.True(violations.Count == 0, "Server RPC handlers missing TryAuthenticateServerSender guard:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void AllHoverableImplementations_DefineAllThreeValheim10Methods()
        {
            var (modAssembly, _) = LoadAssemblies();
            var violations = new List<string>();
            int hoverableTypesChecked = 0;

            string[] requiredMethods = { "GetHoverText", "GetHoverName", "GetHoverOffset" };

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                if (type.IsInterface || type.IsAbstract)
                {
                    continue;
                }

                if (!ImplementsInterface(type, "Hoverable"))
                {
                    continue;
                }

                hoverableTypesChecked++;

                foreach (string requiredName in requiredMethods)
                {
                    if (!HasParameterlessInterfaceMethod(type, requiredName, "Hoverable"))
                    {
                        violations.Add($"{type.FullName} implements Hoverable but is missing Valheim 1.0 method {requiredName}().");
                    }
                }
            }

            Assert.True(hoverableTypesChecked > 0, "Expected at least one Hoverable implementation in ValheimTTT.dll.");
            Assert.True(violations.Count == 0, "Valheim 1.0 Hoverable 3-method violations:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void AllZNetIsDedicatedCalls_EnforceGuiManagerIsHeadlessGuard()
        {
            var (modAssembly, _) = LoadAssemblies();
            var allMethods = EnumerateAllTypes(modAssembly.MainModule.Types)
                .SelectMany(t => t.Methods)
                .Where(m => m.HasBody)
                .ToList();

            var directHeadlessMethods = new HashSet<MethodDefinition>(
                allMethods.Where(m => MethodInvokesMethod(m, "GUIManager", "IsHeadless")));

            // Methods that directly call GUIManager::IsHeadless or call a ValheimTTT helper that does.
            var guardedMethods = new HashSet<MethodDefinition>(directHeadlessMethods);
            foreach (var m in allMethods)
            {
                if (guardedMethods.Contains(m))
                {
                    continue;
                }

                foreach (var instr in m.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        TryResolveIntraModuleMethod(mr, modAssembly.MainModule) is MethodDefinition target &&
                        directHeadlessMethods.Contains(target))
                    {
                        guardedMethods.Add(m);
                        break;
                    }
                }
            }

            // Build reverse caller map inside ValheimTTT.dll for isolated [NoInlining] bridge methods.
            var callersByCallee = new Dictionary<MethodDefinition, List<MethodDefinition>>();
            foreach (var caller in allMethods)
            {
                foreach (var instr in caller.Body.Instructions)
                {
                    if (instr.Operand is MethodReference mr &&
                        TryResolveIntraModuleMethod(mr, modAssembly.MainModule) is MethodDefinition callee)
                    {
                        if (!callersByCallee.TryGetValue(callee, out var list))
                        {
                            list = new List<MethodDefinition>();
                            callersByCallee[callee] = list;
                        }
                        list.Add(caller);
                    }
                }
            }

            var violations = new List<string>();
            foreach (var method in allMethods)
            {
                if (!MethodInvokesMethod(method, "ZNet", "IsDedicated"))
                {
                    continue;
                }

                if (guardedMethods.Contains(method))
                {
                    continue;
                }

                // Allow a private/internal NoInlining bridge method ONLY when every caller in ValheimTTT.dll
                // invokes GUIManager::IsHeadless (directly or via a direct headless helper).
                bool isAuditedBridge =
                    !method.IsPublic &&
                    callersByCallee.TryGetValue(method, out var callers) &&
                    callers.Count > 0 &&
                    callers.All(c => guardedMethods.Contains(c));

                if (!isAuditedBridge)
                {
                    violations.Add($"{method.DeclaringType.FullName}::{method.Name} calls ZNet::IsDedicated() without GUIManager::IsHeadless() guard.");
                }
            }

            Assert.True(
                violations.Count == 0,
                "Valheim 1.0.12 ZNet.IsDedicated() headless-guard violations detected:\n" + string.Join("\n", violations));
        }

        [Fact]
        public void TestAppDomain_LoadsZeroValheimGameAssembliesViaReflection()
        {
            string[] loadedGameAssemblies = AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(a => a.GetName().Name ?? string.Empty)
                .Where(name =>
                    name.StartsWith("assembly_", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "gui_framework", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, "Splatform", StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            Assert.True(
                loadedGameAssemblies.Length == 0,
                "Valheim game assemblies must never be loaded via System.Reflection in tests (use Mono.Cecil statically). Loaded: " +
                string.Join(", ", loadedGameAssemblies));
        }

        [Fact]
        public void VersionConsistency_MatchesAcrossCsprojConstantsManifestAndThunderstoreToml()
        {
            string repoRoot = FindRepoRoot();

            string csprojText = File.ReadAllText(Path.Combine(repoRoot, "src", "ValheimTTT", "ValheimTTT.csproj"));
            var csprojMatch = System.Text.RegularExpressions.Regex.Match(
                csprojText,
                @"<Version>\s*([^<\s]+)\s*</Version>",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            Assert.True(csprojMatch.Success, "Could not find <Version> in ValheimTTT.csproj.");
            string csprojVersion = csprojMatch.Groups[1].Value.Trim();

            string manifestText = File.ReadAllText(Path.Combine(repoRoot, "packaging", "manifest.json"));
            var manifestMatch = System.Text.RegularExpressions.Regex.Match(
                manifestText,
                @"""version_number""\s*:\s*""([^""]+)""",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            Assert.True(manifestMatch.Success, "Could not find version_number in packaging/manifest.json.");
            string manifestVersion = manifestMatch.Groups[1].Value.Trim();

            string tomlText = File.ReadAllText(Path.Combine(repoRoot, "packaging", "thunderstore.toml"));
            var tomlMatch = System.Text.RegularExpressions.Regex.Match(
                tomlText,
                @"(?:versionNumber|version_number)\s*=\s*""([^""]+)""",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            Assert.True(tomlMatch.Success, "Could not find versionNumber/version_number in packaging/thunderstore.toml.");
            string tomlVersion = tomlMatch.Groups[1].Value.Trim();

            string constantsVersion = ValheimTTT.Core.TttConstants.PluginVersion;

            Assert.Equal("3.6.0", constantsVersion);
            Assert.Equal(constantsVersion, csprojVersion);
            Assert.Equal(constantsVersion, manifestVersion);
            Assert.Equal(constantsVersion, tomlVersion);
        }

        [Fact]
        public void ZeroCreatePrimitiveAudit_NoGameObjectCreatePrimitiveInValheimTtt()
        {
            var (modAssembly, _) = LoadAssemblies();
            var violations = new List<string>();

            foreach (var type in EnumerateAllTypes(modAssembly.MainModule.Types))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (var instr in method.Body.Instructions)
                    {
                        if (instr.Operand is MethodReference mr &&
                            string.Equals(mr.DeclaringType?.FullName, "UnityEngine.GameObject", StringComparison.Ordinal) &&
                            string.Equals(mr.Name, "CreatePrimitive", StringComparison.Ordinal))
                        {
                            violations.Add($"{type.FullName}::{method.Name} (IL_{instr.Offset:X4}) calls UnityEngine.GameObject::CreatePrimitive");
                        }
                    }
                }
            }

            Assert.True(
                violations.Count == 0,
                "UnityEngine.GameObject.CreatePrimitive calls are forbidden in ValheimTTT.dll:\n" +
                string.Join("\n", violations));
        }

        [Fact]
        public void TttSabotageFixture_ImplementsAllThreeValheim10HoverableMethods()
        {
            var (modAssembly, _) = LoadAssemblies();
            TypeDefinition? fixtureType = modAssembly.MainModule.GetType("ValheimTTT.Combat.TttSabotageFixture");
            Assert.True(
                fixtureType != null,
                "Expected type ValheimTTT.Combat.TttSabotageFixture to exist in ValheimTTT.dll.");

            Assert.True(
                ImplementsInterface(fixtureType!, "Hoverable"),
                "ValheimTTT.Combat.TttSabotageFixture must implement Hoverable.");
            Assert.True(
                ImplementsInterface(fixtureType!, "Interactable"),
                "ValheimTTT.Combat.TttSabotageFixture must implement Interactable.");

            var requiredHoverableMethods = new (string Name, string ReturnType)[]
            {
                ("GetHoverText", "System.String"),
                ("GetHoverName", "System.String"),
                ("GetHoverOffset", "System.Single")
            };

            foreach (var (methodName, expectedReturnType) in requiredHoverableMethods)
            {
                Assert.True(
                    HasParameterlessInterfaceMethod(fixtureType!, methodName, "Hoverable"),
                    $"ValheimTTT.Combat.TttSabotageFixture must implement Valheim 1.0 Hoverable method {methodName}().");

                MethodDefinition? methodDef = FindParameterlessInterfaceMethod(fixtureType!, methodName, "Hoverable");
                Assert.True(
                    methodDef != null,
                    $"Could not resolve concrete parameterless Hoverable method {methodName}() on ValheimTTT.Combat.TttSabotageFixture.");
                Assert.Empty(methodDef!.Parameters);
                Assert.Equal(expectedReturnType, NormalizeCecilTypeName(methodDef.ReturnType));
            }
        }

        private static bool MethodInvokesServerPeerAuthGuard(MethodDefinition method, bool isFromServerValid)
        {
            if (MethodInvokesGetServerPeerId(method))
            {
                return true;
            }

            return isFromServerValid && MethodInvokesMethod(method, "UnicastRpcBus", "IsFromServer");
        }

        private static bool MethodInvokesMethod(MethodDefinition method, string declaringTypeName, string methodName)
        {
            if (!method.HasBody)
            {
                return false;
            }

            foreach (var instr in method.Body.Instructions)
            {
                if (instr.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, declaringTypeName, StringComparison.Ordinal) &&
                    string.Equals(mr.Name, methodName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static MethodDefinition? TryResolveIntraModuleMethod(MethodReference mr, ModuleDefinition module)
        {
            if (mr is MethodDefinition md)
            {
                return md.Module == module ? md : null;
            }

            MethodReference baseMr = mr is GenericInstanceMethod gim ? gim.ElementMethod : mr;
            TypeReference? decl = baseMr.DeclaringType is GenericInstanceType git
                ? git.ElementType
                : baseMr.DeclaringType;
            if (decl == null || decl.Scope != module)
            {
                return null;
            }

            try
            {
                MethodDefinition? resolved = baseMr.Resolve();
                return resolved != null && resolved.Module == module ? resolved : null;
            }
            catch
            {
                return null;
            }
        }

        private static TypeDefinition? TryResolveTypeSafe(TypeReference? tr)
        {
            if (tr == null)
            {
                return null;
            }

            try
            {
                return tr.Resolve();
            }
            catch
            {
                return null;
            }
        }

        private static bool ImplementsInterface(TypeDefinition type, string interfaceFullName)
        {
            TypeDefinition? cur = type;
            while (cur != null)
            {
                foreach (var iface in cur.Interfaces)
                {
                    if (string.Equals(iface.InterfaceType.FullName, interfaceFullName, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                cur = TryResolveTypeSafe(cur.BaseType);
            }

            return false;
        }

        private static bool HasParameterlessInterfaceMethod(TypeDefinition type, string methodName, string interfaceFullName)
        {
            string explicitName = interfaceFullName + "." + methodName;
            TypeDefinition? cur = type;
            while (cur != null)
            {
                foreach (var m in cur.Methods)
                {
                    if (m.IsAbstract || m.Parameters.Count != 0)
                    {
                        continue;
                    }

                    if (string.Equals(m.Name, methodName, StringComparison.Ordinal) ||
                        string.Equals(m.Name, explicitName, StringComparison.Ordinal) ||
                        m.Overrides.Any(ov =>
                            string.Equals(ov.Name, methodName, StringComparison.Ordinal) &&
                            string.Equals(ov.DeclaringType.FullName, interfaceFullName, StringComparison.Ordinal)))
                    {
                        return true;
                    }
                }

                cur = TryResolveTypeSafe(cur.BaseType);
            }

            return false;
        }

        private static MethodDefinition? FindParameterlessInterfaceMethod(TypeDefinition type, string methodName, string interfaceFullName)
        {
            string explicitName = interfaceFullName + "." + methodName;
            TypeDefinition? cur = type;
            while (cur != null)
            {
                foreach (var m in cur.Methods)
                {
                    if (m.IsAbstract || m.Parameters.Count != 0)
                    {
                        continue;
                    }

                    if (string.Equals(m.Name, methodName, StringComparison.Ordinal) ||
                        string.Equals(m.Name, explicitName, StringComparison.Ordinal) ||
                        m.Overrides.Any(ov =>
                            string.Equals(ov.Name, methodName, StringComparison.Ordinal) &&
                            string.Equals(ov.DeclaringType.FullName, interfaceFullName, StringComparison.Ordinal)))
                    {
                        return m;
                    }
                }

                cur = TryResolveTypeSafe(cur.BaseType);
            }

            return null;
        }

        private static bool MethodInvokesGetServerPeerId(MethodDefinition method)
        {
            if (!method.HasBody)
            {
                return false;
            }

            foreach (var instr in method.Body.Instructions)
            {
                if (instr.Operand is MethodReference mr &&
                    string.Equals(mr.DeclaringType?.Name, "ZRoutedRpc", StringComparison.Ordinal) &&
                    string.Equals(mr.Name, "GetServerPeerID", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<MethodDefinition> FindStateMachineMoveNextMethods(
            TypeDefinition declaringType,
            MethodDefinition method)
        {
            var seen = new HashSet<TypeDefinition>();

            if (method.HasCustomAttributes)
            {
                foreach (var attr in method.CustomAttributes)
                {
                    string attrName = attr.AttributeType.FullName;
                    if ((attrName == "System.Runtime.CompilerServices.IteratorStateMachineAttribute" ||
                         attrName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute") &&
                        attr.ConstructorArguments.Count == 1 &&
                        attr.ConstructorArguments[0].Value is TypeReference tr)
                    {
                        TypeDefinition? smType = tr.Resolve();
                        if (smType != null && seen.Add(smType))
                        {
                            var moveNext = smType.Methods.FirstOrDefault(m => m.Name == "MoveNext");
                            if (moveNext != null)
                            {
                                yield return moveNext;
                            }
                        }
                    }
                }
            }

            string prefix = "<" + method.Name + ">d__";
            foreach (var nested in declaringType.NestedTypes)
            {
                if (nested.Name.StartsWith(prefix, StringComparison.Ordinal) && seen.Add(nested))
                {
                    var moveNext = nested.Methods.FirstOrDefault(m => m.Name == "MoveNext");
                    if (moveNext != null)
                    {
                        yield return moveNext;
                    }
                }
            }
        }

        private static List<(Instruction CallInstruction, string? KeyLiteral)> ResolveZdoStringSetCallKeys(MethodDefinition method)
        {
            var results = new List<(Instruction, string?)>();
            var body = method.Body;
            if (body == null || body.Instructions.Count == 0)
            {
                return results;
            }

            var visitedStacks = new Dictionary<Instruction, List<string?>>();
            var worklist = new Queue<Instruction>();
            var recordedCalls = new HashSet<Instruction>();

            void Enqueue(Instruction? target, List<string?> stackCopy)
            {
                if (target == null || visitedStacks.ContainsKey(target))
                {
                    return;
                }

                visitedStacks[target] = stackCopy;
                worklist.Enqueue(target);
            }

            Enqueue(body.Instructions[0], new List<string?>());
            foreach (var eh in body.ExceptionHandlers)
            {
                if (eh.HandlerStart != null)
                {
                    var ehStack = eh.HandlerType == ExceptionHandlerType.Catch || eh.HandlerType == ExceptionHandlerType.Filter
                        ? new List<string?> { null }
                        : new List<string?>();
                    Enqueue(eh.HandlerStart, ehStack);
                }

                if (eh.FilterStart != null)
                {
                    Enqueue(eh.FilterStart, new List<string?> { null });
                }
            }

            while (worklist.Count > 0)
            {
                var cur = worklist.Dequeue();
                var stack = new List<string?>(visitedStacks[cur]);

                if (cur.Operand is MethodReference zdoMr &&
                    zdoMr.DeclaringType.Name == "ZDO" &&
                    zdoMr.Name.StartsWith("Set", StringComparison.Ordinal) &&
                    zdoMr.Parameters.Count >= 1 &&
                    zdoMr.Parameters[0].ParameterType.FullName == "System.String" &&
                    recordedCalls.Add(cur))
                {
                    int keyIndex = stack.Count - zdoMr.Parameters.Count;
                    string? keyLiteral = (keyIndex >= 0 && keyIndex < stack.Count) ? stack[keyIndex] : null;
                    results.Add((cur, keyLiteral));
                }

                string? topBeforePop = stack.Count > 0 ? stack[stack.Count - 1] : null;

                if (cur.OpCode.StackBehaviourPop == StackBehaviour.PopAll)
                {
                    stack.Clear();
                }
                else
                {
                    int popCount = ComputeStackPopCount(method, cur);
                    int removeCount = Math.Min(popCount, stack.Count);
                    if (removeCount > 0)
                    {
                        stack.RemoveRange(stack.Count - removeCount, removeCount);
                    }
                }

                if (cur.OpCode == OpCodes.Ldstr && cur.Operand is string strLiteral)
                {
                    stack.Add(strLiteral);
                }
                else if (cur.OpCode.StackBehaviourPush == StackBehaviour.Push1_push1)
                {
                    stack.Add(topBeforePop);
                    stack.Add(topBeforePop);
                }
                else
                {
                    int pushCount = ComputeStackPushCount(cur);
                    for (int p = 0; p < pushCount; p++)
                    {
                        stack.Add(null);
                    }
                }

                switch (cur.OpCode.FlowControl)
                {
                    case FlowControl.Branch:
                        if (cur.Operand is Instruction branchTarget)
                        {
                            Enqueue(branchTarget, new List<string?>(stack));
                        }
                        break;

                    case FlowControl.Cond_Branch:
                        if (cur.Operand is Instruction condTarget)
                        {
                            Enqueue(condTarget, new List<string?>(stack));
                        }
                        else if (cur.Operand is Instruction[] switchTargets)
                        {
                            foreach (var st in switchTargets)
                            {
                                Enqueue(st, new List<string?>(stack));
                            }
                        }

                        Enqueue(cur.Next, new List<string?>(stack));
                        break;

                    case FlowControl.Return:
                    case FlowControl.Throw:
                        break;

                    default:
                        Enqueue(cur.Next, new List<string?>(stack));
                        break;
                }
            }

            return results;
        }

        private static int ComputeStackPopCount(MethodDefinition method, Instruction instr)
        {
            switch (instr.OpCode.StackBehaviourPop)
            {
                case StackBehaviour.Pop0:
                    return 0;
                case StackBehaviour.Pop1:
                case StackBehaviour.Popi:
                case StackBehaviour.Popref:
                    return 1;
                case StackBehaviour.Pop1_pop1:
                case StackBehaviour.Popi_pop1:
                case StackBehaviour.Popi_popi:
                case StackBehaviour.Popi_popi8:
                case StackBehaviour.Popi_popr4:
                case StackBehaviour.Popi_popr8:
                case StackBehaviour.Popref_pop1:
                case StackBehaviour.Popref_popi:
                    return 2;
                case StackBehaviour.Popi_popi_popi:
                case StackBehaviour.Popref_popi_popi:
                case StackBehaviour.Popref_popi_popi8:
                case StackBehaviour.Popref_popi_popr4:
                case StackBehaviour.Popref_popi_popr8:
                case StackBehaviour.Popref_popi_popref:
                    return 3;
                case StackBehaviour.Varpop:
                    if (instr.OpCode == OpCodes.Ret)
                    {
                        return method.ReturnType.FullName == "System.Void" ? 0 : 1;
                    }

                    if (instr.Operand is IMethodSignature sig)
                    {
                        int count = sig.Parameters.Count;
                        if (sig.HasThis && instr.OpCode != OpCodes.Newobj)
                        {
                            count++;
                        }

                        return count;
                    }

                    return 0;
                default:
                    return 0;
            }
        }

        private static int ComputeStackPushCount(Instruction instr)
        {
            switch (instr.OpCode.StackBehaviourPush)
            {
                case StackBehaviour.Push0:
                    return 0;
                case StackBehaviour.Push1:
                case StackBehaviour.Pushi:
                case StackBehaviour.Pushi8:
                case StackBehaviour.Pushr4:
                case StackBehaviour.Pushr8:
                case StackBehaviour.Pushref:
                    return 1;
                case StackBehaviour.Push1_push1:
                    return 2;
                case StackBehaviour.Varpush:
                    if (instr.Operand is IMethodSignature sig)
                    {
                        return (instr.OpCode == OpCodes.Newobj || sig.ReturnType.FullName != "System.Void") ? 1 : 0;
                    }

                    return 0;
                default:
                    return 0;
            }
        }

        private static IEnumerable<TypeDefinition> EnumerateAllTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var t in types)
            {
                yield return t;
                foreach (var nested in EnumerateAllTypes(t.NestedTypes))
                {
                    yield return nested;
                }
            }
        }

        private static bool HasCustomAttribute(ICustomAttributeProvider provider, string attrFullName)
        {
            return provider.HasCustomAttributes &&
                   provider.CustomAttributes.Any(a => a.AttributeType.FullName == attrFullName);
        }

        private sealed class HarmonyPatchSpec
        {
            public string? DeclaringTypeFullName { get; set; }
            public string? MethodName { get; set; }
            public int? MethodType { get; set; }
            public string[]? ArgumentTypes { get; set; }
            public int[]? ArgumentVariations { get; set; }
        }

        private static List<HarmonyPatchSpec> ExtractHarmonyPatchInfos(ICustomAttributeProvider provider)
        {
            var list = new List<HarmonyPatchSpec>();
            if (!provider.HasCustomAttributes)
            {
                return list;
            }

            foreach (var attr in provider.CustomAttributes.Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch"))
            {
                var spec = new HarmonyPatchSpec();
                foreach (var arg in attr.ConstructorArguments)
                {
                    string argTypeName = arg.Type.FullName;
                    if (argTypeName == "System.Type" && arg.Value is TypeReference tr)
                    {
                        spec.DeclaringTypeFullName = NormalizeCecilTypeName(tr);
                    }
                    else if (argTypeName == "System.String" && arg.Value is string s)
                    {
                        if (spec.DeclaringTypeFullName == null && s.Contains('.') && attr.ConstructorArguments.Count >= 2 &&
                            attr.ConstructorArguments[1].Type.FullName == "System.String")
                        {
                            spec.DeclaringTypeFullName = s.Replace('+', '/');
                        }
                        else if (spec.MethodName == null)
                        {
                            spec.MethodName = s;
                        }
                    }
                    else if (argTypeName == "HarmonyLib.MethodType" && arg.Value != null)
                    {
                        spec.MethodType = Convert.ToInt32(arg.Value);
                    }
                    else if (argTypeName == "System.Type[]" && arg.Value is CustomAttributeArgument[] typeArray)
                    {
                        spec.ArgumentTypes = typeArray
                            .Select(x => x.Value is TypeReference ptr ? NormalizeCecilTypeName(ptr) : string.Empty)
                            .ToArray();
                    }
                    else if (argTypeName == "HarmonyLib.ArgumentType[]" && arg.Value is CustomAttributeArgument[] varArray)
                    {
                        spec.ArgumentVariations = varArray
                            .Select(x => x.Value != null ? Convert.ToInt32(x.Value) : 0)
                            .ToArray();
                    }
                }

                list.Add(spec);
            }

            return list;
        }

        private static List<HarmonyPatchSpec> CombinePatchInfos(List<HarmonyPatchSpec> classPatches, List<HarmonyPatchSpec> methodPatches)
        {
            if (classPatches.Count == 0)
            {
                return methodPatches;
            }

            if (methodPatches.Count == 0)
            {
                return classPatches;
            }

            var combined = new List<HarmonyPatchSpec>();
            foreach (var cp in classPatches)
            {
                foreach (var mp in methodPatches)
                {
                    combined.Add(new HarmonyPatchSpec
                    {
                        DeclaringTypeFullName = mp.DeclaringTypeFullName ?? cp.DeclaringTypeFullName,
                        MethodName = mp.MethodName ?? cp.MethodName,
                        MethodType = mp.MethodType ?? cp.MethodType,
                        ArgumentTypes = mp.ArgumentTypes ?? cp.ArgumentTypes,
                        ArgumentVariations = mp.ArgumentVariations ?? cp.ArgumentVariations
                    });
                }
            }

            return combined;
        }

        private static string NormalizeCecilTypeName(TypeReference tr)
        {
            if (tr is GenericParameter gp)
            {
                return gp.Type == GenericParameterType.Method ? $"!!{gp.Position}" : $"!{gp.Position}";
            }
            if (tr is ByReferenceType brt)
            {
                return NormalizeCecilTypeName(brt.ElementType) + "&";
            }
            if (tr is ArrayType at)
            {
                return NormalizeCecilTypeName(at.ElementType) + "[]";
            }
            if (tr is GenericInstanceType git)
            {
                string args = string.Join(",", git.GenericArguments.Select(NormalizeCecilTypeName));
                return $"{git.ElementType.FullName}<{args}>";
            }
            return tr.FullName;
        }

        private static TypeDefinition? ResolveValheimType(string typeFullName, Dictionary<string, AssemblyDefinition> valheimAssemblies)
        {
            string normalized = typeFullName.Replace('+', '/');
            foreach (var asm in valheimAssemblies.Values)
            {
                var found = ResolveTypeInAssembly(asm, normalized);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static TypeDefinition? FindTypeRecursive(IEnumerable<TypeDefinition> types, string fullName)
        {
            foreach (var t in types)
            {
                if (t.FullName == fullName)
                {
                    return t;
                }

                if (t.HasNestedTypes)
                {
                    var nested = FindTypeRecursive(t.NestedTypes, fullName);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        private static List<MethodDefinition> FindMatchingMethods(
            TypeDefinition targetType,
            string methodName,
            string[]? argumentTypes,
            int[]? argumentVariations)
        {
            var results = new List<MethodDefinition>();
            var seenSignatures = new HashSet<string>(StringComparer.Ordinal);
            TypeDefinition? cur = targetType;

            while (cur != null)
            {
                foreach (var m in cur.Methods)
                {
                    if (m.Name != methodName)
                    {
                        continue;
                    }

                    string sigKey = string.Join(",", m.Parameters.Select(p => NormalizeCecilTypeName(p.ParameterType)));

                    if (argumentTypes == null)
                    {
                        if (seenSignatures.Add(sigKey))
                        {
                            results.Add(m);
                        }
                        continue;
                    }

                    if (m.Parameters.Count != argumentTypes.Length)
                    {
                        continue;
                    }

                    bool match = true;
                    for (int i = 0; i < argumentTypes.Length; i++)
                    {
                        string expected = argumentTypes[i];
                        if (argumentVariations != null && i < argumentVariations.Length &&
                            (argumentVariations[i] == 1 || argumentVariations[i] == 2) &&
                            !expected.EndsWith("&", StringComparison.Ordinal))
                        {
                            expected += "&";
                        }

                        string actual = NormalizeCecilTypeName(m.Parameters[i].ParameterType);
                        if (!string.Equals(actual, expected, StringComparison.Ordinal))
                        {
                            match = false;
                            break;
                        }
                    }

                    if (match && seenSignatures.Add(sigKey))
                    {
                        results.Add(m);
                    }
                }

                cur = TryResolveTypeSafe(cur.BaseType);
            }

            return results;
        }

        private static bool IsValheimTargetScope(TypeReference tr, out string scopeName)
        {
            TypeReference unwrapped = UnwrapElementType(tr);
            if (unwrapped is GenericParameter)
            {
                scopeName = string.Empty;
                return false;
            }

            scopeName = unwrapped.Scope?.Name ?? string.Empty;
            if (scopeName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                scopeName = scopeName.Substring(0, scopeName.Length - 4);
            }

            return TargetValheimAssemblyNames.Contains(scopeName, StringComparer.OrdinalIgnoreCase) ||
                   string.Equals(scopeName, "UnityEngine", StringComparison.OrdinalIgnoreCase) ||
                   scopeName.StartsWith("UnityEngine.", StringComparison.OrdinalIgnoreCase);
        }

        private static TypeReference UnwrapElementType(TypeReference tr)
        {
            while (tr is TypeSpecification spec)
            {
                tr = spec.ElementType;
            }
            return tr;
        }

        private static void ValidateTypeReference(
            TypeReference tr,
            string context,
            Dictionary<string, AssemblyDefinition> valheimAssemblies,
            List<string> unresolved)
        {
            if (tr is GenericInstanceType git)
            {
                ValidateTypeReference(git.ElementType, context, valheimAssemblies, unresolved);
                foreach (var arg in git.GenericArguments)
                {
                    ValidateTypeReference(arg, context, valheimAssemblies, unresolved);
                }
                return;
            }

            if (tr is TypeSpecification spec)
            {
                ValidateTypeReference(spec.ElementType, context, valheimAssemblies, unresolved);
                return;
            }

            if (!IsValheimTargetScope(tr, out string scopeName))
            {
                return;
            }

            if (!valheimAssemblies.TryGetValue(scopeName, out var asm))
            {
                unresolved.Add($"{context}: Assembly '{scopeName}' not loaded for type '{tr.FullName}'.");
                return;
            }

            var resolved = ResolveTypeInAssembly(asm, tr.FullName);
            if (resolved == null)
            {
                unresolved.Add($"{context}: Missing type '{tr.FullName}' in '{scopeName}'.");
            }
        }

        private static void ValidateFieldReference(
            FieldReference fr,
            string context,
            Dictionary<string, AssemblyDefinition> valheimAssemblies,
            List<string> unresolved)
        {
            ValidateTypeReference(fr.DeclaringType, context, valheimAssemblies, unresolved);
            ValidateTypeReference(fr.FieldType, context, valheimAssemblies, unresolved);

            if (fr.DeclaringType is ArrayType)
            {
                return;
            }

            TypeReference decl = fr.DeclaringType is GenericInstanceType git ? git.ElementType : fr.DeclaringType;
            if (!IsValheimTargetScope(decl, out string scopeName) || !valheimAssemblies.TryGetValue(scopeName, out var asm))
            {
                return;
            }

            var typeDef = ResolveTypeInAssembly(asm, decl.FullName);
            if (typeDef == null)
            {
                return;
            }

            var cur = typeDef;
            while (cur != null)
            {
                if (cur.Fields.Any(f => f.Name == fr.Name))
                {
                    return;
                }
                cur = TryResolveTypeSafe(cur.BaseType);
            }

            unresolved.Add($"{context}: Missing field '{decl.FullName}::{fr.Name}'.");
        }

        private static void ValidateMethodReference(
            MethodReference mr,
            string context,
            Dictionary<string, AssemblyDefinition> valheimAssemblies,
            List<string> unresolved)
        {
            ValidateTypeReference(mr.DeclaringType, context, valheimAssemblies, unresolved);
            ValidateTypeReference(mr.ReturnType, context, valheimAssemblies, unresolved);
            foreach (var p in mr.Parameters)
            {
                ValidateTypeReference(p.ParameterType, context, valheimAssemblies, unresolved);
            }

            if (mr.DeclaringType is ArrayType)
            {
                return;
            }

            MethodReference baseMethod = mr is GenericInstanceMethod gim ? gim.ElementMethod : mr;
            TypeReference decl = baseMethod.DeclaringType is GenericInstanceType git
                ? git.ElementType
                : baseMethod.DeclaringType;

            if (!IsValheimTargetScope(decl, out string scopeName) || !valheimAssemblies.TryGetValue(scopeName, out var asm))
            {
                return;
            }

            var typeDef = ResolveTypeInAssembly(asm, decl.FullName);
            if (typeDef == null)
            {
                return;
            }

            bool isGenericDecl = baseMethod.DeclaringType is GenericInstanceType;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<TypeDefinition>();
            queue.Enqueue(typeDef);

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (!visited.Add(cur.FullName))
                {
                    continue;
                }

                foreach (var candidate in cur.Methods)
                {
                    if (candidate.Name != baseMethod.Name ||
                        candidate.Parameters.Count != baseMethod.Parameters.Count ||
                        candidate.GenericParameters.Count != baseMethod.GenericParameters.Count)
                    {
                        continue;
                    }

                    bool paramsMatch = true;
                    for (int i = 0; i < candidate.Parameters.Count; i++)
                    {
                        var cParam = candidate.Parameters[i].ParameterType;
                        var mParam = baseMethod.Parameters[i].ParameterType;
                        if (isGenericDecl && (cParam is GenericParameter || cParam.ContainsGenericParameter))
                        {
                            continue;
                        }

                        if (!string.Equals(NormalizeCecilTypeName(cParam), NormalizeCecilTypeName(mParam), StringComparison.Ordinal))
                        {
                            paramsMatch = false;
                            break;
                        }
                    }

                    if (paramsMatch)
                    {
                        return;
                    }
                }

                var baseDef = TryResolveTypeSafe(cur.BaseType);
                if (baseDef != null)
                {
                    queue.Enqueue(baseDef);
                }

                foreach (var iface in cur.Interfaces)
                {
                    var ifaceDef = TryResolveTypeSafe(iface.InterfaceType);
                    if (ifaceDef != null)
                    {
                        queue.Enqueue(ifaceDef);
                    }
                }
            }

            string paramList = string.Join(", ", baseMethod.Parameters.Select(p => NormalizeCecilTypeName(p.ParameterType)));
            unresolved.Add($"{context}: Missing method '{decl.FullName}::{baseMethod.Name}({paramList})'.");
        }

        private static TypeDefinition? ResolveTypeInAssembly(AssemblyDefinition asm, string fullName)
        {
            string normalized = fullName.Replace('+', '/');
            var direct = asm.MainModule.GetType(normalized)
                         ?? FindTypeRecursive(asm.MainModule.Types, normalized);
            if (direct != null)
            {
                return direct;
            }

            if (asm.MainModule.HasExportedTypes)
            {
                foreach (var exported in asm.MainModule.ExportedTypes)
                {
                    if (string.Equals(exported.FullName, normalized, StringComparison.Ordinal))
                    {
                        try
                        {
                            var resolvedExport = exported.Resolve();
                            if (resolvedExport != null)
                            {
                                return resolvedExport;
                            }
                        }
                        catch
                        {
                            // Ignore unresolvable external forwarder.
                        }
                    }
                }

                int slashIdx = normalized.IndexOf('/');
                if (slashIdx > 0)
                {
                    string outerName = normalized.Substring(0, slashIdx);
                    foreach (var exported in asm.MainModule.ExportedTypes)
                    {
                        if (string.Equals(exported.FullName, outerName, StringComparison.Ordinal))
                        {
                            try
                            {
                                var outerDef = exported.Resolve();
                                if (outerDef != null)
                                {
                                    var nested = FindTypeRecursive(outerDef.NestedTypes, normalized);
                                    if (nested != null)
                                    {
                                        return nested;
                                    }
                                }
                            }
                            catch
                            {
                                // Ignore unresolvable external forwarder.
                            }
                        }
                    }
                }
            }

            return null;
        }
    }
}
