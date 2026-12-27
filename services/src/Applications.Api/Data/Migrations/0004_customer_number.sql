-- What the process needs besides the documents: the customer's number at the insurer, with which Registries checks the
-- owner and the claims history, and the date of the application, from which ages and periods are counted. Never edit this
-- script after it has been applied; add 0005_... instead.

ALTER TABLE applications
    -- from the customer's token (Keycloak); null for a new customer, who has no number yet
    ADD COLUMN customer_number  text NULL,
    -- the day of the submission in Slovenia; a test application may state another one
    ADD COLUMN application_date date NULL;

UPDATE applications SET application_date = (created_at AT TIME ZONE 'Europe/Ljubljana')::date;
ALTER TABLE applications ALTER COLUMN application_date SET NOT NULL;
