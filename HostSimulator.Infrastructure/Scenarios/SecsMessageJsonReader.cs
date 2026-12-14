using System;
using System.Collections.Generic;
using System.Linq;
using HostSimulator.Domain;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HostSimulator.Infrastructure.Scenarios
{
    /// <summary>
    /// Parses a single SECS-II message from JSON for manual sending. The JSON shape matches the
    /// <c>message</c> object used in scenario files:
    /// <code>{ "stream": 2, "function": 41, "wBit": true, "item": { "format": "List", "items": [ ... ] } }</code>
    /// Unknown properties are rejected so that a typo cannot silently weaken the message.
    /// </summary>
    public static class SecsMessageJsonReader
    {
        /// <exception cref="ArgumentException">The text is empty, malformed, or violates the message rules.</exception>
        public static SecsMessageData Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Message JSON is empty.");

            MessageDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<MessageDto>(
                    json,
                    new JsonSerializerSettings
                    {
                        MissingMemberHandling = MissingMemberHandling.Error,
                        DateParseHandling = DateParseHandling.None
                    });
            }
            catch (JsonException ex)
            {
                throw new ArgumentException($"Message JSON is not valid: {ex.Message}", ex);
            }

            if (dto == null)
                throw new ArgumentException("Message JSON is empty.");

            try
            {
                return ToMessage(dto);
            }
            catch (OverflowException ex)
            {
                throw new ArgumentException($"Message content is invalid: {ex.Message}", ex);
            }
        }

        private static SecsMessageData ToMessage(MessageDto dto)
        {
            if (dto.Stream == 0 || dto.Stream > 127)
                throw new ArgumentException("Message stream must be between 1 and 127.");
            return new SecsMessageData(
                dto.Stream,
                dto.Function,
                dto.WBit,
                0,
                dto.Item == null ? null : ToItem(dto.Item));
        }

        private static SecsItemData ToItem(ItemDto dto)
        {
            if (dto == null)
                throw new ArgumentException("Item is missing.");
            if (dto.Format == null || !Enum.GetNames(typeof(SecsDataFormat)).Contains(dto.Format))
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
