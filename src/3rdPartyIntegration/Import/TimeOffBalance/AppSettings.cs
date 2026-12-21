// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

namespace TimeOffBalance.SampleClient
{
    /// <summary>Settings for interactive Dataverse authentication.</summary>
    public class AppSettings
    {
        /// <summary>Gets or sets the application ID.</summary>
        public string ClientId { get; set; }

        /// <summary>Gets or sets the registered redirect URI.</summary>
        public string RedirectUri { get; set; }

        /// <summary>Gets or sets the Dataverse organization URL.</summary>
        public string DynamicsUrl { get; set; }
    }
}