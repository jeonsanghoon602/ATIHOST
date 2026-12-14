using System;
using System.Collections.Generic;
using System.Linq;

namespace HostSimulator.Domain
{
    public sealed class ReportData
    {
        public ushort ReportId { get; }
        public bool IsDefined { get; }
        public IReadOnlyList<SecsItemData> Values { get; }
        /// <summary>Variable names aligned with Values; empty when the report is not in the catalog.</summary>
        public IReadOnlyList<string> VariableNames { get; }

        public ReportData(ushort reportId, bool isDefined, IList<SecsItemData> values, IList<string> variableNames)
        {
            ReportId = reportId;
            IsDefined = isDefined;
            Values = new List<SecsItemData>(values).AsReadOnly();
            VariableNames = new List<string>(variableNames).AsReadOnly();
        }
    }

    public sealed class EventReport
    {
        public uint DataId { get; }
        public uint Ceid { get; }
        public bool IsKnownEvent { get; }
        public string EventName { get; }
        public IReadOnlyList<ReportData> Reports { get; }

        public EventReport(uint dataId, uint ceid, bool isKnownEvent, string eventName, IList<ReportData> reports)
        {
            DataId = dataId;
            Ceid = ceid;
            IsKnownEvent = isKnownEvent;
            EventName = eventName ?? string.Empty;
            Reports = new List<ReportData>(reports).AsReadOnly();
        }
    }

    public sealed class AlarmReport
    {
        public byte AlarmCode { get; }
        public bool IsSet => (AlarmCode & 0x80) != 0;
        public byte Category => (byte)(AlarmCode & 0x7F);
        public uint Alid { get; }
        public string Text { get; }
        public bool IsKnownAlarm { get; }

        public AlarmReport(byte alarmCode, uint alid, string text, bool isKnownAlarm)
        {
            AlarmCode = alarmCode;
            Alid = alid;
            Text = text ?? string.Empty;
            IsKnownAlarm = isKnownAlarm;
        }
    }

    public sealed class RemoteCommandRequest
    {
        public string Rcmd { get; }
        public IReadOnlyList<KeyValuePair<string, SecsItemData>> Parameters { get; }

        public RemoteCommandRequest(string rcmd, IEnumerable<KeyValuePair<string, SecsItemData>> parameters)
        {
            Rcmd = rcmd ?? string.Empty;
            Parameters = (parameters ?? Enumerable.Empty<KeyValuePair<string, SecsItemData>>()).ToList().AsReadOnly();
        }
    }

    public sealed class ParameterAck
    {
        public string Name { get; }
        public byte Cpack { get; }

        public ParameterAck(string name, byte cpack)
        {
            Name = name;
            Cpack = cpack;
        }
    }

    public sealed class RemoteCommandValidation
    {
        public const byte HcackAcknowledged = 0;
        public const byte HcackCommandNotExist = 1;
        public const byte HcackParameterInvalid = 3;
        public const byte CpackNameNotExist = 1;
        public const byte CpackIllegalValue = 2;
        public const byte CpackIllegalFormat = 3;

        public byte Hcack { get; }
        public IReadOnlyList<ParameterAck> ParameterErrors { get; }
        public bool IsValid => Hcack == HcackAcknowledged;

        public RemoteCommandValidation(byte hcack, IEnumerable<ParameterAck> errors)
        {
            Hcack = hcack;
            ParameterErrors = (errors ?? Enumerable.Empty<ParameterAck>()).ToList().AsReadOnly();
        }
    }

    public sealed class ParseResult<T> where T : class
    {
        public T Value { get; }
        public IReadOnlyList<string> Errors { get; }
        public bool IsValid => Value != null && Errors.Count == 0;

        public ParseResult(T value, IEnumerable<string> errors)
        {
            Value = value;
            Errors = (errors ?? Enumerable.Empty<string>()).ToList().AsReadOnly();
        }
    }

    /// <summary>
    /// Interprets and validates S2F41, S5F1 and S6F11 against an equipment catalog.
    /// Item formats follow the Data Item Dictionary of the Interface Specification
    /// (DATAID/RPTID = U2, CEID = U4, ALID = U2, ALCD = B, RCMD/CPNAME = A).
    /// </summary>
    public sealed class MessageInterpreter
    {
        private readonly EquipmentMessageCatalog _catalog;

