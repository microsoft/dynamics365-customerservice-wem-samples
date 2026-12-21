// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

namespace TimeOffBalance.SampleClient
{
    internal static class TimeOffBalanceSchema
    {
        internal const string TableName = "msdyn_wemtimeoffbalance";
        internal const string PrimaryId = "msdyn_wemtimeoffbalanceid";
        internal const string Agent = "msdyn_agent";
        internal const string TimeOffType = "msdyn_timeofftype";
        internal const string AvailableHours = "msdyn_availablebalancehours";
        internal const string Watermark = "msdyn_timeoffbalancesyncedthroughon";
    }
}