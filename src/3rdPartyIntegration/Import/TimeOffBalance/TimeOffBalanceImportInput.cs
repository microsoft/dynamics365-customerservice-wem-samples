// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;

namespace TimeOffBalance.SampleClient
{
    /// <summary>A balance calculated by HRIS after processing an export.</summary>
    public class TimeOffBalanceImportInput
    {
        /// <summary>Gets or sets the existing bookable resource ID.</summary>
        public Guid? AgentId { get; set; }

        /// <summary>Gets or sets the existing time-off type ID.</summary>
        public Guid? TimeOffTypeId { get; set; }

        /// <summary>Gets or sets available hours, including negative balances.</summary>
        public decimal? AvailableBalanceHours { get; set; }

        /// <summary>Gets or sets the original UTC checkpoint text.</summary>
        public string TimeOffBalanceSyncedThroughOn { get; set; }
    }
}