        public MessageInterpreter(EquipmentMessageCatalog catalog)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public ParseResult<EventReport> ParseEventReport(SecsMessageData message)
        {
            var errors = new List<string>();
            if (!Is(message, 6, 11))
                return new ParseResult<EventReport>(null, new[] { "Message is not S6F11." });

            var root = message.Item;
            if (root == null || root.Format != SecsDataFormat.List || root.Children.Count != 3)
                return new ParseResult<EventReport>(null, new[] { "S6F11 must be L:3 {DATAID, CEID, L:a reports}." });

            if (!TryUnsigned(root.Children[0], SecsDataFormat.U2, out var dataId))
                errors.Add("S6F11 DATAID must be a single U2.");
            if (!TryUnsigned(root.Children[1], SecsDataFormat.U4, out var ceid))
                errors.Add("S6F11 CEID must be a single U4.");
            var list = root.Children[2];
            if (list.Format != SecsDataFormat.List)
                errors.Add("S6F11 report list must be a List.");
            if (errors.Count > 0)
                return new ParseResult<EventReport>(null, errors);

            var known = _catalog.TryGetEvent((uint)ceid, out var eventDef);
            var reports = new List<ReportData>();
            foreach (var rpt in list.Children)
            {
                if (rpt.Format != SecsDataFormat.List || rpt.Children.Count != 2
                    || !TryUnsigned(rpt.Children[0], SecsDataFormat.U2, out var rptId)
                    || rpt.Children[1].Format != SecsDataFormat.List)
                {
                    errors.Add("S6F11 report must be L:2 {RPTID (U2), L:b values}.");
                    continue;
                }

                // Only the catalog's default links are accepted; host-defined links (S2F33/S2F35) are not tracked.
                if (known && !eventDef.ReportIds.Contains((ushort)rptId))
                    errors.Add($"RPTID {rptId} is not linked to CEID {ceid}.");

                var values = rpt.Children[1].Children.ToList();
                var names = new List<string>();
                var defined = _catalog.TryGetReport((ushort)rptId, out var rptDef);
                if (defined)
                {
                    if (rptDef.VariableIds.Count != values.Count)
                        errors.Add($"RPTID {rptId} expects {rptDef.VariableIds.Count} values but received {values.Count}.");
                    else
                        for (var i = 0; i < values.Count; i++)
                        {
                            var vid = rptDef.VariableIds[i];
                            if (_catalog.TryGetVariable(vid, out var varDef))
                            {
                                names.Add(varDef.Name);
                                if (!FormatMatches(values[i], varDef.Format))
                                    errors.Add($"RPTID {rptId} VID {vid} ({varDef.Name}) expects {varDef.Format} but received {values[i].Format}.");
                            }
                            else
                                names.Add("VID" + vid);
                        }
                }
                reports.Add(new ReportData((ushort)rptId, defined, values, names));
            }

            return new ParseResult<EventReport>(
                new EventReport((uint)dataId, (uint)ceid, known, known ? eventDef.Name : string.Empty, reports), errors);
        }

        public ParseResult<AlarmReport> ParseAlarmReport(SecsMessageData message)
        {
            if (!Is(message, 5, 1))
                return new ParseResult<AlarmReport>(null, new[] { "Message is not S5F1." });

            var root = message.Item;
            if (root == null || root.Format != SecsDataFormat.List || root.Children.Count != 3)
                return new ParseResult<AlarmReport>(null, new[] { "S5F1 must be L:3 {ALCD, ALID, ALTX}." });

            var errors = new List<string>();
            var alcd = root.Children[0];
            if (alcd.Format != SecsDataFormat.Binary || !(alcd.Value is byte[] b) || b.Length != 1)
                errors.Add("S5F1 ALCD must be a single byte.");
            if (!TryUnsigned(root.Children[1], SecsDataFormat.U2, out var alid))
                errors.Add("S5F1 ALID must be a single U2.");
            if (root.Children[2].Format != SecsDataFormat.Ascii)
                errors.Add("S5F1 ALTX must be ASCII.");
            if (errors.Count > 0)
                return new ParseResult<AlarmReport>(null, errors);

            var known = _catalog.TryGetAlarm((uint)alid, out _);
            return new ParseResult<AlarmReport>(
                new AlarmReport(((byte[])alcd.Value)[0], (uint)alid, (string)root.Children[2].Value, known), null);
        }

