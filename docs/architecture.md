# Architektura a API

```mermaid
flowchart LR
    browser["Prohlížeč · Blazor WASM"] -->|HTTPS| web["web · Caddy"]
    web -->|"/api/*, /hubs/*, /health/*"| api["api · ASP.NET Core"]
    api -->|Npgsql / SQL| db[(PostgreSQL)]
```

Caddy obsluhuje statický web a předává backendové požadavky API; v `Development` také `/openapi/*` a `/swagger/*`.

| Umístění | Odpovědnost |
| --- | --- |
| [Portal.Web](../src/Portal.Web/) | Stránky, HTTP klient, přihlášení v paměti |
| [Portal.Api](../src/Portal.Api/) | Web API: Controllery, aplikační služby (`AuthService`, `CompanyMembershipService`), repozitáře (`IUserRepository`, `ICompanyRepository`, `IJobOfferRepository`), SignalR hub a health checky |
| [Portal.Contracts](../src/Portal.Contracts/) | Sdílené request/response DTO a validační modely |
| [Database](../Database/) | Schéma a počáteční role |
| [deploy/Caddyfile](../deploy/Caddyfile) | HTTPS, směrování, obsluha WASM |

## Struktura vrstev backendu (`Portal.Api`)

V rámci refaktorizace byla oddělena aplikační a databázová logika z controllerů do samostatných vrstev:

```mermaid
flowchart TD
    Controller["API Controller\n(HTTP, routing, stavové kódy, DTO)"]
    Service["Aplikační / Business služba\n(AuthService, CompanyMembershipService)"]
    Repo["Repozitář s rozhraním\n(IUserRepository, ICompanyRepository, IJobOfferRepository)"]
    DB[("PostgreSQL\n(Npgsql, transakce, SQL)")]

    Controller -->|Volá business operace| Service
    Controller -.->|Přímé čtení / CRUD bez extra logiky| Repo
    Service -->|Předává perzistenci| Repo
    Repo -->|Parametrizované SQL / transakce| DB
```

1. **API Controllery** (`*Controller.cs`):
   - Odpovídají výhradně za HTTP vrstvu: routování, čtení claims z JWT kontextu (`sub`), autorizační politiky a mapování stavových kódů (např. Problem Details pro `400`, `401`, `403`, `404`, `409`).
   - Neobsahují žádné SQL příkazy ani přímou správu transakcí.

2. **Aplikační služby** (`AuthService`, `CompanyMembershipService`):
   - Zapouzdřují business operace a validační logiku vyžadující koordinaci více komponent (např. hashování hesla, re-hashing a vydávání JWT tokenu při loginu/registraci).
   - Zajišťují autorizační kontroly členství firmy před provedením akce.

3. **Repozitáře** (`*Repository.cs` s rozhraními `I*Repository.cs`):
   - Zapouzdřují veškerou SQL komunikaci přes `NpgsqlDataSource` a `NpgsqlCommand`.
   - Spravují explicitní databázové transakce, řádkové zamykání (`FOR UPDATE`, `FOR SHARE`) a řešení konfliktů (`PostgresException` pro unikátní klíče).
   - Vracejí silně typované enumy statusů (např. `RegisterUserStatus`, `CreateCompanyStatus`, `MemberManagementStatus`, `JobUpdateStatus`) pro přesné mapování v controllerech.

## Rozhraní API

