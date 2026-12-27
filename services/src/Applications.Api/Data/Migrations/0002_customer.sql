-- Customer portal: the owner of an application (subject of the customer's token), a readable reference, the cover the
-- customer chose, the whole customer-visible lifecycle and the snapshots the process reports (supplement request,
-- offer, policy, rejection). Never edit this script after it has been applied; add 0003_... instead.

ALTER TABLE applications DROP CONSTRAINT applications_status_check;
ALTER TABLE applications ADD CONSTRAINT applications_status_check CHECK (status IN (
    'ODDANA', 'V_OBRAVNAVI', 'CAKA_DOPOLNITEV', 'PONUDBA', 'SPREJETA', 'SKLENJENO', 'ZAVRNJENA', 'ZAPRTA', 'POTEKLA'));

ALTER TABLE applications
    -- null for applications submitted on the internal route (test harness)
    ADD COLUMN owner              text NULL,
    ADD COLUMN reference          text NULL,
    ADD COLUMN insurance_type     text NULL CHECK (insurance_type IN ('AO', 'AO+KASKO')),
    ADD COLUMN deductible         int NULL CHECK (deductible IN (0, 1, 2)),
    -- a technician reviewed (or is reviewing) the application
    ADD COLUMN reviewed           boolean NOT NULL DEFAULT false,
    -- current snapshots as the customer sees them; their history is in the event log
    ADD COLUMN supplement_request jsonb NULL,
    ADD COLUMN offer              jsonb NULL,
    ADD COLUMN policy             jsonb NULL,
    ADD COLUMN rejection          jsonb NULL;

-- readable number for the customer: VL-<year>-<n>, at least 4 digits
CREATE SEQUENCE application_reference_seq;
WITH numbered AS (SELECT id, created_at, row_number() OVER (ORDER BY created_at, id) AS n FROM applications)
UPDATE applications a
SET reference = 'VL-' || to_char(numbered.created_at AT TIME ZONE 'UTC', 'YYYY') || '-'
                || lpad(numbered.n::text, greatest(4, length(numbered.n::text)), '0')
FROM numbered WHERE numbered.id = a.id;
SELECT setval('application_reference_seq', greatest((SELECT count(*) FROM applications), 1), (SELECT count(*) FROM applications) > 0);
ALTER TABLE applications ALTER COLUMN reference SET NOT NULL;
ALTER TABLE applications ADD CONSTRAINT applications_reference_key UNIQUE (reference);

CREATE INDEX applications_owner_idx ON applications (owner, created_at DESC) WHERE owner IS NOT NULL;

-- the outbox has two destinations: the process (messages to Camunda) and Kafka (published_at)
ALTER TABLE events ADD COLUMN process_published_at timestamptz NULL;
