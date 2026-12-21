// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace TimeOff.SampleClient
{
    /// <summary>
    /// Represents the console app.
    /// </summary>
    public static class Program
    {
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        /// <param name="args">Optional incremental export cutoff.</param>
        /// <returns>Zero for success, one for export failure, two for invalid arguments.</returns>
        public static async Task<int> Main(string[] args)
        {
            DateTimeOffset? cutoff = null;
            if (args.Length != 0)
            {
                if (args.Length != 2 || args[0] != "--last-synced-through-utc" ||
                    !args[1].EndsWith("Z", StringComparison.Ordinal) ||
                    !DateTimeOffset.TryParse(
                        args[1],
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                        out var parsed) ||
                    parsed > DateTimeOffset.UtcNow)
                {
                    Console.Error.WriteLine("Usage: TimeOff.SampleClient [--last-synced-through-utc <UTC timestamp ending in Z, not in the future>]");
                    return 2;
                }

                cutoff = parsed;
            }

            try
            {
                var configuration = new ConfigurationBuilder()
                    .SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile("appSettings.json")
                    .Build();
                var settings = new AppSettings();
                configuration.Bind(settings);
                if (!Guid.TryParse(settings.ClientId, out var appId) || appId == Guid.Empty ||
                    !Uri.TryCreate(settings.RedirectUri, UriKind.Absolute, out _) ||
                    !Uri.TryCreate(settings.DynamicsUrl, UriKind.Absolute, out var orgUri) ||
                    orgUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException("Configure clientId, redirectUri, and an HTTPS dynamicsUrl before exporting.");
                }

                using var dvClient = new DataverseClient(settings);
                var torTypes = await dvClient.GetTimeOffTypes();
                var torRequests = await dvClient.GetTimeOffRequests(false, cutoff);
                if (cutoff.HasValue)
                {
                    var contents = ExportFile.Serialize(torTypes, torRequests, cutoff.Value);
                    var filename = await ExportFile.Write(contents, Directory.GetCurrentDirectory(), DateTimeOffset.UtcNow);
                    Console.WriteLine($"Exported: {filename}");
                    return 0;
                }

                Console.WriteLine("Time Off Types");
                Console.WriteLine("==============");
                foreach (var torType in torTypes)
                {
                    Console.WriteLine($"Id: {torType.Id} | Name: {torType.msdyn_Name}");
                }

                Console.WriteLine(" ");
                Console.WriteLine("Time Off Requests");
                Console.WriteLine("=================");
                foreach (var torRequest in torRequests)
                {
                    Console.WriteLine($"Id: {torRequest.Id} Name: {torRequest.msdyn_Name}");
                    Console.WriteLine($"  Start: {torRequest.msdyn_StartTime} End: {torRequest.msdyn_EndTime}");
                    Console.WriteLine($"  Status: {torRequest.msdyn_RequestStatus}");
                    Console.WriteLine($"  Time off type: {torRequest.msdyn_TimeOffType?.Id}");
                    Console.WriteLine($"  Is full day: {torRequest.msdyn_IsFullDay}");
                    Console.WriteLine($"  Agent (Bookable Resource): {torRequest.msdyn_Agent?.Id}");
                    Console.WriteLine(" ");
                }

                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Export failed: {exception.Message}");
                return 1;
            }
        }
    }
}