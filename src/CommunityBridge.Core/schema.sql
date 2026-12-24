-- Marks the file as a Community Bridge database ("CBRD"), so reset never replaces anything else.
PRAGMA application_id = 0x43425244;

CREATE TABLE nonprofits (
    id   TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL
) STRICT;

-- UNIQUE (nonprofit_id, id) lets requests use composite foreign keys, so a request
-- cannot point at another nonprofit's staff, participant or fund (R-09).
CREATE TABLE staff (
    id           TEXT PRIMARY KEY NOT NULL,
    nonprofit_id TEXT NOT NULL REFERENCES nonprofits (id),
    name         TEXT NOT NULL,
    role         TEXT NOT NULL CHECK (role IN ('CaseWorker', 'ProgramManager', 'Finance')),
    UNIQUE (nonprofit_id, id)
) STRICT;

CREATE TABLE participants (
    id           TEXT PRIMARY KEY NOT NULL,
    nonprofit_id TEXT NOT NULL REFERENCES nonprofits (id),
    name         TEXT NOT NULL,
    UNIQUE (nonprofit_id, id)
) STRICT;

CREATE TABLE funds (
    id               TEXT PRIMARY KEY NOT NULL,
    nonprofit_id     TEXT NOT NULL REFERENCES nonprofits (id),
    name             TEXT NOT NULL,
    allocation_cents INTEGER NOT NULL CHECK (allocation_cents >= 0),
    UNIQUE (nonprofit_id, id)
) STRICT;

CREATE TABLE requests (
    seq             INTEGER PRIMARY KEY,   -- insertion order, breaks ties in "newest first"
    id              TEXT NOT NULL UNIQUE,
    nonprofit_id    TEXT NOT NULL REFERENCES nonprofits (id),
    participant_id  TEXT NOT NULL,
    fund_id         TEXT NOT NULL,
    amount_cents    INTEGER NOT NULL CHECK (amount_cents > 0),
    purpose         TEXT NOT NULL CHECK (purpose <> '' AND length(purpose) <= 500),
    status          TEXT NOT NULL CHECK (status IN ('Pending', 'Approved', 'Rejected', 'Paid')),
    idempotency_key TEXT NOT NULL,
    created_by      TEXT NOT NULL,
    created_at      TEXT NOT NULL,
    decided_by      TEXT,
    decided_at      TEXT,
    paid_by         TEXT,
    paid_at         TEXT,
    UNIQUE (created_by, idempotency_key),  -- R-07
    CHECK ((status = 'Pending') = (decided_by IS NULL)),
    CHECK ((decided_by IS NULL) = (decided_at IS NULL)),
    CHECK ((status = 'Paid') = (paid_by IS NOT NULL)),
    CHECK ((paid_by IS NULL) = (paid_at IS NULL)),
    FOREIGN KEY (nonprofit_id, participant_id) REFERENCES participants (nonprofit_id, id),
    FOREIGN KEY (nonprofit_id, fund_id)        REFERENCES funds (nonprofit_id, id),
    FOREIGN KEY (nonprofit_id, created_by)     REFERENCES staff (nonprofit_id, id),
    FOREIGN KEY (nonprofit_id, decided_by)     REFERENCES staff (nonprofit_id, id),
    FOREIGN KEY (nonprofit_id, paid_by)        REFERENCES staff (nonprofit_id, id)
) STRICT;

CREATE INDEX requests_by_fund ON requests (fund_id, status);

-- Second guard. FundingService checks these rules first; if a trigger fires, the service has a bug.

CREATE TRIGGER requests_start_pending BEFORE INSERT ON requests
WHEN NEW.status <> 'Pending'
BEGIN
    SELECT RAISE(ABORT, 'guard: requests start as Pending');
END;

-- INSERT OR REPLACE deletes the old row without firing delete triggers, so block it here.
CREATE TRIGGER requests_no_replace BEFORE INSERT ON requests
WHEN EXISTS (SELECT 1 FROM requests
             WHERE seq = NEW.seq OR id = NEW.id
                OR (created_by = NEW.created_by AND idempotency_key = NEW.idempotency_key))
BEGIN
    SELECT RAISE(ABORT, 'guard: request already exists');
END;

CREATE TRIGGER requests_no_delete BEFORE DELETE ON requests
BEGIN
    SELECT RAISE(ABORT, 'guard: requests cannot be deleted');
END;

CREATE TRIGGER requests_no_edit BEFORE UPDATE ON requests
WHEN (NEW.seq, NEW.id, NEW.nonprofit_id, NEW.participant_id, NEW.fund_id, NEW.amount_cents,
      NEW.purpose, NEW.idempotency_key, NEW.created_by, NEW.created_at)
  IS NOT
     (OLD.seq, OLD.id, OLD.nonprofit_id, OLD.participant_id, OLD.fund_id, OLD.amount_cents,
      OLD.purpose, OLD.idempotency_key, OLD.created_by, OLD.created_at)
  OR (OLD.decided_by IS NOT NULL
      AND (NEW.decided_by, NEW.decided_at) IS NOT (OLD.decided_by, OLD.decided_at))
BEGIN
    SELECT RAISE(ABORT, 'guard: submitted fields cannot change');
END;

CREATE TRIGGER requests_transition BEFORE UPDATE ON requests
WHEN NOT ((OLD.status = 'Pending'  AND NEW.status IN ('Approved', 'Rejected'))
       OR (OLD.status = 'Approved' AND NEW.status = 'Paid'))
BEGIN
    SELECT RAISE(ABORT, 'guard: transition not allowed');
END;

CREATE TRIGGER requests_no_overspend BEFORE UPDATE ON requests
WHEN OLD.status = 'Pending' AND NEW.status = 'Approved'
 AND NEW.amount_cents
     + (SELECT COALESCE(SUM(amount_cents), 0) FROM requests
        WHERE fund_id = NEW.fund_id AND status IN ('Approved', 'Paid'))
   > (SELECT allocation_cents FROM funds WHERE id = NEW.fund_id)
BEGIN
    SELECT RAISE(ABORT, 'guard: fund would be overspent');
END;
