# Exporting time-off requests from Dynamics 365 Workforce Management

## In this article

- [Prerequisites](#prerequisites)
- [Update app config](#update-app-config)
- [Run the export sample](#run-the-export-sample)
- [Complete an incremental sync cycle](#complete-an-incremental-sync-cycle)
- [Failure recovery](#failure-recovery)
- [Query and synchronization limitations](#query-and-synchronization-limitations)

This [standalone .NET console sample](../../../../src/3rdPartyIntegration/Export/TimeOffRequests/Program.cs) reads WEM time-off requests from Dataverse. An incremental invocation writes a JSON file for a customer-owned HR Information System (HRIS) integration. The sample does not send data to HRIS, calculate balances, or persist integration checkpoints.

## Prerequisites

- An intended Dynamics 365 Customer Service organization with WEM installed.
- The .NET 9 SDK.
- A Dataverse user who signs in interactively and can read time-off requests, time-off types, bookable resources, and users. Related-record access is needed for joined agent, email, and type fields.

## Update app config

Update [appSettings.json](../../../../src/3rdPartyIntegration/Export/TimeOffRequests/appSettings.json):

| Key | Value |
| --- | --- |
| `clientId` | Microsoft Entra application ID allowed to call Dataverse using interactive OAuth. |
| `redirectUri` | The registered redirect URI, for example `http://localhost`. |
| `dynamicsUrl` | Your organization URL, for example `https://your-org.crm.dynamics.com/`. |

The organization URL is deliberately empty in the shipped configuration; the sample fails before authentication until you set an HTTPS URL. It uses interactive OAuth, not a tenant ID, certificate, or client secret. For a different app registration, configure its matching redirect URI and public-client authentication. The example application ID is public, not a credential.

This demonstrates interactive access, not unattended production authentication. Separate invocations can require separate sign-ins; a production integration must choose appropriate Dataverse authentication and implement its own HRIS processing and recovery.

## Run the export sample

From the repository root, supply the last completely processed checkpoint:

```powershell
dotnet run --project src\3rdPartyIntegration\Export\TimeOffRequests\TimeOff.SampleClient.csproj -- --last-synced-through-utc 2026-10-01T00:00:00Z
```

The timestamp must be valid UTC text ending in uppercase `Z` and must not be in the future. Missing zones and numeric offsets, including `+00:00`, are rejected before authentication. Use an actual prior checkpoint; the date above is illustrative.

An incremental invocation creates `timeoffrequests-<UTC timestamp>.json` in the current working directory; there is no filename argument. It writes a uniquely named temporary file, closes it, then moves it to the final filename in the same directory without overwriting. A collision fails the run. Failure attempts to remove only that run's temporary file; termination or cleanup failure can leave a temporary file, not a partially serialized final file.

The envelope contains `syncedThroughOnUtc`, `timeOffTypes`, and `requests`; see [sample-export.json](sample-export.json). The checkpoint is the greatest returned Dataverse `modifiedon`, never earlier than the supplied cutoff. Empty results retain the cutoff and contain an empty `requests` array. A missing request `modifiedon` fails the export.

Requests include IDs, joined agent/user/type details, status, timestamps, hours, full-day flag, and start/end times. Null fields stay null rather than becoming zero or empty text. `canceledOn` is nullable: it reads `msdyn_canceledon` only if returned by the organization and is not inferred from `modifiedon`. Request start/end values retain their Dataverse representation; do not infer an employee's time zone from this file. The type catalog selects only ID and name.

For compatibility, **running without arguments retains the original console demonstration**, listing time-off types and all time-off requests without creating a JSON export. Do not use that mode as an incremental synchronization cycle.

Exit codes are `0` for success, `1` for query/configuration/file failure, and `2` for invalid arguments. The underlying Dataverse client is disposed when the run exits.

> [!WARNING]
> Exports can contain employee names, email addresses, and leave information. Protect files and processing ledgers using your organization's access, retention, and deletion policies. Do not commit real exports or organization configuration.

## Complete an incremental sync cycle

| Value | Meaning |
| --- | --- |
| T1: `lastSyncedThroughUtc` | Last completely processed request checkpoint; supplied as `--last-synced-through-utc`. |
| T2: `syncedThroughOnUtc` | Greatest returned `modifiedon`, never earlier than T1; retained with the export batch. |
| `timeOffBalanceSyncedThroughOn` | T2 attached to each calculated balance in the import JSON array. |
| `msdyn_timeoffbalancesyncedthroughon` | Watermark stored with the imported Dataverse balance. |

1. Load T1 from durable customer-owned state.
2. Export every page using T1; retain the completed file and T2. Export success alone is not synchronization success.
3. Resolve every agent/type mapping and process every request in HRIS. Deduplicate by organization, request ID, and `modifiedon`; reconcile a cancellation against the previously processed request rather than deducting it again. Keep a durable per-request processing ledger.
4. After processing the complete batch, calculate current balances for affected employee/type pairs. Retain WEM IDs and T2 with each result; do not import intermediate calculations.
5. [Import balances](../../Import/TimeOffBalance/readme.md#synchronization-checkpoints-and-recovery) with `timeOffBalanceSyncedThroughOn = T2`. Read back the amount and stored watermark, recording completion per pair.
6. Only after all HRIS processing and required imports are confirmed, atomically persist T2 as the next T1.

If no requests are returned, T2 remains T1. A supporting WEM solution accepts equal-watermark balance writes for HRIS-only accruals, corrections, and resets; do not fabricate a newer request timestamp. The watermark is **not an HRIS revision**. Serialize calculations, imports, and retries per employee/type across integration instances; retain HRIS source ordering and suppress obsolete retries. A delayed obsolete payload with the same watermark can overwrite a later correction. Read-then-write and server watermark validation are not atomic concurrency guarantees.

## Failure recovery

| Failure | Action |
| --- | --- |
| Query or file write fails | Keep T1; ignore temporary files and retry export. |
| Mapping or HRIS processing fails | Keep T1; resume the retained batch using its processing ledger. |
| Some imports succeed and another fails | Keep T1; retain per-pair completion and retry only unresolved, still-current work. Earlier writes are not rolled back. |
| Import response is lost | Read back the same pair. Compare both T2 and the expected amount. Different values require reconciliation, not a blind same-watermark retry. |
| Stored watermark is newer than T2 | Stop replaying the old calculation and reconcile against the newer completed cycle. Do not substitute the current time to force acceptance. |
| Checkpoint persistence fails | Recover from the retained batch and confirmed imports before persisting its T2. |

## Query and synchronization limitations

Incremental requests satisfy `requesttype = Timeoff`, `requeststatus = Approved OR Canceled`, and **`modifiedon > T1`**. Pending, in-review, and rejected requests are excluded. Results order by `modifiedon`, `createdon`, and request ID ascending. Both queries follow paging cookies and page numbers until `MoreRecords` is false, using the platform's default page size. Left-outer joins preserve requests when related values are unavailable; missing table privileges can still fail the query.

This is a timestamp-based sample, **not a lossless change feed or a snapshot**. Strict `>` without overlap can miss changes sharing a completed timestamp or becoming visible after its boundary; later approvals/cancellations and paging can race the export. Deduplication cannot recover changes never observed. A production integration requiring lossless synchronization needs an appropriate change-tracking or reconciliation strategy in addition to this sample.

Run local sample checks without authenticating or writing to Dataverse:

```powershell
dotnet test src\Tests\TimeOff.Samples.Tests\TimeOff.Samples.Tests.csproj
```
