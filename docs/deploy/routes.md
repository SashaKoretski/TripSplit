# Карта внешних маршрутов (WebLab#4)

Единая точка входа - nginx на хосте, порт из `HTTP_PORT` (по умолчанию `8080`).

| External path | Target | Internal path | Access | Cache | Notes |
|---|---|---|---|---|---|
| `/api/v1/...` | backend `webui` | `/api/v1/...` без изменений | публичный, JWT на уровне эндпоинтов | no-cache | путь и query сохраняются как есть |
| `/api/v1/docs` | backend `webui`, Swagger UI | `/swagger` + passthrough `/api-docs/openapi.yaml` | публичный | no-cache | `SwaggerEndpoint` в коде задан абсолютным путем - отдельный proxy-location обязателен |
| `/legacy` | backend `webui`, реальный MVC Web UI | `/` | как у `/legacy` (cookie-сессия) | no-cache (html) | решение пользователя: это настоящий рабочий Web UI, не статика |
| `/documentation` | статический HTML, рендер README.md | статический файл, отдает nginx | публичный | кэшируемо | генерируется при сборке образа nginx (Python + `markdown`) |
| `/` | статический HTML-заглушка (будущий SPA) | redirect на `/static/` | публичный | кэшируемо | эскизы из WebLab#1 (`docs/Web_Interface/*.png`) + логотип; реальный Web UI остался на `/legacy` |
| `/reserved/` | та же статическая заглушка, что `/` | `/static/` напрямую (без redirect) | публичный | кэшируемо | по заданию ведет на ту же страницу, что `/` |
| `/static/` | статические файлы заглушки (`index.html`, `img/`) | - | публичный | кэшируемо | вспомогательный путь для `/` и `/reserved/`, не из обязательного списка задания |
| `/admin` | `pgadmin` | внутренний порт 80, без host-порта | Basic auth в nginx (`admin` / см. `.env`) | no-cache | не публикуется без Basic auth |
| `/status` | backend `webui`, `GET /status` | `/status` | публичный | no-cache | человекочитаемый статус + uptime |
| `/health` | backend `webui`, `GET /health` | `/health` | публичный | no-cache | liveness - процесс жив, зависимости не проверяются |
| `/ready` | backend `webui`, `GET /ready` | `/ready` | публичный | no-cache | readiness - Postgres (открытие соединения) + MinIO (`HeadBucket`) |
| `/management` | backend `webui`, `GET /management` | `/management` | Basic auth в nginx | no-cache | навигация по служебным URL |

## Проверенные пересечения

- `/api/v1/docs` и `/api-docs/openapi.yaml` обрабатываются отдельными `location` **до** общего `/api/v1/` - не перехватываются проксированием API.
- SPA-fallback отсутствует (это не SPA) - перехвата `/api` общим fallback-роутом нет.
- `/admin` и `/management` недоступны без Basic auth (`401` проверено smoke-тестом).
- `/reserved/` отдает тот же контент, что `/` (статическая заглушка) - по заданию.
- Внутренняя навигация реального Web UI (`/legacy` -> `/Account/Login`, `/Trips` и т.п.
  без префикса `/legacy`) обслуживается отдельным fallback `location /` (ниже
  `location = /` по тексту файла, но это не важно - `=` всегда приоритетнее для
  точного `/`) - без него редиректы Web UI после `/legacy` вели в 404.
- `/management` не обходит защиту `/admin` - ссылка на `/admin` есть, но сам `/admin` защищен независимо на уровне nginx, а не через `/management`.

## Известная особенность nginx (на будущее)

`return 301 <path>;` в nginx всегда формирует **абсолютный** `Location`, собранный через
`$host` - а `$host` **не включает порт**. При локальном порте, отличном от 80/443, это
роняет порт из редиректа (клиент уходит на `http://localhost/...` вместо
`http://localhost:8080/...`). Для `/documentation`, `/admin`, `/reserved` и `/` это
обойдено явным `return 301/302 $scheme://$http_host/...;` (`$http_host` сохраняет порт).

**Вторая находка**: `location = / { root ...; }` (или `alias`) совместно с отдельным
`location / { proxy_pass ...; }` (нужен как fallback для внутренней навигации
реального Web UI) у nginx 1.27 отдает `404` вместо файла - воспроизведено
стабильно, независимо от пересборки образа и пересоздания контейнера. Обходится
через `return 302 $scheme://$http_host/static/;` в `location = /` вместо прямой
раздачи файла - сам файл раздается отдельным, независимым `location /static/`
(префиксная локация, без `=` - там `alias` работает корректно).
