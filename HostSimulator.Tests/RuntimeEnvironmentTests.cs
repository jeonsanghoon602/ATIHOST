using HostSimulator.Infrastructure.Runtime;
using Xunit;

namespace HostSimulator.Tests
{
    public class RuntimeEnvironmentTests
    {
        [Theory]
        [InlineData(461808, true)]   // 4.7.2 exactly
        [InlineData(528040, true)]   // 4.8
        [InlineData(461807, false)]  // just below 4.7.2
        [InlineData(394802, false)]  // 4.6.2
        public void IsRelease472OrLater_ComparesAgainstThreshold(int release, bool expected)
        {
            Assert.Equal(expected, RuntimeEnvironment.IsRelease472OrLater(release));
        }

        [Fact]
        public void GetAssemblyVersion_Null_ReturnsUnknown()
        {
            Assert.Equal("unknown", RuntimeEnvironment.GetAssemblyVersion(null));
        }

        [Fact]
        public void GetAssemblyVersion_ReturnsNonEmptyForLoadedAssembly()
        {
            var version = RuntimeEnvironment.GetAssemblyVersion(typeof(RuntimeEnvironment).Assembly);
            Assert.False(string.IsNullOrWhiteSpace(version));
        }

        [Fact]
        public void ProcessArchitecture_IsX86OrX64()
        {
            Assert.Contains(RuntimeEnvironment.ProcessArchitecture, new[] { "x86", "x64" });
        }
    }
}
