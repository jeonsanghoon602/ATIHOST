using System;
using System.IO;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Scenarios;
using Xunit;

namespace HostSimulator.Tests
{
    public class ScenarioRepositoryTests
    {
        private static ScenarioDefinition Load(string json)
        {
            var path = Path.GetTempFileName();
            try
            {
                File.WriteAllText(path, json.Replace('\'', '"'));
                return new JsonScenarioRepository(path).Load();
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string Scenario(string steps) => "{ 'name': 't', 'steps': [" + steps + "] }";

        private const string Wait = "{ 'action': 'wait', 'name': 'e', 'stream': 6, 'function': 11 }";

        [Fact]
        public void Load_ReadsStepsValuesAndTimeouts()
        {
            var scenario = Load(
                "{ 'name': 't', 'defaultTimeoutSeconds': 7, 'steps': ["
                + "{ 'action': 'CONNECT' },"
                + "{ 'action': 'wait', 'stream': 6, 'function': 11, 'timeoutSeconds': 0.5,"
                + "  'where': [ { 'path': [1], 'equals': { 'format': 'U4', 'value': [1320] } } ] },"
                + "{ 'action': 'assert', 'path': [0], 'equals': { 'format': 'Ascii', 'value': '2026-01-01T00:00:00' } },"
                + "{ 'action': 'delay', 'seconds': 30 } ] }");

            Assert.Equal(TimeSpan.FromSeconds(7), scenario.Steps[0].Timeout);
            Assert.Equal(TimeSpan.FromSeconds(0.5), scenario.Steps[1].Timeout);
            Assert.True(SecsItemFields.AreEqual(SecsItemData.U4(1320), scenario.Steps[1].Conditions[0].Expected));
            Assert.Equal("2026-01-01T00:00:00", scenario.Steps[2].Conditions[0].Expected.Value);
            Assert.Equal(TimeSpan.FromSeconds(35), scenario.Steps[3].Timeout);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{ 'action': 'jump' }")]
        [InlineData("{ 'action': '0' }")]
        [InlineData("{ 'action': 'connect', 'timeoutSecond': 1 }")]
        [InlineData("{ 'action': 'connect', 'timeoutSeconds': 0 }")]
        [InlineData("{ 'action': 'connect', 'timeoutSeconds': 3601 }")]
        [InlineData("{ 'action': 'connect', 'seconds': 1 }")]
        [InlineData("{ 'action': 'delay' }")]
        [InlineData("{ 'action': 'delay', 'seconds': 10, 'timeoutSeconds': 1 }")]
        [InlineData("{ 'action': 'delay', 'seconds': 10, 'timeoutSeconds': 10 }")]
        [InlineData("{ 'action': 'send' }")]
        [InlineData("{ 'action': 'send', 'message': { 'stream': 1, 'function': 2 } }")]
        [InlineData("{ 'action': 'send', 'message': { 'stream': 1, 'function': 1, 'item': { 'format': 'U1', 'value': 256 } } }")]
        [InlineData("{ 'action': 'send', 'message': { 'stream': 1, 'function': 1, 'item': { 'format': 'U4', 'value': '1' } } }")]
        [InlineData("{ 'action': 'send', 'message': { 'stream': 1, 'function': 1, 'item': { 'format': 'X', 'value': 1 } } }")]
        [InlineData("{ 'action': 'send', 'message': { 'stream': 1, 'function': 1, 'item': { 'format': 'List', 'value': 1 } } }")]
        [InlineData("{ 'action': 'assert', 'path': [0], 'equals': { 'format': 'U1', 'value': 0 } }")]
        [InlineData("{ 'action': 'reply', 'message': { 'stream': 6, 'function': 12 } }")]
        [InlineData(Wait + ", { 'action': 'reply', 'to': 'x', 'message': { 'stream': 6, 'function': 12 } }")]
        [InlineData(Wait + ", { 'action': 'assert', 'source': 'x', 'path': [0], 'equals': { 'format': 'U1', 'value': 0 } }")]
        [InlineData(Wait + ", { 'action': 'assert', 'path': [-1], 'equals': { 'format': 'U1', 'value': 0 } }")]
        [InlineData(Wait + ", { 'action': 'assert', 'path': [0] }")]
        [InlineData(Wait + ", " + Wait)]
        public void Load_RejectsInvalidSteps(string steps)
        {
            Assert.Throws<InvalidDataException>(() => Load(Scenario(steps)));
        }

        [Theory]
        [InlineData("not json")]
        [InlineData("")]
        [InlineData("{ 'steps': [ { 'action': 'connect' } ] }")]
        public void Load_RejectsInvalidFiles(string json)
        {
            Assert.Throws<InvalidDataException>(() => Load(json));
        }

        [Fact]
        public void Load_RejectsMissingFile()
        {
            var repository = new JsonScenarioRepository(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

            Assert.Throws<InvalidDataException>(() => repository.Load());
        }
    }
}
