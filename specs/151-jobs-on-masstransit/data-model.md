# Data Model: Move background jobs to MassTransit consumers

The living model is amended in place: [data-model.md](../001-birrapoint-mvp/data-model.md) §Invitation,
§ResultsPipeline, §ResultEmailDelivery, §DispatchJob. This file only summarises the change.

| Schema | Added | Changed | Removed (PR 3) |
|---|---|---|---|
| `organization` | — | `Invitations.SendQueuedAt` (timestamptz, null) — PR 1 | — |
| `publication` | `ResultsPipelines`, `ResultEmailDeliveries` — PR 2 | — | — |
| `jobs` | — | — | `DispatchJobs`, `__EFMigrationsHistory`, schema |

**ResultsPipeline** (one per competition): `CompetitionId` (PK, plain id, no FK), `SheetsStatus`, `ArchiveStatus`
(`Pending` \| `Running` \| `Completed` \| `Failed`, stored as text), `PendingRefreshEntryIds` (`uuid[]`, default empty),
`CreatedAt`, `UpdatedAt`. Rules: sheets complete before the archive starts; `RequestRefresh` only appends while
`ArchiveStatus != Completed`; `TakePendingRefreshes` returns and clears the list when the archive completes.

**ResultEmailDelivery** (one per competition and participant): `Id` (PK), `CompetitionId`, `ParticipantId`
(unique together), `Status` (`Pending` \| `Running` \| `Completed` \| `Failed`), `Attempts` (int), `LastError`
(varchar 2000, null), `SentAt` (null), `CreatedAt`, `UpdatedAt`. Transitions: `Pending → Running → Completed`;
`Running → Pending` (failed, not final) or `Failed` (final); `Failed → Pending` only through `Retry()` (attempts reset,
raises `ResultEmailRetryRequested`). `Completed` is terminal.

**Invitation.SendQueuedAt**: set by `QueueSend()`/`Resend()` (raise `InvitationSendQueued`), cleared on `Sent` and on
the final failed attempt. The `send-invitation` message carries the stamp (`queuedAt`, whole microseconds); the
consumer sends only while it equals the current value, and the failure write only touches the invitation while it
still matches. Notify selects `Status = Pending AND SendQueuedAt IS NULL`. Not exposed by the API.

Domain events (in-process, no table): `JudgeAccountRequested`, `InvitationSendQueued` (Organization),
`ResultEmailRetryRequested` (Publication).