| Metoda a cesta | Přístup | Výsledek |
| --- | --- | --- |
| `POST /api/auth/register` | Veřejný | `201` + JWT; duplicitní e-mail `409` |
| `POST /api/auth/login` | Veřejný | `200` + JWT; nesprávné údaje `401` |
| `POST /api/auth/logout` | Aktivní účet a platný JWT | Odvolání předloženého tokenu a ukončení jeho připojení k chatu; `204` |
| `GET /api/auth/me` | JWT | Aktivní vlastní účet; jinak `401` |
| `GET /api/account` | Aktivní účet a platný JWT | Údaje aktuálního účtu (včetně telefonu); jinak `401` |
| `PUT /api/account` | Aktivní účet a platný JWT | Aktualizace jména, příjmení a telefonu; `200` + aktualizovaný účet, neplatné údaje `400` |
| `PUT /api/account/password` | Aktivní účet a platný JWT | Změna hesla po ověření současného hesla; `204`, nesprávné současné heslo či neplatné nové heslo `400` |
| `POST /api/account/deactivate` | Aktivní účet a platný JWT | Po ověření hesla předá vlastnictví a deaktivuje účet i členství. Úspěch `204`, nesprávné heslo `400`, chybějící či neplatný převod `409`. |
| `GET /api/profile` | Aktivní účet `candidate` | Kompletní profil uchazeče (údaje, praxe, vzdělání) |
| `PUT /api/profile` | Aktivní účet `candidate` | Aktualizace základních údajů a dovedností, `200` |
| `GET /api/profile/experiences` | Aktivní účet `candidate` | Seznam vlastních pracovních zkušeností |
| `GET /api/profile/experiences/{id}` | Aktivní účet `candidate` | Detail vlastní pracovní zkušenosti, cizí či neexistující `404` |
| `POST /api/profile/experiences` | Aktivní účet `candidate` | Přidání nové pracovní zkušenosti, `201` + `Location` detailu |
| `PUT /api/profile/experiences/{id}` | Aktivní účet `candidate` | Úprava pracovní zkušenosti, cizí či neexistující `404` |
| `DELETE /api/profile/experiences/{id}` | Aktivní účet `candidate` | Smazání pracovní zkušenosti, `204`, cizí či neexistující `404` |
| `GET /api/profile/education` | Aktivní účet `candidate` | Seznam vlastního vzdělání |
| `GET /api/profile/education/{id}` | Aktivní účet `candidate` | Detail vlastního vzdělání, cizí či neexistující `404` |
| `POST /api/profile/education` | Aktivní účet `candidate` | Přidání záznamu o vzdělání, `201` + `Location` detailu |
| `PUT /api/profile/education/{id}` | Aktivní účet `candidate` | Úprava záznamu o vzdělání, cizí či neexistující `404` |
| `DELETE /api/profile/education/{id}` | Aktivní účet `candidate` | Smazání záznamu o vzdělání, `204`, cizí či neexistující `404` |
| `POST /api/profiles/me/cv-reviews` *(alias `/api/profile/cv/reviews`)* | Aktivní účet `candidate`, rate limit `ai-cv-review` | Spuštění AI analýzy vybraného nebo aktuálního CV; `200`, nenalezeno `404`, limit `429` |
| `GET /api/profiles/me/cv-reviews` *(alias `/api/profile/cv/reviews`)* | Aktivní účet `candidate` | Historie AI hodnocení vlastních životopisů |
| `GET /api/profiles/me/cv-reviews/{id}` *(alias `/api/profile/cv/reviews/{id}`)* | Aktivní účet `candidate` | Detail AI hodnocení CV; cizí či neexistující `404` |
| `POST /api/companies` | Aktivní účet `company` | Vytvoření firmy a členství zakladatele `owner` v jedné transakci; `201` + detail, duplicita registračního čísla v zemi `409` |
| `GET /api/companies` | JWT `company` | Seznam firem s vlastním aktivním členstvím a aktivním firemním účtem |
| `GET /api/companies/{companyId}` | Aktivní účet `company` a členství | Firma a vlastní členství; nepřístupná či neexistující firma `404` |
| `POST /api/companies/{companyId}/jobs` | Aktivní účet `company` a členství | Nový koncept nabídky; `201` + detail pro správu |
| `PUT /api/companies/{companyId}/jobs/{jobId}` | Aktivní účet `company` a členství | Nahrazení editovatelných údajů konceptu; jiný stav nabídky `409` |
| `GET /api/companies/{companyId}/jobs?offset=0&limit=20` | Aktivní účet `company` a členství | Nabídky vlastní firmy ve všech stavech |
| `GET /api/companies/{companyId}/jobs/{jobId}` | Aktivní účet `company` a členství | Detail nabídky pro správu; cizí či neexistující nabídka `404` |
| `GET /api/companies/{companyId}/jobs/{jobId}/stages` | Aktivní účet `company` a členství | Náborová kola nabídky podle pořadí |
| `POST /api/companies/{companyId}/jobs/{jobId}/stages` | Aktivní účet `company` a členství | Definice nového kola; `201`, obsazená pozice `409` |
| `PUT /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}` | Aktivní účet `company` a členství | Úprava definice kola; konflikt pozice nebo změna typu použitého kola `409` |
| `DELETE /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}` | Aktivní účet `company` a členství | Smazání nepoužitého kola; `204`, použité kolo `409` |
| `PUT /api/companies/{companyId}/jobs/{jobId}/stages/order` | Aktivní účet `company` a členství | Atomické přeskládání všech kol nabídky na pozice `1..N`; neplatný seznam `400` |
| `GET /api/companies/{companyId}/applications/{applicationId}/stages` | Aktivní účet `company` a členství | Přiřazená kola přihlášky podle pořadí, včetně postupu a výsledků |
| `PUT /api/companies/{companyId}/applications/{applicationId}/stages/{stageId}` | Aktivní účet `company` a členství | Přiřazení kola stejné nabídky; nové `201`, existující `200` beze změny |
| `PATCH /api/companies/{companyId}/applications/{applicationId}/stages/{stageId}/status` | Aktivní účet `company` a členství | Záznam postupu/výsledku kola; neplatný přechod nebo ukončená přihláška `409` |
| `GET /api/companies/{companyId}/applications/{applicationId}/stages/{stageId}/evaluations` | Aktivní účet `company` a členství | Interní HR hodnocení přiřazeného kola |
| `POST /api/companies/{companyId}/applications/{applicationId}/stages/{stageId}/evaluations` | Aktivní účet `company` a členství | Nové hodnocení s volitelným skóre a povinnou poznámkou; `201` |
| `PUT /api/companies/{companyId}/applications/{applicationId}/stages/{stageId}/evaluations/{evaluationId}` | Aktivní účet `company`, členství a autorství | Úprava vlastního hodnocení; cizí autor `403`, ukončená přihláška `409` |
| `POST /api/companies/{companyId}/applications/{applicationId}/cv-reviews` | Aktivní účet `company` a členství, rate limit `ai-cv-review` | Spuštění AI analýzy shody CV s požadavky pozice; `200`, nenalezeno `404`, limit `429` |
| `GET /api/companies/{companyId}/applications/{applicationId}/cv-reviews` | Aktivní účet `company` a členství | Historie AI analýz shody k přihlášce |
| `GET /api/companies/{companyId}/applications/{applicationId}/cv-reviews/{id}` | Aktivní účet `company` a členství | Detail AI analýzy shody; neexistující `404` |
| `GET /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}/slots` | Aktivní účet `company` a členství | Aktivní i neaktivní termíny kola typu pohovor |
| `POST /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}/slots` | Aktivní účet `company` a členství | Nový termín aktivního HR stejné firmy; `201`, překryv `409` |
| `PUT /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}/slots/{slotId}` | Aktivní účet `company` a členství | Úprava termínu nebo jeho reaktivace; překryv či rezervace `409` |
| `DELETE /api/companies/{companyId}/jobs/{jobId}/stages/{stageId}/slots/{slotId}` | Aktivní účet `company` a členství | Deaktivace neobsazeného termínu se zachováním historie; `204`, obsazený `409` |
| `GET /api/applications/{applicationId}/stages/{stageId}/slots` | Aktivní účet `candidate`, vlastní přihláška a přiřazené kolo pohovoru | Dostupné termíny obsahují pouze `id`, `startsAt`, `endsAt` a `isOnline` |
| `GET /api/applications/{applicationId}/stages/{stageId}/bookings` | Aktivní účet `candidate`, vlastní přihláška a přiřazené kolo pohovoru | Vlastní rezervace včetně historie. Odkaz je dostupný jen u potvrzené rezervace do konce pohovoru. |
| `POST /api/applications/{applicationId}/stages/{stageId}/bookings` | Aktivní účet `candidate`, vlastní přihláška a přiřazené kolo pohovoru | Rezervace dostupného termínu vrátí `201`. Duplicita, nedostupnost nebo odkaz používaný jiným uchazečem vrátí `409`. |
| `DELETE /api/applications/{applicationId}/stages/{stageId}/bookings/{bookingId}` | Aktivní účet `candidate`, vlastní rezervace | Zrušení budoucí potvrzené rezervace; `204`, nepovolený stav nebo uplynulý začátek `409` |
| `POST /api/companies/{companyId}/jobs/{jobId}/publish` | Aktivní účet `company` a členství | Publikace konceptu s budoucím nebo neurčeným deadlinem; `200` + detail, nepovolený stav či uplynulý deadline `409` |
| `POST /api/companies/{companyId}/jobs/{jobId}/close` | Aktivní účet `company` a členství | Uzavření publikované nabídky se zachováním `publishedAt`; `200` + detail, nepovolený stav `409` |
| `GET /api/companies/{companyId}/members` | Aktivní účet `company` a členství | Seznam aktivních členství HR týmu |
| `POST /api/companies/{companyId}/members` | Aktivní `owner` nebo `admin` | Přidání existujícího aktivního firemního účtu nebo obnovení členství; `201`, duplicita `409` |
| `PATCH /api/companies/{companyId}/members/{memberId}` | Aktivní `owner` nebo `admin` | Změna role HR na `admin` či `recruiter`; `200` |
| `DELETE /api/companies/{companyId}/members/{memberId}` | Aktivní `owner` nebo `admin` | Deaktivace HR členství se zachováním vazeb; `204` |
| `GET /api/jobs?offset=0&limit=20&q=&workMode=&employmentType=&location=&salaryMin=&sort=newest` | Veřejný | Zveřejněné nabídky s neuplynulým nebo neurčeným deadlinem; volitelné fulltextové vyhledávání (`q`), filtry (`workMode`, `employmentType`, `location`, `salaryMin`) a řazení (`newest`, `salary_desc`, `deadline_asc`) |
| `GET /api/jobs/{jobId}` | Veřejný | Detail dostupné nabídky s údaji firmy; ostatní stavy, uplynulý deadline či neexistující ID `404` |
| `/hubs/notifications` (SignalR) | JWT | Změny schránky přihlášeného uživatele na všech jeho připojených zařízeních. |
| `/hubs/chat` (SignalR) | JWT | Živý chat. Při doručení zprávy se kontroluje aktuální přístup příjemců ke konverzaci. |
| `GET /health/live` | Veřejný | Běh procesu API |
| `GET /health/ready` | Veřejný | Spojení s DB a přítomnost rolí `candidate` a `company`; při chybě `503` |
| `GET /swagger/v1/swagger.json` | Jen Development | OpenAPI JSON specifikace |
| `GET /swagger` | Jen Development | Swagger UI |

