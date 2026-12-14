using System;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Scenarios;
using Xunit;

namespace HostSimulator.Tests
{
    public class SecsMessageJsonReaderTests
    {
        private static SecsMessageData Read(string json) => SecsMessageJsonReader.Read(json.Replace('\'', '"'));

        [Fact]
        public void Read_ParsesStreamFunctionWBitAndItem()
        {
            var message = Read(
                "{ 'stream': 2, 'function': 41, 'wBit': true, 'item': { 'format': 'List', 'items': [ "
                + "{ 'format': 'Ascii', 'value': 'START' }, { 'format': 'U4', 'value': 1320 } ] } }");

            Assert.Equal(2, message.Stream);
            Assert.Equal(41, message.Function);
            Assert.True(message.WBit);
            Assert.Equal(SecsDataFormat.List, message.Item.Format);
            Assert.Equal(2, message.Item.Children.Count);
            Assert.Equal("START", message.Item.Children[0].Value);
            Assert.True(SecsItemFields.AreEqual(SecsItemData.U4(1320), message.Item.Children[1]));
        }

        [Fact]
        public void Read_AllowsMessageWithoutItem()
        {
            var message = Read("{ 'stream': 1, 'function': 1, 'wBit': true }");

            Assert.Equal(1, message.Stream);
            Assert.Equal(1, message.Function);
            Assert.True(message.WBit);
            Assert.Null(message.Item);
        }

        [Fact]
        public void Read_AcceptsArrayValues()
        {
            var message = Read("{ 'stream': 1, 'function': 3, 'item': { 'format': 'U2', 'value': [ 1, 2, 3 ] } }");

            Assert.True(SecsItemFields.AreEqual(SecsItemData.U2(1, 2, 3), message.Item));
        }

        [Theory]
        [InlineData("")]
        [InlineData("not json")]
        [InlineData("{ 'function': 1 }")]                                           // stream 0 rejected
        [InlineData("{ 'stream': 200, 'function': 1 }")]                            // stream out of range
        [InlineData("{ 'stream': 1, 'function': 1, 'extra': 5 }")]                  // unknown property
        [InlineData("{ 'stream': 1, 'function': 1, 'item': { 'format': 'X', 'value': 1 } }")]
        [InlineData("{ 'stream': 1, 'function': 1, 'item': { 'format': 'List', 'value': 1 } }")]
        [InlineData("{ 'stream': 1, 'function': 1, 'item': { 'format': 'U1', 'value': 256 } }")]
        [InlineData("{ 'stream': 1, 'function': 1, 'item': { 'format': 'U4', 'value': '1' } }")]
        [InlineData("{ 'stream': 1, 'function': 1, 'item': { 'format': 'U1' } }")]  // missing value
        public void Read_RejectsInvalidMessages(string json)
        {
            Assert.Throws<ArgumentException>(() => Read(json));
        }
    }
}
