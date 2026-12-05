using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace SAM.Tests
{
    /// <summary>
    /// Where Windows looks for the DLLs that SAM calls into directly.
    /// </summary>
    /// <remarks>
    /// Without <see cref="DefaultDllImportSearchPathsAttribute"/>, .NET looks for a P/Invoke's DLL
    /// in the assembly's own folder first. A <c>dwmapi.dll</c> left in the folder SAM was extracted
    /// to, such as a downloads folder, would then be loaded in place of the one Windows ships.
    /// Every DLL SAM imports is part of Windows, so every import asks for System32 alone.
    /// </remarks>
    [Trait(TestCategory.Name, TestCategory.Unit)]
    public class NativeImportTests
    {
        private const BindingFlags _AllDeclared =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance |
            BindingFlags.DeclaredOnly;

        private static readonly Assembly[] _Assemblies =
        {
            typeof(SAM.API.Steam).Assembly,
            typeof(SAM.Core.ViewModels.GameLibraryViewModel).Assembly,
            typeof(SAM.UI.ThemedWindow).Assembly,
            typeof(SAM.Picker.MainWindow).Assembly,
            typeof(SAM.Game.MainWindow).Assembly,
        };

        private static IEnumerable<MethodInfo> Imports(Assembly assembly)
        {
            return assembly.GetTypes()
                .SelectMany(type => type.GetMethods(_AllDeclared))
                .Where(method => (method.Attributes & MethodAttributes.PinvokeImpl) != 0);
        }

        private static DllImportSearchPath? SearchPaths(MethodInfo method)
        {
            var attribute = method.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>() ??
                method.Module.Assembly.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>();
            return attribute?.Paths;
        }

        private static string Describe(MethodInfo method)
        {
            var library = method.GetCustomAttribute<DllImportAttribute>()?.Value ?? "?";
            return method.DeclaringType.FullName + "." + method.Name + " (" + library + ")";
        }

        [Fact]
        public void EveryNativeImportLoadsItsDllFromSystem32Only()
        {
            var imports = _Assemblies.SelectMany(Imports).ToList();

            // SAM.API, SAM.UI and SAM.Game call into Windows; finding none means the search broke.
            Assert.True(imports.Count >= 3, $"Only {imports.Count} native imports found.");

            var unguarded = imports
                .Where(method => SearchPaths(method) != DllImportSearchPath.System32)
                .Select(Describe)
                .OrderBy(name => name)
                .ToList();

            Assert.True(
                unguarded.Count == 0,
                "Native imports that may load a DLL from outside System32: " + string.Join(", ", unguarded));
        }

        /// <summary>
        /// Each import still finds its DLL and entry point with the search held to System32. The
        /// imports that load Steam are bound here without being called, so Steam is never touched.
        /// </summary>
        [Fact]
        public void EveryNativeImportBindsToItsWindowsDll()
        {
            var failures = new List<string>();
            foreach (var method in _Assemblies.SelectMany(Imports))
            {
                try
                {
                    // Binds the import as its first call would, without making the call.
                    Marshal.Prelink(method);
                }
                catch (Exception exception)
                {
                    failures.Add(Describe(method) + ": " + exception.GetType().Name + " " + exception.Message);
                }
            }

            Assert.True(failures.Count == 0, "Native imports that did not bind: " + string.Join("; ", failures));
        }
    }
}
