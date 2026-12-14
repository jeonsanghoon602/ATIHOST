using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using HostSimulator.Application;
using HostSimulator.Domain;
using HostSimulator.Infrastructure.Catalog;
using HostSimulator.Protocol;
using Xunit;

namespace HostSimulator.Tests
{
    public class CatalogReviewTests
    {
        private static EquipmentMessageCatalog SpecCatalog()
        {
            return new JsonCatalogRepository(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "Catalog", "sun2-micron.catalog.json")).Load();
        }

        private static SecsItemData Report11401() => SecsItemData.CreateList(
            SecsItemData.U2(11401), SecsItemData.CreateList(SecsItemData.U1(1), SecsItemData.U1(0)));

        private static SecsMessageData S6F11(SecsItemData dataId, SecsItemData ceid, params SecsItemData[] reports)
        {
            return new SecsMessageData(6, 11, true, 0,
                SecsItemData.CreateList(dataId, ceid, SecsItemData.CreateList(reports)));
        }

        private static SecsMessageData S5F1(SecsItemData alid)
        {
            return new SecsMessageData(5, 1, true, 0, SecsItemData.CreateList(
                SecsItemData.Binary(new byte[] { 0x86 }), alid, SecsItemData.Ascii("Too Small Avail Memory")));
        }

        [Fact]
        public void EventReport_ReportNotLinkedToCeid_IsError()
        {
            var r = new MessageInterpreter(SpecCatalog()).ParseEventReport(
                S6F11(SecsItemData.U2(1), SecsItemData.U4(1), Report11401()));

            Assert.False(r.IsValid);
            Assert.Contains(r.Errors, e => e.Contains("not linked"));
        }

        [Fact]
        public void Identifiers_OutsideSpecTypes_AreErrors()
        {
            var interpreter = new MessageInterpreter(SpecCatalog());
            var badReport = SecsItemData.CreateList(SecsItemData.U4(11401), SecsItemData.CreateList());

            Assert.False(interpreter.ParseAlarmReport(S5F1(SecsItemData.U4(70000))).IsValid);
            Assert.False(interpreter.ParseEventReport(S6F11(SecsItemData.U4(1), SecsItemData.U4(11401))).IsValid);
            Assert.False(interpreter.ParseEventReport(S6F11(SecsItemData.U2(1), SecsItemData.U2(11401))).IsValid);
            Assert.False(interpreter.ParseEventReport(
                S6F11(SecsItemData.U2(1), SecsItemData.U4(11401), badReport)).IsValid);
        }

        private sealed class NullLogger : ILogger
        {
            public void Info(string message) { }
            public void Warn(string message) { }
            public void Error(string message) { }
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        [Fact]
        public async Task Dispatcher_OverLoopbackHsms_AnswersS6F11AndS5F1()
        {
            var port = FreePort();
            using (var equipment = new Secs4NetAdapter(new NullLogger()))
            using (var host = new HsmsConnectionManager(() => new Secs4NetAdapter(new NullLogger()), new NullLogger()))
            using (var dispatcher = new CatalogMessageDispatcher(host, SpecCatalog(), new NullLogger()))
            {
                dispatcher.Attach();
                var equipmentConnect = equipment.ConnectAsync(
                    new ConnectionParameters("127.0.0.1", port, false, 1), TimeSpan.FromSeconds(20));
                await host.StartAsync(new EquipmentProfile(
                    "Loopback", "127.0.0.1", port, true, 1, 45, 1, 5, 10, 5, false, 1));
                await equipmentConnect;

                var s6f12 = await equipment.SendAsync(S6F11(SecsItemData.U2(1), SecsItemData.U4(11401), Report11401()));
                var s5f2 = await equipment.SendAsync(S5F1(SecsItemData.U2(100)));

                Assert.True(s6f12.IsSuccess, s6f12.ToString());
                Assert.Equal(12, s6f12.Reply.Function);
                Assert.True(s5f2.IsSuccess, s5f2.ToString());
                Assert.Equal(2, s5f2.Reply.Function);
                await host.StopAsync();
            }
        }
    }
}
