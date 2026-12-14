using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HostSimulator.Domain;
using Newtonsoft.Json;

namespace HostSimulator.Infrastructure.Catalog
{
    public sealed class JsonCatalogRepository
    {
        private readonly string _filePath;

        public JsonCatalogRepository(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("File path must not be null or empty.", nameof(filePath));
            _filePath = filePath;
        }

        /// <exception cref="InvalidDataException">The file is missing, malformed, or violates the catalog rules.</exception>
        public EquipmentMessageCatalog Load()
        {
            if (!File.Exists(_filePath))
                throw new InvalidDataException($"Catalog file not found: {_filePath}");

            CatalogDto dto;
            try
            {
                dto = JsonConvert.DeserializeObject<CatalogDto>(File.ReadAllText(_filePath, Encoding.UTF8));
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException($"Catalog file is not valid JSON: {ex.Message}", ex);
            }
            if (dto == null)
                throw new InvalidDataException("Catalog file is empty.");

            try
            {
                return new EquipmentMessageCatalog(
                    dto.Name,
                    (dto.Events ?? new List<EventDto>()).Select(e => new CollectionEventDefinition(
                        e.Ceid, e.Name, e.Enabled, (e.ReportIds ?? new List<uint>()).Select(ToReportId), e.Description)),
                    (dto.Reports ?? new List<ReportDto>()).Select(r => new ReportDefinition(
                        ToReportId(r.ReportId), r.VariableIds ?? new List<uint>())),
                    (dto.Variables ?? new List<VariableDto>()).Select(v => new VariableDefinition(
                        v.Vid, v.Name, ParseFormat(v.Format, "VID " + v.Vid), v.Classification)),
                    (dto.RemoteCommands ?? new List<RemoteCommandDto>()).Select(c => new RemoteCommandDefinition(
                        c.Name,
                        (c.Parameters ?? new List<ParameterDto>()).Select(p => new RemoteCommandParameterDefinition(
                            p.Name, ParseFormat(p.Format, "RCMD " + c.Name), p.Required)))),
                    (dto.Alarms ?? new List<AlarmDto>()).Select(a => new AlarmDefinition(a.Alid, a.Text, a.Category, a.Enabled)),
                    dto.AutoReply);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"Catalog content is invalid: {ex.Message}", ex);
            }
        }

        private static ushort ToReportId(uint id)
        {
            if (id > ushort.MaxValue)
                throw new ArgumentException($"RPTID out of range: {id}");
            return (ushort)id;
        }

        private static SecsDataFormat ParseFormat(string text, string owner)
        {
            if (!Enum.TryParse(text, false, out SecsDataFormat format))
                throw new ArgumentException($"Unknown data format '{text}' for {owner}.");
            return format;
        }

        private sealed class CatalogDto
        {
            public string Name { get; set; }
            public Dictionary<string, bool> AutoReply { get; set; }
            public List<EventDto> Events { get; set; }
            public List<ReportDto> Reports { get; set; }
            public List<VariableDto> Variables { get; set; }
            public List<RemoteCommandDto> RemoteCommands { get; set; }
            public List<AlarmDto> Alarms { get; set; }
        }

        private sealed class EventDto
        {
            public uint Ceid { get; set; }
            public string Name { get; set; }
            public bool Enabled { get; set; }
            public List<uint> ReportIds { get; set; }
            public string Description { get; set; }
        }

        private sealed class ReportDto
        {
            public uint ReportId { get; set; }
            public List<uint> VariableIds { get; set; }
        }

        private sealed class VariableDto
        {
            public uint Vid { get; set; }
            public string Name { get; set; }
            public string Format { get; set; }
            public string Classification { get; set; }
        }

        private sealed class RemoteCommandDto
        {
            public string Name { get; set; }
            public List<ParameterDto> Parameters { get; set; }
        }

        private sealed class ParameterDto
        {
            public string Name { get; set; }
            public string Format { get; set; }
            public bool Required { get; set; }
        }

        private sealed class AlarmDto
        {
            public uint Alid { get; set; }
            public byte Category { get; set; }
            public bool Enabled { get; set; }
            public string Text { get; set; }
        }
    }
}
