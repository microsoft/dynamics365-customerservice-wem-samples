// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace TimeOffBalance.SampleClient
{
    /// <summary>Imports a fully validated JSON batch in input order.</summary>
    public static class Program
    {
        /// <summary>Runs the import. Valid input writes to the configured organization.</summary>
        /// <param name="args">One input JSON file path.</param>
        /// <returns>Zero for success, one for import failure, two for invalid input.</returns>
        public static async Task<int> Main(string[] args)
        {
            if (args.Length != 1)
            {
                Console.Error.WriteLine("Usage: TimeOffBalance.SampleClient <input.json>");
                return 2;
            }

            IReadOnlyList<TimeOffBalanceImportInput> inputs;
            try
            {
                inputs = ParseInputJson(await File.ReadAllTextAsync(args[0]));
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException ||
                exception is JsonException || exception is ArgumentException)
            {
                Console.Error.WriteLine($"Invalid input: {exception.Message}");
                return 2;
            }

            var completed = 0;
            try
            {
                var configuration = new ConfigurationBuilder()
                    .SetBasePath(AppContext.BaseDirectory)
                    .AddJsonFile("appSettings.json")
                    .Build();
                var settings = new AppSettings
                {
                    ClientId = configuration["clientId"],
                    RedirectUri = configuration["redirectUri"],
                    DynamicsUrl = configuration["dynamicsUrl"],
                };
                if (!Guid.TryParse(settings.ClientId, out var appId) || appId == Guid.Empty ||
                    !Uri.TryCreate(settings.RedirectUri, UriKind.Absolute, out _) ||
                    !Uri.TryCreate(settings.DynamicsUrl, UriKind.Absolute, out var orgUri) ||
                    orgUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException("Configure clientId, redirectUri, and an HTTPS dynamicsUrl before importing.");
                }

                using var client = new DataverseClient(settings);
                foreach (var input in inputs)
                {
                    var timestamp = ParseUtcTimestamp(input.TimeOffBalanceSyncedThroughOn);
                    var result = await client.ImportTimeOffBalanceRecord(
                        input.AgentId.Value,
                        input.TimeOffTypeId.Value,
                        input.AvailableBalanceHours.Value,
                        timestamp.UtcDateTime);
                    completed++;
                    Console.WriteLine($"{result.Operation}: {result.BalanceId}; submitted watermark {result.TimeOffBalanceSyncedThroughOn:O}");
                }

                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine($"Import failed before completing record {completed + 1}; {completed} records completed. {exception.Message}");
                Console.Error.WriteLine("Earlier writes are not rolled back. Read back affected rows before retrying; a failed write's outcome may be unknown.");
                return 1;
            }
        }

        internal static IReadOnlyList<TimeOffBalanceImportInput> ParseInputJson(string json)
        {
            var inputs = JsonSerializer.Deserialize<List<TimeOffBalanceImportInput>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            });
            if (inputs == null || inputs.Count == 0)
            {
                throw new ArgumentException("Input must be a nonempty JSON array.");
            }

            for (var index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];
                if (input == null || !input.AgentId.HasValue || input.AgentId == Guid.Empty ||
                    !input.TimeOffTypeId.HasValue || input.TimeOffTypeId == Guid.Empty ||
                    !input.AvailableBalanceHours.HasValue)
                {
                    throw new ArgumentException($"Record {index + 1} requires nonempty agentId and timeOffTypeId GUIDs and availableBalanceHours.");
                }

                ParseUtcTimestamp(input.TimeOffBalanceSyncedThroughOn);
            }

            return inputs;
        }

        private static DateTimeOffset ParseUtcTimestamp(string value)
        {
            if (value == null || !value.EndsWith("Z", StringComparison.Ordinal) ||
                !DateTimeOffset.TryParse(
                    value,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var result))
            {
                throw new ArgumentException("timeOffBalanceSyncedThroughOn must be a UTC timestamp ending in Z.");
            }

            return result;
        }
    }
}