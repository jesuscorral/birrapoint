import Dexie from 'dexie';
import type { Table } from 'dexie';

import type {
  EvaluationComments,
  EvaluationDescriptors,
  EvaluationScores,
} from '../../shared/evaluations/evaluation-record';

/**
 * In-progress evaluation-sheet fields (data-model.md §Client-side stores), written ≤300 ms after
 * each change (SC-003) and deleted on successful submit. `tastingTableId` isn't part of the key
 * but is needed to know where the draft eventually submits — and, like `OutboxRow`'s own
 * `tastingTableId` index, is indexed (v2) because judge removal needs to look up "drafts for this table"
 * directly when a judge is removed, not only the ones that happen to have a matching outbox row.
 */
export interface DraftRow {
  beerEntryId: string;
  tastingTableId: string;
  scores: EvaluationScores;
  comments: EvaluationComments;
  /** Session 2026-09-21 (FR-063) — optional, not indexed, so no Dexie version bump was needed. */
  descriptors?: EvaluationDescriptors;
  feedback?: string;
  updatedAt: string;
}

/**
 * Submitted-but-unsynced evaluation payload + attempt metadata (R-08), keyed by the deterministic
 * `{competitionId}:{tableId}:{judgeId}:{entryId}` idempotency key (R-07). `tastingTableId` is
 * indexed (not just embedded in the key) because judge removal needs to look up "outbox items for this
 * table" when a judge is removed.
 */
export interface OutboxRow {
  idempotencyKey: string;
  tastingTableId: string;
  beerEntryId: string;
  scores: EvaluationScores;
  comments: EvaluationComments;
  /** Session 2026-09-21 (FR-063) — optional, not indexed, so no Dexie version bump was needed. */
  descriptors?: EvaluationDescriptors;
  feedback?: string;
  attempts: number;
  lastAttemptAt?: string;
  lastError?: string;
}

/** IndexedDB via Dexie (R-08) — a cache, never the source of truth; a device wipe loses only unsynced work (FR-027). */
export class BirraPointDb extends Dexie {
  drafts!: Table<DraftRow, string>;
  outbox!: Table<OutboxRow, string>;

  constructor() {
    super('birrapoint');
    this.version(1).stores({
      drafts: 'beerEntryId',
      outbox: 'idempotencyKey, tastingTableId',
    });
    // v2: index drafts by tastingTableId too, so rejectOutboxForTable() can purge every
    // draft for a table directly — not only the ones that happen to already have a matching
    // outbox row.
    this.version(2).stores({
      drafts: 'beerEntryId, tastingTableId',
    });
  }
}

export const db = new BirraPointDb();
