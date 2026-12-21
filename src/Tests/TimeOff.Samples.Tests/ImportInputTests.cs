// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TimeOffBalance.SampleClient;

namespace TimeOff.Samples.Tests
{
    [TestClass]
    public class ImportInputTests
    {
        private const string ValidRecord = """
            {"agentId":"11111111-1111-1111-1111-111111111111",
             "timeOffTypeId":"22222222-2222-2222-2222-222222222222",
             "availableBalanceHours":104,"timeOffBalanceSyncedThroughOn":"2026-10-03T11:00:00Z"}
            """;

        [TestMethod]
        [DataRow(-8)]
        [DataRow(0)]
        [DataRow(112)]
        public void AcceptsNegativeZeroAndPositiveHours(int hours)
        {
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["availableBalanceHours"] = hours;
            var input = Program.ParseInputJson($"[{record}]").Single();
            Assert.AreEqual((decimal)hours, input.AvailableBalanceHours);
        }

        [TestMethod]
        public void AcceptsRepeatedPairsInInputOrder()
        {
            var later = JsonNode.Parse(ValidRecord).AsObject();
            later["availableBalanceHours"] = 112;
            var inputs = Program.ParseInputJson($"[{ValidRecord},{later}]");
            Assert.AreEqual(2, inputs.Count);
            Assert.AreEqual(inputs[0].AgentId, inputs[1].AgentId);
            Assert.AreEqual(inputs[0].TimeOffTypeId, inputs[1].TimeOffTypeId);
            Assert.AreEqual(104m, inputs[0].AvailableBalanceHours);
            Assert.AreEqual(112m, inputs[1].AvailableBalanceHours);
        }

        [TestMethod]
        [DataRow("2026-10-03T11:00:00")]
        [DataRow("2026-10-03T11:00:00+00:00")]
        [DataRow("2026-10-03T11:00:00z")]
        [DataRow("not-a-dateZ")]
        public void RejectsNonUtcOrMalformedWatermarks(string watermark)
        {
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["timeOffBalanceSyncedThroughOn"] = watermark;
            Assert.ThrowsException<ArgumentException>(() => Program.ParseInputJson($"[{record}]"));
        }

        [TestMethod]
        [DataRow(-1)]
        [DataRow(0)]
        public void AcceptsPastAndCurrentWatermarks(int dayOffset)
        {
            var watermark = DateTime.UtcNow.AddDays(dayOffset).ToString("O");
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["timeOffBalanceSyncedThroughOn"] = watermark;
            var input = Program.ParseInputJson($"[{record}]").Single();
            Assert.AreEqual(watermark, input.TimeOffBalanceSyncedThroughOn);
        }

        [TestMethod]
        public void RejectsFutureWatermark()
        {
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["timeOffBalanceSyncedThroughOn"] = DateTime.UtcNow.AddDays(1).ToString("O");
            var exception = Assert.ThrowsException<ArgumentException>(() => Program.ParseInputJson($"[{record}]"));
            StringAssert.Contains(exception.Message, "future");
        }

        [TestMethod]
        [DataRow("agentId")]
        [DataRow("timeOffTypeId")]
        [DataRow("availableBalanceHours")]
        [DataRow("timeOffBalanceSyncedThroughOn")]
        public void RejectsMissingRequiredFields(string field)
        {
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record.Remove(field);
            Assert.ThrowsException<ArgumentException>(() => Program.ParseInputJson($"[{record}]"));
        }

        [TestMethod]
        [DataRow("null")]
        [DataRow("[]")]
        [DataRow("[null]")]
        public void RejectsEmptyOrNullInput(string json)
        {
            Assert.ThrowsException<ArgumentException>(() => Program.ParseInputJson(json));
        }

        [TestMethod]
        public void RejectsNonArrayAndUnknownFields()
        {
            Assert.ThrowsException<JsonException>(() => Program.ParseInputJson(ValidRecord));
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["unsupportedField"] = 10;
            Assert.ThrowsException<JsonException>(() => Program.ParseInputJson($"[{record}]"));
        }

        [TestMethod]
        public async Task InvalidLaterRecordFailsBeforeAuthentication()
        {
            var filename = Path.Combine(Path.GetTempPath(), $"wem-import-{Guid.NewGuid():N}.json");
            try
            {
                await File.WriteAllTextAsync(filename, $"[{ValidRecord},{{}}]");
                Assert.AreEqual(2, await Program.Main(new[] { filename }));
            }
            finally
            {
                File.Delete(filename);
            }
        }

        [TestMethod]
        public async Task FutureLaterRecordFailsBeforeAuthentication()
        {
            var record = JsonNode.Parse(ValidRecord).AsObject();
            record["timeOffBalanceSyncedThroughOn"] = DateTime.UtcNow.AddDays(1).ToString("O");
            var filename = Path.Combine(Path.GetTempPath(), $"wem-import-{Guid.NewGuid():N}.json");
            try
            {
                await File.WriteAllTextAsync(filename, $"[{ValidRecord},{record}]");
                Assert.AreEqual(2, await Program.Main(new[] { filename }));
            }
            finally
            {
                File.Delete(filename);
            }
        }
    }
}
