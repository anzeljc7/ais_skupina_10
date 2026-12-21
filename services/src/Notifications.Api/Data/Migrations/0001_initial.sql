-- Notifications: messages to customers, made from application events (Kafka topic application-events)

-- every application event is handled once: a repeat from Kafka (after a crash or a rebalance) finds its id here
CREATE TABLE handled_events (
    event_id       uuid PRIMARY KEY,
    application_id uuid NOT NULL,
    handled_at     timestamptz NOT NULL
);

-- the customer's inbox (owner is the customer's subject in Keycloak)
CREATE TABLE messages (
    id             uuid PRIMARY KEY,
    owner          text NOT NULL,
    application_id uuid NOT NULL,
    event_id       uuid NOT NULL UNIQUE REFERENCES handled_events (event_id),
    kind           text NOT NULL CHECK (kind IN ('supplement', 'offer', 'policy', 'rejection', 'closed', 'expired')),
    subject        text NOT NULL,
    body           text NOT NULL,
    sent_at        timestamptz NOT NULL,
    read_at        timestamptz NULL
);
CREATE INDEX messages_owner_idx ON messages (owner, sent_at DESC);
