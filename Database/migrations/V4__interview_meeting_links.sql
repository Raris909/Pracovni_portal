-- Remember who could have seen a link even after cancellation or slot edits.
CREATE FUNCTION portal.meeting_link_hash(url text) RETURNS bytea
    LANGUAGE sql IMMUTABLE STRICT
    AS $$ SELECT sha256(convert_to(btrim(url), 'UTF8')) $$;

CREATE TABLE portal.interview_meeting_links (
    company_id uuid NOT NULL REFERENCES portal.companies (id),
    link_hash bytea NOT NULL,
    candidate_id uuid REFERENCES portal.users (id),
    PRIMARY KEY (company_id, link_hash)
);

-- Earlier versions published these links in the available slots list.
-- Unknown recipients (NULL) prevent any new booking with the old URL.
INSERT INTO portal.interview_meeting_links (company_id, link_hash)
SELECT DISTINCT company_id, portal.meeting_link_hash(meeting_url)
FROM portal.interview_slots WHERE meeting_url IS NOT NULL;
