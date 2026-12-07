-- Applications: application (spis vloge), submissions in rounds, documents, records and the event log.
-- Never edit this script after it has been applied; add 0002_... instead.

CREATE TABLE applications (
    id                   uuid PRIMARY KEY,
    external_reference   text NULL,
    status               text NOT NULL CHECK (status IN ('ODDANA', 'V_OBRAVNAVI')),
    created_at           timestamptz NOT NULL,
    case_file_created_at timestamptz NULL,
    -- per-application event counter; the row is locked for every change
    version              int NOT NULL DEFAULT 0
);
CREATE INDEX applications_external_reference_idx ON applications (external_reference);

-- round 0 is the submission, round n the n-th supplement
CREATE TABLE submissions (
    id              uuid PRIMARY KEY,
    application_id  uuid NOT NULL REFERENCES applications (id),
    round           int NOT NULL CHECK (round >= 0),
    idempotency_key text NOT NULL UNIQUE,
    request_sha256  char(64) NOT NULL,
    received_at     timestamptz NOT NULL,
    UNIQUE (application_id, round)
);

CREATE TABLE documents (
    id             uuid PRIMARY KEY,
    application_id uuid NOT NULL REFERENCES applications (id),
    submission_id  uuid NOT NULL REFERENCES submissions (id),
    kind           text NOT NULL CHECK (kind IN ('vloga', 'prometno_dovoljenje', 'potrdilo_o_skodnem_dogajanju',
                                                 'fotografija', 'sporocilo', 'priloga')),
    view           text NULL CHECK (view IN ('spredaj', 'zadaj', 'levo', 'desno', 'stevec')),
    file_name      text NOT NULL,
    media_type     text NOT NULL,
    size_bytes     int NOT NULL,
    sha256         char(64) NOT NULL,
    content        bytea NOT NULL,
    created_at     timestamptz NOT NULL
);
-- JPEG and PDF do not compress; store out of line without trying
ALTER TABLE documents ALTER COLUMN content SET STORAGE EXTERNAL;
CREATE INDEX documents_application_idx ON documents (application_id);

-- append-only, versioned records written by agents (extracted data, vehicle assessment); latest version is current
CREATE TABLE records (
    id             uuid PRIMARY KEY,
    application_id uuid NOT NULL REFERENCES applications (id),
    kind           text NOT NULL CHECK (kind IN ('extraction', 'vehicle_assessment')),
    version        int NOT NULL,
    data           jsonb NOT NULL,
    sha256         char(64) NOT NULL,
    actor          text NOT NULL,
    created_at     timestamptz NOT NULL,
    UNIQUE (application_id, kind, version)
);

-- event log and transactional outbox: every change and its event are written in one transaction;
-- published_at is for a later dispatcher to Kafka
CREATE TABLE events (
    sequence            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    id                  uuid NOT NULL UNIQUE,
    application_id      uuid NOT NULL REFERENCES applications (id),
    application_version int NOT NULL,
    type                text NOT NULL,
    occurred_at         timestamptz NOT NULL,
    actor               text NOT NULL,
    payload             jsonb NOT NULL,
    published_at        timestamptz NULL,
    UNIQUE (application_id, application_version)
);
CREATE INDEX events_unpublished_idx ON events (sequence) WHERE published_at IS NULL;
