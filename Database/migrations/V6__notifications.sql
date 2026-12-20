SET LOCAL search_path = portal, public;

-- Missing row = all enabled. NULL disables a reminder. Re-enabling only affects future checkpoints.
CREATE TABLE notification_preferences (
    user_id uuid PRIMARY KEY REFERENCES users(id) ON DELETE CASCADE,
    chat boolean NOT NULL DEFAULT true,
    applications boolean NOT NULL DEFAULT true,
    interviews boolean NOT NULL DEFAULT true,
    team boolean NOT NULL DEFAULT true,
    first_reminder_since timestamptz DEFAULT '-infinity',
    second_reminder_since timestamptz DEFAULT '-infinity',
    first_reminder_minutes integer NOT NULL DEFAULT 1440 CHECK (first_reminder_minutes BETWEEN 1 AND 10080),
    second_reminder_minutes integer NOT NULL DEFAULT 60 CHECK (second_reminder_minutes BETWEEN 1 AND 10080),
    CONSTRAINT distinct_active_reminders CHECK (
        first_reminder_since IS NULL OR second_reminder_since IS NULL OR first_reminder_minutes <> second_reminder_minutes
    )
);

CREATE TABLE notifications (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    -- Only HR notifications require continued membership.
    company_id uuid REFERENCES companies(id) ON DELETE CASCADE,
    application_id uuid REFERENCES applications(id) ON DELETE CASCADE,
    conversation_id uuid REFERENCES conversations(id) ON DELETE CASCADE,
    title text NOT NULL,
    context text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    is_read boolean NOT NULL DEFAULT false,
    reminder_booking_id uuid REFERENCES interview_bookings(id) ON DELETE CASCADE,
    reminder_slot smallint CONSTRAINT valid_reminder_slot CHECK (reminder_slot IN (1, 2)),
    chat_message_count integer CHECK (chat_message_count IS NULL OR (conversation_id IS NOT NULL AND chat_message_count > 0)),
    CONSTRAINT reminder_fields_together CHECK ((reminder_booking_id IS NULL) = (reminder_slot IS NULL))
);
CREATE INDEX notifications_inbox ON notifications(user_id, created_at DESC, id DESC);
CREATE INDEX notifications_unread ON notifications(user_id) WHERE NOT is_read;

-- Identify each reminder by slot even when its lead time changes.
CREATE UNIQUE INDEX notification_reminder_once
    ON notifications (reminder_booking_id, reminder_slot, user_id)
    WHERE reminder_booking_id IS NOT NULL;
CREATE INDEX active_interviews_by_start ON interview_slots (starts_at) WHERE is_active;

CREATE UNIQUE INDEX notifications_chat_group ON notifications (user_id, conversation_id)
    WHERE chat_message_count IS NOT NULL;

CREATE VIEW visible_notifications AS
SELECT n.id, n.user_id, n.company_id, n.application_id, n.conversation_id,
       n.title, n.context, n.created_at, n.is_read, n.chat_message_count
FROM portal.notifications n
WHERE (n.conversation_id IS NULL OR n.chat_message_count IS NOT NULL)
AND EXISTS (SELECT FROM portal.users u WHERE u.id = n.user_id AND u.is_active)
AND (n.company_id IS NULL OR EXISTS (
    SELECT FROM portal.company_members m
    WHERE m.company_id = n.company_id AND m.user_id = n.user_id AND m.is_active
));

-- Filter each recipient before inserting or updating a chat group.
CREATE FUNCTION notify_application(app_id uuid, heading text, for_hr boolean,
    member_id uuid DEFAULT NULL, chat_id uuid DEFAULT NULL, interview boolean DEFAULT false)
