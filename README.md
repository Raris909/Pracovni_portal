# Pracovní portál

## Příprava

Použijte Docker Compose s [podporou `!override`](https://docs.docker.com/reference/compose-file/merge/#replace-value), Bash a OpenSSL.
Při prvním spuštění vytvořte konfiguraci pomocí `bash scripts/setup-env.sh`.
V `.env` vyplňte `GEMINI__MODEL` pro start API a `GEMINI__APIKEY` pro AI analýzy.

## Lokální vývoj

S `SITE_ADDRESS=localhost` spusťte web na https://localhost včetně vývojového API a Swaggeru.

```bash
docker compose -f compose.yaml -f compose.dev.yaml up --build -d
```

Pro zastavení použijte `docker compose -f compose.yaml -f compose.dev.yaml down`.
Viz také [místní certifikát](docs/deployment.md#místní-https) a [vývoj bez kontejnerů API a webu](docs/development.md).

## Produkce

Na samostatném serveru nastavte vlastní tajné údaje a veřejnou doménu v `SITE_ADDRESS`.
Postupujte podle [návodu k nasazení](docs/deployment.md#veřejná-doména).

```bash
docker compose -f compose.yaml up --build -d
```

Pro zastavení použijte `docker compose -f compose.yaml down`.
Oba režimy používají stejný název projektu a datové cesty. Na stejném hostiteli je nespouštějte nad společnými daty.

## Chyba hesla databaze po zmene .env

Pokud API hlasi `password authentication failed for user "portal"`, ulozena
databaze muze mit jine heslo nez aktualni `.env`. PostgreSQL pouzije
`POSTGRES_PASSWORD` pouze pri prvnim vytvoreni databaze; restart kontejneru heslo
ve stavajicim svazku nezmeni.

Pro lokalni databazi srovnej heslo s `.env` bez smazani dat:

```bash
docker compose -f compose.yaml -f compose.dev.yaml up -d --wait db
docker compose -f compose.yaml -f compose.dev.yaml exec -T db psql -v ON_ERROR_STOP=1 -U portal -d portal <<'SQL'
\getenv portal_password POSTGRES_PASSWORD
ALTER ROLE portal WITH PASSWORD :'portal_password';
SQL
```
