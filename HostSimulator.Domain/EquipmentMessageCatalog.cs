using System;
using System.Collections.Generic;
using System.Linq;

namespace HostSimulator.Domain
{
    public sealed class CollectionEventDefinition
    {
        public uint Ceid { get; }
        public string Name { get; }
        public bool Enabled { get; }
        public IReadOnlyList<ushort> ReportIds { get; }
        public string Description { get; }

        public CollectionEventDefinition(uint ceid, string name, bool enabled, IEnumerable<ushort> reportIds, string description)
        {
            Ceid = ceid;
            Name = name ?? string.Empty;
            Enabled = enabled;
            ReportIds = (reportIds ?? Enumerable.Empty<ushort>()).ToList().AsReadOnly();
            Description = description ?? string.Empty;
        }
    }

    public sealed class ReportDefinition
    {
        public ushort ReportId { get; }
        public IReadOnlyList<uint> VariableIds { get; }

        public ReportDefinition(ushort reportId, IEnumerable<uint> variableIds)
        {
            ReportId = reportId;
            VariableIds = (variableIds ?? Enumerable.Empty<uint>()).ToList().AsReadOnly();
        }
    }

    public sealed class VariableDefinition
    {
        public uint Vid { get; }
        public string Name { get; }
        /// <summary>SecsDataFormat.List for LIST variables.</summary>
        public SecsDataFormat Format { get; }
        /// <summary>SV, DVVAL or ECV as written in the Interface Specification.</summary>
        public string Classification { get; }

        public VariableDefinition(uint vid, string name, SecsDataFormat format, string classification)
        {
            Vid = vid;
            Name = name ?? string.Empty;
            Format = format;
            Classification = classification ?? string.Empty;
        }
    }

    public sealed class RemoteCommandParameterDefinition
    {
        public string Name { get; }
        public SecsDataFormat Format { get; }
        public bool Required { get; }

        public RemoteCommandParameterDefinition(string name, SecsDataFormat format, bool required)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Parameter name is required.", nameof(name));
            Name = name;
            Format = format;
            Required = required;
        }
    }

    public sealed class RemoteCommandDefinition
    {
        public string Name { get; }
        public IReadOnlyList<RemoteCommandParameterDefinition> Parameters { get; }

        public RemoteCommandDefinition(string name, IEnumerable<RemoteCommandParameterDefinition> parameters)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("RCMD name is required.", nameof(name));
            Name = name;
            Parameters = (parameters ?? Enumerable.Empty<RemoteCommandParameterDefinition>()).ToList().AsReadOnly();
        }
    }

    public sealed class AlarmDefinition
    {
        public uint Alid { get; }
        public string Text { get; }

        /// <summary>Alarm category code (ALCD bits 7-1).</summary>
        public byte Category { get; }
        public bool Enabled { get; }

        public AlarmDefinition(uint alid, string text, byte category = 0, bool enabled = true)
        {
            Alid = alid;
            Text = text ?? string.Empty;
            Category = category;
            Enabled = enabled;
        }
    }

    /// <summary>
    /// Equipment-specific message definitions, kept out of code so they can follow the Interface Specification.
    /// </summary>
    public sealed class EquipmentMessageCatalog
    {
        private readonly Dictionary<uint, CollectionEventDefinition> _events;
        private readonly Dictionary<ushort, ReportDefinition> _reports;
        private readonly Dictionary<uint, VariableDefinition> _variables;
        private readonly Dictionary<string, RemoteCommandDefinition> _commands;
        private readonly Dictionary<uint, AlarmDefinition> _alarms;
        private readonly Dictionary<string, bool> _autoReply;
        private readonly object _autoReplyLock = new object();

        public string Name { get; }
        public IReadOnlyCollection<CollectionEventDefinition> Events => _events.Values;
        public IReadOnlyCollection<ReportDefinition> Reports => _reports.Values;
        public IReadOnlyCollection<VariableDefinition> Variables => _variables.Values;
        public IReadOnlyCollection<RemoteCommandDefinition> RemoteCommands => _commands.Values;
        public IReadOnlyCollection<AlarmDefinition> Alarms => _alarms.Values;

        public EquipmentMessageCatalog(
            string name,
            IEnumerable<CollectionEventDefinition> events,
            IEnumerable<ReportDefinition> reports,
            IEnumerable<VariableDefinition> variables,
            IEnumerable<RemoteCommandDefinition> remoteCommands,
            IEnumerable<AlarmDefinition> alarms,
            IDictionary<string, bool> autoReply)
        {
            Name = name ?? string.Empty;
            _events = ToMap(events, e => e.Ceid, "CEID");
            _reports = ToMap(reports, r => r.ReportId, "RPTID");
            _variables = ToMap(variables, v => v.Vid, "VID");
            _commands = ToMap(remoteCommands, c => c.Name, "RCMD");
            _alarms = ToMap(alarms, a => a.Alid, "ALID");
            _autoReply = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (autoReply != null)
                foreach (var kv in autoReply)
                    _autoReply[kv.Key] = kv.Value;
        }

        private static Dictionary<TKey, T> ToMap<TKey, T>(IEnumerable<T> items, Func<T, TKey> key, string label)
        {
            var map = new Dictionary<TKey, T>();
            foreach (var item in items ?? Enumerable.Empty<T>())
            {
                var k = key(item);
                if (map.ContainsKey(k))
                    throw new ArgumentException($"Duplicate {label} in catalog: {k}");
                map[k] = item;
            }
            return map;
        }

        public bool TryGetEvent(uint ceid, out CollectionEventDefinition definition) => _events.TryGetValue(ceid, out definition);
        public bool TryGetReport(ushort reportId, out ReportDefinition definition) => _reports.TryGetValue(reportId, out definition);
        public bool TryGetVariable(uint vid, out VariableDefinition definition) => _variables.TryGetValue(vid, out definition);
        public bool TryGetAlarm(uint alid, out AlarmDefinition definition) => _alarms.TryGetValue(alid, out definition);

        public bool TryGetRemoteCommand(string name, out RemoteCommandDefinition definition)
        {
            if (name == null)
            {
                definition = null;
                return false;
            }
            return _commands.TryGetValue(name, out definition);
        }

        /// <summary>Auto reply is off unless the catalog or SetAutoReply enables it.</summary>
        public bool IsAutoReplyEnabled(byte stream, byte function)
        {
            lock (_autoReplyLock)
                return _autoReply.TryGetValue(Key(stream, function), out var enabled) && enabled;
        }

        public void SetAutoReply(byte stream, byte function, bool enabled)
        {
            lock (_autoReplyLock)
                _autoReply[Key(stream, function)] = enabled;
        }

        public IReadOnlyDictionary<string, bool> GetAutoReplySettings()
        {
            lock (_autoReplyLock)
                return new Dictionary<string, bool>(_autoReply, StringComparer.OrdinalIgnoreCase);
        }

        private static string Key(byte stream, byte function) => $"S{stream}F{function}";
    }
}
