# Преднастроенное подключение к Postgres - на защите не нужно вручную вводить
# host/port/пароль, только логин самого pgAdmin (email/пароль из PGADMIN_DEFAULT_*).
#
# Креды в pgpass - те же dev-only значения, что в .env.example (POSTGRES_PASSWORD=12345).
# Если POSTGRES_PASSWORD в реальном .env переопределен - пересобрать этот образ с новым pgpass.
FROM dpage/pgadmin4:8

COPY servers.json /pgadmin4/servers.json
COPY --chown=5050:0 --chmod=600 pgpass /pgadmin4/pgpass
