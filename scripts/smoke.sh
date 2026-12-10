#!/usr/bin/env bash
# Smoke test внешних маршрутов WebLab#4. Запуск: scripts/smoke.sh [base_url]
# По умолчанию base_url = http://localhost:8080 (HTTP_PORT из .env).
set -u

BASE_URL="${1:-http://localhost:8080}"
FAILED=0
PASSED=0

# Код ответа без следования редиректам. Доп. аргументы curl передаются как отдельные
# позиционные параметры (а не одной строкой), иначе кавычки внутри ломаются при expansion.
check() {
    local desc="$1" method="$2" path="$3" expected="$4"
    shift 4
    local code
    code=$(curl -s -o /dev/null -w "%{http_code}" -X "$method" "$@" "${BASE_URL}${path}")
    if [[ "$code" == "$expected" ]]; then
        echo "OK   [$code] $desc ($method $path)"
        PASSED=$((PASSED + 1))
    else
        echo "FAIL [$code, ожидался $expected] $desc ($method $path)"
        FAILED=$((FAILED + 1))
    fi
}

# Код ответа после следования редиректам (конечная страница).
check_followed() {
    local desc="$1" path="$2" expected="$3"
    local code
    code=$(curl -s -o /dev/null -w "%{http_code}" -L --max-redirs 5 "${BASE_URL}${path}")
    if [[ "$code" == "$expected" ]]; then
        echo "OK   [$code после редиректов] $desc (GET $path)"
        PASSED=$((PASSED + 1))
    else
        echo "FAIL [$code после редиректов, ожидался $expected] $desc (GET $path)"
        FAILED=$((FAILED + 1))
    fi
}

check_no_redirect_loop() {
    local desc="$1" path="$2"
    shift 2
    local code
    code=$(curl -s -o /dev/null -w "%{http_code}" -L --max-redirs 10 "$@" "${BASE_URL}${path}")
    if [[ "$code" != "000" ]]; then
        echo "OK   [$code] $desc - редирект-луп не обнаружен"
        PASSED=$((PASSED + 1))
    else
        echo "FAIL [000] $desc - похоже на редирект-луп (curl исчерпал --max-redirs)"
        FAILED=$((FAILED + 1))
    fi
}

echo "=== WebLab#4 smoke test, base URL: $BASE_URL ==="
echo

# --- Health / ready / status ---
check "liveness"                 GET "/health" 200
check "readiness"                GET "/ready"  200
check "человекочитаемый статус"  GET "/status" 200

# --- Root / reserved: статическая заглушка SPA (эскизы WebLab#1) ---
check "/ -> redirect на /static/"            GET "/" 302
check_followed "/ -> контент заглушки SPA"   "/" 200
check "/reserved/ -> та же заглушка SPA"     GET "/reserved/" 200
check "/static/img/logo_ts.png доступен"     GET "/static/img/logo_ts.png" 200

# --- Legacy: реальный, рабочий Web UI (решение пользователя) ---
check "/legacy -> redirect на реальный Web UI" GET "/legacy" 302
check_followed "/legacy -> контент реального Web UI" "/legacy" 200

# --- /reserved без завершающего слеша: redirect должен сохранять порт ---
# (регрессия: nginx возвращает абсолютный Location через $host, который не
# включает порт - без явного $http_host редирект уводил на localhost без :8080).
check "/reserved без / - redirect"  GET "/reserved" 301
check_followed "/reserved без / - контент" "/reserved" 200

# --- Documentation (301 на /documentation/, затем статика) ---
check "документация - redirect"         GET "/documentation" 301
check_followed "документация - контент" "/documentation" 200

# --- API (сохранение пути и query, не перехватывается статикой/SPA) ---
check "API - несуществующий путь дает 404" GET "/api/v1/does-not-exist" 404
check "API - auth/token без email -> 400"  POST "/api/v1/auth/token" 400 -H "Content-Type: application/json" -d "{}"

