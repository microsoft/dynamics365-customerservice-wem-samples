// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Xrm.Sdk;

namespace TimeOff.SampleClient
{
    internal static class ExportFile
    {
        internal static string Serialize(IEnumerable<msdyn_TimeOffType> types, IEnumerable<msdyn_WemRequest> requests, DateTimeOffset cutoff)
        {
            var watermark = cutoff.UtcDateTime;
            var exportedRequests = requests.Select(request =>
            {
                var modifiedOn = ToUtc(request.ModifiedOn) ??
                    throw new InvalidOperationException($"Request {request.Id} has no modifiedon; checkpoint cannot be calculated.");
                if (modifiedOn > watermark)
                {
                    watermark = modifiedOn;
                }

                return new
                {
                    id = request.Id,
                    agentId = request.msdyn_Agent?.Id,
                    agentName = request.GetAttributeValue<AliasedValue>("agent.name")?.Value as string,
                    systemUserId = (request.GetAttributeValue<AliasedValue>("agent.userid")?.Value as EntityReference)?.Id,
                    agentEmail = request.GetAttributeValue<AliasedValue>("user.internalemailaddress")?.Value as string,
                    timeOffTypeId = request.msdyn_TimeOffType?.Id,
                    timeOffTypeName = request.GetAttributeValue<AliasedValue>("type.msdyn_name")?.Value as string,
                    status = request.msdyn_RequestStatus?.ToString(),
                    createdOn = ToUtc(request.CreatedOn),
                    modifiedOn,
                    reviewedOn = ToUtc(request.msdyn_ReviewedOn),
                    canceledOn = ToUtc(request.GetAttributeValue<DateTime?>("msdyn_canceledon")),
                    shiftHours = request.msdyn_ShiftHours,
                    isFullDay = request.msdyn_IsFullDay,
                    startTime = request.msdyn_StartTime,
                    endTime = request.msdyn_EndTime,
                };
            }).ToArray();
            return JsonSerializer.Serialize(
                new
                {
                    syncedThroughOnUtc = watermark,
                    timeOffTypes = types.Select(type => new { id = type.Id, name = type.msdyn_Name }).ToArray(),
                    requests = exportedRequests,
                },
                new JsonSerializerOptions { WriteIndented = true });
        }

        internal static async Task<string> Write(string contents, string directory, DateTimeOffset timestamp)
        {
            var filename = Path.Combine(directory, $"timeoffrequests-{timestamp.UtcDateTime:yyyyMMddTHHmmssfffffffZ}.json");
            var temporary = Path.Combine(directory, $".{Path.GetRandomFileName()}.tmp");
            var createdTemporary = false;
            try
            {
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    createdTemporary = true;
                    await using var writer = new StreamWriter(stream);
                    await writer.WriteAsync(contents);
                }

                File.Move(temporary, filename, false);
                createdTemporary = false;
                return filename;
            }
            finally
            {
                if (createdTemporary)
                {
                    try
                    {
                        File.Delete(temporary);
                    }
                    catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                    {
                        Console.Error.WriteLine($"Temporary export cleanup failed for {temporary}: {exception.Message}");
                    }
                }
            }
        }

        private static DateTime? ToUtc(DateTime? value)
        {
            if (!value.HasValue)
            {
                return null;
            }

            // Dataverse UTC attributes may arrive with an unspecified DateTime kind.
            return value.Value.Kind == DateTimeKind.Local ? value.Value.ToUniversalTime() :
                DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        }
    }
}