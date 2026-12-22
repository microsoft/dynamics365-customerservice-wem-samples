# Export time-off requests

## In this article

- [Prerequisites](#prerequisites)
- [Configure the sample](#configure-the-sample)
- [Run the export sample](#run-the-export-sample)
- [Complete an incremental synchronization cycle](#complete-an-incremental-synchronization-cycle)
- [Failure recovery](#failure-recovery)
- [Query and synchronization limitations](#query-and-synchronization-limitations)

Use this [standalone .NET console sample](../../../../src/3rdPartyIntegration/Export/TimeOffRequests/Program.cs) to export time-off requests from Dataverse for workforce management in Dynamics 365 Customer Service. The incremental export creates a JSON file for integration with your human resources information system (HRIS). The sample doesn't send data to your HRIS, calculate balances, or save synchronization checkpoints.

## Prerequisites

- A target Dynamics 365 Customer Service environment with the WEM solution installed.
- The .NET 9 SDK.
- A Dataverse user account that supports interactive sign-in and has read access to time-off requests, time-off types, bookable resources, and users. Access to related records is required to retrieve joined employee, email, and time-off type information.

## Configure the sample

Update [appSettings.json](../../../../src/3rdPartyIntegration/Export/TimeOffRequests/appSettings.json):

| Key | Value |
| --- | --- |
| `clientId` | Microsoft Entra application ID allowed to call Dataverse using interactive OAuth. |
| `redirectUri` | The registered redirect URI, for example `http://localhost`. |
| `dynamicsUrl` | Your organization URL, for example `https://your-org.crm.dynamics.com/`. |

The sample configuration leaves `dynamicsUrl` empty. Set it to an HTTPS URL before running the sample; otherwise, configuration validation fails before authentication.

The sample uses interactive OAuth authentication, not a tenant ID, certificate, or client secret. If you use a different app registration, configure its matching redirect URI and public-client authentication. The example application ID is public and isn't a credential.

This authentication approach demonstrates interactive access, not unattended production use. You might need to sign in again for each run. For a production integration, choose an appropriate Dataverse authentication method and implement HRIS processing and recovery.

## Run the export sample

From the repository root, run the following command. Replace the example timestamp with the checkpoint from the last fully processed export batch.

```powershell
dotnet run --project src\3rdPartyIntegration\Export\TimeOffRequests\TimeOff.SampleClient.csproj -- --last-synced-through-utc 2026-10-01T00:00:00Z
```

Specify a valid UTC timestamp that ends in uppercase `Z` and isn't in the future. The sample rejects timestamps without a time zone and timestamps with numeric offsets, including `+00:00`, before authentication.

An incremental export creates `timeoffrequests-<UTC timestamp>.json` in the current working directory. You can't specify a file name.

The sample writes the export to a uniquely named temporary file, closes it, and then moves it to the final file name in the same directory. It doesn't overwrite existing files. If the final file already exists, the export fails.

If the export fails, the sample attempts to delete only the temporary file created by that run. Process termination or a cleanup failure can leave a temporary file, but not a partially serialized final file.

The JSON output contains `syncedThroughOnUtc`, `timeOffTypes`, and `requests`. For an example, see [sample-export.json](sample-export.json).

The checkpoint is the latest Dataverse `modifiedon` timestamp returned by the query and is never earlier than the supplied cutoff. If no requests are returned, the checkpoint remains unchanged and `requests` is an empty array. If a returned request has no `modifiedon` value, the export fails.

Requests include IDs, joined employee, user, and time-off type details, status, timestamps, hours, the full-day flag, and start and end times. Null fields stay null rather than becoming zero or empty text. `canceledOn` is nullable: it reads `msdyn_canceledon` only if returned by the Dataverse environment and isn't inferred from `modifiedon`. Request start and end values retain their Dataverse representation; don't infer an employee's time zone from this file. The type catalog selects only ID and name.

For compatibility, **running without arguments retains the original console demonstration**, listing time-off types and all time-off requests without creating a JSON export. Do not use that mode as an incremental synchronization cycle.

Exit codes are `0` for success, `1` for query/configuration/file failure, and `2` for invalid arguments. The underlying Dataverse client is disposed when the run exits.

> [!WARNING]
> Exports can contain employee names, email addresses, and leave information. Protect files and processing ledgers using your organization's access, retention, and deletion policies. Do not commit real exports or organization configuration.

## Complete an incremental synchronization cycle

| Value | Meaning |
| --- | --- |
| T1: `lastSyncedThroughUtc` | Last completely processed request checkpoint; supplied as `--last-synced-through-utc`. |
| T2: `syncedThroughOnUtc` | Greatest returned `modifiedon`, never earlier than T1; retained with the export batch. |
| `timeOffBalanceSyncedThroughOn` | T2 attached to each calculated balance in the import JSON array. |
| `msdyn_timeoffbalancesyncedthroughon` | Watermark stored with the imported Dataverse balance. |

1. Load T1 from your integration's durable state.
2. Export every page using T1; retain the completed file and T2. Export success alone is not synchronization success.
3. Resolve every employee and time-off type mapping and process every request in HRIS. Deduplicate by Dataverse environment, request ID, and `modifiedon`; reconcile a cancellation against the previously processed request rather than deducting it again. Keep a durable per-request processing ledger.
4. After processing the complete batch, calculate current balances for affected employee and time-off type combinations. Retain WEM IDs and T2 with each result; do not import intermediate calculations.
5. [Import balances](../../Import/TimeOffBalance/readme.md#synchronization-checkpoints-and-recovery) with `timeOffBalanceSyncedThroughOn = T2`. Read back the amount and stored watermark, recording completion for each employee and time-off type combination.
6. Only after all HRIS processing and required imports are confirmed, atomically persist T2 as the next T1.

If no requests are returned, T2 remains T1. A WEM solution that supports equal-watermark writes accepts balance updates for HRIS-only accruals, corrections, and resets. Don't create a newer request timestamp for these updates.

The watermark **doesn't identify an HRIS revision**. Process calculations, imports, and retries sequentially for each employee and time-off type combination across all integration instances. Preserve HRIS source ordering and prevent obsolete retries. A delayed, obsolete payload with the same watermark can overwrite a later correction. Neither the read-then-write process nor server-side watermark validation guarantees atomic concurrency control.

## Failure recovery

| Failure | Action |
| --- | --- |
| Query or file write fails | Keep T1; ignore temporary files and retry export. |
| Mapping or HRIS processing fails | Keep T1; resume the retained batch using its processing ledger. |
| Some imports succeed and another fails | Keep T1; retain completion state for each employee and time-off type combination and retry only unresolved, still-current work. Earlier writes are not rolled back. |
| Import response is lost | Read back the same employee and time-off type combination. Compare both T2 and the expected amount. Different values require reconciliation, not a blind same-watermark retry. |
| Stored watermark is newer than T2 | Stop replaying the old calculation and reconcile against the newer completed cycle. Do not substitute the current time to force acceptance. |
| Checkpoint persistence fails | Recover from the retained batch and confirmed imports before persisting its T2. |

## Query and synchronization limitations

Incremental requests satisfy `requesttype = Timeoff`, `requeststatus = Approved OR Canceled`, and **`modifiedon > T1`**. Pending, in-review, and rejected requests are excluded. Results order by `modifiedon`, `createdon`, and request ID ascending. Both queries follow paging cookies and page numbers until `MoreRecords` is false, using the platform's default page size. Left-outer joins preserve requests when related values are unavailable; missing table privileges can still fail the query.

This timestamp-based sample **isn't a lossless change feed or a snapshot**. Because the query uses strict `>` filtering without an overlapping interval, it can miss changes that share a completed checkpoint timestamp or become visible after that checkpoint. Approvals and cancellations can also occur while the export retrieves pages.

Deduplication can't recover changes that the export never returned. If your production integration requires lossless synchronization, implement an appropriate change-tracking or reconciliation strategy in addition to this sample.

Run local sample checks without authenticating or writing to Dataverse:

```powershell
dotnet test src\Tests\TimeOff.Samples.Tests\TimeOff.Samples.Tests.csproj
```