- JSON: `camelCase`; validační a aplikační chyby: Problem Details (`application/problem+json`).
- Nabídky: `offset ≥ 0`, `limit 1–100`, `salaryMin ≥ 0`, `workMode` (`onsite`/`hybrid`/`remote`), `employmentType` (`full_time`/`part_time`/`contract`/`internship`), `sort` (`newest`/`salary_desc`/`deadline_asc`); neplatné hodnoty → `400`.
- Datové modely kontraktů: [AuthContracts.cs](../src/Portal.Contracts/Auth/AuthContracts.cs), [AccountContracts.cs](../src/Portal.Contracts/Auth/AccountContracts.cs), [CompanyContracts.cs](../src/Portal.Contracts/Companies/CompanyContracts.cs), [JobOfferContracts.cs](../src/Portal.Contracts/Jobs/JobOfferContracts.cs).

## Přihlášení a oprávnění

- Hesla: ASP.NET Core `PasswordHasher<UserResponse>` (PBKDF2) s kontrolou zastaralého hashe a automatickým re-hashem při úspěšném přihlášení.
- JWT: HS256, výchozí platnost 30 minut; role `candidate` / `company`.
- Registrace a login vracejí `accessToken`, `expiresAt`, `user`.
- HTTP hlavička: `Authorization: Bearer <accessToken>`.
- Chráněná API vyžadují aktivní účet. Po deaktivaci účtu server odmítne i dříve vydaný JWT s kódem `401`.
- Odhlášení odvolá předložený token podle `jti`. Ostatní přihlášení stejného účtu zůstávají platná.
- SignalR přijímá `access_token` v query pouze pod `/hubs/chat` a `/hubs/notifications`. Po vypršení tokenu server ukončí spojení.
- Správu HR týmu provádí `owner` nebo `admin`; členství vlastníka je chráněné proti smazání i změně role.
- AI analýza CV (`GeminiCvAnalysisClient`): API klíč se posílá v hlavičce `x-goog-api-key` (ne v URL), timeout HTTP klienta je 45 s, extrakce `.docx` blokuje DTD/XXE a omezuje velikost rozbaleného XML (5 MB), systémové instrukce jsou oddělené (`system_instruction`) a interní výjimky se klientovi maskují řízenou hláškou.
- Rate limiting (`ai-cv-review`): `POST` endpointy AI analýz omezují požadavky na 10 za minutu na uživatele (`429 Too Many Requests` s hlavičkou `Retry-After`).

