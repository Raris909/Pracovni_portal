# Databáze

- PostgreSQL 17; schéma `portal`; rozšíření `btree_gist`.
- Schéma a počáteční data spravuje Flyway pomocí [verzovaných SQL migrací](../Database/migrations/).
- Klíče: UUID nebo složené; časové okamžiky: `timestamptz`; snímky a AI výsledky: JSONB.
- Schéma zahrnuje i funkce, které API zatím neposkytuje.

## Tabulky

| Oblast | Tabulky |
| --- | --- |
| Účty | `roles`, `users`, `revoked_access_tokens` |
| Profil | `candidate_profiles`, `candidate_experiences`, `candidate_education` |
| Firmy | `companies`, `company_members` |
| Dokumenty | `candidate_documents`, `application_documents` |
| Nabídky | `job_offers`, `recruitment_stages` |
| Nábor | `applications`, `application_stages`, `candidate_evaluations` |
| Pohovory | `interview_slots`, `interview_bookings`, `interview_meeting_links` |
| AI | `candidate_cv_reviews`, `application_cv_reviews` |
| Chat | `conversations`, `chat_messages` |
| Oznámení | `notifications`, `notification_preferences`, `scheduled_notifications`, pohledy `visible_notifications` a `interview_reminder_times` |


## Důležitá pravidla

- E-mail je unikátní bez rozlišení velikosti písmen; uchazeč má nejvýše jednu přihlášku na nabídku.
- Složené FK hlídají shodu firmy, nabídky a vlastníka dokumentu; autorizaci zajišťuje API, RLS není zavedené.
- Dokument nelze přepsat; nové CV znamená nový záznam. Backend musí zachovat snímek profilu a přílohy odeslané přihlášky.
- Nejvýše jedna nezrušená rezervace na termín a na přihlášku/kolo; aktivní termíny stejného člena firmy se nepřekrývají.
- Při [deaktivaci účtu vlastníka](architecture.md#deaktivace-účtu-vlastníka) musí v každé jeho firmě zůstat aktivní vlastník. Předání vlastnictví a deaktivaci provádí API v jedné transakci.
- Historické vazby převážně brání smazání; nabídky archivovat, účty deaktivovat.

## Inicializace a změny

Služba `migrate` v Compose počká na PostgreSQL a spustí Flyway. API se spustí po úspěšné migraci. Flyway ukládá historii do `portal.flyway_schema_history`. Nové i testovací databáze začínají migrací `V1`, která založí tabulky a role `candidate` a `company`.

Každá další změna patří do nového souboru `V<N>__popis.sql`. Použité migrace neměnit.

### Převod existující databáze na Flyway

Jednorázově vytvořit zálohu a ověřit, že dosavadní schéma odpovídá migraci `V1`. Pak databázi označit verzí 1 a aplikovat zbývající migrace:

```bash
docker compose -f compose.yaml up -d --wait db
docker compose -f compose.yaml run --rm migrate -baselineVersion=1 baseline
docker compose -f compose.yaml run --rm migrate
```

Výpis tabulek běžící DB:

```bash
docker compose -f compose.yaml exec db psql -U portal -d portal -c '\dt portal.*'
```
