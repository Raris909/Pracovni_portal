CREATE TABLE portal.revoked_access_tokens (
    token_id uuid PRIMARY KEY,
    reject_until timestamptz NOT NULL
);
CREATE INDEX revoked_access_tokens_reject_until_idx ON portal.revoked_access_tokens (reject_until);
