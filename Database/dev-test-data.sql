SET client_encoding = 'UTF8';

DO $$
DECLARE
    v_owner uuid; v_company uuid; v_member uuid; v_members uuid[];
    v_job uuid; v_rec record; v_stg record; v_interviewer uuid; v_day timestamptz;
    v_turn integer := 0; v_count integer := 0; i integer;
BEGIN
    SELECT id INTO v_owner FROM portal.users WHERE lower(email) = 'hr@test.cz';
    IF v_owner IS NULL THEN
        RAISE EXCEPTION 'Nejdřív zaregistruj hr@test.cz (krok 1).';
    END IF;

    -- Firma: použije se existující firma uživatele hr@test.cz, jinak se vytvoří nová.
    SELECT company_id, id INTO v_company, v_member FROM portal.company_members WHERE user_id = v_owner LIMIT 1;
    IF v_company IS NULL THEN
        INSERT INTO portal.companies (name, registration_number, country_code, description, website_url, address)
        VALUES ('TechNova s.r.o.', '12345678', 'CZ',
                'Vývojářská firma zaměřená na mobilní a webové aplikace.',
                'https://technova.example.com', 'Karlínské náměstí 1, Praha')
        RETURNING id INTO v_company;
        INSERT INTO portal.company_members (company_id, user_id, role)
        VALUES (v_company, v_owner, 'owner') RETURNING id INTO v_member;
    END IF;

    -- Další členové týmu: hr2 = admin, hr3 = recruiter
    INSERT INTO portal.company_members (company_id, user_id, role)
    SELECT v_company, u.id, t.member_role
    FROM (VALUES ('hr2@test.cz', 'admin'), ('hr3@test.cz', 'recruiter')) AS t(email, member_role)
    JOIN portal.users u ON lower(u.email) = t.email
    WHERE NOT EXISTS (SELECT 1 FROM portal.company_members m WHERE m.user_id = u.id);

    SELECT array_agg(m.id) INTO v_members
    FROM portal.company_members m WHERE m.company_id = v_company AND m.is_active;

    FOR v_rec IN SELECT * FROM (VALUES
        ('Senior Java vývojář', 'Návrh a vývoj backendových služeb v Javě a Spring Boot.', E'Java 17+\nSpring Boot\nSQL', 'Praha', 'hybrid', 'full_time', 90000, 130000,
         'screening|Screening životopisu;test|Domácí úkol;interview|Technický pohovor;interview|Pohovor s vedoucím týmu;offer|Nabídka'),
        ('Product Owner', 'Vedení produktu, práce s backlogem a komunikace se zákazníky.', E'Zkušenost s agilním vývojem\nKomunikační dovednosti', 'Brno', 'hybrid', 'full_time', 75000, 100000,
         'screening|Screening životopisu;interview|Pohovor s HR;test|Případová studie;interview|Prezentace řešení;offer|Nabídka'),
        ('Systémový administrátor', 'Správa serverů a interní infrastruktury.', E'Linux\nSíťové technologie', 'Ostrava', 'onsite', 'full_time', 50000, 70000,
         'screening|Screening životopisu;interview|Pohovor;offer|Nabídka'),
        ('Marketingový specialista', 'Plánování kampaní a správa sociálních sítí.', E'Zkušenost s PPC\nKreativita', 'Praha', 'remote', 'full_time', 45000, 65000,
         'screening|Screening životopisu;test|Zadání kampaně;interview|Pohovor;offer|Nabídka'),
        ('Technická podpora (zkrácený úvazek)', 'Pomoc zákazníkům s používáním produktu.', E'Komunikativnost\nZákladní IT znalosti', 'Plzeň', 'onsite', 'part_time', 28000, 38000,
         'screening|Screening životopisu;interview|Pohovor')
    ) AS t(title, description, requirements, location, work_mode, employment_type, salary_min, salary_max, stages)
    LOOP
        IF EXISTS (SELECT 1 FROM portal.job_offers WHERE company_id = v_company AND title = v_rec.title) THEN
            CONTINUE;
        END IF;

        INSERT INTO portal.job_offers (company_id, created_by_member_id, title, description, requirements, location,
            work_mode, employment_type, salary_min, salary_max, salary_currency, salary_period,
            status, published_at, application_deadline)
        VALUES (v_company, v_member, v_rec.title, v_rec.description, v_rec.requirements, v_rec.location,
            v_rec.work_mode, v_rec.employment_type, v_rec.salary_min, v_rec.salary_max, 'CZK', 'month',
            'published', now() - interval '1 day', now() + interval '45 days')
        RETURNING id INTO v_job;

        INSERT INTO portal.recruitment_stages (job_offer_id, name, kind, position)
        SELECT v_job, split_part(s, '|', 2), split_part(s, '|', 1), ord::integer
        FROM unnest(string_to_array(v_rec.stages, ';')) WITH ORDINALITY AS u(s, ord);

        -- 5 hodinových termínů pro každé kolo typu interview, tazatelé se střídají
        FOR v_stg IN SELECT id FROM portal.recruitment_stages
                     WHERE job_offer_id = v_job AND kind = 'interview' ORDER BY position
        LOOP
            v_turn := v_turn + 1;
            v_interviewer := v_members[1 + (v_turn % array_length(v_members, 1))];
            SELECT date_trunc('day', GREATEST(coalesce(max(ends_at), now()), now())) + interval '1 day'
              INTO v_day FROM portal.interview_slots WHERE interviewer_member_id = v_interviewer;
            FOR i IN 0..4 LOOP
                INSERT INTO portal.interview_slots (job_offer_id, company_id, stage_id, interviewer_member_id,
                    starts_at, ends_at, location, meeting_url)
                VALUES (v_job, v_company, v_stg.id, v_interviewer,
                    v_day + make_interval(hours => 9 + i), v_day + make_interval(hours => 10 + i),
                    CASE WHEN i % 2 = 0 THEN v_rec.location || ', kancelář TechNova' END,
                    CASE WHEN i % 2 = 1 THEN 'https://meet.example.com/technova/' || gen_random_uuid() END);
            END LOOP;
        END LOOP;

        v_count := v_count + 1;
    END LOOP;

    RAISE NOTICE 'Vloženo nových nabídek: %', v_count;
END $$;
