# WebLab#4 - внешний web-server и воспроизводимый стенд

Реализация ADR-003 из WebLab#1 ("способ доставки приложения", вариант A -
полностью контейнеризованный `docker-compose`) плюс внешний reverse proxy и
обязательные служебные маршруты по заданию `ai/tasks_web/LAB04.md`.

## Выбор web-server'а

**Решение пользователя: NGINX.** Альтернативы (Caddy, Traefik) не выбраны -
NGINX проще объяснить на защите, богатая база примеров для нужной
маршрутизации, upstream-блок легко расширяется под балансировку в WebLab#5.

## Архитектура стенда

```
                    nginx (единая точка входа, host-порт из HTTP_PORT)
                   /    |       |        |        \
              webui  pgadmin  (static   (status/   (документация,
          (ASP.NET    (DB     /docs)    health/    статическая)
           Core, MVC   admin           ready/
           + REST API) UI)             management
               |    \                  - тот же webui)
           postgres  minio
```

- `webui` (`TripSplit.WebUI`) - один процесс ASP.NET Core: существующий
  server-rendered Web UI (cookie-сессия) **и** REST API `/api/v1` (JWT) из
  WebLab#2/#3. Отдельного frontend-порта нет - backend и frontend это один
  и тот же процесс.
- `postgres` - была не контейнеризована до этой лабы (пробел, зафиксированный
  в ADR-003); схема накатывается автоматически через `docker-entrypoint-initdb.d`
  (переиспользует существующий `src/TripSplit.DataAccess/Infrastructure/Sql/init.sql`,
  без дублирования).
- `minio` / `minio-init` - без изменений логики, только конфигурация креденшлов
  вынесена в `.env`.
- `pgadmin` - DB admin UI за `/admin` (пользователь выбрал pgAdmin, не Adminer).
  Без host-порта - доступен только через nginx.
- `nginx` - единственный сервис с опубликованным host-портом.

## Запуск с нуля

```powershell
cp .env.example .env    # на Windows: Copy-Item .env.example .env
docker compose build
docker compose up -d
bash scripts/smoke.sh   # или scripts/smoke.sh http://localhost:<HTTP_PORT>
```

Проверено реальным запуском (`docker compose down` -> `docker compose up -d`
без ручных правок) - все 5 сервисов поднимаются healthy, `scripts/smoke.sh`
проходит 25/25.

## Конфигурация через env

См. `.env.example` (фиктивные значения, без реальных секретов):
`POSTGRES_*`, `MINIO_*`, `JWT_SIGNING_KEY`, `PGADMIN_DEFAULT_EMAIL/PASSWORD`,
`HTTP_PORT`.

## Защита `/admin` и `/management`

**Решение пользователя: Basic auth в nginx** (а не "только internal network"
или "только localhost bind"). Дополнительно, независимо от Basic auth,
`pgadmin` не публикует host-порт вообще - доступ только через nginx. Это
строго надежнее, чем только Basic auth, и не противоречит выбору пользователя.

Dev-креды Basic auth (`admin` / `admin123`) зафиксированы в
`infra/nginx/.htpasswd` (хэш, не plaintext) - по аналогии с уже существующими
в проекте тривиальными dev-кредами (`postgres/12345`, `minioadmin/minioadmin`).
**Не для продакшена.**

Логин самого pgAdmin (email/пароль, отдельно от Basic auth) - из
`PGADMIN_DEFAULT_EMAIL`/`PGADMIN_DEFAULT_PASSWORD` (`.env.example`:
`admin@example.com` / `admin123`). Подключение к `postgres` (host, port,
database, username) преднастроено через `infra/pgadmin/servers.json` +
`infra/pgadmin/pgpass` (встроены в образ `infra/pgadmin/Dockerfile`, права
`600`, владелец - рантайм-пользователь `pgadmin`, uid 5050) - после логина
в дереве серверов сразу видна `TripSplit (docker)`, пароль Postgres вводить
вручную не нужно. Если `POSTGRES_PASSWORD` переопределен в реальном `.env`,
нужно обновить `infra/pgadmin/pgpass` и пересобрать образ `pgadmin`.

