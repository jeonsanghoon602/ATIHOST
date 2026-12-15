using System.Collections.Generic;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Logging;
using Xunit;

namespace HostSimulator.Tests
{
    public class LogRetentionOptionsTests
    {
        private sealed class StubSettings : ISettingsProvider
        {
            private readonly Dictionary<string, string> _values;
            public StubSettings(Dictionary<string, string> values) { _values = values; }
            public string GetSetting(string key) => _values.TryGetValue(key, out var v) ? v : null;
            public string GetSetting(string key, string defaultValue) => _values.TryGetValue(key, out var v) ? v : defaultValue;
        }

        [Fact]
        public void FromSettings_Null_ReturnsDefaults()
        {
            var options = LogRetentionOptions.FromSettings(null);
            Assert.Equal(LogRetentionOptions.DefaultMaxFileSizeBytes, options.MaxFileSizeBytes);
            Assert.Equal(LogRetentionOptions.DefaultRetentionDays, options.RetentionDays);
            Assert.Equal(LogRetentionOptions.DefaultMaxTotalSizeBytes, options.MaxTotalSizeBytes);
        }

        [Fact]
        public void FromSettings_ReadsMegabytesAndDays()
        {
            var settings = new StubSettings(new Dictionary<string, string>
            {
                ["LogMaxFileSizeMB"] = "5",
                ["LogRetentionDays"] = "7",
                ["LogMaxTotalSizeMB"] = "200",
            });

            var options = LogRetentionOptions.FromSettings(settings);

            Assert.Equal(5L * 1024 * 1024, options.MaxFileSizeBytes);
            Assert.Equal(7, options.RetentionDays);
            Assert.Equal(200L * 1024 * 1024, options.MaxTotalSizeBytes);
        }

        [Fact]
        public void FromSettings_InvalidValues_FallBackToDefaults()
        {
            var settings = new StubSettings(new Dictionary<string, string>
            {
                ["LogMaxFileSizeMB"] = "not-a-number",
                ["LogRetentionDays"] = "-3",
            });

            var options = LogRetentionOptions.FromSettings(settings);

            Assert.Equal(LogRetentionOptions.DefaultMaxFileSizeBytes, options.MaxFileSizeBytes);
            Assert.Equal(LogRetentionOptions.DefaultRetentionDays, options.RetentionDays);
        }

        [Fact]
        public void FromSettings_OutOfRangeRetentionDays_FallsBackToDefault()
        {
            // int.MaxValue days would overflow the age-cutoff arithmetic; it must fall back, not pass through.
            var settings = new StubSettings(new Dictionary<string, string>
            {
                ["LogRetentionDays"] = int.MaxValue.ToString(),
            });

            var options = LogRetentionOptions.FromSettings(settings);

            Assert.Equal(LogRetentionOptions.DefaultRetentionDays, options.RetentionDays);
            Assert.True(options.RetentionDays <= LogRetentionOptions.MaxRetentionDays);
        }

        [Fact]
        public void FromSettings_OverflowingMegabytes_FallsBackToDefault()
        {
            // A value this large would overflow when multiplied to bytes and silently disable the limit.
            var settings = new StubSettings(new Dictionary<string, string>
            {
                ["LogMaxTotalSizeMB"] = "8796093022208",
            });

            var options = LogRetentionOptions.FromSettings(settings);

            Assert.Equal(LogRetentionOptions.DefaultMaxTotalSizeBytes, options.MaxTotalSizeBytes);
            Assert.True(options.MaxTotalSizeBytes > 0, "the total-size cap must stay enabled, not overflow to a disabled/negative value");
        }

        [Fact]
        public void ZeroValues_DisableLimits()
        {
            var settings = new StubSettings(new Dictionary<string, string>
            {
                ["LogMaxFileSizeMB"] = "0",
                ["LogRetentionDays"] = "0",
                ["LogMaxTotalSizeMB"] = "0",
            });

            var options = LogRetentionOptions.FromSettings(settings);

            Assert.False(options.SizeRollingEnabled);
            Assert.False(options.AgeDeletionEnabled);
            Assert.False(options.TotalSizeCapEnabled);
        }
    }
}