# --- Swagger (относительный redirect на index.html, затем страница) ---
check "Swagger UI - redirect"  GET "/api/v1/docs/" 301
check_followed "Swagger UI - контент" "/api/v1/docs/" 200
check "Swagger - openapi.yaml" GET "/api-docs/openapi.yaml" 200

# --- Admin / management: без авторизации должны быть запрещены ---
check "/admin без Basic auth -> 401"      GET "/admin/"   401
check "/management без Basic auth -> 401" GET "/management" 401

# --- Admin / management: с корректной Basic auth proxy пропускает дальше ---
# (302 на /admin/login - это уже собственный логин pgAdmin, не блокировка nginx)
check "/admin с Basic auth -> пропущен в pgAdmin" GET "/admin/" 302 -u admin:admin123
check "/management с Basic auth -> доступен"      GET "/management" 200 -u admin:admin123

# --- Отсутствие редирект-лупов на ключевых путях ---
check_no_redirect_loop "/"              "/"
check_no_redirect_loop "/legacy"        "/legacy"
check_no_redirect_loop "/reserved/"     "/reserved/"
check_no_redirect_loop "/documentation" "/documentation"
check_no_redirect_loop "/api/v1/docs/"  "/api/v1/docs/"
check_no_redirect_loop "/admin/ (с auth)" "/admin/" -u admin:admin123

# --- Сквозной сценарий API через прокси: регистрация -> токен -> авторизованный запрос ---
# Только curl + встроенные возможности bash (без date/sed/grep) - на некоторых
# машинах прямой вызов git-bash.exe без "-l" не подхватывает PATH к Git\usr\bin,
# и внешние coreutils-утилиты оказываются недоступны, хотя curl есть в самой Windows.
EMAIL="smoke-${RANDOM}${RANDOM}@example.com"
register_code=$(curl -s -o /dev/null -w "%{http_code}" -X POST "${BASE_URL}/api/v1/users" \
    -H "Content-Type: application/json" -d "{\"name\":\"Smoke Test\",\"email\":\"${EMAIL}\"}")
if [[ "$register_code" == "201" ]]; then
    echo "OK   [201] сквозной сценарий - регистрация"
    PASSED=$((PASSED + 1))
    token_resp=$(curl -s -X POST "${BASE_URL}/api/v1/auth/token" -H "Content-Type: application/json" \
        -d "{\"email\":\"${EMAIL}\"}")
    token=""
    if [[ "$token_resp" =~ \"accessToken\":\"([^\"]+)\" ]]; then
        token="${BASH_REMATCH[1]}"
    fi
    trips_code=$(curl -s -o /dev/null -w "%{http_code}" "${BASE_URL}/api/v1/trips" \
        -H "Authorization: Bearer ${token}")
    if [[ "$trips_code" == "200" ]]; then
        echo "OK   [200] сквозной сценарий - авторизованный запрос (JWT, query-параметры пагинации)"
        PASSED=$((PASSED + 1))
    else
        echo "FAIL [$trips_code, ожидался 200] сквозной сценарий - авторизованный запрос"
        FAILED=$((FAILED + 1))
    fi

    # Сохранение query-строки через префикс /api/v1 - nginx не должен ее терять/менять.
    trips_paged=$(curl -s "${BASE_URL}/api/v1/trips?page=2&pageSize=5" -H "Authorization: Bearer ${token}")
    if [[ "$trips_paged" == *'"page":2'* && "$trips_paged" == *'"pageSize":5'* ]]; then
        echo "OK   [page=2&pageSize=5 сохранены] сохранение query-строки через /api/v1"
        PASSED=$((PASSED + 1))
    else
        echo "FAIL [$trips_paged] query-строка не дошла до backend без изменений"
        FAILED=$((FAILED + 1))
    fi
else
    echo "FAIL [$register_code, ожидался 201] сквозной сценарий - регистрация"
    FAILED=$((FAILED + 1))
fi

echo
echo "=== Итог: $PASSED OK, $FAILED FAIL ==="
[[ $FAILED -eq 0 ]]
