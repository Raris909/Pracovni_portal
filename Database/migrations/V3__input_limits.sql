SET LOCAL search_path = portal, public;

-- NOT VALID: stávající řádky se nekontrolují, nové a upravené musí pravidla splnit.
ALTER TABLE chat_messages
    ADD CONSTRAINT chat_messages_body_max_length
    CHECK (char_length(body) <= 4000) NOT VALID;

ALTER TABLE applications
    ADD CONSTRAINT applications_cover_message_max_length
    CHECK (cover_message IS NULL OR char_length(cover_message) <= 5000) NOT VALID;

ALTER TABLE users
    ADD CONSTRAINT users_phone_format
    CHECK (phone IS NULL OR phone ~ '^\+?[0-9(][0-9 ()\-]{4,29}$') NOT VALID;