## `/legacy`, `/`, `/reserved/`

Старого web UI/SPA в истории проекта не было, поэтому изначально `/legacy`
вел на тот же backend, что и `/` - "legacy" в смысле "текущая версия страницы
до будущего обновления фронта". **Обновление (дополнительное требование,
2026-12-10)**: `/` должен отдавать статику - приветственный HTML
(`infra/nginx/static/index.html`) с эскизами будущего приложения
(`infra/nginx/static/img/`, скриншоты Web UI из WebLab#1 +
`logo_ts.png` в заголовке слева от надписи "TripSplit"). Поэтому:

- `/legacy` - реальный, рабочий Web UI (backend `webui`), без изменений.
- `/` и `/reserved/` - статическая заглушка (та самая "текущая версия
  страницы" из прежнего решения теперь переехала именно сюда, раз появился
  первый шаг к будущему фронту); `/reserved/` по заданию отдает тот же
  контент, что `/`.
- `/static/` - вспомогательный путь, откуда `/` и `/reserved/` берут файлы
  (не из обязательного списка задания, но нужен как физическое место для
  `index.html`/`img/`).

Внутренняя навигация реального Web UI (переходы по `/Account/Login`,
`/Trips` и т.п. без префикса `/legacy`) обслуживается отдельным fallback
`location /` в nginx - без него редиректы после `/legacy` вели в `404`
(подробности и вторая находка про `location = /` - в `docs/deploy/routes.md`).

## `/documentation`

**Решение пользователя: рендер `README.md` в HTML** (не raw-текст, не ссылка
на GitHub). Рендерится при сборке образа `nginx` (Python 3.12 + `markdown==3.7`,
multi-stage, без лишнего контейнера в runtime) - отдает nginx напрямую,
backend не затрагивается.

## `/health`, `/ready`, `/status`, `/management`

До этой лабы таких эндпоинтов не было - добавлены аддитивно в
`src/TripSplit.WebUI/Infrastructure/Ops/OpsEndpoints.cs`, не часть контракта
`/api/v1`:

- **`/health`** - liveness, фиксированный `200 { status: "healthy" }`.
  Зависимости не проверяются - это проверка, что процесс не завис.
- **`/ready`** - readiness: открывает соединение с Postgres и делает
  `HeadBucket` в MinIO (таймаут 2с на каждую). `503`, если хоть одна
  зависимость недоступна - запрос не сможет быть обслужен полноценно.
- **`/status`** - то же самое + uptime процесса, человекочитаемый JSON.
- **`/management`** - HTML-страница со ссылками на все служебные URL, за той
  же Basic auth, что `/admin`.

## Этап 6 - проверка управляемости (выполнено)

Внутренний порт `webui` изменен `8080 -> 9090` в трех местах
(`src/TripSplit.WebUI/Dockerfile`, `docker-compose.yml` healthcheck,
`infra/nginx/nginx.conf` upstream) без изменения внешнего контракта
(`http://localhost:8080/...` не изменился). После пересборки и повторного
запуска `scripts/smoke.sh` снова прошел 25/25, `docker compose ps` показывает
`webui` на `9090/tcp` изнутри.

## Известные ограничения (не выдаются за устраненные)

- DataProtection-ключи ASP.NET Core хранятся в контейнере `webui`
  (`/root/.aspnet/DataProtection-Keys`) без persistent volume - при пересборке
  образа существующие cookie-сессии Web UI инвалидируются. Для учебного стенда
  не критично, для продакшена нужен persistent volume или внешний key ring.
- Nginx резолвит `upstream` хосты при старте; при живом редеплое зависимого
  сервиса в неудачный момент nginx может не подняться (встречено при первом
  запуске, когда `pgadmin` падал на невалидном email) - смягчено `depends_on`
  + `healthcheck`, но не исключено полностью при ручных частичных перезапусках.
- Basic auth и все dev-креды в `.env.example`/`.htpasswd` - только для
  локального учебного стенда.