RETURNS void LANGUAGE sql AS $$
    INSERT INTO portal.notifications AS inbox
        (user_id, company_id, application_id, conversation_id, title, context, chat_message_count)
    SELECT u.id, CASE WHEN for_hr THEN a.company_id END, a.id, chat_id, heading,
        j.title || ' · ' || CASE WHEN for_hr THEN candidate.first_name || ' ' || candidate.last_name ELSE c.name END,
        CASE WHEN chat_id IS NOT NULL THEN 1 END
    FROM portal.applications a
    JOIN portal.job_offers j ON j.id = a.job_offer_id
    JOIN portal.companies c ON c.id = a.company_id
    JOIN portal.users candidate ON candidate.id = a.candidate_id
    LEFT JOIN portal.company_members m ON for_hr AND m.company_id = a.company_id AND m.is_active
        AND (member_id IS NULL OR m.id = member_id)
    JOIN portal.users u ON u.id = CASE WHEN for_hr THEN m.user_id ELSE a.candidate_id END AND u.is_active
    LEFT JOIN portal.notification_preferences p ON p.user_id = u.id
    WHERE a.id = app_id AND (p.user_id IS NULL OR CASE
        WHEN chat_id IS NOT NULL THEN p.chat
        WHEN interview THEN p.interviews
        ELSE p.applications END)
    ORDER BY u.id
    ON CONFLICT (user_id, conversation_id) WHERE chat_message_count IS NOT NULL
    DO UPDATE SET
        chat_message_count = CASE WHEN inbox.is_read THEN 1 ELSE inbox.chat_message_count + 1 END,
        is_read = false,
        created_at = GREATEST(inbox.created_at, EXCLUDED.created_at),
        context = EXCLUDED.context;
$$;

CREATE FUNCTION application_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'INSERT' THEN
        PERFORM portal.notify_application(NEW.id, 'Nová přihláška', true);
    ELSIF NEW.status <> OLD.status THEN
        PERFORM portal.notify_application(NEW.id, CASE NEW.status
            WHEN 'submitted' THEN 'Přihláška je znovu podaná'
            WHEN 'in_progress' THEN 'Firma posuzuje vaši přihlášku'
            WHEN 'accepted' THEN 'Firma přijala vaši přihlášku'
            WHEN 'rejected' THEN 'Firma zamítla vaši přihlášku'
            WHEN 'withdrawn' THEN 'Přihláška byla stažena' END, false);
    END IF;
    IF NEW.assigned_member_id IS DISTINCT FROM OLD.assigned_member_id THEN
        IF NEW.assigned_member_id IS NOT NULL THEN
            PERFORM portal.notify_application(NEW.id, 'Máte na starosti novou přihlášku', true, NEW.assigned_member_id);
        END IF;
        IF OLD.assigned_member_id IS NOT NULL THEN
            PERFORM portal.notify_application(NEW.id, 'Přihlášku už nemáte na starosti', true, OLD.assigned_member_id);
        END IF;
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER application_notification AFTER INSERT OR UPDATE ON applications
    FOR EACH ROW EXECUTE FUNCTION application_notification();

CREATE FUNCTION stage_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    PERFORM portal.notify_application(NEW.application_id, s.name || ' · ' || CASE NEW.status
        WHEN 'in_progress' THEN 'Kolo začalo'
        WHEN 'passed' THEN 'Úspěšně dokončeno'
        WHEN 'failed' THEN 'Neúspěšně dokončeno'
        WHEN 'skipped' THEN 'Kolo přeskočeno'
        ELSE 'Čeká na zahájení' END, false)
    FROM portal.recruitment_stages s WHERE s.id = NEW.stage_id;
    RETURN NEW;
END;
$$;
CREATE TRIGGER stage_notification AFTER UPDATE ON application_stages
    FOR EACH ROW WHEN (OLD.status <> NEW.status) EXECUTE FUNCTION stage_notification();

CREATE FUNCTION chat_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    PERFORM portal.notify_application(c.application_id, 'Nová zpráva v chatu',
        c.candidate_id = NEW.sender_user_id, NULL, c.id)
    FROM portal.conversations c WHERE c.id = NEW.conversation_id;
    RETURN NEW;
END;
$$;
CREATE TRIGGER chat_notification AFTER INSERT ON chat_messages
    FOR EACH ROW EXECUTE FUNCTION chat_notification();

CREATE FUNCTION slot_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.is_active AND NEW.starts_at > now() AND (TG_OP = 'INSERT' OR NOT OLD.is_active OR NEW.starts_at <> OLD.starts_at) THEN
        PERFORM portal.notify_application(a.id, 'Nový termín pohovoru', false, interview => true)
        FROM portal.application_stages st JOIN portal.applications a ON a.id = st.application_id
        WHERE st.stage_id = NEW.stage_id AND st.status IN ('pending','in_progress')
          AND a.status IN ('submitted','in_progress')
          AND NOT EXISTS (SELECT FROM portal.interview_bookings b WHERE b.status <> 'cancelled'
              AND (b.slot_id = NEW.id OR (b.application_id = a.id AND b.stage_id = NEW.stage_id)))
          AND NOT EXISTS (
              SELECT FROM portal.interview_bookings b
              JOIN portal.applications other ON other.id = b.application_id
              JOIN portal.interview_slots slot ON slot.id = b.slot_id
              WHERE other.candidate_id = a.candidate_id AND b.status <> 'cancelled'
                AND slot.starts_at < NEW.ends_at AND slot.ends_at > NEW.starts_at)
          AND NOT EXISTS (SELECT FROM portal.interview_meeting_links l WHERE l.company_id = NEW.company_id
              AND l.link_hash = portal.meeting_link_hash(NEW.meeting_url) AND l.candidate_id IS DISTINCT FROM a.candidate_id);
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER slot_notification AFTER INSERT OR UPDATE ON interview_slots
    FOR EACH ROW EXECUTE FUNCTION slot_notification();

