-- Offers: one offer per application, composed and checked in step "Sestavi in preveri ponudbo" (T_ponudba).
-- Never edit this script after it has been applied; add 0002_... instead.

CREATE SEQUENCE offer_number_seq;

CREATE TABLE offers (
    -- PON-<year>-<n>, at least 4 digits
    number               text PRIMARY KEY,
    application_id       uuid NOT NULL UNIQUE,
    -- the customer (subject of the token); null for applications without one (test harness)
    owner                text NULL,
    status               text NOT NULL CHECK (status IN ('PONUDBA', 'SPREJETA')),
    created_at           timestamptz NOT NULL,
    valid_until          date NOT NULL,
    insurance_type       text NOT NULL CHECK (insurance_type IN ('AO', 'AO+KASKO')),
    deductible           int NULL CHECK (deductible IN (0, 1, 2)),
    mtpl                 numeric(12, 2) NOT NULL,
    casco                numeric(12, 2) NOT NULL,
    total                numeric(12, 2) NOT NULL,
    tariff               text NOT NULL,
    rules_version        text NOT NULL,
    considered           jsonb NOT NULL,
    justification        text NOT NULL,
    -- agent: the justification agent's text passed the check; predloga: the neutral template replaced it
    justification_source text NOT NULL CHECK (justification_source IN ('agent', 'predloga')),
    -- the agent's text when it was replaced, for the trace
    rejected_justification text NULL,
    -- the premium record as Premium calculated it (amounts, breakdown, tariff)
    premium              jsonb NOT NULL,
    customer             jsonb NULL,
    vehicle              jsonb NULL,
    reviewed             boolean NOT NULL DEFAULT false,
    accepted_at          timestamptz NULL,
    CONSTRAINT offers_total_check CHECK (total = mtpl + casco)
);

CREATE INDEX offers_owner_idx ON offers (owner) WHERE owner IS NOT NULL;
