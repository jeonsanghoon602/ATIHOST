using System;
using System.Reflection;
using Microsoft.Win32;

namespace HostSimulator.Infrastructure.Runtime
{
    /// <summary>
    /// Reports the deployment environment so the simulator can show its version and verify the target PC
    /// before field use (HOST-011): the installed .NET Framework release, the process bitness (x86/x64),
    /// and the application version baked into the executable.
    /// </summary>
    public static class RuntimeEnvironment
    {
        /// <summary>
        /// The registry <c>Release</c> value for .NET Framework 4.7.2. A machine whose
        /// <c>HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full</c> Release is at least this has 4.7.2
        /// or later installed. See the Microsoft "how to determine which versions are installed" table.
        /// </summary>
        public const int Net472Release = 461808;

        /// <summary>Returns true if <paramref name="release"/> indicates .NET Framework 4.7.2 or later.</summary>
        public static bool IsRelease472OrLater(int release) => release >= Net472Release;

        /// <summary>
        /// Reads the installed .NET Framework 4.x release from the registry. Returns null when the key is
        /// absent (no 4.5+ runtime) or cannot be read.
        /// </summary>
        public static int? GetInstalledNetFrameworkRelease()
        {
            try
            {
                using (var key = RegistryKey
                    .OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry32)
                    .OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    if (key == null)
                        return null;
                    var value = key.GetValue("Release");
                    return value is int release ? release : (int?)null;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>True when the local machine has .NET Framework 4.7.2 or later installed.</summary>
        public static bool IsNet472OrLaterInstalled()
        {
            var release = GetInstalledNetFrameworkRelease();
            return release.HasValue && IsRelease472OrLater(release.Value);
        }

        /// <summary>"x64" or "x86" for the current process.</summary>
        public static string ProcessArchitecture => Environment.Is64BitProcess ? "x64" : "x86";

        /// <summary>The informational or assembly version of the entry executable (the simulator app).</summary>
        public static string GetAppVersion()
        {
            var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
            return GetAssemblyVersion(assembly);
        }

        /// <summary>Returns the informational version if present, otherwise the assembly version.</summary>
        public static string GetAssemblyVersion(Assembly assembly)
        {
            if (assembly == null)
                return "unknown";

            var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (info != null && !string.IsNullOrWhiteSpace(info.InformationalVersion))
                return info.InformationalVersion;

            return assembly.GetName().Version?.ToString() ?? "unknown";
        }

        /// <summary>A one-line summary for logs and the title bar, e.g. "v1.0.0 (x64, .NET 461814)".</summary>
        public static string DescribeForDisplay()
        {
            var release = GetInstalledNetFrameworkRelease();
            var net = release.HasValue ? release.Value.ToString() : "unknown";
            return $"v{GetAppVersion()} ({ProcessArchitecture}, .NET Framework release {net})";
        }
    }
}
