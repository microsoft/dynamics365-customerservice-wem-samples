# Importing time-off balances into Dynamics 365 Workforce Management

## In this article

- [Importing time-off balances into Dynamics 365 Workforce Management](#importing-time-off-balances-into-dynamics-365-workforce-management)
  - [In this article](#in-this-article)
  - [Introduction](#introduction)
  - [Security prerequisites](#security-prerequisites)
  - [Run the import sample](#run-the-import-sample)
  - [Negative scenario records](#negative-scenario-records)
  - [High-level overview](#high-level-overview)
  - [Synchronization checkpoints and recovery](#synchronization-checkpoints-and-recovery)
  - [Data model](#data-model)
    - [Time-Off Balance (`msdyn_wemtimeoffbalance`)](#time-off-balance-msdyn_wemtimeoffbalance)
  - [Steps to import a balance from a 3rd party system](#steps-to-import-a-balance-from-a-3rd-party-system)
  - [Idempotency and concurrency](#idempotency-and-concurrency)
    - [Recover duplicate active balances](#recover-duplicate-active-balances)
  - [Validation performed by Dynamics 365](#validation-performed-by-dynamics-365)

## Introduction

Dynamics 365 Workforce Management stores and displays an employee's current available time-off balance, in hours, per time-off type. The balance itself is owned and calculated by the customer's HR Information System (HRIS); HRIS remains the system of record. A customer-owned integration imports the latest calculated balance into Dynamics 365 so that employees and supervisors can see it in context on the time-off request form and the supervisor request card.

This sample requires a WEM solution version exposing `msdyn_wemtimeoffbalance` and the server validation described below. The sample does not install that solution or implement its plugins. Verify metadata, roles, and equal/older-watermark behavior in the intended non-production organization before enabling an integration.

This article describes the data model and the ordered steps a customer-owned integration follows to import a balance. The [standalone import sample](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/Program.cs) owns its [Dataverse client](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/DataverseClient.cs), schema constants, result model, and OAuth settings, with no dependency on the export project. Its `ImportTimeOffBalanceRecord` method performs the read-then-write described below using late-bound SDK entities; no generated proxy registration is required. Your own integration is free to use the [Organization Service](https://learn.microsoft.com/power-apps/developer/data-platform/org-service/overview) or the [Dataverse OData Web API](https://learn.microsoft.com/power-apps/developer/data-platform/webapi/overview) instead; the same ordered steps apply either way.

[Return to top](#in-this-article)

## Security prerequisites

Before importing, an administrator must verify the effective security roles of the integration identity, employees, and reviewers:

- The integration identity needs permission to read, create, and update the balance records used by the import, and appropriate lookup access and Append/Append To privileges for their resource and type references. Verify ownership-assignment permissions, including Assign where applicable, because the plugin assigns the employee as owner.
- Each employee's linked Dataverse user must have at least Basic (user-level) Read privilege on the Time Off Balance table (`msdyn_wemtimeoffbalance`, privilege `prvReadmsdyn_wemtimeoffbalance`). The plugin makes that user the balance owner. Ownership does not grant a missing table privilege; an import can fail when the intended owner lacks the required privilege.
- Managers and supervisor-team members also need Read privilege on the table. A record share supplies record access, not a missing table privilege.

Customer-defined roles, including copies of older shipped roles, must be reviewed and updated explicitly. Importing a new solution does not automatically add these privileges to independently maintained custom roles. An administrator can grant the minimum required privilege through an appropriate role assigned directly or through a team with applicable privilege inheritance. Do not grant organization-wide Read merely to enable access to an employee's own or explicitly shared balances.

The plugin does not assign security roles, elevate employee privileges, or fall back to the integration user as owner. If an import fails because the intended owner lacks table privileges, correct the user's role configuration, read back the affected balance to establish the write outcome, and retry the appropriate record. Confirm these prerequisites in a non-production organization with the actual custom roles before enabling the integration.

See [Dataverse ownership-based security](https://learn.microsoft.com/en-us/power-platform/admin/wp-security-cds) for the distinction between table privileges, record ownership, and sharing.

[Return to top](#in-this-article)

## Run the import sample

Install the .NET 9 SDK. Set the deliberately empty `dynamicsUrl` in [the import configuration](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/appSettings.json) to your HTTPS Dataverse organization URL; configuration is validated before authentication. The sample uses interactive OAuth through `clientId` and `redirectUri`; sign in as a user with permission to read, create, and update time-off balance records.

This is an interactive demonstration, not unattended production authentication. One invocation uses one client for the entire JSON batch; separate invocations can require separate sign-ins. A production integration must choose appropriate Dataverse authentication and maintain its own processing, ordering, and recovery state.

Prepare a JSON file containing an array of balances, even when importing only one record. Supply the existing agent and time-off type IDs, the HRIS-calculated hours, and the completed export's `syncedThroughOnUtc` checkpoint as `timeOffBalanceSyncedThroughOn`. The [array example below](#synchronization-checkpoints-and-recovery) shows all required fields. The included [sample-input.json](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/sample-input.json) contains two illustrative writes to the same pair at an equal watermark; replace its IDs and values for your target before importing. Unknown JSON properties are rejected.

From the repository root, pass that file path as the only argument:

```powershell
dotnet run --project src\3rdPartyIntegration\Import\TimeOffBalance\TimeOffBalance.SampleClient.csproj -- src\3rdPartyIntegration\Import\TimeOffBalance\sample-input.json
```

Use HRIS-calculated available hours such as `40.5`, `0`, or `-8` and a valid UTC timestamp ending in uppercase `Z`, such as `2026-10-09T10:17:15.0000000Z`. JSON input preserves the original timestamp text, requires the `Z` suffix, and validates it using the built-in date parser. Missing zones, numeric offsets (including `+00:00`), invalid dates, and future timestamps are rejected before authentication. The future check uses the host's current UTC clock; keep that clock accurate. Use the captured export checkpoint, not the current time at import or a timestamp from an unprocessed cycle.

> [!WARNING]
> A valid invocation writes a balance to the configured organization. Run only against an intended target and with an actual HRIS-calculated balance. The sample does not calculate balances or send requests to an HRIS.

The command reports `Created` or `Updated`, the balance row ID, and the submitted watermark, not a read-back of the stored timestamp. Exit codes are `0` for success, `1` for an import failure, and `2` for invalid input. Missing or extra arguments, unreadable or malformed files, non-array JSON, empty or null arrays, null records, and missing or invalid required fields are rejected before authentication. There is no validation-only mode: valid input proceeds to import. Server validation errors, including strictly older watermarks, return exit code `1`; equal watermarks are accepted.

Imports run sequentially and stop on the first failure. A record failure reports its one-based index and the number of completed records. Earlier writes are not rolled back, and a failed write's outcome can be unknown if its response was lost. Configuration or connection failures report zero completed records before any import begins. Read back affected rows and maintain per-pair completion state before retrying a partial batch.

Repeated agent/type pairs in one input array are allowed and are not deduplicated. They are written in input order; at an equal watermark, the later successful write replaces the earlier amount. Normally send only the latest desired HRIS calculation for each pair. The included repeated-pair example demonstrates sequential updates, not an atomic batch.

[Return to top](#in-this-article)

## Negative scenario records

[negative-scenarios.json](../../../../src/3rdPartyIntegration/Import/TimeOffBalance/negative-scenarios.json) contains 12 deliberately invalid requests, separate from normal import input:

- Create without watermark, available hours, agent, or time-off type.
- Create a duplicate employee/type balance.
- Create with a nonexistent agent (platform lookup rejection, not a custom plugin validation).
- Update an immutable agent or time-off type.
- Update available hours without a watermark.
- Clear available hours or the watermark explicitly.
- Submit a strictly older watermark.

Each case specifies `scenario`, `operation`, raw logical-name `attributes`, and a placeholder existing `balanceId` for updates. These are fixtures for manual API/plugin testing; this sample does not implement a negative-scenario runner or assert exact resource-message text. Omitting a field and sending explicit JSON `null` exercise different paths. Verify the expected rejection against the deployed version and caller language, not merely an unrelated fault.

These fixtures are descriptions, not directly executable Web API POST bodies. For Organization Service calls, convert lookup GUIDs to `EntityReference` values. For Web API calls, resolve the relationship navigation names and entity-set names from your org's metadata and construct the corresponding `@odata.bind` values; do not send lookup GUID strings as ordinary attributes.

The raw payload shape is **not compatible with the normal import array**, whose records require `agentId`, `timeOffTypeId`, `availableBalanceHours`, and `timeOffBalanceSyncedThroughOn`. Client validation rejects missing or invalid required fields before authentication, so it cannot send those malformed inputs to the plugin. The normal read-then-write flow also cannot force a duplicate create or change an existing row's immutable agent or time-off type. Use the specified raw attributes in a separately prepared manual create/update request instead.

Before manual testing, confirm the intended disposable non-production organization and replace every placeholder agent/type ID and existing balance ID. Verify that the duplicate pair already exists, that the older-watermark case is strictly before the canonical row's current stored watermark, and that the nonexistent agent still does not exist.

For missing-field Create cases, use an otherwise valid pair with **no active balance**, so a duplicate check cannot mask the required-field validation. For immutable-lookup Update cases, read the target first, retain its current amount, watermark, and unchanged lookup, and change only the lookup under test. Use existing replacement references so lookup-existence validation cannot mask immutability.

> [!WARNING]
> Manual API requests write to the target organization. If the server accepts an invalid request, data can be committed; these fixtures provide no execution or cleanup automation.

Authentication or connectivity failures do not demonstrate plugin rejection. Check the fault and plugin traces to establish which validation ran; message matching alone is not execution-flow evidence.

Missing pre-images are a registration failure, not something these payloads can simulate. Testing a resource without a linked user requires a separately prepared real resource; a random missing resource tests lookup existence instead.

[Return to top](#in-this-article)

## High-level overview

The two sync directions work together:

1. A customer-owned integration **exports** the WEM time-off requests that were approved or canceled since its watermark, using the pattern in the [export sample](../../Export/TimeOffRequests/readme.md), and sends them to HRIS.
1. HRIS processes the complete export, recalculates the employee's balance, and returns the new hours together with that export's request-derived `syncedThroughOnUtc` checkpoint (the latest returned `modifiedon`, never earlier than the supplied cutoff).
1. The integration **imports** that balance back into Dynamics 365 by writing a `msdyn_wemtimeoffbalance` row, following the steps below.

Dynamics 365 only needs the employee, the time-off type, the current balance in hours, and the synced-through watermark. HRIS-specific employee codes, time-off codes, source labels, effective dates, and correlation identifiers are mapped and logged by the integration before it calls Dataverse; Dynamics 365 does not store them.

[Return to top](#in-this-article)

## Synchronization checkpoints and recovery

Follow the [complete incremental sync cycle](../../Export/TimeOffRequests/readme.md#complete-an-incremental-sync-cycle) for exporting requests, applying them in HRIS, importing balances, and persisting the next cutoff. The samples do not perform HRIS processing or maintain a recovery ledger.

Use the completed export's file-level `syncedThroughOnUtc` as the import input `timeOffBalanceSyncedThroughOn`. The importer writes it to `msdyn_timeoffbalancesyncedthroughon` alongside the available balance. Keep the timestamp unchanged through the round trip; do not replace it with the import machine's current time, an individual request's earlier timestamp, or a timestamp from a batch HRIS has not finished processing.

For example, if the export checkpoint is `2026-10-03T11:00:00Z` and HRIS calculates 104 available hours for an affected pair after processing the complete batch, the input file contains this array (also available as [sample-import.json](sample-import.json)):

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

The server rejects only timestamps strictly older than the canonical stored watermark; equality is accepted. If a response was lost, read back the row and compare the stored timestamp and expected values. An equal timestamp with matching values can be recorded as already applied. If values differ, reconcile the current HRIS calculation and processing ledger before retrying: an obsolete retry with the same watermark would be accepted and could overwrite a later correction. A newer stored timestamp means another cycle has advanced WEM request coverage; do not force the old calculation through. Keep per-pair completion state because an import batch can commit earlier rows before a later row fails, and retry only unresolved, still-current work.

An empty export retains the previous checkpoint. An HRIS-only accrual, correction, or reset can reuse that unchanged watermark when WEM request coverage has not changed; do not invent a newer timestamp. The watermark is not an HRIS source timestamp or version. Serialize calculations, imports, and retries per employee and time-off type, maintain HRIS source ordering in the integration's own state, and suppress obsolete retries. The last accepted equal-watermark write wins on the updated row; the server cannot distinguish a current HRIS change from a delayed obsolete payload with the same watermark. This does not solve authoritative freshness or make concurrent writes atomic.

For a positive equal-watermark check in a confirmed test organization, first import the example above with `104` hours. With no intervening source change, keep its IDs and timestamp and import HRIS-calculated values of `112`, `-8`, and `-8` in sequence. Each update is accepted (increase, decrease, and unchanged amount); read back each amount and the unchanged watermark. Equality is not a negative scenario.

The export uses strict `>` with no overlap. This recovery procedure prevents skipping known unfinished work, not changes that become visible after their timestamp boundary has passed. See the export guide's lossless-synchronization limitation before treating the timestamp as proof that every change was observed.

[Return to top](#in-this-article)

## Data model

### Time-Off Balance (`msdyn_wemtimeoffbalance`)

Entity **msdyn_wemtimeoffbalance** stores the latest synchronized available balance for one employee and one time-off type. The following attributes are written by the import:

| Display Name (*Logical name*) | Value type | Required | Description |
| ----------------------------- | ---------- | :------: | ----------- |
| Agent (*msdyn_agent*) | Lookup on `bookableresource` | Yes | The employee the balance belongs to. Must resolve to an existing user-backed bookable resource. |
| Time-Off Type (*msdyn_timeofftype*) | Lookup on `msdyn_timeofftype` | Yes | The WEM time-off type the balance applies to. Must resolve to an existing type. |
| Available Balance Hours (*msdyn_availablebalancehours*) | Decimal | Yes | The current available balance, **in hours**, including positive, zero, or negative HRIS-calculated values. Dynamics 365 does not accept days. |
| Synced Through On (*msdyn_timeoffbalancesyncedthroughon*) | DateTime (UTC) | Yes | The successfully processed export's request-derived `syncedThroughOnUtc` checkpoint. Used for ordering validation and displayed alongside the balance in current WEM request experiences; it is not an HRIS revision or freshness guarantee. |

[Return to top](#in-this-article)

## Steps to import a balance from a 3rd party system

For each balance HRIS returns, the integration performs a **read-then-write**:

1. Map the HRIS employee and leave code to the Dynamics 365 identifiers your export cycle already resolved: the `bookableresource` id (`agentId`) and the `msdyn_timeofftype` id (`timeOffTypeId`).

1. Determine `availableBalanceHours` - the current balance in hours, exactly as HRIS calculated it.

1. Set `timeOffBalanceSyncedThroughOn` to the file-level `syncedThroughOnUtc` calculated from the latest returned `modifiedon` (never earlier than the previous cutoff). Use it only after HRIS has successfully processed that complete export and calculated this balance. The importer retains its existing parameter and Dataverse field names.

1. **Read** up to two active (`statecode = 0`) `msdyn_wemtimeoffbalance` rows for this `agentId` and `timeOffTypeId`. If more than one active row matches, reject the import without writing and resolve the active duplicates.

1. **Write**:
  - If exactly one row exists, **update** it, setting only `msdyn_availablebalancehours` and `msdyn_timeoffbalancesyncedthroughon`. The immutable agent/type references are not resubmitted.
  - If no row exists, **create** one, setting `msdyn_agent`, `msdyn_timeofftype`, `msdyn_availablebalancehours`, and `msdyn_timeoffbalancesyncedthroughon`.

Inactive balances are retired history, not current balances. The importer leaves them untouched and creates a new active row when no active match exists; it never automatically reactivates or deletes a retired row. WEM's current-balance displays, create duplicate check, and canonical watermark query also exclude inactive rows. Within the active rows, canonical selection remains greatest synced-through watermark, then latest create time. Retirement does not change the equal-watermark or concurrency limitations below.

[Return to top](#in-this-article)

## Idempotency and concurrency

Use one serialized writer per employee/type pair across all integration instances, including creates, reactivations, updates, and retries. The active-row duplicate check is best-effort and does not lock the pair. Reactivation must not introduce another active row; inactive balances remain retired history and do not block replacement creates.

### Recover duplicate active balances

The sample deliberately stops without writing when multiple active matches exist. It does not choose and deactivate records automatically. An administrator or integration owner must:

1. Pause every writer for the affected employee/type pair.
2. Retrieve all active matching balances with paging. Retain the canonical row: greatest synced-through watermark, then latest created time, then primary ID ascending for an exact tie. Record the retained and other row IDs in the integration's recovery ledger.
3. Deactivate the other active rows through supported Dataverse updates. Use the inactive state's default status reason from your organization's metadata rather than assuming a `statuscode` value. Preserve them as history; do not delete them or reactivate existing retired rows.
4. Read back the pair and confirm exactly one active row remains. Reconcile its hours and watermark with the current HRIS calculation; do not overwrite it with an obsolete retry payload.
5. Resume the single serialized writer and retry only unresolved, still-current imports. If any recovery step fails, keep the writers paused until readback confirms the intended state.

Before relying on retirement or duplicate recovery, verify that your deployed table exposes an inactive state and permits the transition. If metadata is incomplete or Dataverse rejects the state/status update, keep writers paused and have an administrator resolve the deployed solution or configuration; do not guess status codes or delete history to bypass the failure.

The sample uses **no alternate key**. It reads before writing so exactly one existing row is updated and multiple matches are rejected, but that check alone cannot prevent two concurrent callers from creating the same pair. Do not rely on deterministic primary-ID generation. Serialize calculations, imports, and retries for each employee/type pair, resolve existing duplicates before importing, and do not assume a read-then-write is an atomic upsert. Equal-watermark writes are accepted by a supporting solution, so an obsolete retry can overwrite a later balance at the same watermark; use the read-back and ledger recovery described above. The plugin's canonical-row query and watermark check provide no atomic concurrency guarantee.

[Return to top](#in-this-article)

## Validation performed by Dynamics 365

A server-side plugin validates every balance import:

- **Strictly older watermarks are rejected; equal watermarks are accepted.** For a given employee and time-off type, an update whose `msdyn_timeoffbalancesyncedthroughon` is **strictly older than** the canonical stored value is rejected. Always send the WEM request watermark HRIS actually processed. Sequential updates keep coverage nondecreasing, but this cannot reject an obsolete HRIS calculation carrying the same watermark.
- **The employee resource must have a linked system user.** A `bookableresource` with no associated user is rejected. The error carries no employee-readable values.
- **Hours only.** Balance values are decimal hours, with positive, zero, and negative amounts preserved. Convert from days in HRIS before importing.

The imported balance can be momentarily stale between a WEM approval or cancellation and the next HRIS round trip. Current WEM request experiences display the stored synced-through checkpoint alongside the available balance using the viewer's locale and time zone. That checkpoint records WEM request coverage, not the age or authoritative freshness of the HRIS calculation.

[Return to top](#in-this-article)
