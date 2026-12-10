# Карта внешних маршрутов (WebLab#4)

Единая точка входа - nginx на хосте, порт из `HTTP_PORT` (по умолчанию `8080`).

| External path | Target | Internal path | Access | Cache | Notes |
|---|---|---|---|---|---|
| `/api/v1/...` | backend `webui` | `/api/v1/...` без изменений | публичный, JWT на уровне эндпоинтов | no-cache | путь и query сохраняются как есть |
| `/api/v1/docs` | backend `webui`, Swagger UI | `/swagger` + passthrough `/api-docs/openapi.yaml` | публичный | no-cache | `SwaggerEndpoint` в коде задан абсолютным путем - отдельный proxy-location обязателен |
| `/legacy` | backend `webui`, тот же MVC Web UI | `/` | как у `/` (cookie-сессия) | no-cache (html) | решение пользователя: пока нет нового фронта, legacy = текущая версия страницы |
| `/documentation` | статический HTML, рендер README.md | статический файл, отдает nginx | публичный | кэшируемо | генерируется при сборке образа nginx (Python + `markdown`) |
| `/` | backend `webui`, MVC Web UI | `/` | публичный (cookie-сессия внутри) | no-cache (html) | существующий UI, не менялся; логотип добавлен прямо в `_Layout.cshtml` |
| `/reserved/` | backend `webui`, тот же MVC Web UI | `/` | публичный | no-cache | по заданию ведет на ту же страницу, что `/` |
| `/admin` | `pgadmin` | внутренний порт 80, без host-порта | Basic auth в nginx (`admin` / см. `.env`) | no-cache | не публикуется без Basic auth |
| `/status` | backend `webui`, `GET /status` | `/status` | публичный | no-cache | человекочитаемый статус + uptime |
| `/health` | backend `webui`, `GET /health` | `/health` | публичный | no-cache | liveness - процесс жив, зависимости не проверяются |
| `/ready` | backend `webui`, `GET /ready` | `/ready` | публичный | no-cache | readiness - Postgres (открытие соединения) + MinIO (`HeadBucket`) |
| `/management` | backend `webui`, `GET /management` | `/management` | Basic auth в nginx | no-cache | навигация по служебным URL |

## Проверенные пересечения

- `/api/v1/docs` и `/api-docs/openapi.yaml` обрабатываются отдельными `location` **до** общего `/api/v1/` - не перехватываются проксированием API.
- SPA-fallback отсутствует (это не SPA) - перехвата `/api` общим fallback-роутом нет.
- `/admin` и `/management` недоступны без Basic auth (`401` проверено smoke-тестом).
- `/reserved/` и `/legacy` ведут на тот же backend, что `/` - по решению пользователя.
- `/management` не обходит защиту `/admin` - ссылка на `/admin` есть, но сам `/admin` защищен независимо на уровне nginx, а не через `/management`.

## Известная особенность nginx (на будущее)

`return 301 <path>;` в nginx всегда формирует **абсолютный** `Location`, собранный через
`$host` - а `$host` **не включает порт**. При локальном порте, отличном от 80/443, это
роняет порт из редиректа (клиент уходит на `http://localhost/...` вместо
`http://localhost:8080/...`). Для `/documentation`, `/admin` и `/reserved` это
обойдено явным `return 301 $scheme://$http_host/...;` (`$http_host` сохраняет порт).
