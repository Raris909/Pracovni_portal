-- =====================================================================
-- Simuluje práci HR nad přihláškami uchazeče (NEPOUŽÍVAT v produkci).
-- Spusť AŽ PO tom, co se v mobilní aplikaci přihlásíš na nabídky z dev-test-data.sql.
--
--   Get-Content Database\dev-test-hr-actions.sql -Raw | docker compose exec -T db psql -v ON_ERROR_STOP=1 -U portal -d portal
--
-- Co udělá:
--   * "Flutter vývojář":     přihláška v řízení, screening splněn, pohovor probíhá (lze rezervovat termín)
--   * "Junior .NET vývojář": přihláška zamítnuta, screening nesplněn
--   * "Správce databází":    přihláška přijata, screening splněn
--   * ke všem konverzacím přidá zprávy od HR
-- Skript lze pouštět opakovaně (stavy se jen znovu nastaví, zprávy se nezdvojují).
-- =====================================================================
DO $$
DECLARE
    v_user uuid;
    v_company uuid;
    v_member uuid;
    v_app uuid;
BEGIN
    SELECT u.id, cm.company_id, cm.id INTO v_user, v_company, v_member
    FROM portal.users u
    JOIN portal.company_members cm ON cm.user_id = u.id
    WHERE lower(u.email) = 'hr@test.cz';

    IF v_user IS NULL THEN
        RAISE EXCEPTION 'Nejdřív spusť dev-test-data.sql.';
    END IF;

    -- Flutter vývojář: v řízení, screening splněn, pohovor probíhá
    SELECT a.id INTO v_app
    FROM portal.applications a JOIN portal.job_offers j ON j.id = a.job_offer_id
    WHERE a.company_id = v_company AND j.title = 'Flutter vývojář'
    ORDER BY a.submitted_at DESC LIMIT 1;
    IF v_app IS NOT NULL THEN
        UPDATE portal.applications SET status = 'in_progress', assigned_member_id = v_member WHERE id = v_app;
        UPDATE portal.application_stages ast
           SET status = 'passed', started_at = now() - interval '2 days', completed_at = now() - interval '1 day'
          FROM portal.recruitment_stages rs
         WHERE rs.id = ast.stage_id AND ast.application_id = v_app AND rs.position = 1;
        UPDATE portal.application_stages ast
           SET status = 'in_progress', started_at = now() - interval '1 day', completed_at = NULL
          FROM portal.recruitment_stages rs
         WHERE rs.id = ast.stage_id AND ast.application_id = v_app AND rs.position = 2;
        INSERT INTO portal.chat_messages (conversation_id, sender_user_id, body, sent_at)
        SELECT c.id, v_user, 'Váš životopis nás zaujal. Prosíme, vyberte si v aplikaci termín technického pohovoru.',
               now() - interval '1 hour'
        FROM portal.conversations c
        WHERE c.application_id = v_app
          AND NOT EXISTS (SELECT 1 FROM portal.chat_messages m
                          WHERE m.conversation_id = c.id AND m.body LIKE 'Váš životopis nás zaujal%');
    END IF;

    -- Junior .NET vývojář: zamítnuto
    SELECT a.id INTO v_app
    FROM portal.applications a JOIN portal.job_offers j ON j.id = a.job_offer_id
    WHERE a.company_id = v_company AND j.title = 'Junior .NET vývojář'
    ORDER BY a.submitted_at DESC LIMIT 1;
    IF v_app IS NOT NULL THEN
        UPDATE portal.applications SET status = 'rejected', assigned_member_id = v_member WHERE id = v_app;
        UPDATE portal.application_stages ast
           SET status = 'failed', started_at = now() - interval '2 days', completed_at = now() - interval '1 day'
          FROM portal.recruitment_stages rs
         WHERE rs.id = ast.stage_id AND ast.application_id = v_app AND rs.position = 1;
    END IF;

    -- Správce databází: přijato
    SELECT a.id INTO v_app
    FROM portal.applications a JOIN portal.job_offers j ON j.id = a.job_offer_id
    WHERE a.company_id = v_company AND j.title = 'Správce databází'
    ORDER BY a.submitted_at DESC LIMIT 1;
    IF v_app IS NOT NULL THEN
        UPDATE portal.applications SET status = 'accepted', assigned_member_id = v_member WHERE id = v_app;
        UPDATE portal.application_stages ast
           SET status = 'passed', started_at = now() - interval '2 days', completed_at = now() - interval '1 day'
          FROM portal.recruitment_stages rs
         WHERE rs.id = ast.stage_id AND ast.application_id = v_app AND rs.position = 1;
    END IF;

    -- Uvítací zpráva od HR do každé konverzace, která ještě žádnou zprávu nemá
    INSERT INTO portal.chat_messages (conversation_id, sender_user_id, body, sent_at)
    SELECT c.id, v_user,
           'Dobrý den, děkujeme za přihlášku na pozici ' || j.title || '. Brzy se Vám ozveme.',
           now() - interval '3 hours'
    FROM portal.conversations c
    JOIN portal.applications a ON a.id = c.application_id
    JOIN portal.job_offers j ON j.id = a.job_offer_id
    WHERE c.company_id = v_company
      AND NOT EXISTS (SELECT 1 FROM portal.chat_messages m WHERE m.conversation_id = c.id);

    RAISE NOTICE 'Hotovo.';
END $$;
