-- =====================================================================
-- Testovací data pro vývoj (NEPOUŽÍVAT v produkci).
-- Vytvoří firmu, pracovní nabídky, kola výběrového řízení a termíny pohovorů.
--
-- PŘED SPUŠTĚNÍM zaregistruj HR uživatele (role company) přes API:
--   Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/auth/register `
--     -ContentType 'application/json' -Body (@{
--       firstName='Eva'; lastName='Nováková'; email='hr@test.cz';
--       password='Silne-Heslo-2026'; confirmPassword='Silne-Heslo-2026'; role='company'
--     } | ConvertTo-Json)
--
-- Spuštění (z kořene repozitáře):
--   Get-Content Database\dev-test-data.sql -Raw | docker compose exec -T db psql -v ON_ERROR_STOP=1 -U portal -d portal
--
-- Skript lze pustit opakovaně, podruhé nic nevloží.
-- =====================================================================
DO $$
DECLARE
    v_user uuid;
    v_company uuid;
    v_member uuid;
    v_job uuid;
    v_rec record;
    v_day integer := 1;
    i integer;
BEGIN
    SELECT u.id INTO v_user
    FROM portal.users u
    JOIN portal.roles r ON r.id = u.role_id
    WHERE lower(u.email) = 'hr@test.cz' AND r.name = 'company';

    IF v_user IS NULL THEN
        RAISE EXCEPTION 'Nejdřív zaregistruj HR uživatele hr@test.cz s rolí company (viz komentář nahoře).';
    END IF;

    IF EXISTS (SELECT 1 FROM portal.company_members WHERE user_id = v_user) THEN
        RAISE NOTICE 'Testovací data už existují, nic se nevkládá.';
        RETURN;
    END IF;

    INSERT INTO portal.companies (name, registration_number, country_code, description, website_url, address)
    VALUES ('TechNova s.r.o.', '12345678', 'CZ',
            'Vývojářská firma se zaměřením na mobilní a webové aplikace.',
            'https://technova.example.com', 'Karlínské náměstí 1, Praha')
    RETURNING id INTO v_company;

    INSERT INTO portal.company_members (company_id, user_id, role)
    VALUES (v_company, v_user, 'owner')
    RETURNING id INTO v_member;

    -- 1) Flutter vývojář: plat, 3 kola
    INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
        work_mode, employment_type, salary_min, salary_max, salary_currency, salary_period,
        status, published_at, application_deadline)
    VALUES (v_company, v_member, 'Flutter vývojář',
        'Budeš vyvíjet mobilní aplikaci pro uchazeče o zaměstnání ve Flutteru.',
        E'Znalost Dartu a Flutteru\nZkušenost s REST API\nZnalost Gitu',
        'Praha', 'remote', 'full_time', 70000, 100000, 'CZK', 'month',
        'published', now() - interval '3 days', now() + interval '60 days')
    RETURNING id INTO v_job;
    INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position, description) VALUES
        (v_job, 'Screening CV', 'screening', 1, 'Posouzení životopisu'),
        (v_job, 'Technický pohovor', 'interview', 2, 'Online pohovor s vývojáři'),
        (v_job, 'Nabídka', 'offer', 3, NULL);

    -- 2) Junior .NET vývojář: hybrid, 2 kola
    INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
        work_mode, employment_type, salary_min, salary_max, salary_currency, salary_period,
        status, published_at, application_deadline)
    VALUES (v_company, v_member, 'Junior .NET vývojář',
        'Vývoj backendu v C# a ASP.NET Core, práce v týmu se seniory.',
        E'Základy C#\nZáklady SQL',
        'Praha', 'hybrid', 'full_time', 50000, 65000, 'CZK', 'month',
        'published', now() - interval '2 days', now() + interval '45 days')
    RETURNING id INTO v_job;
    INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position, description) VALUES
        (v_job, 'Screening CV', 'screening', 1, NULL),
        (v_job, 'Pohovor', 'interview', 2, 'Osobní pohovor v kanceláři');

    -- 3) Správce databází: bez platu, kontrakt, 1 kolo
    INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
        work_mode, employment_type, status, published_at, application_deadline)
    VALUES (v_company, v_member, 'Správce databází',
        'Správa a optimalizace PostgreSQL databází.',
        'Zkušenost s PostgreSQL',
        'Brno', 'onsite', 'contract',
        'published', now() - interval '1 day', now() + interval '30 days')
    RETURNING id INTO v_job;
    INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position, description) VALUES
        (v_job, 'Screening CV', 'screening', 1, NULL);

    -- 4) Stáž s hodinovou sazbou
    INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
        work_mode, employment_type, salary_min, salary_max, salary_currency, salary_period,
        status, published_at, application_deadline)
    VALUES (v_company, v_member, 'Letní stáž UX designer',
        'Pomoc s návrhem uživatelského rozhraní.',
        'Základy Figmy',
        'Ostrava', 'onsite', 'internship', 250, 300, 'CZK', 'hour',
        'published', now() - interval '12 hours', now() + interval '20 days')
    RETURNING id INTO v_job;
    INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position, description) VALUES
        (v_job, 'Screening portfolia', 'screening', 1, NULL),
        (v_job, 'Pohovor', 'interview', 2, NULL);

    -- Termíny pohovorů: 6 hodinových slotů pro každé kolo typu interview, každé na jiný den
    -- (jeden interviewer nesmí mít překrývající se termíny).
    FOR v_rec IN
        SELECT rs.id AS stage_id, rs.job_offer_id
        FROM portal.recruitment_stages rs
        JOIN portal.job_offers j ON j.id = rs.job_offer_id
        WHERE j.company_id = v_company AND rs.kind = 'interview'
        ORDER BY j.title
    LOOP
        FOR i IN 0..5 LOOP
            INSERT INTO portal.interview_slots (job_offer_id, company_id, stage_id, interviewer_member_id,
                starts_at, ends_at, location, meeting_url)
            VALUES (v_rec.job_offer_id, v_company, v_rec.stage_id, v_member,
                date_trunc('day', now()) + make_interval(days => v_day, hours => 9 + i),
                date_trunc('day', now()) + make_interval(days => v_day, hours => 10 + i),
                CASE WHEN i % 2 = 0 THEN 'Praha, Karlínské náměstí 1' END,
                CASE WHEN i % 2 = 1 THEN 'https://meet.example.com/technova/' || gen_random_uuid() END);
        END LOOP;
        v_day := v_day + 1;
    END LOOP;

    -- 5) Dalších 22 nabídek, aby seznam přesáhl velikost stránky (20) a šlo zkusit "načíst další".
    INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
        work_mode, employment_type, status, published_at, application_deadline)
    SELECT v_company, v_member, 'Testovací pozice ' || g, 'Popis testovací pozice ' || g, '',
        (ARRAY['Praha', 'Brno', 'Ostrava', 'Plzeň'])[1 + g % 4],
        (ARRAY['onsite', 'hybrid', 'remote'])[1 + g % 3],
        'full_time', 'published', now() - make_interval(hours => g), now() + interval '30 days'
    FROM generate_series(1, 22) AS g;

    RAISE NOTICE 'Hotovo: firma TechNova, 26 nabídek, termíny pohovorů.';
END $$;

-- Úklid výplňových nabídek (volitelně):
--   DELETE FROM portal.job_offers WHERE title LIKE 'Testovací pozice %';
