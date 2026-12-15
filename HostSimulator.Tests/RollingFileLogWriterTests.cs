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

        private long TotalBytes(string prefix = "")
        {
            return Directory.Exists(_dir)
                ? Directory.GetFiles(_dir, prefix + "*.log").Sum(f => new FileInfo(f).Length)
                : 0;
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
            // The cap must hold against the actual bytes on disk, including the final write.
            Assert.True(TotalBytes() <= 250, $"total {TotalBytes()} exceeded cap 250");
        }

        [Fact]
        public void Append_TotalCap_TrimsRolledFiles_SameDay_ByActualBytes()
        {
            // With rolling ON, same-day writes roll into indexed files; the cap must trim the oldest rolled
            // parts so the actual bytes on disk stay within the cap (not just a filename check).
            var opts = new LogRetentionOptions(maxFileSizeBytes: 120, retentionDays: 0, maxTotalSizeBytes: 250);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var day = new DateTime(2026, 4, 1, 10, 0, 0);
            var entry = new string('y', 99) + "\n"; // ~100 bytes

            for (var i = 0; i < 5; i++)
                writer.Append(entry, day);

            Assert.True(TotalBytes() <= 250, $"total {TotalBytes()} exceeded cap 250");
        }

        [Fact]
        public void Append_RollingDisabled_CurrentFileGrowsPastCap_SameDay()
        {
            // Documented behavior: with rolling disabled there is only the current file, which is never
            // deleted, so a single file grows past the total cap. (Enable rolling to bound same-day logs.)
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 0, maxTotalSizeBytes: 250);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var day = new DateTime(2026, 4, 2, 10, 0, 0);
            var entry = new string('y', 99) + "\n"; // ~100 bytes

            for (var i = 0; i < 5; i++)
                writer.Append(entry, day);

            Assert.Equal(new[] { "20260402.log" }, LogFiles());
            Assert.True(TotalBytes() > 250, "a single un-rolled file is expected to grow past the cap");
        }

        [Fact]
        public void Append_WriteFailure_PreservesExistingLogs()
        {
            // The cap is enforced after the write, so a write that fails must not have deleted older files
            // to make room for data that never landed.
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 0, maxTotalSizeBytes: 250);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var entry = new string('a', 99) + "\n"; // ~100 bytes

            writer.Append(entry, new DateTime(2026, 7, 1, 10, 0, 0));
            writer.Append(entry, new DateTime(2026, 7, 2, 10, 0, 0));

            var prior = Path.Combine(_dir, "20260701.log");
            var current = Path.Combine(_dir, "20260702.log");

            // Lock the current file so the next append fails with the earlier file still present.
            using (new FileStream(current, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                Assert.ThrowsAny<IOException>(() => writer.Append(entry, new DateTime(2026, 7, 2, 11, 0, 0)));
            }

            Assert.True(File.Exists(prior), "the earlier log must survive a failed write");
        }

        [Fact]
        public void Append_CurrentFileLargerThanCap_IsNeverDeleted()
        {
            // A single entry larger than the cap: the current file is never deleted, so it is written and
            // kept even though the stream then exceeds the cap (documented policy).
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: 0, maxTotalSizeBytes: 150);
            var writer = new RollingFileLogWriter(_dir, "", opts);
            var big = new string('z', 300) + "\n"; // ~301 bytes

            writer.Append(big, new DateTime(2026, 5, 1, 10, 0, 0));

            Assert.Equal(new[] { "20260501.log" }, LogFiles());
            Assert.True(TotalBytes() > 150);
        }

        [Fact]
        public void Append_HugeRetentionDays_DoesNotThrow_AndStillWrites()
        {
            // A retention value large enough to overflow DateTime.AddDays must be clamped, not thrown, so the
            // background log path does not swallow an exception and drop the write.
            var opts = new LogRetentionOptions(maxFileSizeBytes: 0, retentionDays: int.MaxValue, maxTotalSizeBytes: 0);
            var writer = new RollingFileLogWriter(_dir, "", opts);

            writer.Append("entry\n", new DateTime(2026, 6, 1, 10, 0, 0));

            Assert.Equal(new[] { "20260601.log" }, LogFiles());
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
