using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HostSimulator.Infrastructure.Logging
{
    /// <summary>
    /// Appends text to dated log files for one log stream and enforces a <see cref="LogRetentionOptions"/>
    /// policy: it rolls the current file to an indexed sibling once it would exceed the per-file size cap,
    /// and deletes old files by age and by total size so a long-running deployment cannot fill the disk
    /// (HOST-011).
    /// <para>
    /// Files are named <c>{prefix}{yyyyMMdd}.log</c>, then <c>{prefix}{yyyyMMdd}.1.log</c>,
    /// <c>{prefix}{yyyyMMdd}.2.log</c>, ... as the day's file rolls. Each stream only ever reads, rolls or
    /// deletes files that match its own prefix and this name pattern, so two writers sharing a directory
    /// (the event log and the message log) never disturb each other's files.
    /// </para>
    /// Instances are thread-safe; every public operation is serialized on an internal lock.
    /// </summary>
    public sealed class RollingFileLogWriter
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        private readonly string _directory;
        private readonly string _prefix;
        private readonly LogRetentionOptions _options;
        private readonly Regex _namePattern;
        private readonly object _lock = new object();

        private DateTime _currentDate = DateTime.MinValue;
        private int _currentIndex;
        private string _currentPath;
        private long _currentSize;

        public RollingFileLogWriter(string directory, string filePrefix, LogRetentionOptions options)
        {
            _directory = directory ?? throw new ArgumentNullException(nameof(directory));
            _prefix = filePrefix ?? string.Empty;
            _options = options ?? LogRetentionOptions.Default;
            Directory.CreateDirectory(_directory);
            _namePattern = new Regex(
                "^" + Regex.Escape(_prefix) + @"(\d{8})(?:\.(\d+))?\.log$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        /// <summary>Appends <paramref name="content"/>, rolling the file and applying retention as needed.</summary>
        public void Append(string content, DateTime now)
        {
            if (string.IsNullOrEmpty(content))
                return;

            lock (_lock)
            {
                if (now.Date != _currentDate)
                {
                    _currentDate = now.Date;
                    InitForDate(now.Date);
                }

                var bytes = Utf8NoBom.GetByteCount(content);
                if (_options.SizeRollingEnabled && _currentSize > 0 && _currentSize + bytes > _options.MaxFileSizeBytes)
                    RollToNextIndex();

                File.AppendAllText(_currentPath, content, Utf8NoBom);
                _currentSize += bytes;
            }
        }

        private void InitForDate(DateTime date)
        {
            // Continue the latest existing file for this date rather than overwriting history.
            _currentIndex = HighestIndexForDate(date);
            _currentPath = BuildPath(date, _currentIndex);
            _currentSize = FileLength(_currentPath);

            if (_options.SizeRollingEnabled && _currentSize > 0 && _currentSize >= _options.MaxFileSizeBytes)
                RollToNextIndex();
            else
                Cleanup(date);
        }

        private void RollToNextIndex()
        {
            _currentIndex++;
            _currentPath = BuildPath(_currentDate, _currentIndex);
            _currentSize = FileLength(_currentPath);
            Cleanup(_currentDate);
        }

        private int HighestIndexForDate(DateTime date)
        {
            var highest = 0;
            foreach (var file in EnumerateStreamFiles())
            {
                if (TryParseName(Path.GetFileName(file.Path), out var fileDate, out var index)
                    && fileDate == date.Date && index > highest)
                {
                    highest = index;
                }
            }
            return highest;
        }

        private void Cleanup(DateTime today)
        {
            if (!_options.AgeDeletionEnabled && !_options.TotalSizeCapEnabled)
                return;

            List<LogFile> files;
            try
            {
                files = EnumerateStreamFiles().ToList();
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            if (_options.AgeDeletionEnabled)
            {
                var cutoff = today.Date.AddDays(-_options.RetentionDays);
                foreach (var file in files.Where(f => f.Date < cutoff).ToList())
                {
                    if (TryDelete(file.Path))
                        files.Remove(file);
                }
            }

            if (_options.TotalSizeCapEnabled)
            {
                var total = files.Sum(f => f.Length);
                if (total <= _options.MaxTotalSizeBytes)
                    return;

                // Oldest first (by date, then roll index); never delete the file being written.
                foreach (var file in files.OrderBy(f => f.Date).ThenBy(f => f.Index))
                {
                    if (total <= _options.MaxTotalSizeBytes)
                        break;
                    if (IsCurrentFile(file.Path))
                        continue;
                    if (TryDelete(file.Path))
                        total -= file.Length;
                }
            }
        }

        private IEnumerable<LogFile> EnumerateStreamFiles()
        {
            foreach (var path in Directory.EnumerateFiles(_directory, "*.log"))
            {
                var name = Path.GetFileName(path);
                if (!TryParseName(name, out var date, out var index))
                    continue;

                long length;
                try { length = new FileInfo(path).Length; }
                catch { continue; }

                yield return new LogFile(path, date, index, length);
            }
        }

        private bool TryParseName(string fileName, out DateTime date, out int index)
        {
            date = DateTime.MinValue;
            index = 0;
            var match = _namePattern.Match(fileName);
            if (!match.Success)
                return false;

            if (!DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return false;

            if (match.Groups[2].Success)
                int.TryParse(match.Groups[2].Value, out index);

            return true;
        }

        private string BuildPath(DateTime date, int index)
        {
            var name = index <= 0
                ? $"{_prefix}{date:yyyyMMdd}.log"
                : $"{_prefix}{date:yyyyMMdd}.{index}.log";
            return Path.Combine(_directory, name);
        }

        private bool IsCurrentFile(string path)
        {
            return _currentPath != null
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_currentPath), StringComparison.OrdinalIgnoreCase);
        }

        private static long FileLength(string path)
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
            catch { return 0; }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch
            {
                // A file held open or removed concurrently must not break logging.
                return false;
            }
        }

        private sealed class LogFile
        {
            public LogFile(string path, DateTime date, int index, long length)
            {
                Path = path;
                Date = date;
                Index = index;
                Length = length;
            }

            public string Path { get; }
            public DateTime Date { get; }
            public int Index { get; }
            public long Length { get; }
        }
    }
}