CREATE FUNCTION booking_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF TG_OP = 'INSERT' OR OLD.status <> NEW.status THEN
        PERFORM portal.notify_application(NEW.application_id,
            CASE NEW.status WHEN 'confirmed' THEN 'Uchazeč rezervoval pohovor'
                WHEN 'cancelled' THEN 'Uchazeč zrušil rezervaci pohovoru' END, true, s.interviewer_member_id, interview => true)
        FROM portal.interview_slots s WHERE s.id = NEW.slot_id AND NEW.status IN ('confirmed','cancelled');
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER booking_notification AFTER INSERT OR UPDATE ON interview_bookings
    FOR EACH ROW EXECUTE FUNCTION booking_notification();

CREATE FUNCTION membership_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF (TG_OP = 'INSERT' AND NEW.role <> 'owner') OR
        (TG_OP = 'UPDATE' AND (NEW.is_active <> OLD.is_active OR NEW.role <> OLD.role)) THEN
        INSERT INTO portal.notifications(user_id, company_id, title, context)
        SELECT NEW.user_id, CASE WHEN NEW.is_active THEN NEW.company_id END,
            CASE WHEN NOT NEW.is_active THEN 'Členství v HR týmu skončilo'
                 WHEN NEW.role = 'owner' THEN 'Přebíráte vlastnictví firmy'
                 WHEN NEW.role = 'admin' THEN 'V HR týmu máte roli správce'
                 ELSE 'V HR týmu máte roli náboráře' END, c.name
        FROM portal.companies c WHERE c.id = NEW.company_id
          AND NOT EXISTS (SELECT FROM portal.notification_preferences p
                          WHERE p.user_id = NEW.user_id AND NOT p.team);
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER membership_notification AFTER INSERT OR UPDATE ON company_members
    FOR EACH ROW EXECUTE FUNCTION membership_notification();

CREATE FUNCTION job_closed_notification() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    PERFORM portal.notify_application(a.id, 'Firma ukončila příjem přihlášek', false)
    FROM portal.applications a
    WHERE a.job_offer_id = NEW.id AND a.status IN ('submitted', 'in_progress');
    RETURN NEW;
END;
$$;
CREATE TRIGGER job_closed_notification AFTER UPDATE ON job_offers
    FOR EACH ROW WHEN (OLD.status = 'published' AND NEW.status = 'closed')
    EXECUTE FUNCTION job_closed_notification();

-- Remove stale reminders from both inboxes. The delete trigger refreshes connected devices.
CREATE FUNCTION remove_cancelled_reminders() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    DELETE FROM portal.notifications WHERE reminder_booking_id = NEW.id;
    RETURN NEW;
END;
$$;

CREATE TRIGGER remove_cancelled_reminders AFTER UPDATE OF status ON interview_bookings
    FOR EACH ROW WHEN (OLD.status = 'confirmed' AND NEW.status = 'cancelled')
    EXECUTE FUNCTION remove_cancelled_reminders();

-- PostgreSQL delivers NOTIFY after commit and coalesces identical payloads
-- within a transaction (including "mark all as read").
CREATE FUNCTION signal_notification_change() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('portal_notification_changes', COALESCE(NEW.user_id, OLD.user_id)::text);
    RETURN NULL;
END;
$$;

CREATE TRIGGER notification_change AFTER INSERT OR DELETE ON notifications
    FOR EACH ROW EXECUTE FUNCTION signal_notification_change();
CREATE TRIGGER notification_read_change AFTER UPDATE OF is_read ON notifications
    FOR EACH ROW WHEN (OLD.is_read IS DISTINCT FROM NEW.is_read)
    EXECUTE FUNCTION signal_notification_change();

