// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Moq;
using TimeOffBalance.SampleClient;

namespace TimeOff.Samples.Tests
{
    [TestClass]
    public class BalanceWriteTests
    {
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task WritesOnlyActivePairWithNegativeHoursAndSubmittedWatermark(bool exists)
        {
            var agentId = Guid.NewGuid();
            var typeId = Guid.NewGuid();
            var balanceId = Guid.NewGuid();
            var watermark = new DateTime(2026, 10, 3, 11, 0, 0, DateTimeKind.Utc);
            var rows = new EntityCollection();
            if (exists)
            {
                rows.Entities.Add(new Entity(TimeOffBalanceSchema.TableName, balanceId));
            }

            QueryExpression query = null;
            Entity written = null;
            var service = new Mock<IOrganizationServiceAsync2>(MockBehavior.Strict);
            service.Setup(client => client.RetrieveMultipleAsync(It.IsAny<QueryBase>()))
                .Callback<QueryBase>(value => query = (QueryExpression)value).ReturnsAsync(rows);
            if (exists)
            {
                service.Setup(client => client.UpdateAsync(It.IsAny<Entity>()))
                    .Callback<Entity>(value => written = value).Returns(Task.CompletedTask);
            }
            else
            {
                service.Setup(client => client.CreateAsync(It.IsAny<Entity>()))
                    .Callback<Entity>(value => written = value).ReturnsAsync(balanceId);
            }

            using var client = new DataverseClient(service.Object);
            var result = await client.ImportTimeOffBalanceRecord(agentId, typeId, -8, watermark);
            Assert.AreEqual(exists ? "Updated" : "Created", result.Operation);
            Assert.AreEqual(balanceId, result.BalanceId);
            Assert.AreEqual(2, query.TopCount);
            Assert.AreEqual(0, query.Criteria.Conditions.Single(condition => condition.AttributeName == "statecode").Values[0]);
            Assert.AreEqual(-8m, written.GetAttributeValue<decimal>(TimeOffBalanceSchema.AvailableHours));
            Assert.AreEqual(watermark, written.GetAttributeValue<DateTime>(TimeOffBalanceSchema.Watermark));
            if (exists)
            {
                Assert.AreEqual(balanceId, written.Id);
                Assert.AreEqual(2, written.Attributes.Count);
                Assert.IsFalse(written.Contains(TimeOffBalanceSchema.Agent));
                Assert.IsFalse(written.Contains(TimeOffBalanceSchema.TimeOffType));
            }
            else
            {
                Assert.AreEqual(4, written.Attributes.Count);
                Assert.AreEqual(agentId, written.GetAttributeValue<EntityReference>(TimeOffBalanceSchema.Agent).Id);
                Assert.AreEqual(typeId, written.GetAttributeValue<EntityReference>(TimeOffBalanceSchema.TimeOffType).Id);
            }

            service.VerifyAll();
            service.VerifyNoOtherCalls();
        }

        [TestMethod]
        public async Task EmptyCreateIdIsNotReportedAsSuccess()
        {
            var service = new Mock<IOrganizationServiceAsync2>(MockBehavior.Strict);
            service.Setup(client => client.RetrieveMultipleAsync(It.IsAny<QueryBase>())).ReturnsAsync(new EntityCollection());
            service.Setup(client => client.CreateAsync(It.IsAny<Entity>())).ReturnsAsync(Guid.Empty);
            using var client = new DataverseClient(service.Object);
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => client.ImportTimeOffBalanceRecord(
                Guid.NewGuid(), Guid.NewGuid(), 104, DateTime.UtcNow));
        }

        [TestMethod]
        public async Task DuplicateActiveMatchesFailWithoutWriting()
        {
            var rows = new EntityCollection();
            rows.Entities.Add(new Entity(TimeOffBalanceSchema.TableName, Guid.NewGuid()));
            rows.Entities.Add(new Entity(TimeOffBalanceSchema.TableName, Guid.NewGuid()));
            var service = new Mock<IOrganizationServiceAsync2>(MockBehavior.Strict);
            service.Setup(client => client.RetrieveMultipleAsync(It.IsAny<QueryBase>())).ReturnsAsync(rows);
            using var client = new DataverseClient(service.Object);
            await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => client.ImportTimeOffBalanceRecord(
                Guid.NewGuid(), Guid.NewGuid(), 104, DateTime.UtcNow));
            service.Verify(client => client.RetrieveMultipleAsync(It.IsAny<QueryBase>()), Times.Once);
            service.VerifyNoOtherCalls();
        }
    }
}
