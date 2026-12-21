// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace TimeOffBalance.SampleClient
{
    /// <summary>
    /// Writes HRIS-calculated time-off balances to Dataverse.
    /// </summary>
    public class DataverseClient : IDisposable
    {
        private readonly IOrganizationServiceAsync2 client;
        private readonly ServiceClient ownedClient;

        /// <summary>
        /// Initializes a new instance of the <see cref="DataverseClient"/> class.
        /// </summary>
        /// <param name="appSettings">The application settings.</param>
        public DataverseClient(AppSettings appSettings)
        {
            var connectionString = $"AuthType=OAuth;Url={appSettings.DynamicsUrl};RedirectUri={appSettings.RedirectUri};AppId={appSettings.ClientId};LoginPrompt=Auto";
            ownedClient = new ServiceClient(connectionString);
            if (!ownedClient.IsReady)
            {
                var error = ownedClient.LastError;
                ownedClient.Dispose();
                throw new InvalidOperationException($"Dataverse connection failed: {error}");
            }

            client = ownedClient;
        }

        internal DataverseClient(IOrganizationServiceAsync2 client)
        {
            this.client = client;
        }

        /// <summary>
        /// Reads the active balance for the employee and time-off type, then updates it or creates one.
        /// Rejects duplicate active matches and preserves retired rows without reactivating them.
        /// </summary>
        /// <param name="agentId">Existing bookable resource id for the employee.</param>
        /// <param name="timeOffTypeId">Existing time-off type id.</param>
        /// <param name="availableBalanceHours">Current available balance in hours.</param>
        /// <param name="timeOffBalanceSyncedThroughOn">The successfully processed export cycle's syncedThroughOnUtc checkpoint.</param>
        /// <returns>The written balance id, operation, and checkpoint.</returns>
        public async Task<TimeOffBalanceImportResult> ImportTimeOffBalanceRecord(Guid agentId, Guid timeOffTypeId, decimal availableBalanceHours, DateTime timeOffBalanceSyncedThroughOn)
        {
            var existingQuery = new QueryExpression(TimeOffBalanceSchema.TableName)
            {
                ColumnSet = new ColumnSet(TimeOffBalanceSchema.PrimaryId),
                TopCount = 2,
                Criteria = new FilterExpression(LogicalOperator.And)
                {
                    Conditions =
                    {
                        new ConditionExpression(TimeOffBalanceSchema.Agent, ConditionOperator.Equal, agentId),
                        new ConditionExpression(TimeOffBalanceSchema.TimeOffType, ConditionOperator.Equal, timeOffTypeId),
                        new ConditionExpression("statecode", ConditionOperator.Equal, 0),
                    },
                },
            };

            var existing = await client.RetrieveMultipleAsync(existingQuery);
            if (existing == null)
            {
                throw new InvalidOperationException("Dataverse returned no balance query response; no write was attempted.");
            }

            if (existing.Entities.Count > 1)
            {
                throw new InvalidOperationException("Multiple active time-off balances match this agent and time-off type. No changes were made. Pause writers for this pair and follow 'Recover duplicate active balances' in doc/3rdPartyIntegration/Import/TimeOffBalance/readme.md before retrying.");
            }

            var existingRow = existing.Entities.FirstOrDefault();

            var balance = new Entity(TimeOffBalanceSchema.TableName)
            {
                [TimeOffBalanceSchema.AvailableHours] = availableBalanceHours,
                [TimeOffBalanceSchema.Watermark] = timeOffBalanceSyncedThroughOn,
            };

            string operation;
            Guid balanceId;
            if (existingRow != null)
            {
                balance.Id = existingRow.Id;
                await client.UpdateAsync(balance);
                operation = "Updated";
                balanceId = existingRow.Id;
            }
            else
            {
                balance[TimeOffBalanceSchema.Agent] = new EntityReference("bookableresource", agentId);
                balance[TimeOffBalanceSchema.TimeOffType] = new EntityReference("msdyn_timeofftype", timeOffTypeId);
                balanceId = await client.CreateAsync(balance);
                if (balanceId == Guid.Empty)
                {
                    throw new InvalidOperationException($"Dataverse did not confirm a created balance ID. Read back the pair before retrying. {ownedClient?.LastError}");
                }

                operation = "Created";
            }

            return new TimeOffBalanceImportResult
            {
                BalanceId = balanceId,
                Operation = operation,
                TimeOffBalanceSyncedThroughOn = timeOffBalanceSyncedThroughOn,
            };
        }

        /// <summary>
        /// Releases the underlying Dataverse SDK client.
        /// </summary>
        public void Dispose()
        {
            ownedClient?.Dispose();
        }
    }
}