### Deaktivace účtu vlastníka

Ve webovém formuláři **Můj účet → Deaktivace účtu** se po zaškrtnutí potvrzení zobrazí výběr nástupce u každé firmy, která by zůstala bez aktivního vlastníka. Pokud uživatel nemá komu předat vlastnictví, nejprve přidá kolegu v sekci HR tým. Ostatní účty mohou dál odesílat jen `currentPassword`.

`POST /api/account/deactivate` přijímá vedle hesla volitelný objekt `ownershipTransfers`. Klíč je ID firmy a hodnota je ID aktivního členství nástupce z `GET /api/companies/{companyId}/members`. Nástupcem může být správce nebo náborář s aktivním firemním účtem ve stejné firmě. Za dalšího vlastníka se počítá pouze aktivní člen s rolí `owner` a aktivním firemním účtem.

API zamyká firmy v pořadí podle ID a znovu ověřuje složení týmu v transakci. Při chybějícím, nadbytečném nebo neplatném převodu vrátí `409` a celý požadavek vrátí zpět. Po změně týmu je potřeba znovu načíst dostupná členství. Při úspěchu zůstávají nabídky i historické vazby na pracovníky zachovány. Předání vlastnictví samo nepřerozděluje přihlášky ani termíny pohovorů.

## Pravidla pro další vývoj

- **Dodržovat oddělení vrstev:** Nové controllery nesmí přímo volat SQL. Veškerou databázovou práci směrovat do odpovídajícího repozitáře pod rozhraním (pro snazší mockování a testovatelnost v `Portal.Api.Tests`).
- **Transakce a integrita:** Vícekrokové operace (např. registrace se založením profilu, vytvoření firmy se zakladatelem) řešit v jedné databázové transakci.
- **SQL přístup:** SQL psát parametrizovaně přímo pro Npgsql, bez ORM.
- **Autorizace na úrovni dat:** Vždy v SQL dotazech ověřovat aktivní členství ve firmě a stav účtu (`is_active`), nespoléhat pouze na platnost JWT tokenu.