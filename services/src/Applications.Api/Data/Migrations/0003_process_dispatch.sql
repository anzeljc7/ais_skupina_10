-- The outbox dispatcher passes ApplicationSubmitted and SupplementReceived on to the process (Camunda messages
-- application-received and supplement-received). Never edit this script after it has been applied; add 0004_... instead.

-- Before the dispatcher the test script started the process itself: those events are not passed on again.
UPDATE events SET process_published_at = occurred_at WHERE process_published_at IS NULL;

CREATE INDEX events_process_pending_idx ON events (sequence)
    WHERE process_published_at IS NULL AND type IN ('ApplicationSubmitted', 'SupplementReceived');