-- An additional message changes the preview even if the group was already unread.
CREATE TRIGGER notification_chat_change AFTER UPDATE OF chat_message_count ON notifications
    FOR EACH ROW WHEN (OLD.chat_message_count IS DISTINCT FROM NEW.chat_message_count)
    EXECUTE FUNCTION signal_notification_change();

-- Only pending reminders live in this queue. The inbox records delivered slots.
CREATE TABLE scheduled_notifications (
    booking_id uuid NOT NULL REFERENCES interview_bookings(id) ON DELETE CASCADE,
    user_id uuid NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    reminder_slot smallint NOT NULL CHECK (reminder_slot IN (1, 2)),
    scheduled_at timestamptz NOT NULL,
    expires_at timestamptz NOT NULL CHECK (expires_at > scheduled_at),
    PRIMARY KEY (booking_id, user_id, reminder_slot)
);
CREATE INDEX scheduled_notifications_due ON scheduled_notifications (scheduled_at);
CREATE INDEX scheduled_notifications_recipient ON scheduled_notifications (user_id);
CREATE INDEX interview_slots_interviewer_start ON interview_slots (interviewer_member_id, starts_at);

-- Used only for scheduling. Either the booking or recipient is known when rescheduling.
CREATE VIEW interview_reminder_times AS
WITH recipients AS (
    SELECT b.id AS booking_id, a.candidate_id AS user_id, b.booked_at, s.starts_at
    FROM portal.interview_bookings b
    JOIN portal.interview_slots s ON s.id = b.slot_id
    JOIN portal.applications a ON a.id = b.application_id
    WHERE b.status = 'confirmed' AND s.starts_at > now()
    UNION ALL
    SELECT b.id, m.user_id, b.booked_at, s.starts_at
    FROM portal.interview_bookings b
    JOIN portal.interview_slots s ON s.id = b.slot_id
    JOIN portal.company_members m ON m.id = s.interviewer_member_id
    WHERE b.status = 'confirmed' AND s.starts_at > now()
), times AS (
    SELECT r.booking_id, r.user_id, t.slot::smallint AS reminder_slot,
           t.due AS scheduled_at,
           lead(t.due, 1, r.starts_at) OVER (PARTITION BY r.booking_id, r.user_id ORDER BY t.due) AS expires_at
    FROM recipients r
    LEFT JOIN portal.notification_preferences p ON p.user_id = r.user_id
    CROSS JOIN LATERAL (VALUES
        (1, r.starts_at - COALESCE(p.first_reminder_minutes, 1440) * interval '1 minute', p.first_reminder_since),
        (2, r.starts_at - COALESCE(p.second_reminder_minutes, 60) * interval '1 minute', p.second_reminder_since)
    ) AS t(slot, due, enabled_since)
    WHERE t.due >= r.booked_at AND (p.user_id IS NULL OR t.due >= t.enabled_since)
)
SELECT t.* FROM times t
WHERE t.expires_at > now() AND NOT EXISTS (
    SELECT FROM portal.notifications n WHERE n.reminder_booking_id = t.booking_id
        AND n.user_id = t.user_id AND n.reminder_slot = t.reminder_slot
);

CREATE FUNCTION schedule_booking_reminders() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    -- Serialize with preference changes, including the first save when no preference row exists.
    PERFORM pg_advisory_xact_lock(hashtextextended(participant::text, 73))
    FROM (
        SELECT a.candidate_id AS participant FROM portal.applications a WHERE a.id = NEW.application_id
        UNION
        SELECT m.user_id FROM portal.interview_slots s
        JOIN portal.company_members m ON m.id = s.interviewer_member_id WHERE s.id = NEW.slot_id
    ) participants ORDER BY participant;

    IF TG_OP = 'UPDATE' THEN
        DELETE FROM portal.scheduled_notifications WHERE booking_id = NEW.id;
    END IF;
    IF NEW.status = 'confirmed' THEN
        INSERT INTO portal.scheduled_notifications
        SELECT * FROM portal.interview_reminder_times WHERE booking_id = NEW.id;
    END IF;
    RETURN NEW;
END;
$$;

CREATE TRIGGER schedule_booking_reminders AFTER INSERT OR UPDATE OF status, booked_at, slot_id ON interview_bookings
    FOR EACH ROW EXECUTE FUNCTION schedule_booking_reminders();

