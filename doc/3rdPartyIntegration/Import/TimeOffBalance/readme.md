# Import time-off balances

## In this article

- [Introduction](#introduction)
- [Security prerequisites](#security-prerequisites)
- [Run the import sample](#run-the-import-sample)
- [Test invalid requests](#test-invalid-requests)
- [How export and import work together](#how-export-and-import-work-together)
- [Synchronization checkpoints and recovery](#synchronization-checkpoints-and-recovery)
- [Data model](#data-model)
- [Time-off balance (`msdyn_wemtimeoffbalance`)](#time-off-balance-msdyn_wemtimeoffbalance)
- [Import a balance from a third-party system](#import-a-balance-from-a-third-party-system)
- [Idempotency and concurrency](#idempotency-and-concurrency)
- [Recover duplicate active balances](#recover-duplicate-active-balances)
- [Server-side validation](#server-side-validation)

## Introduction

Workforce management in Dynamics 365 Customer Service stores and displays each employee's current available time-off balance, in hours, for each time-off type. Your human resources information system (HRIS) calculates and owns the balance and remains the system of record. Your integration imports the latest calculated balance into Dynamics 365 so that employees and supervisors can view it on the time-off request form and supervisor request card.

Before using this sample, verify that your WEM solution version includes the `msdyn_wemtimeoffbalance` table and the server-side validation described in this article. The sample doesn't install the solution or implement its plug-ins. In the target non-production Dataverse environment, verify the table metadata, security roles, and handling of equal and older watermarks before enabling the integration.

This article explains the data model and the sequence your integration must follow to import a balance. The [standalone import sample](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/Program.cs) includes its own [Dataverse client](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/DataverseClient.cs), schema constants, result model, and OAuth settings. It doesn't depend on the export project.

The `ImportTimeOffBalanceRecord` method uses late-bound SDK entities to perform the read-then-write process described in this article. Generated proxy registration isn't required. Your integration can instead use the [Organization Service](https://learn.microsoft.com/power-apps/developer/data-platform/org-service/overview) or [Dataverse Web API](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/overview), following the same sequence.

[Return to top](#in-this-article)

## Security prerequisites

Before importing, an administrator must verify the effective security roles of the integration identity, employees, and reviewers:

- The integration identity needs permission to read, create, and update the balance records used by the import, and appropriate lookup access and Append/Append To privileges for their resource and type references. Verify ownership-assignment permissions, including Assign where applicable, because the plug-in assigns the employee as owner.
- Each employee's linked Dataverse user must have at least Basic (user-level) Read privilege on the Time Off Balance table (`msdyn_wemtimeoffbalance`, privilege `prvReadmsdyn_wemtimeoffbalance`). The plug-in makes that user the balance owner. Ownership does not grant a missing table privilege; an import can fail when the intended owner lacks the required privilege.
- Managers and supervisor-team members also need Read privilege on the table. A record share supplies record access, not a missing table privilege.

Review and explicitly update custom security roles, including copies of older predefined roles. Importing a new solution doesn't automatically add privileges to independently maintained custom roles. An administrator can grant the minimum required privilege through a role assigned directly to the user or through a team with the applicable privilege inheritance. Don't grant organization-wide Read access just to provide access to an employee's own or explicitly shared balances.

The plug-in doesn't assign security roles, elevate employee privileges, or fall back to the integration user as owner. If an import fails because the intended owner lacks table privileges, correct the user's role configuration, read back the affected balance to establish the write outcome, and retry the appropriate record. Confirm these prerequisites in a non-production Dataverse environment with the actual custom roles before enabling the integration.

See [Dataverse ownership-based security](https://learn.microsoft.com/en-us/power-platform/admin/wp-security-cds) for the distinction between table privileges, record ownership, and sharing.

[Return to top](#in-this-article)

## Run the import sample

Install the .NET 9 SDK. The sample leaves `dynamicsUrl` empty in [the import configuration](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/appSettings.json). Set it to your HTTPS Dataverse organization URL; configuration is validated before authentication. The sample uses interactive OAuth through `clientId` and `redirectUri`; sign in as a user with permission to read, create, and update time-off balance records.

This is an interactive demonstration, not unattended production authentication. One invocation uses one client for the entire JSON batch; separate invocations can require separate sign-ins. A production integration must choose appropriate Dataverse authentication and maintain its own processing, ordering, and recovery state.

Prepare a JSON file containing an array of balances, even when importing only one record. Supply the existing bookable-resource (employee) and time-off type IDs, the HRIS-calculated hours, and the completed export's `syncedThroughOnUtc` checkpoint as `timeOffBalanceSyncedThroughOn`. The [array example below](#synchronization-checkpoints-and-recovery) shows all required fields. The included [sample-input.json](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/sample-input.json) contains two illustrative writes to the same employee and time-off type combination at an equal watermark; replace its IDs and values for your target Dataverse environment before importing. Unknown JSON properties are rejected.

From the repository root, pass that file path as the only argument:

```powershell
dotnet run --project src\3rdPartyIntegration\Import\TimeOffBalance\TimeOffBalance.SampleClient.csproj -- src\3rdPartyIntegration\Import\TimeOffBalance\sample-input.json
```

Use HRIS-calculated available hours such as `40.5`, `0`, or `-8` and a valid UTC timestamp ending in uppercase `Z`, such as `2026-10-09T10:17:15.0000000Z`. JSON input preserves the original timestamp text, requires the `Z` suffix, and validates it using the built-in date parser. Missing zones, numeric offsets (including `+00:00`), invalid dates, and future timestamps are rejected before authentication. The future check uses the host's current UTC clock; keep that clock accurate. Use the captured export checkpoint, not the current time at import or a timestamp from an unprocessed cycle.

> [!WARNING]
> Running the sample with valid input writes balances to the configured Dataverse environment. Verify the target environment and use actual HRIS-calculated balances. The sample doesn't calculate balances or send requests to an HRIS.

The command reports `Created` or `Updated`, the balance row ID, and the submitted watermark, not a read-back of the stored timestamp. Exit codes are `0` for success, `1` for an import failure, and `2` for invalid input. Missing or extra arguments, unreadable or malformed files, non-array JSON, empty or null arrays, null records, and missing or invalid required fields are rejected before authentication. There is no validation-only mode: valid input proceeds to import. Server validation errors, including strictly older watermarks, return exit code `1`; equal watermarks are accepted.

The sample imports records sequentially and stops at the first failure. The error identifies the failed record by its position in the array, starting at 1, and reports the number of completed records. Earlier writes aren't rolled back. If a write response is lost, the write outcome might be unknown. Configuration or connection failures report zero completed records because no imports have started. Before retrying a partial batch, read back affected records and track completion for each employee and time-off type combination.

The input array can contain multiple records for the same employee and time-off type. The sample doesn't deduplicate them and writes them in input order. When watermarks are equal, a later successful write replaces the earlier balance amount. Normally, include only the latest required HRIS calculation for each combination. The repeated-record example demonstrates sequential updates, not an atomic batch.

[Return to top](#in-this-article)

## Test invalid requests

The [negative-scenarios.json](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/negative-scenarios.json) file contains 12 intentionally invalid requests for manual API and plug-in testing. These requests are separate from normal import input:

- Create without watermark, available hours, agent, or time-off type.
- Create a duplicate balance for an employee and time-off type combination.
- Create with a nonexistent employee resource (platform lookup rejection, not a custom plug-in validation).
- Update an immutable agent or time-off type.
- Update available hours without a watermark.
- Clear available hours or the watermark explicitly.
- Submit a strictly older watermark.

Each case specifies `scenario`, `operation`, raw logical-name `attributes`, and a placeholder existing `balanceId` for updates. These are fixtures for manual API and plug-in testing; this sample doesn't implement a negative-scenario runner or assert exact resource-message text. Omitting a field and sending explicit JSON `null` exercise different paths. Verify that each request fails for the expected validation reason in the deployed solution version and the caller's language. An unrelated error doesn't demonstrate that the expected validation ran.

These fixtures are descriptions, not directly executable Web API POST bodies. For Organization Service calls, convert lookup GUIDs to `EntityReference` values. For Web API calls, resolve the relationship navigation names and entity-set names from your Dataverse environment's metadata and construct the corresponding `@odata.bind` values; do not send lookup GUID strings as ordinary attributes.

The raw payload shape is **not compatible with the normal import array**, whose records require `agentId`, `timeOffTypeId`, `availableBalanceHours`, and `timeOffBalanceSyncedThroughOn`. Client validation rejects missing or invalid required fields before authentication, so it cannot send those malformed inputs to the plug-in. The normal read-then-write flow also cannot force a duplicate create or change an existing row's immutable agent or time-off type. Use the specified raw attributes in a separately prepared manual create or update request instead.

Before manual testing, confirm the target disposable non-production Dataverse environment and replace every placeholder bookable-resource (employee) ID, time-off type ID, and existing balance ID. Verify that the duplicate employee and time-off type combination already exists, that the older-watermark case is strictly before the canonical row's current stored watermark, and that the nonexistent employee resource still doesn't exist.

For missing-field Create cases, use an otherwise valid pair with **no active balance**, so a duplicate check cannot mask the required-field validation. For immutable-lookup Update cases, read the target first, retain its current amount, watermark, and unchanged lookup, and change only the lookup under test. Use existing replacement references so lookup-existence validation cannot mask immutability.

> [!WARNING]
> Manual API requests write to the target Dataverse environment. If the server accepts an invalid request, data can be committed; these fixtures provide no execution or cleanup automation.

Authentication or connectivity failures don't demonstrate plug-in rejection. Matching an error message alone doesn't establish which validation ran. Check the error details and plug-in traces.

Missing pre-images are a registration failure, not something these payloads can simulate. Testing a resource without a linked user requires a separately prepared real resource; a random missing resource tests lookup existence instead.

[Return to top](#in-this-article)

## How export and import work together

The two synchronization directions work together:

1. Your integration **exports** the WEM time-off requests that were approved or canceled since its watermark, using the pattern in the [export sample](../../Export/TimeOffRequests/readme.md), and sends them to HRIS.
1. HRIS processes the complete export, recalculates the employee's balance, and returns the new hours together with that export's request-derived `syncedThroughOnUtc` checkpoint (the latest returned `modifiedon`, never earlier than the supplied cutoff).
1. The integration **imports** that balance back into Dynamics 365 by writing a `msdyn_wemtimeoffbalance` row, following the steps below.

Dynamics 365 only needs the employee, the time-off type, the current balance in hours, and the synced-through watermark. HRIS-specific employee codes, time-off codes, source labels, effective dates, and correlation identifiers are mapped and logged by the integration before it calls Dataverse; Dynamics 365 does not store them.

[Return to top](#in-this-article)

## Synchronization checkpoints and recovery

Follow the [complete incremental synchronization cycle](../../Export/TimeOffRequests/readme.md#complete-an-incremental-synchronization-cycle) for exporting requests, applying them in HRIS, importing balances, and persisting the next cutoff. The samples do not perform HRIS processing or maintain a recovery ledger.

Use the completed export's file-level `syncedThroughOnUtc` as the import input `timeOffBalanceSyncedThroughOn`. The importer writes it to `msdyn_timeoffbalancesyncedthroughon` alongside the available balance. Keep the timestamp unchanged through the round trip; do not replace it with the import machine's current time, an individual request's earlier timestamp, or a timestamp from a batch HRIS has not finished processing.

For example, if the export checkpoint is `2026-10-03T11:00:00Z` and HRIS calculates 104 available hours for an affected employee and time-off type combination after processing the complete batch, the input file contains this array (also available as [sample-import.json](sample-import.json)):

```json
[
  {
    "agentId": "11111111-1111-1111-1111-111111111111",
    "timeOffTypeId": "22222222-2222-2222-2222-222222222222",
    "availableBalanceHours": 104,
    "timeOffBalanceSyncedThroughOn": "2026-10-03T11:00:00Z"
  }
]
```

Replace the placeholder agent and time-off type GUIDs with existing IDs and use actual HRIS-calculated hours. After import, verify the stored amount and timestamp. Only after every required balance import for the batch is confirmed should the integration save `2026-10-03T11:00:00Z` as its next export cutoff.

The server rejects only timestamps strictly older than the canonical stored watermark; equality is accepted. If a response was lost, read back the row and compare the stored timestamp and expected values. An equal timestamp with matching values can be recorded as already applied. If values differ, reconcile the current HRIS calculation and processing ledger before retrying: an obsolete retry with the same watermark would be accepted and could overwrite a later correction. A newer stored timestamp means another cycle has advanced WEM request coverage; do not force the old calculation through. Keep completion state for each employee and time-off type combination because an import batch can commit earlier rows before a later row fails, and retry only unresolved, still-current work.

An empty export retains the previous checkpoint. An HRIS-only accrual, correction, or reset can reuse that unchanged watermark when WEM request coverage has not changed; do not invent a newer timestamp. The watermark is not an HRIS source timestamp or version. Serialize calculations, imports, and retries per employee and time-off type, maintain HRIS source ordering in the integration's own state, and suppress obsolete retries. The last accepted equal-watermark write wins on the updated row; the server cannot distinguish a current HRIS change from a delayed obsolete payload with the same watermark. An equal watermark doesn't establish whether the balance reflects the latest HRIS calculation, and it doesn't make concurrent writes atomic.

For a positive equal-watermark check in a confirmed test Dataverse environment, first import the example above with `104` hours. With no intervening source change, keep its IDs and timestamp and import HRIS-calculated values of `112`, `-8`, and `-8` in sequence. Each update is accepted (increase, decrease, and unchanged amount); read back each amount and the unchanged watermark. Equality is not a negative scenario.

The export uses strict `>` with no overlap. This recovery procedure prevents skipping known unfinished work, not changes that become visible after their timestamp boundary has passed. See the export guide's lossless-synchronization limitation before treating the timestamp as proof that every change was observed.

[Return to top](#in-this-article)

## Data model

### Time-off balance (`msdyn_wemtimeoffbalance`)

The `msdyn_wemtimeoffbalance` table stores the latest synchronized available balance for one employee and one time-off type. The following attributes are written by the import:

| Display name (*Logical name*) | Value type | Required | Description |
| ----------------------------- | ---------- | :------: | ----------- |
| Agent (*msdyn_agent*) | Lookup on `bookableresource` | Yes | The employee the balance belongs to. Must resolve to an existing user-backed bookable resource. |
| Time-Off Type (*msdyn_timeofftype*) | Lookup on `msdyn_timeofftype` | Yes | The WEM time-off type the balance applies to. Must resolve to an existing type. |
| Available Balance Hours (*msdyn_availablebalancehours*) | Decimal | Yes | The current available balance, **in hours**, including positive, zero, or negative HRIS-calculated values. Dynamics 365 does not accept days. |
| Synced Through On (*msdyn_timeoffbalancesyncedthroughon*) | DateTime (UTC) | Yes | The successfully processed export's request-derived `syncedThroughOnUtc` checkpoint. Used for ordering validation and displayed alongside the balance in current WEM request experiences; it is not an HRIS revision or freshness guarantee. |

[Return to top](#in-this-article)

## Import a balance from a third-party system

For each balance HRIS returns, the integration performs a **read-then-write**:

1. Map the HRIS employee and leave code to the Dynamics 365 identifiers your export cycle already resolved: the `bookableresource` ID (`agentId`) and the `msdyn_timeofftype` ID (`timeOffTypeId`).

1. Determine `availableBalanceHours`: the current balance in hours, exactly as HRIS calculated it.

1. Set `timeOffBalanceSyncedThroughOn` to the file-level `syncedThroughOnUtc` calculated from the latest returned `modifiedon` (never earlier than the previous cutoff). Use it only after HRIS has successfully processed that complete export and calculated this balance. The importer retains its existing parameter and Dataverse field names.

1. **Read** up to two active (`statecode = 0`) `msdyn_wemtimeoffbalance` rows for this `agentId` and `timeOffTypeId`. If more than one active row matches, reject the import without writing and resolve the active duplicates.

1. **Write**:
   - If exactly one row exists, **update** it, setting only `msdyn_availablebalancehours` and `msdyn_timeoffbalancesyncedthroughon`. The immutable employee and time-off type references are not resubmitted.
   - If no row exists, **create** one, setting `msdyn_agent`, `msdyn_timeofftype`, `msdyn_availablebalancehours`, and `msdyn_timeoffbalancesyncedthroughon`.

Inactive balances are retired history, not current balances. The importer leaves them untouched and creates a new active row when no active match exists; it never automatically reactivates or deletes a retired row. WEM's current-balance displays, create duplicate check, and canonical watermark query also exclude inactive rows. Within the active rows, canonical selection remains greatest synced-through watermark, then latest create time. Retirement does not change the equal-watermark or concurrency limitations below.

[Return to top](#in-this-article)

## Idempotency and concurrency

Use one serialized writer per employee and time-off type combination across all integration instances, including creates, reactivations, updates, and retries. The active-row duplicate check is best-effort and doesn't lock the combination. Reactivation must not introduce another active row; inactive balances remain retired history and do not block replacement creates.

### Recover duplicate active balances

The sample deliberately stops without writing when multiple active matches exist. It doesn't choose and deactivate records automatically.

Before following this procedure, verify that the deployed table exposes an inactive state and permits the transition. If metadata is incomplete or Dataverse rejects the state or status update, keep all writers paused and ask an administrator to resolve the deployed solution or configuration issue. Don't guess status codes or delete historical records to bypass the failure.

An administrator or integration owner must:

1. Pause every writer for the affected employee and time-off type combination.
2. Retrieve all active matching balances with paging. Retain the canonical row: greatest synced-through watermark, then latest created time, then primary ID ascending for an exact tie. Record the retained and other row IDs in the integration's recovery ledger.
3. Deactivate the other active rows through supported Dataverse updates. Use the inactive state's default status reason from your Dataverse environment's metadata rather than assuming a `statuscode` value. Preserve them as history; do not delete them or reactivate existing retired rows.
4. Read back the employee and time-off type combination and confirm exactly one active row remains. Reconcile its hours and watermark with the current HRIS calculation; do not overwrite it with an obsolete retry payload.
5. Resume the single serialized writer and retry only unresolved, still-current imports. If any recovery step fails, keep the writers paused until read-back verification confirms the intended state.

The sample uses **no alternate key**. It reads before writing so exactly one existing row is updated and multiple matches are rejected, but that check alone cannot prevent two concurrent callers from creating balances for the same employee and time-off type combination. Do not rely on deterministic primary-ID generation. Serialize calculations, imports, and retries for each employee and time-off type combination, resolve existing duplicates before importing, and do not assume a read-then-write is an atomic upsert. Equal-watermark writes are accepted by a supporting solution, so an obsolete retry can overwrite a later balance at the same watermark; use the read-back verification and ledger recovery described above. The plug-in's canonical-row query and watermark check provide no atomic concurrency guarantee.

[Return to top](#in-this-article)

## Server-side validation

A server-side plug-in validates every balance import:

- **Strictly older watermarks are rejected; equal watermarks are accepted.** For a given employee and time-off type, an update whose `msdyn_timeoffbalancesyncedthroughon` is **strictly older than** the canonical stored value is rejected. Always send the WEM request watermark HRIS actually processed. Sequential updates keep coverage nondecreasing, but this cannot reject an obsolete HRIS calculation carrying the same watermark.
- **The employee resource must have a linked system user.** A `bookableresource` with no associated user is rejected. The error carries no employee-readable values.
- **Hours only.** Balance values are decimal hours, with positive, zero, and negative amounts preserved. Convert from days in HRIS before importing.

The imported balance can temporarily be out of date between a WEM approval or cancellation and the next completed exchange with your HRIS. Current WEM request experiences display the stored synchronization checkpoint alongside the available balance in the viewer's locale and time zone. The checkpoint indicates WEM request coverage; it doesn't establish the age of the HRIS calculation or whether that calculation is current.

[Return to top](#in-this-article)
