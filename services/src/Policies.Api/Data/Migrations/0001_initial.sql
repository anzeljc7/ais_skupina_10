-- Policies: one policy per accepted offer, issued in step "Izdaj polico" (T_polica).
-- Never edit this script after it has been applied; add 0002_... instead.

CREATE SEQUENCE policy_number_seq;

CREATE TABLE policies (
    -- POL-<year>-<n>, at least 4 digits
    number         text PRIMARY KEY,
    application_id uuid NOT NULL UNIQUE,
    offer_number   text NOT NULL UNIQUE,
    -- the customer (subject of the token); null for applications without one (test harness)
    owner          text NULL,
    issued_at      timestamptz NOT NULL,
    valid_from     date NOT NULL,
    valid_to       date NOT NULL,
    insurance_type text NOT NULL CHECK (insurance_type IN ('AO', 'AO+KASKO')),
    deductible     int NULL CHECK (deductible IN (0, 1, 2)),
    mtpl           numeric(12, 2) NOT NULL,
    casco          numeric(12, 2) NOT NULL,
    total          numeric(12, 2) NOT NULL,
    tariff         text NOT NULL,
    customer       jsonb NULL,
    vehicle        jsonb NULL,
    CONSTRAINT policies_period_check CHECK (valid_to > valid_from),
    CONSTRAINT policies_total_check CHECK (total = mtpl + casco)
);

CREATE INDEX policies_owner_idx ON policies (owner) WHERE owner IS NOT NULL;