CREATE FUNCTION reschedule_user_reminders() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    recipient uuid := COALESCE(NEW.user_id, OLD.user_id);
BEGIN
    IF TG_OP = 'UPDATE' AND
        (NEW.first_reminder_minutes, NEW.second_reminder_minutes, NEW.first_reminder_since, NEW.second_reminder_since)
        IS NOT DISTINCT FROM
        (OLD.first_reminder_minutes, OLD.second_reminder_minutes, OLD.first_reminder_since, OLD.second_reminder_since)
    THEN RETURN NEW; END IF;

    PERFORM pg_advisory_xact_lock(hashtextextended(recipient::text, 73));
    DELETE FROM portal.scheduled_notifications WHERE user_id = recipient;
    INSERT INTO portal.scheduled_notifications
    SELECT * FROM portal.interview_reminder_times WHERE user_id = recipient;
    RETURN NULL;
END;
$$;

CREATE TRIGGER reschedule_user_reminders AFTER INSERT OR UPDATE OR DELETE ON notification_preferences
    FOR EACH ROW EXECUTE FUNCTION reschedule_user_reminders();

-- Also seed bookings made before notifications were introduced.
INSERT INTO scheduled_notifications SELECT * FROM interview_reminder_times;

-- Lock the booking against cancellation and take at most one batch per transaction.
-- Each reminder expires at the next enabled reminder or the interview start.
CREATE FUNCTION dispatch_interview_reminders(as_of timestamptz) RETURNS integer LANGUAGE plpgsql AS $$
DECLARE
    processed integer;
BEGIN
    -- Avoid planning the delivery joins on idle ticks.
    IF NOT EXISTS (SELECT FROM portal.scheduled_notifications WHERE scheduled_at <= as_of) THEN
        RETURN 0;
    END IF;

    WITH batch AS MATERIALIZED (
        SELECT q.booking_id, q.user_id, q.reminder_slot
        FROM portal.scheduled_notifications q
        JOIN portal.interview_bookings b ON b.id = q.booking_id
        WHERE q.scheduled_at <= as_of
        ORDER BY q.scheduled_at
        LIMIT 100 FOR NO KEY UPDATE OF b, q SKIP LOCKED
    ), taken AS (
        DELETE FROM portal.scheduled_notifications q USING batch
        WHERE (q.booking_id, q.user_id, q.reminder_slot) = (batch.booking_id, batch.user_id, batch.reminder_slot)
        RETURNING q.*
    ), delivered AS (
        INSERT INTO portal.notifications
            (user_id, company_id, application_id, reminder_booking_id, reminder_slot, title, context)
        SELECT t.user_id, CASE WHEN t.user_id = m.user_id THEN a.company_id END, a.id, b.id, t.reminder_slot,
               CASE WHEN s.starts_at - t.scheduled_at <= interval '1 hour'
                    THEN 'Pohovor začne brzy' ELSE 'Připomínka pohovoru' END,
               to_char(s.starts_at AT TIME ZONE 'Europe/Prague', 'FMDD. FMMM. YYYY "v" HH24:MI')
                   || ' (čas v Praze) · ' || j.title || ' · ' ||
                   CASE WHEN t.user_id = m.user_id THEN candidate.first_name || ' ' || candidate.last_name ELSE c.name END
        FROM taken t
        JOIN portal.interview_bookings b ON b.id = t.booking_id AND b.status = 'confirmed'
        JOIN portal.interview_slots s ON s.id = b.slot_id AND s.is_active
        JOIN portal.applications a ON a.id = b.application_id
        JOIN portal.application_stages st ON st.application_id = a.id AND st.stage_id = b.stage_id
        JOIN portal.company_members m ON m.id = s.interviewer_member_id AND m.is_active
        JOIN portal.users interviewer ON interviewer.id = m.user_id AND interviewer.is_active
        JOIN portal.users candidate ON candidate.id = a.candidate_id AND candidate.is_active
        JOIN portal.job_offers j ON j.id = a.job_offer_id
        JOIN portal.companies c ON c.id = a.company_id
        WHERE t.expires_at > as_of AND s.starts_at > as_of
          AND t.user_id IN (a.candidate_id, m.user_id)
          AND a.status IN ('submitted', 'in_progress') AND st.status IN ('pending', 'in_progress')
        ON CONFLICT (reminder_booking_id, reminder_slot, user_id)
            WHERE reminder_booking_id IS NOT NULL DO NOTHING
    )
    SELECT count(*)::integer INTO processed FROM taken;
    RETURN processed;
END;
$$;
