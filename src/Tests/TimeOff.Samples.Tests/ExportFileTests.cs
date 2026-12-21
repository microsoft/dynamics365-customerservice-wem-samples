// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xrm.Sdk;
using TimeOff.SampleClient;

namespace TimeOff.Samples.Tests
{
    [TestClass]
    public class ExportFileTests
    {
        private static readonly DateTimeOffset Cutoff = DateTimeOffset.Parse("2026-10-01T00:00:00Z");

        [TestMethod]
        public void JoinedUserLookupProducesItsIdAndRelatedValues()
        {
            var userId = Guid.NewGuid();
            var request = new msdyn_WemRequest { Id = Guid.NewGuid() };
            request["modifiedon"] = Cutoff.UtcDateTime;
            request["agent.userid"] = new AliasedValue("bookableresource", "userid", new EntityReference("systemuser", userId));
            request["agent.name"] = new AliasedValue("bookableresource", "name", "Sample Agent");
            request["user.internalemailaddress"] = new AliasedValue("systemuser", "internalemailaddress", "sample.agent@contoso.com");
            using var json = JsonDocument.Parse(ExportFile.Serialize(
                Array.Empty<msdyn_TimeOffType>(), new[] { request }, Cutoff));
            var exported = json.RootElement.GetProperty("requests")[0];
            Assert.AreEqual(userId, exported.GetProperty("systemUserId").GetGuid());
            Assert.AreEqual("Sample Agent", exported.GetProperty("agentName").GetString());
            Assert.AreEqual("sample.agent@contoso.com", exported.GetProperty("agentEmail").GetString());
        }

        [TestMethod]
        public void CheckpointUsesGreatestModifiedTimeAndPreservesNulls()
        {
            var latest = new msdyn_WemRequest { Id = Guid.NewGuid() };
            latest["modifiedon"] = Cutoff.AddDays(2).UtcDateTime;
            var earlier = new msdyn_WemRequest { Id = Guid.NewGuid() };
            earlier["modifiedon"] = Cutoff.AddDays(1).UtcDateTime;
            using var json = JsonDocument.Parse(ExportFile.Serialize(
                Array.Empty<msdyn_TimeOffType>(), new[] { latest, earlier }, Cutoff));
            Assert.AreEqual(Cutoff.AddDays(2), json.RootElement.GetProperty("syncedThroughOnUtc").GetDateTimeOffset());
            Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("requests")[0].GetProperty("shiftHours").ValueKind);
            Assert.AreEqual(JsonValueKind.Null, json.RootElement.GetProperty("requests")[0].GetProperty("agentId").ValueKind);
        }

        [TestMethod]
        public void EmptyExportRetainsCutoff()
        {
            using var json = JsonDocument.Parse(ExportFile.Serialize(
                Array.Empty<msdyn_TimeOffType>(), Array.Empty<msdyn_WemRequest>(), Cutoff));
            Assert.AreEqual(Cutoff, json.RootElement.GetProperty("syncedThroughOnUtc").GetDateTimeOffset());
            Assert.AreEqual(0, json.RootElement.GetProperty("requests").GetArrayLength());
        }

        [TestMethod]
        public void CheckpointNeverRegressesAndMissingModifiedTimeFails()
        {
            var older = new msdyn_WemRequest { Id = Guid.NewGuid() };
            older["modifiedon"] = Cutoff.AddDays(-1).UtcDateTime;
            using var json = JsonDocument.Parse(ExportFile.Serialize(
                Array.Empty<msdyn_TimeOffType>(), new[] { older }, Cutoff));
            Assert.AreEqual(Cutoff, json.RootElement.GetProperty("syncedThroughOnUtc").GetDateTimeOffset());
            Assert.ThrowsException<InvalidOperationException>(() => ExportFile.Serialize(
                Array.Empty<msdyn_TimeOffType>(), new[] { new msdyn_WemRequest() }, Cutoff));
        }

        [TestMethod]
        public async Task FileCollisionPreservesCompletedExportAndCleansTemporaryFile()
        {
            var directory = Path.Combine(Path.GetTempPath(), $"wem-export-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                var filename = await ExportFile.Write("original", directory, Cutoff);
                await Assert.ThrowsExceptionAsync<IOException>(() => ExportFile.Write("replacement", directory, Cutoff));
                Assert.AreEqual("original", await File.ReadAllTextAsync(filename));
                Assert.AreEqual(1, Directory.GetFiles(directory).Length);
            }
            finally
            {
                foreach (var filename in Directory.GetFiles(directory))
                {
                    File.Delete(filename);
                }

                Directory.Delete(directory);
            }
        }

        [TestMethod]
        [DataRow("2026-10-03T11:00:00+00:00")]
        [DataRow("2026-10-03T11:00:00")]
        [DataRow("2999-10-03T11:00:00Z")]
        public async Task InvalidCutoffFailsBeforeAuthentication(string cutoff)
        {
            Assert.AreEqual(2, await Program.Main(new[] { "--last-synced-through-utc", cutoff }));
        }
    }
}