        public ParseResult<RemoteCommandRequest> ParseRemoteCommand(SecsMessageData message)
        {
            if (!Is(message, 2, 41))
                return new ParseResult<RemoteCommandRequest>(null, new[] { "Message is not S2F41." });

            var root = message.Item;
            if (root == null || root.Format != SecsDataFormat.List || root.Children.Count != 2
                || root.Children[0].Format != SecsDataFormat.Ascii
                || root.Children[1].Format != SecsDataFormat.List)
                return new ParseResult<RemoteCommandRequest>(null, new[] { "S2F41 must be L:2 {RCMD, L:n {L:2 {CPNAME, CPVAL}}}." });

            var parameters = new List<KeyValuePair<string, SecsItemData>>();
            foreach (var p in root.Children[1].Children)
            {
                if (p.Format != SecsDataFormat.List || p.Children.Count != 2 || p.Children[0].Format != SecsDataFormat.Ascii)
                    return new ParseResult<RemoteCommandRequest>(null, new[] { "S2F41 parameter must be L:2 {CPNAME, CPVAL}." });
                parameters.Add(new KeyValuePair<string, SecsItemData>((string)p.Children[0].Value, p.Children[1]));
            }
            return new ParseResult<RemoteCommandRequest>(new RemoteCommandRequest((string)root.Children[0].Value, parameters), null);
        }

        /// <summary>Validates RCMD and parameters; the result carries the HCACK/CPACK the equipment is expected to answer.</summary>
        public RemoteCommandValidation ValidateRemoteCommand(RemoteCommandRequest request)
        {
            if (request == null)
                throw new ArgumentNullException(nameof(request));

            if (!_catalog.TryGetRemoteCommand(request.Rcmd, out var def))
                return new RemoteCommandValidation(RemoteCommandValidation.HcackCommandNotExist, null);

            var errors = new List<ParameterAck>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in request.Parameters)
            {
                var pd = def.Parameters.FirstOrDefault(x => x.Name == p.Key);
                if (pd == null)
                    errors.Add(new ParameterAck(p.Key, RemoteCommandValidation.CpackNameNotExist));
                else if (!seen.Add(p.Key) || !FormatMatches(p.Value, pd.Format))
                    errors.Add(new ParameterAck(p.Key, RemoteCommandValidation.CpackIllegalFormat));
            }
            foreach (var pd in def.Parameters.Where(x => x.Required))
                if (!request.Parameters.Any(x => x.Key == pd.Name))
                    errors.Add(new ParameterAck(pd.Name, RemoteCommandValidation.CpackIllegalValue));

            return new RemoteCommandValidation(
                errors.Count == 0 ? RemoteCommandValidation.HcackAcknowledged : RemoteCommandValidation.HcackParameterInvalid,
                errors);
        }

        /// <summary>Builds a validated S2F41; returns errors instead of a message when RCMD or parameters violate the catalog.</summary>
        public ParseResult<SecsMessageData> BuildRemoteCommand(string rcmd, IEnumerable<KeyValuePair<string, SecsItemData>> parameters)
        {
            var request = new RemoteCommandRequest(rcmd, parameters);
            var validation = ValidateRemoteCommand(request);
            if (!validation.IsValid)
            {
                var errors = new List<string>();
                if (validation.Hcack == RemoteCommandValidation.HcackCommandNotExist)
                    errors.Add($"RCMD '{rcmd}' is not defined in the catalog.");
                errors.AddRange(validation.ParameterErrors.Select(e => $"Parameter '{e.Name}' rejected (CPACK={e.Cpack})."));
                return new ParseResult<SecsMessageData>(null, errors);
            }

            var cps = request.Parameters
                .Select(p => SecsItemData.CreateList(SecsItemData.Ascii(p.Key), p.Value))
                .ToArray();
            var item = SecsItemData.CreateList(SecsItemData.Ascii(rcmd), SecsItemData.CreateList(cps));
            return new ParseResult<SecsMessageData>(new SecsMessageData(2, 41, true, 0, item), null);
        }

        private static bool Is(SecsMessageData m, byte stream, byte function)
        {
            return m != null && m.Stream == stream && m.Function == function;
        }

        private static bool FormatMatches(SecsItemData item, SecsDataFormat expected)
        {
            return item != null && item.Format == expected;
        }

        private static bool TryUnsigned(SecsItemData item, SecsDataFormat expected, out ulong value)
        {
            value = 0;
            if (item == null || item.Format != expected) return false;
            switch (item.Value)
            {
                case ushort[] s when s.Length == 1: value = s[0]; return true;
                case uint[] i when i.Length == 1: value = i[0]; return true;
                default: return false;
            }
        }
    }
}
