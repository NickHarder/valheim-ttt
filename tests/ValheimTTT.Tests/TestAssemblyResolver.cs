using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace ValheimTTT.Tests
{
    internal static class TestAssemblyResolver
    {
        // Strictly limit runtime resolution to Unity core value types (e.g. KeyCode/Vector3).
        // NEVER resolve assembly_valheim or any Valheim game assembly via System.Reflection;
        // game assemblies are inspected exclusively statically via Mono.Cecil in HookCheckTests.
        private static readonly string[] AllowedPrefixes =
        {
            "UnityEngine",
            "Unity."
        };

        private static string? _managedDir;

        [ModuleInitializer]
        internal static void Initialize()
        {
            _managedDir = TryLocateManagedDir();
            AssemblyLoadContext.Default.Resolving += OnResolving;
        }

        private static Assembly? OnResolving(AssemblyLoadContext context, AssemblyName assemblyName)
        {
            string? name = assemblyName.Name;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(_managedDir))
            {
                return null;
            }

            bool allowed = false;
            for (int i = 0; i < AllowedPrefixes.Length; i++)
            {
                if (name.StartsWith(AllowedPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    allowed = true;
                    break;
                }
            }

            if (!allowed)
            {
                return null;
            }

            string candidate = Path.Combine(_managedDir!, name + ".dll");
            if (!File.Exists(candidate))
            {
                return null;
            }

            try
            {
                return context.LoadFromAssemblyPath(candidate);
            }
            catch
            {
                return null;
            }
        }

        private static string? TryLocateManagedDir()
        {
            string? envDir = Environment.GetEnvironmentVariable("MANAGED_DIR");
            if (!string.IsNullOrWhiteSpace(envDir) && File.Exists(Path.Combine(envDir, "assembly_valheim.dll")))
            {
                return envDir;
            }

            string? repoRoot = TryFindRepoRoot();
            if (string.IsNullOrEmpty(repoRoot))
            {
                return null;
            }

            string[] candidates =
            {
                Path.Combine(repoRoot!, "..", ".valheim-server", "valheim_server_Data", "Managed"),
                Path.Combine(repoRoot!, ".valheim-server", "valheim_server_Data", "Managed"),
                Path.Combine(repoRoot!, "valheim_server_Data", "Managed")
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                string full = Path.GetFullPath(candidates[i]);
                if (File.Exists(Path.Combine(full, "assembly_valheim.dll")))
                {
                    return full;
                }
            }

            return null;
        }

        private static string? TryFindRepoRoot()
        {
            var starts = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            for (int i = 0; i < starts.Length; i++)
            {
                var dir = new DirectoryInfo(starts[i]);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "ValheimTTT.sln")))
                    {
                        return dir.FullName;
                    }

                    dir = dir.Parent;
                }
            }

            return null;
        }
    }
}
