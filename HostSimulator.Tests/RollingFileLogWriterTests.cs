using System;
using System.IO;
using System.Linq;
using HostSimulator.Infrastructure.Logging;
using Xunit;

namespace HostSimulator.Tests
{
    public class RollingFileLogWriterTests : IDisposable
    {
        private readonly string _dir;

        public RollingFileLogWriterTests()
        {
            _dir = Path.Combine(Path.GetTempPath(), "HostSimRoll_" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, true);
        }

        private string[] LogFiles(string prefix = "")
        {
            return Directory.Exists(_dir)
                ? Directory.GetFiles(_dir, prefix + "*.log").Select(Path.GetFileName).OrderBy(n => n).ToArray()
                : new string[0];
        }

        [Fact]
        public void Append_WritesToDatedFile()
        {
            var writer = new RollingFileLogWriter(_dir, "", LogRetentionOptions.Default);
            writer.Append("hello\n", new DateTime(2026, 2, 3, 10, 0, 0));

            var files = LogFiles();
            Assert.Single(files);
            Assert.Equal("20260203.log", files[0]);
            Assert.Contains("hello", File.ReadAllText(Path.Combine(_dir, files[0])));
        }

        [Fact]
        public void Append_RollsToIndexedFile_WhenFileSizeExceeded()
        {
            // 50-byte cap; three ~40-byte entries on one day must land in three files.
            var opts = new LogRetentionOptions(maxFileSizeBytes: 50, retentionDays: 0, maxTotalSizeBytes: 0);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var day = new DateTime(2026, 2, 3, 10, 0, 0);
            var entry = new string('x', 40) + "\n";

            writer.Append(entry, day);
            writer.Append(entry, day);
            writer.Append(entry, day);

            var files = LogFiles();
            Assert.Equal(new[] { "20260203.1.log", "20260203.2.log", "20260203.log" }, files);
        }

        [Fact]
        public void Append_DeletesFilesOlderThanRetentionDays()
        {
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 2, maxTotalSizeBytes: 0);
            var writer = new RollingFileLogWriter(_dir, "", opts);

            writer.Append("old\n", new DateTime(2026, 1, 1, 10, 0, 0));
            // A later day triggers cleanup; the first file is now older than the 2-day window.
            writer.Append("new\n", new DateTime(2026, 1, 10, 10, 0, 0));

            var files = LogFiles();
            Assert.Equal(new[] { "20260110.log" }, files);
        }

        [Fact]
        public void Append_EnforcesTotalSizeCap_DeletingOldest()
        {
            // No per-file rolling, no age limit: only the total-size cap applies, across daily files.
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 0, maxTotalSizeBytes: 250);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var entry = new string('y', 99) + "\n"; // ~100 bytes

            for (var day = 1; day <= 5; day++)
                writer.Append(entry, new DateTime(2026, 3, day, 10, 0, 0));

            var files = LogFiles();
            Assert.DoesNotContain("20260301.log", files);
            Assert.DoesNotContain("20260302.log", files);
            Assert.Contains("20260305.log", files);
        }

        [Fact]
        public void DisabledLimits_NeverRollOrDelete()
        {
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 0, maxTotalSizeBytes: 0);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var big = new string('z', 1000) + "\n";

            writer.Append(big, new DateTime(2026, 1, 1, 10, 0, 0));
            writer.Append(big, new DateTime(2026, 1, 1, 10, 0, 0));
            writer.Append(big, new DateTime(2026, 2, 1, 10, 0, 0));

            var files = LogFiles();
            Assert.Equal(new[] { "20260101.log", "20260201.log" }, files);
        }

        [Fact]
        public void Streams_WithDifferentPrefixes_DoNotDeleteEachOther()
        {
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 2, maxTotalSizeBytes: 0);
            var events = new RollingFileLogWriter(_dir, "", opts);
            var messages = new RollingFileLogWriter(_dir, "secs2_", opts);

            // The message stream writes an old-dated file; the event stream then cleans up its own old file.
            messages.Append("msg\n", new DateTime(2026, 1, 1, 10, 0, 0));
            events.Append("evt-old\n", new DateTime(2026, 1, 1, 10, 0, 0));
            events.Append("evt-new\n", new DateTime(2026, 1, 10, 10, 0, 0));

            // The event stream deleted its own old file but must leave the message stream's file intact.
            Assert.True(File.Exists(Path.Combine(_dir, "20260110.log")));
            Assert.False(File.Exists(Path.Combine(_dir, "20260101.log")));
            Assert.True(File.Exists(Path.Combine(_dir, "secs2_20260101.log")));
        }
    }
}
