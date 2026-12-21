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
    }
}
