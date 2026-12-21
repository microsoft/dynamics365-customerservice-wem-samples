// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace TimeOff.SampleClient
{
    /// <inheritdoc/>
    public class DataverseClient : IDataverseClient
    {
        private readonly ServiceClient client;

        /// <summary>
        /// Initializes a new instance of the <see cref="DataverseClient"/> class.
        /// </summary>
        /// <param name="appSettings">The application settings.</param>
        public DataverseClient(AppSettings appSettings)
        {
            var connectionString = $"AuthType=OAuth;Url={appSettings.DynamicsUrl};RedirectUri={appSettings.RedirectUri};AppId={appSettings.ClientId};LoginPrompt=Auto";
            client = new ServiceClient(connectionString);
            if (!client.IsReady)
            {
                var error = client.LastError;
                client.Dispose();
                throw new InvalidOperationException($"Dataverse connection failed: {error}");
            }
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<msdyn_TimeOffType>> GetTimeOffTypes()
        {
            var query = new QueryExpression(msdyn_TimeOffType.EntityLogicalName)
            {
                ColumnSet = new ColumnSet(msdyn_TimeOffType.Fields.msdyn_TimeOffTypeId, msdyn_TimeOffType.Fields.msdyn_Name),
            };

            query.AddOrder(msdyn_TimeOffType.Fields.msdyn_TimeOffTypeId, OrderType.Ascending);
            var torTypes = await RetrieveAll(query);
            return torTypes.Select(e => e.ToEntity<msdyn_TimeOffType>());
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<msdyn_WemRequest>> GetTimeOffRequests(bool approvedRequestsOnly, DateTimeOffset? modifiedAfterUtc = null)
        {
            var query = new QueryExpression(msdyn_WemRequest.EntityLogicalName)
            {
                ColumnSet = new ColumnSet(true), // Retrieve all columns
                Criteria = new FilterExpression
                {
                    Conditions =
                    {
                        new ConditionExpression(msdyn_WemRequest.Fields.msdyn_RequestType, ConditionOperator.Equal, (int)msdyn_WemRequest_msdyn_RequestType.Timeoff),
                    },
                },
            };

            if (approvedRequestsOnly)
            {
                query.Criteria.AddCondition(msdyn_WemRequest.Fields.msdyn_RequestStatus, ConditionOperator.Equal, (int)msdyn_WemRequest_msdyn_RequestStatus.Approved);
            }

            if (modifiedAfterUtc.HasValue)
            {
                query.Criteria.AddCondition(msdyn_WemRequest.Fields.ModifiedOn, ConditionOperator.GreaterThan, modifiedAfterUtc.Value.UtcDateTime);
                query.Criteria.AddFilter(new FilterExpression(LogicalOperator.Or)
                {
                    Conditions =
                    {
                        new ConditionExpression(msdyn_WemRequest.Fields.msdyn_RequestStatus, ConditionOperator.Equal, (int)msdyn_WemRequest_msdyn_RequestStatus.Approved),
                        new ConditionExpression(msdyn_WemRequest.Fields.msdyn_RequestStatus, ConditionOperator.Equal, (int)msdyn_WemRequest_msdyn_RequestStatus.Canceled),
                    },
                });

                var agent = query.AddLink("bookableresource", "msdyn_agent", "bookableresourceid", JoinOperator.LeftOuter);
                agent.EntityAlias = "agent";
                agent.Columns = new ColumnSet("name", "userid");
                var user = agent.AddLink("systemuser", "userid", "systemuserid", JoinOperator.LeftOuter);
                user.EntityAlias = "user";
                user.Columns = new ColumnSet("internalemailaddress");
                var type = query.AddLink("msdyn_timeofftype", "msdyn_timeofftype", "msdyn_timeofftypeid", JoinOperator.LeftOuter);
                type.EntityAlias = "type";
                type.Columns = new ColumnSet("msdyn_name");
            }

            query.AddOrder(msdyn_WemRequest.Fields.ModifiedOn, OrderType.Ascending);
            query.AddOrder(msdyn_WemRequest.Fields.CreatedOn, OrderType.Ascending);
            query.AddOrder(msdyn_WemRequest.Fields.msdyn_WemRequestId, OrderType.Ascending);
            var requests = await RetrieveAll(query);
            return requests.Select(e => e.ToEntity<msdyn_WemRequest>());
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            client.Dispose();
        }

        private async Task<List<Entity>> RetrieveAll(QueryExpression query)
        {
            var records = new List<Entity>();
            query.PageInfo = new PagingInfo { PageNumber = 1 };
            while (true)
            {
                var page = await client.RetrieveMultipleAsync(query);
                if (page == null)
                {
                    throw new InvalidOperationException("Dataverse returned no page response; export is incomplete.");
                }

                records.AddRange(page.Entities);
                if (!page.MoreRecords)
                {
                    return records;
                }

                query.PageInfo.PageNumber++;
                query.PageInfo.PagingCookie = page.PagingCookie;
            }
        }
    }
}