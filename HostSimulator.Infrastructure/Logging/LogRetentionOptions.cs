using HostSimulator.Domain;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Limits on how large and how long log files are kept, so a long-running field deployment does not
    /// fill the disk (HOST-011: 로그 파일 크기와 보관 기간이 제한된다).
    /// <list type="bullet">
    /// <item><see cref="MaxFileSizeBytes"/>: a single log file is rolled to a new indexed file once it
    /// would exceed this size. 0 or less disables size rolling.</item>
    /// <item><see cref="RetentionDays"/>: files whose date is older than this many days are deleted.
    /// 0 or less disables age-based deletion.</item>
    /// <item><see cref="MaxTotalSizeBytes"/>: once the files for a log stream exceed this total, the oldest
    /// are deleted until the total is back under the cap (the current file is never deleted). 0 or less
    /// disables the total-size cap.</item>
    /// </list>
    /// </summary>
    public sealed class LogRetentionOptions
    {
        public const long DefaultMaxFileSizeBytes = 10L * 1024 * 1024;        // 10 MB
        public const int DefaultRetentionDays = 30;
        public const long DefaultMaxTotalSizeBytes = 1024L * 1024 * 1024;     // 1 GB

        /// <summary>Largest accepted value for a size setting, in MB (1 TiB). Converts to bytes without
        /// overflowing a <see cref="long"/>. A configured value above this falls back to the default.</summary>
        public const long MaxSizeMegabytes = 1024L * 1024;                    // 1 TiB
        /// <summary>Largest accepted retention period, in days (~100 years). Keeps the age cutoff within
        /// <see cref="System.DateTime"/> range. A configured value above this falls back to the default.</summary>
        public const int MaxRetentionDays = 36500;

        public LogRetentionOptions(long maxFileSizeBytes, int retentionDays, long maxTotalSizeBytes)
        {
            MaxFileSizeBytes = maxFileSizeBytes;
            RetentionDays = retentionDays;
            MaxTotalSizeBytes = maxTotalSizeBytes;
        }

        public long MaxFileSizeBytes { get; }
        public int RetentionDays { get; }
        public long MaxTotalSizeBytes { get; }

        public bool SizeRollingEnabled => MaxFileSizeBytes > 0;
        public bool AgeDeletionEnabled => RetentionDays > 0;
        public bool TotalSizeCapEnabled => MaxTotalSizeBytes > 0;

        public static LogRetentionOptions Default =>
            new LogRetentionOptions(DefaultMaxFileSizeBytes, DefaultRetentionDays, DefaultMaxTotalSizeBytes);

        /// <summary>
        /// Builds the policy from application settings, falling back to the documented defaults for missing,
        /// non-numeric, negative or out-of-range values. This matters because an out-of-range value must not
        /// silently disable a limit or make the writer throw (and the app's background log path would then
        /// swallow the error and drop logs). Keys (all optional):
        /// <c>LogMaxFileSizeMB</c> and <c>LogMaxTotalSizeMB</c> accept 0..<see cref="MaxSizeMegabytes"/>;
        /// <c>LogRetentionDays</c> accepts 0..<see cref="MaxRetentionDays"/>. A value of 0 disables the
        /// corresponding limit.
        /// </summary>
        public static LogRetentionOptions FromSettings(ISettingsProvider settings)
        {
            if (settings == null)
                return Default;

            var maxFileMb = ParseMegabytes(settings.GetSetting("LogMaxFileSizeMB", null), DefaultMaxFileSizeBytes / (1024 * 1024));
            var retentionDays = ParseDays(settings.GetSetting("LogRetentionDays", null), DefaultRetentionDays);
            var maxTotalMb = ParseMegabytes(settings.GetSetting("LogMaxTotalSizeMB", null), DefaultMaxTotalSizeBytes / (1024 * 1024));

            return new LogRetentionOptions(maxFileMb * 1024 * 1024, retentionDays, maxTotalMb * 1024 * 1024);
        }

        private static long ParseMegabytes(string text, long fallback)
        {
            return long.TryParse(text, out var value) && value >= 0 && value <= MaxSizeMegabytes ? value : fallback;
        }

        private static int ParseDays(string text, int fallback)
        {
            return int.TryParse(text, out var value) && value >= 0 && value <= MaxRetentionDays ? value : fallback;
        }
    }
}
