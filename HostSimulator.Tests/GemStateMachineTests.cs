using System;
using System.Collections.Generic;
using HostSimulator.Domain;
using Xunit;

namespace HostSimulator.Tests
{
    public class GemStateMachineTests
    {
        private readonly StubLogger _logger = new StubLogger();

        private GemStateMachine CreateSut()
        {
            return new GemStateMachine(_logger);
        }

        [Fact]
        public void Initial_state_is_Disabled()
        {
            var sut = CreateSut();
            Assert.Equal(GemCommunicationState.Disabled, sut.CurrentState);
        }

        [Fact]
        public void Constructor_throws_on_null_logger()
        {
            Assert.Throws<ArgumentNullException>(() => new GemStateMachine(null));
        }

        [Theory]
        [InlineData(GemCommunicationState.Disabled, GemCommunicationState.NotCommunicating, true)]
        [InlineData(GemCommunicationState.Disabled, GemCommunicationState.CommunicationEstablished, false)]
        [InlineData(GemCommunicationState.Disabled, GemCommunicationState.Online, false)]
        [InlineData(GemCommunicationState.NotCommunicating, GemCommunicationState.CommunicationEstablished, true)]
        [InlineData(GemCommunicationState.NotCommunicating, GemCommunicationState.Disabled, true)]
        [InlineData(GemCommunicationState.NotCommunicating, GemCommunicationState.Online, false)]
        [InlineData(GemCommunicationState.CommunicationEstablished, GemCommunicationState.Online, true)]
        [InlineData(GemCommunicationState.CommunicationEstablished, GemCommunicationState.Offline, true)]
        [InlineData(GemCommunicationState.CommunicationEstablished, GemCommunicationState.NotCommunicating, true)]
        [InlineData(GemCommunicationState.CommunicationEstablished, GemCommunicationState.Disabled, true)]
        [InlineData(GemCommunicationState.Online, GemCommunicationState.Offline, true)]
        [InlineData(GemCommunicationState.Online, GemCommunicationState.NotCommunicating, true)]
        [InlineData(GemCommunicationState.Online, GemCommunicationState.Disabled, true)]
        [InlineData(GemCommunicationState.Online, GemCommunicationState.CommunicationEstablished, false)]
        [InlineData(GemCommunicationState.Offline, GemCommunicationState.Online, true)]
        [InlineData(GemCommunicationState.Offline, GemCommunicationState.NotCommunicating, true)]
        [InlineData(GemCommunicationState.Offline, GemCommunicationState.Disabled, true)]
        [InlineData(GemCommunicationState.Offline, GemCommunicationState.CommunicationEstablished, false)]
        public void IsValidTransition_returns_expected(GemCommunicationState from, GemCommunicationState to, bool expected)
        {
            Assert.Equal(expected, GemStateMachine.IsValidTransition(from, to));
        }

        [Fact]
        public void TryTransition_succeeds_on_valid_transition()
        {
            var sut = CreateSut();

            var raised = new List<GemStateChangedEventArgs>();
            sut.StateChanged += (s, e) => raised.Add(e);

            Assert.True(sut.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected"));
            Assert.Equal(GemCommunicationState.NotCommunicating, sut.CurrentState);
            Assert.Single(raised);
            Assert.Equal(GemCommunicationState.Disabled, raised[0].PreviousState);
            Assert.Equal(GemCommunicationState.NotCommunicating, raised[0].NewState);
            Assert.Equal("HSMS Selected", raised[0].Reason);
        }

        [Fact]
        public void TryTransition_fails_on_invalid_transition()
        {
            var sut = CreateSut();

            var raised = new List<GemStateChangedEventArgs>();
            sut.StateChanged += (s, e) => raised.Add(e);

            Assert.False(sut.TryTransition(GemCommunicationState.Online, "Invalid"));
            Assert.Equal(GemCommunicationState.Disabled, sut.CurrentState);
            Assert.Empty(raised);
        }

        [Fact]
        public void Reset_returns_to_Disabled()
        {
            var sut = CreateSut();
            sut.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected");
            sut.TryTransition(GemCommunicationState.CommunicationEstablished, "S1F14");
            sut.TryTransition(GemCommunicationState.Online, "S1F18");

            var raised = new List<GemStateChangedEventArgs>();
            sut.StateChanged += (s, e) => raised.Add(e);

            sut.Reset("Disconnected");

            Assert.Equal(GemCommunicationState.Disabled, sut.CurrentState);
            Assert.Single(raised);
            Assert.Equal(GemCommunicationState.Online, raised[0].PreviousState);
        }

        [Fact]
        public void Reset_from_Disabled_does_nothing()
        {
            var sut = CreateSut();

            var raised = new List<GemStateChangedEventArgs>();
            sut.StateChanged += (s, e) => raised.Add(e);

            sut.Reset("Disconnected");

            Assert.Equal(GemCommunicationState.Disabled, sut.CurrentState);
            Assert.Empty(raised);
        }

        [Fact]
        public void Full_lifecycle_Disabled_to_Online_to_Offline_to_Online()
        {
            var sut = CreateSut();

            Assert.True(sut.TryTransition(GemCommunicationState.NotCommunicating, "HSMS Selected"));
            Assert.True(sut.TryTransition(GemCommunicationState.CommunicationEstablished, "S1F14"));
            Assert.True(sut.TryTransition(GemCommunicationState.Online, "S1F18"));
            Assert.True(sut.TryTransition(GemCommunicationState.Offline, "S1F16"));
            Assert.True(sut.TryTransition(GemCommunicationState.Online, "S1F18"));
            Assert.Equal(GemCommunicationState.Online, sut.CurrentState);
        }

        [Theory]
        [InlineData(1, 13, true)]
        [InlineData(1, 14, true)]
        [InlineData(1, 17, true)]
        [InlineData(1, 18, true)]
        [InlineData(1, 15, true)]
        [InlineData(1, 16, true)]
        [InlineData(1, 1, true)]
        [InlineData(1, 2, true)]
        [InlineData(9, 1, true)]
        [InlineData(9, 7, true)]
        [InlineData(2, 41, false)]
        [InlineData(6, 11, false)]
        [InlineData(5, 1, false)]
        public void IsCommandAllowed_in_Disabled_state(byte stream, byte function, bool expected)
        {
            var sut = CreateSut();
            Assert.Equal(expected, sut.IsCommandAllowed(stream, function));
        }

        [Fact]
        public void IsCommandAllowed_in_Online_allows_all()
        {
            var sut = CreateSut();
            sut.TryTransition(GemCommunicationState.NotCommunicating, "");
            sut.TryTransition(GemCommunicationState.CommunicationEstablished, "");
            sut.TryTransition(GemCommunicationState.Online, "");

            Assert.True(sut.IsCommandAllowed(2, 41));
            Assert.True(sut.IsCommandAllowed(6, 11));
            Assert.True(sut.IsCommandAllowed(5, 1));
            Assert.True(sut.IsCommandAllowed(1, 13));
        }

        [Fact]
        public void IsCommandAllowed_in_CommunicationEstablished_blocks_data_commands()
        {
            var sut = CreateSut();
            sut.TryTransition(GemCommunicationState.NotCommunicating, "");
            sut.TryTransition(GemCommunicationState.CommunicationEstablished, "");

            Assert.False(sut.IsCommandAllowed(2, 41));
            Assert.False(sut.IsCommandAllowed(6, 11));
            Assert.True(sut.IsCommandAllowed(1, 17));
        }

        private class StubLogger : ILogger
        {
            public void Info(string message) { }
            public void Warn(string message) { }
            public void Error(string message) { }
        }
    }
}
