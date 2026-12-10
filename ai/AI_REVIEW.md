# AI_REVIEW

## WebLab#4 - web-server, маршрутизация и воспроизводимый стенд (2026-12-10)

**Задача**: поставить внешний web-server/reverse proxy перед существующим
приложением по `ai/tasks_web/LAB04.md` - единый внешний вход
(`/api/v1`, `/api/v1/docs`, `/legacy`, `/documentation`, `/`, `/reserved/`,
`/admin`, `/status`, `/health`, `/ready`, `/management`) и воспроизводимый
запуск через Docker Compose. Приложение не заменялось, только обернуто.

**Агент/модель**: Claude (Sonnet 5), Claude Code CLI.

**Исходный блокер**: ветка `lab3_web` (реализация REST API, WebLab#3) не была
слита в `main` на момент начала лабы. Пользователь выбрал: актуализировать
`main` и создать `lab4_web` от него. По факту `lab3_web` уже был слит в
`origin/main` через PR #14 параллельно - `git pull --ff-only` подтянул его,
отдельный merge не потребовался.

**Ключевые созданные/измененные артефакты**:

- `docker-compose.yml` - добавлены `postgres` (не была контейнеризована,
  целевое состояние ADR-003 из WebLab#1), `webui` (новый `Dockerfile`),
  `pgadmin`, `nginx` (новый сервис, единственный с host-портом). `minio`/
  `minio-init` не изменены по сути, креды вынесены в env.
- `src/TripSplit.WebUI/Dockerfile` - multi-stage build (sdk -> aspnet),
  сохраняет относительный путь к `src/openapi/openapi.yaml`, который код уже
  использовал для Swagger UI (WebLab#3).
- `src/TripSplit.WebUI/Infrastructure/Ops/OpsEndpoints.cs` - `/health` (liveness),
  `/ready` (Postgres + MinIO `HeadBucket`), `/status`, `/management` -
  аддитивно, не часть контракта `/api/v1`.
- `infra/nginx/nginx.conf`, `infra/nginx/Dockerfile`, `infra/nginx/.htpasswd` -
  маршрутизация и рендер `README.md` в HTML для `/documentation` (Python +
  `markdown==3.7`, multi-stage).
- `.env.example`, `.dockerignore` (root и `src/`), `scripts/smoke.sh`,
  `docs/deploy/README.md`, `docs/deploy/routes.md`.

**Выполненные проверки**:

- `dotnet build TripSplit.sln` - 0 ошибок, 0 предупреждений (и после слияния
  `lab3_web` в `main`, и после добавления `OpsEndpoints`).
- `docker compose config` - валиден.
- Реальный чистый запуск: `docker compose down` -> `docker compose up -d`
  без ручных правок - все 5 сервисов healthy.
- `scripts/smoke.sh` - 25/25 OK, включая сквозной сценарий через прокси
  (регистрация -> JWT -> авторизованный `GET /api/v1/trips` с пагинацией).
- Просмотр логов всех 5 сервисов - без скрытых ошибок.
- Этап 6 (управляемость): внутренний порт `webui` изменен `8080 -> 9090` в
  трех местах, внешний контракт не изменился, `scripts/smoke.sh` повторно
  25/25.

**Ключевые решения, принятые пользователем**:

1. Актуализировать `main` (слить `lab3_web`), затем `lab4_web` от него.
2. Web-server - NGINX (не Caddy/Traefik).
3. DB admin UI - pgAdmin (не Adminer).
4. `/legacy` - ведет на тот же backend, что `/` (пользователь: пока нет
   нового фронта, текущая версия страницы и есть "legacy").
5. `/documentation` - рендер `README.md` в HTML, не raw-текст и не ссылка.
6. Защита `/admin`/`/management` - Basic auth в nginx.

**Отклоненные альтернативы**:

- Caddy/Traefik вместо NGINX - не выбраны пользователем.
- Adminer вместо pgAdmin - не выбран пользователем.
- `wget` для healthcheck `webui` - недоступен в `aspnet:8.0`, заменен на
  `curl` (`apt-get install`).
- Автоматический (относительный) redirect nginx для `/documentation` -
  отклонен после того, как реальный запуск показал известную особенность
  nginx: `return 301 <path>;` всегда абсолютный через `$host` (без порта);
  заменен на явный `$scheme://$http_host/...`.

**Зафиксированные, но не устраненные ограничения**:

- DataProtection-ключи `webui` не persisted (volume не добавлен) - сессии Web
  UI инвалидируются при пересборке образа. Для учебного стенда не критично.
- Basic auth и dev-креды в `.env.example`/`.htpasswd` - только для локального
  стенда, явно не для продакшена.

**Дополнение (2026-12-10, по запросу пользователя)**: `pgadmin` переведен с
готового образа `dpage/pgadmin4:8` на собственный `infra/pgadmin/Dockerfile`,
преднастраивающий подключение к `postgres` (`infra/pgadmin/servers.json` +
`infra/pgadmin/pgpass`, права `600`, владелец uid 5050) - на защите не нужно
вручную вводить host/port/пароль Postgres, только логин pgAdmin. Проверено:
запись сервера реально появляется в `pgadmin4.db` (`sqlite3` внутри
контейнера), права и владелец `pgpass` соответствуют требованиям libpq.
Проверка через полноценный браузерный логин pgAdmin (CSRF + сессия) не
проводилась - современный UI pgAdmin не поддается простому curl-скрипту,
это осталось непроверенным автоматически, нужно подтвердить визуально в
браузере.

## WebLab#3 - реализация REST API по контракту (2026-10-18)

**Задача**: подключить `src/openapi/openapi.yaml` (WebLab#2) к существующей
бизнес-логике и доступу к данным по `ai/tasks_web/LAB03.md` - все 24
`operationId`, Swagger UI, Repository/domain/DTO границы, тесты, проверка
нарушения контракта. Старый публичный API сохранять не нужно - его не было
(подтверждено в WebLab#2).

**Агент/модель**: Claude (Sonnet 5), Claude Code CLI.

**Исходный блокер**: `lab3_web` был веткой-сиблингом `lab2_web` (оба от
коммита merge `lab1_web`), контракт и документация WebLab#2 физически
отсутствовали в рабочем дереве. Пользователь смержил `lab2_web` в `main`
(PR #12) и пересобрал `lab3_web` от обновленного `main` - без участия ИИ в
решении о слиянии, только анализ и констатация проблемы.

**Ключевые созданные/измененные артефакты**:

- `src/TripSplit.WebUI/Controllers/Api/V1/*` (новые: `AuthController`,
  `UsersController`, `TripsController`, `ExpensesController`,
  `ReceiptsController`) - все 24 `operationId`.
- `src/TripSplit.WebUI/Dtos/V1/*` (новые) - API DTO, отдельные от domain-моделей.
- `src/TripSplit.WebUI/Infrastructure/Api/*` (новые) - JWT issuance,
  централизованный `ApiExceptionFilter` (domain exception -> RFC 7807 JSON),
  `ForbiddenException`/`UserAlreadyRegisteredException` (API-level, не в BL).
- `src/TripSplit.WebUI/Program.cs` - JWT Bearer auth, Swagger UI (раздает
  статический `openapi.yaml`, без codegen из кода - одна спецификация).
- `src/TripSplit.WebUI/Infrastructure/DomainExceptionFilter.cs` - 1 проверка
  (пропускает `/api/*`, чтобы MVC-фильтр не конфликтовал с API-фильтром).
- `src/TripSplit.BusinessLogic/Models/Expense.cs`,
  `DataAccess/Mapping/ExpenseMapper.cs`,
  `BusinessLogic/Interfaces/Services/IReceiptImageService.cs`,
  `BusinessLogic/Models/Exceptions/UserNotFoundException.cs` - аддитивные
  правки (см. `docs/api/implementation.md`), ни один существующий вызывающий
  код не изменен.
- `src/TripSplit.WebUI.Tests/*` (новый проект, xUnit) - 16 интеграционных
  тестов через `WebApplicationFactory<Program>` и реальный Postgres.
- `docs/api/implementation.md` (новый) - карта `operationId` -> код, найденные
  несоответствия контракта, список непроверенного.

**Выполненные проверки**:

- `dotnet build TripSplit.sln` - 0 ошибок на каждом этапе.
- `dotnet test TripSplit.BusinessLogic.Tests` (MSTest) - 123/123, без изменений,
  на каждом этапе.
- `dotnet test TripSplit.WebUI.Tests` (xUnit, отдельная БД `tripsplit_test`,
  не `tripsplit_db`) - 16/16.
- Живые HTTP-запросы (`curl`) на реальном `tripsplit_db` для каждой из 24
  операций, включая мультишаговые сценарии (создание поездки -> участники ->
  трата -> чек -> PATCH привязки/отвязки -> расчет -> завершение -> удаление);
  тестовые данные удалены после проверки.
- Намеренное нарушение контракта: `ExpenseDto.EffectiveAmount` временно
  замаплен на `Value` вместо `Value - Discount` - `dotnet test` показал
  реальный `FAIL` (`Expected: 50, Actual: 60`), правка отменена, повторный
  прогон - `PASS`. Не коммитилось в сломанном виде.
- Совместимость Web UI: полный cookie-based логин (`Account/LoginByEmail`) и
  `GET /Trips` с сессией - `200`, без изменений в MVC-контроллерах/views.
- `redocly lint` на `src/openapi/openapi.yaml` - 0/0, контракт не менялся.

**Ключевые решения**:

1. Версия API - только `/api/v1`, без параллельного "старого" API - его не
   было (решено еще в WebLab#2, подтверждено повторно по факту кода).
2. JWT: `Microsoft.AspNetCore.Authentication.JwtBearer`, HMAC-ключ в
   `appsettings.json` как dev-плейсхолдер (тот же стиль, что уже принят для
   Postgres/MinIO в проекте).
3. Swagger UI - `Swashbuckle.AspNetCore.SwaggerUI` (только UI, без
   `SwaggerGen`) раздает статический `src/openapi/openapi.yaml` - не
   допущено две расходящиеся спецификации.
4. Пагинация (`listTrips`, `listTripExpenses`) - in-memory в API-слое, без
   изменения `Repository`/SQL (коллекции на пользователя/поездку сейчас малы).
5. `deleteExpense`/`deleteReceipt` - код оставлен физическим удалением,
   расхождение с текстом контракта ("логическое удаление") зафиксировано, не
   исправлено самостоятельно (наблюдаемое поведение API не меняется).
6. Интеграционные тесты - отдельная БД `tripsplit_test`, чтобы не TRUNCATE'ить
   `tripsplit_db` (там уже есть ручные данные пользователя).

**Отклоненные/отложенные альтернативы**:

- Полноценный JSON Patch (RFC 6902) для `patchExpense` вместо Merge Patch -
  решение принято еще в WebLab#2, не пересматривалось.
- Пагинация на уровне `Repository` (SQL `LIMIT`/`OFFSET`) - отложено как
  избыточное для текущего масштаба; если коллекции вырастут, это отдельная
  задача без изменения контракта.
- Переносить membership-check в `addTripParticipant` "для строгости" -
  отклонено: это сделало бы self-join логически невозможным, см.
  `docs/api/implementation.md`.

## WebLab#2 - правки по фидбеку (2026-10-08)

**Задача**: пользователь принес две правки к уже готовому контракту
(`src/openapi/openapi.yaml`) - без изменения бизнес-логики, только контракт
и документация.

**Правка 1 - разделить регистрацию и авторизацию**: `POST /users` при
занятом email раньше возвращал `200 OK` с существующим пользователем
(повторяло BR-08 из Web UI). Теперь - строгая create-семантика: `201` или
`409 user_already_registered`. Вход остается отдельной операцией
`POST /auth/token`. Решение и альтернативы - `docs/api/review.md`, раздел
"Правки от пользователя (2026-10-08)".

**Правка 2 - прямой доступ к изображению чека**: `ReceiptImage` получил
`url` (presigned-ссылка) и `urlExpiresAt`; `Receipt.hasImage: boolean`
заменен на `Receipt.image: ReceiptImage | null`, чтобы фронт получал ссылку
на фото сразу при загрузке и при чтении чека/списка чеков, без отдельного
запроса `GET /receipts/{id}/image` только за ссылкой. Редирект-эндпоинт
(`GET /receipts/{id}/image`) оставлен как вариант "прямой файл" для
`<img src>`.

**Измененные файлы**: `src/openapi/openapi.yaml` (enum кодов ошибок,
`registerUser`, `ReceiptImage`, `Receipt`, описания `uploadReceiptImage`/
`getReceiptImage`), `docs/api/review.md`, `docs/api/scenario-mapping.md`,
`docs/api/README.md`. `.cs`-файлы не менялись.

**Выполненные проверки**: `redocly lint` - 0 ошибок, 0 предупреждений;
`prism mock` - все 24 маршрута резолвятся; вручную прогнаны через curl
`POST /users` (`201`, без `200`-ветки), `PUT /receipts/{id}/image` (ответ
содержит `url`/`urlExpiresAt`), `GET /receipts/{id}` (поле `image` вместо
`hasImage`, со встроенным `url`).

**Отклоненная альтернатива**: не стали убирать 302-редирект
`GET /receipts/{id}/image` в пользу чисто JSON-ответа - оставлены оба
механизма ("файл" через редирект, "ссылка" через поле `url`), так как
пользователь прямо просил "либо файл, либо ссылку", а не замену одного
другим.

## WebLab#2 - проектирование REST API и OpenAPI (2026-10-07)

**Задача**: спроектировать и проверить OpenAPI 3.1 контракт публичного REST
API для TripSplit по `ai/tasks_web/LAB02.md`. Контракт не копирует существующий
API, потому что его не было: `TripSplit.WebUI` - чистый server-rendered
ASP.NET Core MVC (Razor views, cookie-сессия, без AJAX/fetch, без
`[ApiController]`), подтверждено чтением всех контроллеров и `Program.cs`.

**Агент/модель**: Claude (Sonnet 5), Claude Code CLI.

**Ключевые созданные/измененные артефакты**:

- `src/openapi/openapi.yaml` - контракт OpenAPI 3.1.0: `/api/v1`, 14 путей,
  24 уникальных `operationId`, 20 схем. Полный CRUD + обязательный `PATCH`
  (JSON Merge Patch) - сущность `Expense`.
- `src/openapi/redocly.yaml`, `src/openapi/package.json`,
  `src/openapi/.gitignore` - конфиг и закрепленные версии инструментов
  проверки (`@redocly/cli@2.60.0`, `@stoplight/prism-cli@5.14.2`).
- `docs/api/README.md` - обзор контракта, версия, авторизация, карта
  ресурсов, обоснование CRUD/PATCH сущности.
- `docs/api/scenario-mapping.md` - SC-001..003 (WebLab#1) разложены по шагам
  с `operationId`/методом/путем/ожидаемым результатом.
- `docs/api/review.md` - семантическое ревью (Этап 5 LAB02): коды ошибок
  1:1 с доменными исключениями, спорные места (BR-08 при регистрации,
  идемпотентность участников, асимметрия `DELETE` чека и статуса поездки,
  `404` вместо anti-enumeration `401` в `/auth/token`), результаты lint и
  mock-проверки.

Файлы документации - не в `docs/weblab02/`, а по смыслу (`docs/api/`) - по
уже принятому в WebLab#1 правилу не делить документацию по номерам лаб
(зафиксировано отдельно в памяти ассистента, не только здесь).

**Выполненные проверки**:

- Полное чтение `TripSplit.WebUI` (все контроллеры, `Program.cs`, сессия),
  `TripSplit.BusinessLogic` (все модели, интерфейсы и реализации сервисов),
  `init.sql` - для точного соответствия контракта бизнес-правилам BR-01..11
  и реальным доменным исключениям.
- `src/openapi/openapi.yaml` проверен `PyYAML` (синтаксис, уникальность
  `operationId`) и `redocly lint` (0 ошибок, 0 предупреждений после
  исправления 3 реальных ошибок 3.1-совместимости `nullable` и 9+
  предупреждений по нереалистичным примерам id - подробности в
  `docs/api/review.md`).
- `prism mock` - сервер поднят, все 24 маршрута разрешены без ошибок;
  прогнан многошаговый сценарий SC-002/SC-003 (создание поездки -> чек ->
  трата -> `PATCH` привязки/отвязки чека -> расчет -> удаление -> завершение
  поездки) через `curl`, все статусы совпали с контрактом, включая негативный
  кейс (`400` при отсутствии обязательных полей).

**Ключевые решения, принятые пользователем**:

1. Версия API - `/api/v1` (публичного API раньше не было).
2. Аутентификация - `POST /auth/token {email}` -> JWT без refresh (в
   развитие ADR-001 из WebLab#1, которое уже разделило auth Web UI/API).
3. `POST /users` возвращает только `User`, без токена.
4. Участники поездки - единый ресурс `POST /trips/{id}/participants`
   (self-join пустым телом, invite-by-email телом `{email}`), без отдельной
   сущности "приглашение".
5. Завершение поездки - `POST /trips/{id}/finish` (RPC для необратимого
   перехода), не `PATCH` статуса.
6. Привязка трат к чеку - через `PATCH /expenses/{id} {"receiptId": ...}`,
   без отдельного bulk-эндпоинта (заменяет RPC `AttachExpenses`).
7. Полный CRUD и `PATCH` - сущность `Expense`; семантика `PATCH` - JSON
   Merge Patch (RFC 7396).
8. `DELETE` - soft delete для Trip/Expense, hard delete для Receipt/Image
   (как в схеме БД); повторный `DELETE` -> `404`.
9. Пагинация - только `GET /trips` и `GET /trips/{tripId}/expenses`.
10. `GET /receipts/{id}/image` -> `302` редирект на presigned S3 URL.
11. `403` для не-участника поездки - целевое поведение контракта, не
    совпадает с текущим пробелом в Web UI (`TripsController.Details`).
12. Инструмент проверки - Redocly CLI (lint) + Prism (mock), версии
    зафиксированы в `package.json`.
13. Этап 5 (пять спорных мест семантического ревью в `docs/api/review.md`)
    подтвержден как есть, без изменений.
14. Этап 7 (управляемое изменение) - `PUT /receipts/{id}/image`: добавлены
    явный лимит 10 МБ (`maxLength`), `enum` допустимых content-type через
    `encoding`, и новый статус `413 file_too_large`, отдельно от `422`.
    После изменения повторены `lint` (0/0) и `prism mock` (все 24 маршрута
    резолвятся), обновлена `scenario-mapping.md`.

**Отклоненные альтернативы**:

- `/api/v2` "на будущее" - отклонено: до этой лабы публичного API не было,
  версионировать было бы нечего, `v2` ввел бы в заблуждение.
- Отдельная сущность `invitation` с состоянием подтверждения для приглашения
  участников - отклонено: добавление потребовало бы новой бизнес-логики
  (`TripService.AddParticipantAsync` добавляет участника немедленно, без
  подтверждения), что запрещено в этой лабе.
- JSON Patch (RFC 6902) вместо JSON Merge Patch для `PATCH /expenses/{id}` -
  отклонено как избыточное: точечные list-операции не нужны ни одному
  сценарию WebLab#1.
- Anti-enumeration `401` вместо `404` в `POST /auth/token` при
  незарегistrированном email - отклонено: email и так раскрывается через
  `POST /trips/{id}/participants` (приглашение), система не использует
  пароли/секреты, которые имело бы смысл защищать этим способом.
- Spectral вместо Redocly CLI для lint - не выбран пользователем
  (предложен как альтернатива, выбрана рекомендация Redocly CLI + Prism).

**Зафиксированные, но не исправленные пробелы** (контракт описывает их явно,
бизнес-логика не менялась):

- `ReceiptService.DeleteAsync` не проверяет статус поездки, в отличие от
  `CreateAsync` - асимметрия описана в `docs/api/review.md`, решение о том,
  устранять ли ее, - для WebLab#3.
- Проверка членства в поездке (`403` для не-участника) - целевое поведение
  контракта, в MVC (`TripsController.Details`) сейчас не реализовано (пробел
  уже зафиксирован в WebLab#1).

**Реорганизация структуры (2026-10-08, по запросу пользователя)**:
`openapi/` перемещен в `src/openapi/` (контракт и инструменты проверки -
рядом с остальным кодом, не в корне репозитория); `img/` слит в `docs/`
(пользователь хотел единое место для всей документации и диаграмм, `docs/`
уже существовал с WebLab#1). Обновлены все ссылки: `README.md`,
`docs/details.md` (пути к изображениям), `docs/api/README.md`,
`docs/api/review.md` (пути к контракту) и записи этого файла. Содержимое
файлов не менялось, только путь.

## WebLab#1 - анализ, требования и архитектура (2026-09-24)

**Задача**: восстановить и оформить фактическую архитектуру, требования и
пользовательские сценарии существующей системы TripSplit (Web UI) по
`ai/tasks_web/LAB01.md`, закрыть пробелы согласно условию.

**Агент/модель**: Claude (Sonnet 5), Claude Code CLI.

**Ключевые созданные/измененные артефакты**:

- `README.md` - переписан: цель проекта, FR/NFR, use-case, BPMN, 3 сценария, ER,
  технологический стек, диаграмма БД, C4 (Context/Container/Component), черновые
  эскизы экранов, 2+ ADR - весь обязательный минимум изложен прямо в тексте,
  без ссылок на другие файлы
- `docs/details.md` (новый) - развернутая версия того же материала (полные FR/BR,
  полные сценарии, трассировка, карта экранов, полные ADR) плюс то, что не входит
  в обязательный минимум (sequence-диаграммы, C4 L4, конкуренты, инструкция сборки)
- `docs/Business-process/bpmn-create-trip.puml`, `bpmn-add-expense.puml`, `bpmn-settlement.puml` (новые; PNG сгенерированы пользователем)
- `docs/Use-case/Use-Case.puml` - формулировка входа поправлена под факт (email вместо Google)
- `docs/DBML/DBML.dbml` - аннотация `google_id` поправлена под факт
- `docs/ER/ER.puml` - `Transfer`/`TripStatistics` помечены как производные (не хранятся в БД)
- `docs/Business-process/b_process.drawio` - оставлен как обзорная сквозная схема, детализация вынесена в три новых BPMN рядом

Пути выше даны по состоянию на 2026-10-08: изначально (WebLab#1, 2026-09-24)
эти файлы создавались в отдельной папке `img/`, которую пользователь позже
попросил слить в `docs/` - все ссылки в этой записи обновлены на новое
место, факт создания и содержание файлов не изменились.

Промежуточный вариант (`docs/requirements.md`, `scenarios.md`, `traceability.md`,
`screens.md`, `docs/adr/*.md`, отдельный README лабы) был создан, затем по
запросу пользователя объединен в корневой `README.md` и `docs/details.md` -
чтобы структура проекта не показывала деление по лабораторным.

**Выполненные проверки**:

- Полное чтение исходного кода: `BusinessLogic`, `DataAccess`, `WebUI` (контроллеры, views, сессия, DI), `init.sql`, `docker-compose.yml`, `appsettings.json`, тестов.
- Синтаксис всех новых/измененных `.puml`-файлов проверен реальной компиляцией (`plantuml.jar -checkonly`, exit code 0 для всех пяти файлов).
- PNG-рендер новых BPMN и измененных диаграмм НЕ проверен визуально с читаемым результатом - в песочнице агента нет кириллического шрифта (эффект воспроизведен и на уже существующем `Use-Case.puml`, то есть проблема окружения, а не файлов). Пользователю нужно сгенерировать PNG самостоятельно обычным для проекта инструментом.
- Ссылки между новыми `.md`-файлами не проверялись автоматическим линтером (инструмента для этого в проекте нет) - проверены вручную при написании.

**Ключевые решения, принятые пользователем**:

1. Ключевые сценарии - Create Trip / Add Expense / Settlement (SC-001..003), совпадают с существующими sequence-диаграммами.
2. Auth-расхождение (Google в документации vs email в коде) фиксируется по факту: документация приведена в соответствие с кодом (email-вход), Google OAuth не выдается за реализованное поведение.
3. Заморожены как не подлежащие пересмотру: схема БД и алгоритм расчета долгов. Схема аутентификации - открыта для пересмотра (см. ADR-001).
4. TelegramBot исключен из архитектурных материалов (C4, Use Case) - вне текущего фокуса (веб).
5. NFR зафиксированы как целевые (не измеренные) ориентиры: NFR-PERF-001 (p95 < 300 мс при ~10 RPS), NFR-REL-001 (availability ≥ 99% + 0 потерь данных), NFR-SEC-001 (100% trip-scoped действий требуют членства в поездке + HttpOnly/CSRF).
6. ADR-001: раздельная авторизация - email для Web UI, token-based (JWT) для будущего REST API.
7. ADR-002: хранение изображений чеков остается в S3/MinIO (без изменений).
8. ADR-003: целевое состояние доставки - единый `docker-compose` (Postgres + MinIO + Web UI); реализация - отдельная задача.
9. Документы структурированы по смыслу (`docs/`), а не по лабораторным - отдельного README для лабы нет, все ссылки - в корневом `README.md`. (Изначально диаграммы лежали в отдельной `img/`, слита в `docs/` 2026-10-08 по запросу пользователя.)

**Отклоненные альтернативы**:

- ADR-001: полноценный Google OAuth вместо email-входа - отклонено как существенная работа вне текущего объема, требующая внешнего провайдера и секретов.
- ADR-002: BLOB в Postgres и локальная файловая система - отклонены из-за конфликта с NFR-PERF-001 и с планами на горизонтальное масштабирование.
- ADR-003: переход на Kubernetes - отклонено как избыточное для текущего масштаба проекта.
- Удаление старого `b_process.drawio` - отклонено в пользу сохранения его как обзорной схемы.

**Зафиксированные, но не исправленные пробелы** (код не менялся):

- `TripsController.Details` не проверяет членство пользователя в поездке (расхождение с целевым NFR-SEC-001).
- Атомарность операции "запись в БД + загрузка файла в S3" в `ReceiptImageService` не проверена.
- PostgreSQL и Web UI не контейнеризованы (только MinIO в `docker-compose.yml`) - целевое состояние зафиксировано в ADR-003, реализация - отдельная задача.
