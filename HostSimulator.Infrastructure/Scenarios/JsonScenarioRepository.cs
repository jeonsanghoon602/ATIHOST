using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HostSimulator.Domain;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HostSimulator.Infrastructure.Scenarios
{
    /// <summary>Loads a scenario from JSON. Unknown properties are rejected so that typos do not pass silently.</summary>
    public sealed class JsonScenarioRepository
    {
        private const double DefaultTimeoutSeconds = 45;
        private const double DelayTimeoutMarginSeconds = 5;

        private readonly string _filePath;

        public JsonScenarioRepository(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be null or empty.", nameof(filePath));
            _filePath = filePath;
        }

        /// <exception cref="InvalidDataException">The file is missing, malformed, or violates the scenario rules.</exception>
        public ScenarioDefinition Load()
        {
            if (!File.Exists(_filePath))
                throw new InvalidDataException($"Scenario file not found: {_filePath}");

            ScenarioDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<ScenarioDto>(
                    File.ReadAllText(_filePath, Encoding.UTF8),
                    new JsonSerializerSettings
                    {
                        MissingMemberHandling = MissingMemberHandling.Error,
                        DateParseHandling = DateParseHandling.None
                    });
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Scenario file is not valid: {ex.Message}", ex);
            }
            if (dto == null)
                throw new InvalidDataException("Scenario file is empty.");

            try
            {
                var defaultTimeout = dto.DefaultTimeoutSeconds ?? DefaultTimeoutSeconds;
                var steps = (dto.Steps ?? new List<StepDto>())
                    .Select((s, i) => ToStep(s, i + 1, defaultTimeout))
                    .ToList();
                return new ScenarioDefinition(dto.Name, steps);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"Scenario content is invalid: {ex.Message}", ex);
            }
            catch (OverflowException ex)
            {
                throw new InvalidDataException($"Scenario content is invalid: {ex.Message}", ex);
            }
        }

        private static ScenarioStep ToStep(StepDto dto, int number, double defaultTimeout)
        {
            if (dto == null)
                throw new ArgumentException($"Step {number}: step is null.");
            var names = Enum.GetNames(typeof(ScenarioAction));
            var actionName = names.FirstOrDefault(n => string.Equals(n, dto.Action, StringComparison.OrdinalIgnoreCase));
            if (actionName == null)
                throw new ArgumentException($"Step {number}: unknown action '{dto.Action}'.");
            var action = (ScenarioAction)Enum.Parse(typeof(ScenarioAction), actionName);

            try
            {
                RejectUnused(dto, action);

                var delay = TimeSpan.FromSeconds(dto.Seconds ?? 0);
                var timeout = dto.TimeoutSeconds
                    ?? Math.Max(defaultTimeout, delay > TimeSpan.Zero ? delay.TotalSeconds + DelayTimeoutMarginSeconds : 0);

                var conditions = new List<FieldCondition>();
                if (action == ScenarioAction.Wait)
                    conditions.AddRange((dto.Where ?? new List<ConditionDto>())
                        .Select(c => new FieldCondition(c.Path, ToItem(c.Expected))));
                else if (action == ScenarioAction.Assert && dto.Expected != null)
                    conditions.Add(new FieldCondition(dto.Path, ToItem(dto.Expected)));

                return new ScenarioStep(
                    action,
                    TimeSpan.FromSeconds(timeout),
                    dto.Name,
                    dto.Message == null ? null : ToMessage(dto.Message),
                    dto.Stream ?? 0,
                    dto.Function ?? 0,
                    conditions,
                    action == ScenarioAction.Reply ? dto.To : dto.Source,
                    delay);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"Step {number}: {ex.Message}", ex);
            }
        }

        /// <summary>A property that the action ignores is most likely a mistake that would weaken the test.</summary>
        private static void RejectUnused(StepDto dto, ScenarioAction action)
        {
            var used = new List<string>();
            switch (action)
            {
                case ScenarioAction.Send: used.Add("message"); break;
                case ScenarioAction.Reply: used.AddRange(new[] { "message", "to" }); break;
                case ScenarioAction.Wait: used.AddRange(new[] { "stream", "function", "where" }); break;
                case ScenarioAction.Assert: used.AddRange(new[] { "source", "path", "equals" }); break;
                case ScenarioAction.Delay: used.Add("seconds"); break;
            }

            var present = new Dictionary<string, object>
            {
                { "message", dto.Message }, { "to", dto.To }, { "stream", dto.Stream }, { "function", dto.Function },
                { "where", dto.Where }, { "source", dto.Source }, { "path", dto.Path }, { "equals", dto.Expected },
                { "seconds", dto.Seconds }
            };
            var unused = present.Where(p => p.Value != null && !used.Contains(p.Key)).Select(p => p.Key).ToList();
            if (unused.Count > 0)
                throw new ArgumentException($"'{string.Join("', '", unused)}' is not used by {action}.");
        }

        private static SecsMessageData ToMessage(MessageDto dto)
        {
            if (dto.Stream == 0 || dto.Stream > 127)
                throw new ArgumentException("Message stream must be between 1 and 127.");
            return new SecsMessageData(dto.Stream, dto.Function, dto.WBit, 0,
                dto.Item == null ? null : ToItem(dto.Item));
        }

        private static SecsItemData ToItem(ItemDto dto)
        {
            if (dto == null)
                throw new ArgumentException("Item is missing.");
            if (!Enum.GetNames(typeof(SecsDataFormat)).Contains(dto.Format))
                throw new ArgumentException($"Unknown data format '{dto.Format}'.");
            var format = (SecsDataFormat)Enum.Parse(typeof(SecsDataFormat), dto.Format);

            if (format == SecsDataFormat.List)
            {
                if (dto.Value != null)
                    throw new ArgumentException("A List uses 'items', not 'value'.");
                return SecsItemData.CreateList((dto.Items ?? new List<ItemDto>()).Select(ToItem).ToArray());
            }

            if (dto.Items != null)
                throw new ArgumentException($"{format} uses 'value', not 'items'.");
            if (dto.Value == null || dto.Value.Type == JTokenType.Null)
                throw new ArgumentException($"{format} needs a 'value'.");

            switch (format)
            {
                case SecsDataFormat.Ascii:
                case SecsDataFormat.Jis8:
                    if (dto.Value.Type != JTokenType.String)
                        throw new ArgumentException($"{format} value must be a string.");
                    return SecsItemData.Create(format, (string)dto.Value);
                case SecsDataFormat.Boolean: return ToArray<bool>(format, dto.Value, JTokenType.Boolean);
                case SecsDataFormat.Binary:
                case SecsDataFormat.U1: return ToArray<byte>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.U2: return ToArray<ushort>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.U4: return ToArray<uint>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.U8: return ToArray<ulong>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.I1: return ToArray<sbyte>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.I2: return ToArray<short>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.I4: return ToArray<int>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.I8: return ToArray<long>(format, dto.Value, JTokenType.Integer);
                case SecsDataFormat.F4: return ToArray<float>(format, dto.Value, JTokenType.Integer, JTokenType.Float);
                case SecsDataFormat.F8: return ToArray<double>(format, dto.Value, JTokenType.Integer, JTokenType.Float);
                default:
                    throw new ArgumentException($"Unsupported data format '{format}'.");
            }
        }

        /// <summary>A single value and an array of values are both accepted.</summary>
        private static SecsItemData ToArray<T>(SecsDataFormat format, JToken value, params JTokenType[] allowed)
        {
            var tokens = value.Type == JTokenType.Array ? value.Children().ToArray() : new[] { value };
            if (tokens.Any(t => !allowed.Contains(t.Type)))
                throw new ArgumentException($"{format} value has the wrong JSON type.");
            return SecsItemData.Create(format, tokens.Select(t => t.ToObject<T>()).ToArray());
        }

        private sealed class ScenarioDto
        {
            public string Name { get; set; }
            public double? DefaultTimeoutSeconds { get; set; }
            public List<StepDto> Steps { get; set; }
        }

        private sealed class StepDto
        {
            public string Action { get; set; }
            public string Name { get; set; }
            public double? TimeoutSeconds { get; set; }
            public MessageDto Message { get; set; }
            public byte? Stream { get; set; }
            public byte? Function { get; set; }
            public List<ConditionDto> Where { get; set; }
            public string Source { get; set; }
            public List<int> Path { get; set; }
            [JsonProperty("equals")]
            public ItemDto Expected { get; set; }
            public string To { get; set; }
            public double? Seconds { get; set; }
        }

        private sealed class ConditionDto
        {
            public List<int> Path { get; set; }
            [JsonProperty("equals")]
            public ItemDto Expected { get; set; }
        }

        private sealed class MessageDto
        {
            public byte Stream { get; set; }
            public byte Function { get; set; }
            public bool WBit { get; set; }
            public ItemDto Item { get; set; }
        }

        private sealed class ItemDto
        {
            public string Format { get; set; }
            public JToken Value { get; set; }
            public List<ItemDto> Items { get; set; }
        }
    }
}
