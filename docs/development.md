# Vývoj

Požadavky: .NET 10 SDK, Docker Compose s [podporou `!override`](https://docs.docker.com/reference/compose-file/merge/#replace-value), Bash, OpenSSL.

## Lokální spuštění

Dokončete [přípravu konfigurace](../README.md#příprava). Celý stack v Dockeru spustíte podle [lokálního návodu](../README.md#lokální-vývoj). Pro vývoj přes `dotnet watch` spusťte v Dockeru pouze databázi a migrace.

```bash
docker compose -f compose.yaml -f compose.dev.yaml up -d --wait db
docker compose -f compose.yaml -f compose.dev.yaml run --rm migrate
dotnet watch --project src/Portal.Api
```

Ve druhém terminálu:

```bash
dotnet watch --project src/Portal.Web
```

| Služba | Adresa |
| --- | --- |
| Web | http://localhost:5180 |
| API | http://localhost:5080 |
| Swagger UI | http://localhost:5080/swagger |
| OpenAPI JSON | http://localhost:5080/swagger/v1/swagger.json |
| PostgreSQL | `localhost:5433`, databáze/uživatel `portal` |

- API v `Development` načítá kořenový `.env`; po změně restartovat API.
- Priorita konfigurace: argumenty → proměnné prostředí → `.env` → `appsettings.json`.
- Změna portů: upravit také [ApiBaseUrl](../src/Portal.Web/wwwroot/appsettings.Development.json) a CORS v [Program.cs](../src/Portal.Api/Program.cs).
- Lokální API a API z vývojového Compose sdílejí port `5080`; spouštět jen jedno.

## VS Code

- Nainstalovat doporučená rozšíření z [.vscode/extensions.json](../.vscode/extensions.json).
- **Portal: Full stack** → `F5`: sestavení, databáze, API, web; ladění webu používá Chrome.
- Task **dev: watch**: oba projekty s hot reloadem; web otevřít ručně.
- Úlohy **docker: up**, **docker: down** a **docker: logs** používají vývojovou konfiguraci s porty vázanými na `127.0.0.1`.
- Task **db: stop**: zastavení databáze se zachováním dat.

## Sestavení a testy

```bash
dotnet restore Portal.sln
dotnet build Portal.sln -c Release --no-restore
dotnet test Portal.sln -c Release --no-build --filter "Category!=E2E"
```

| Projekt | Pokrytí | Potřebuje Docker |
| --- | --- | --- |
| `Portal.Api.Tests` | Unit testy controllerů, služeb, validací kontraktů, JWT, CV a AI klienta | Ne |
| `Portal.IntegrationTests` | API integrační testy nad reálnou DB (účty, profily, firmy, nabídky, nábor, pohovory, chat, AI) | Ano |
| `Portal.E2E.Tests` | End-to-end testy Blazor WebAssembly UI + API + SignalR v prohlížeči Chromium (Playwright) | Běžící stack |

- Integrační testy používají vlastní dočasný PostgreSQL a spouštějí v něm stejné migrace Flyway jako Compose.
- Docker daemon musí běžet; databázové testy se při jeho nedostupnosti nepřeskakují.
- Pouze unit testy: `dotnet test tests/Portal.Api.Tests`.
- Změny schématu: [databáze](database.md).

### End-to-end testy (Playwright)

Projekt `tests/Portal.E2E.Tests` testuje kompletní uživatelské scénáře v prohlížeči Chromium (katalog, vyhledávání, stránkování, profil a CV uchazeče, správu firem, nabídek, náborových kol a pohovorových slotů, živý SignalR chat, AI hodnocení CV, oprávnění rolí, validace formulářů, přepínání motivu a mobilní zobrazení).

1. **Jednorázové stažení prohlížeče Chromium** (po sestavení projektu):

   ```bash
   dotnet build tests/Portal.E2E.Tests
   pwsh tests/Portal.E2E.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
   ```

   Na Linuxu x64 bez PowerShellu lze po sestavení použít Node.js přibalený k Playwrightu.

   ```bash
   playwright_dir=tests/Portal.E2E.Tests/bin/Debug/net10.0/.playwright
   "$playwright_dir/node/linux-x64/node" "$playwright_dir/package/cli.js" install chromium
   ```

   Na Windows bez PowerShellu 7:

   ```powershell
   powershell -ExecutionPolicy Bypass -File tests\Portal.E2E.Tests\bin\Debug\net10.0\playwright.ps1 install chromium
   ```

2. **Spuštění proti Docker Compose** (výchozí adresa `https://localhost`; `compose.e2e.yaml` navyšuje rate limit pro `/api/auth/*`):

   ```bash
   docker compose -f compose.yaml -f compose.e2e.yaml up --build -d
   dotnet test tests/Portal.E2E.Tests
   ```

3. **Spuštění proti lokálnímu vývojovému stacku** (`Portal.Api` + `Portal.Web`):

   API je potřeba spustit s vyšším limitem pro auth endpointy (`RateLimiting__AuthPermitLimit=1000`), např.:

   ```powershell
   $env:RateLimiting__AuthPermitLimit = "1000"
   dotnet run --project src/Portal.Api
   ```

   ```bash
   # Linux
   RateLimiting__AuthPermitLimit=1000 dotnet run --project src/Portal.Api
   ```

   A testy následně spustit proti lokálnímu webu:

   ```powershell
   $env:PORTAL_E2E_BASE_URL = "http://localhost:5180"
   dotnet test tests/Portal.E2E.Tests
   ```

   ```bash
   # Linux
   PORTAL_E2E_BASE_URL=http://localhost:5180 dotnet test tests/Portal.E2E.Tests
   ```

| Proměnná prostředí | Výchozí hodnota | Účel |
| --- | --- | --- |
| `PORTAL_E2E_BASE_URL` | `https://localhost` | Adresa testované webové aplikace |
| `PORTAL_E2E_API_URL` | Odvozeno z `PORTAL_E2E_BASE_URL` | Adresa API pro seedování dat (pro `:5180` se automaticky přepne na `:5080`) |
| `PORTAL_E2E_HEADLESS` | `true` | Při `false` otevře viditelné okno prohlížeče se zpomalenými kroky |
| `PORTAL_E2E_REAL_AI` | `false` | Výchozí běh mockuje odpovědi Gemini API přes Playwright; při `true` volá reálné AI API |

- E2E testy jsou označené atributem `Category=E2E`, takže je lze v CI nebo při lokálním běhu přeskočit filtrem `--filter "Category!=E2E"`.
- Lokální self-signed HTTPS certifikát Caddy není nutné pro E2E testy importovat — prohlížeč i seedovací HTTP klient ho v testech automaticky akceptují.