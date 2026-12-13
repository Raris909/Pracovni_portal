# Nasazení

Nejprve dokončete [přípravu konfigurace](../README.md#příprava). Produkční příkazy výslovně vybírají [compose.yaml](../compose.yaml) i se starším souborem `.env`.

## Služby

| Služba | Úloha | Veřejné porty | Trvalé úložiště |
| --- | --- | --- | --- |
| `web` | Caddy, WASM, reverse proxy | 80, 443 | `caddy_data`, `caddy_config` |
| `api` | REST API, SignalR | Žádné | Připojený adresář `artifacts/app_data/private-documents` |
| `init-documents` | Nastavení vlastníka adresáře s dokumenty před spuštěním API | Žádné | — |
| `migrate` | Flyway, aktualizace schématu před spuštěním API | Žádné | — |
| `db` | PostgreSQL 17 | Žádné | `postgres_data` |

Při prvním nasazení Flyway na existující databázi postupovat podle [převodu databáze](database.md#převod-existující-databáze-na-flyway).

## `.env`

| Proměnná | Hodnota / účel |
| --- | --- |
| `POSTGRES_PASSWORD` | Heslo DB; generuje setup skript |
| `JWT__SIGNINGKEY` | Podpisový klíč, min. 64 znaků; generuje setup skript |
| `CONNECTIONSTRINGS__PORTAL` | Lokální API: `localhost:5433`; heslo z `${POSTGRES_PASSWORD}` |
| `SITE_ADDRESS` | `localhost` nebo veřejná doména |
| `HTTP_PORT`, `HTTPS_PORT` | Výchozí `80`, `443` |
| `GEMINI__APIKEY` | API klíč vygenerovaný v AI studiu |
| `GEMINI__MODEL` | Model geminy, který chcete použít například `gemini-3.6-flash` nebo `gemini-3.8-flash` |

- `.env` necommitovat; setup existující soubor nepřepisuje.
- Compose nastavuje API připojení na `db:5432`.
- Změna hesla v `.env` nezmění heslo existující DB; změnit obě společně.
- Změna podpisového klíče zneplatní vydané JWT.

## Místní HTTPS

Po prvním spuštění exportovat veřejný kořenový certifikát Caddy:

```bash
mkdir -p artifacts
docker compose -f compose.yaml -f compose.dev.yaml cp web:/data/caddy/pki/authorities/local/root.crt artifacts/portal-local-ca.crt
```

- Importovat `artifacts/portal-local-ca.crt` do důvěryhodných autorit OS/prohlížeče.
- Ověření bez importu do OS:

```bash
curl --cacert artifacts/portal-local-ca.crt https://localhost/health/ready
```

- Pro jiné porty nastavit např. `HTTP_PORT=8080`, `HTTPS_PORT=8443`.
- Potom používat přímo `https://localhost:8443`; HTTP přesměrování vlastní mapovaný port nezohlední.

## Veřejná doména

1. Nastavit `SITE_ADDRESS=jobs.example.com`; DNS nasměrovat na server.
2. Zpřístupnit porty 80/443; Caddy zajistí certifikát a obnovování.
3. Ověřit konfiguraci, spustit služby a po startu zkontrolovat prostředí API i dostupnost webu. Nahraďte ukázkovou doménu vlastní.

```bash
docker compose -f compose.yaml config -q
docker compose -f compose.yaml up --build -d
docker compose -f compose.yaml ps
docker compose -f compose.yaml exec -T api printenv ASPNETCORE_ENVIRONMENT
curl -fsS https://jobs.example.com/health/ready
```

API má vypsat `Production`, kontrola dostupnosti `Healthy`. Hostitelské porty smí publikovat pouze web. Swagger je vypnutý. Na `/swagger/index.html` a `/swagger/v1/swagger.json` vrací API anonymně HTTP 401 a s platným JWT HTTP 404. Zachovejte svazky Caddy.

Používat pouze základní Compose. Vývojový override zveřejňuje lokální DB/API porty a zapíná `Development`.

## Provoz a záloha

```bash
docker compose -f compose.yaml ps
docker compose -f compose.yaml logs --tail=100 api web db
```

Záloha před změnou schématu; kopii uchovávat mimo server:

```bash
mkdir -p artifacts
docker compose -f compose.yaml exec -T db pg_dump -U portal -d portal -Fc > artifacts/portal.dump
```

- `docker compose -f compose.yaml down`: zastaví a odstraní kontejnery; data zachová.
- `docker compose -f compose.yaml down -v`: odstraní také volumes včetně databáze a certifikátů.
