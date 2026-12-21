// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;

namespace TimeOffBalance.SampleClient
{
    /// <summary>The acknowledged write, not a readback of stored values.</summary>
    public class TimeOffBalanceImportResult
    {
        /// <summary>Gets or sets the written balance ID.</summary>
        public Guid BalanceId { get; set; }

        /// <summary>Gets or sets Created or Updated.</summary>
        public string Operation { get; set; }

        /// <summary>Gets or sets the submitted request checkpoint.</summary>
        public DateTime TimeOffBalanceSyncedThroughOn { get; set; }
    }
}