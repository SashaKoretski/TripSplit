# WebLab 5. Защита TripSplit

Запуск из корня репозитория в PowerShell с Docker Desktop (Linux containers), Compose v2 и Python 3. Достаточно одного стенда на порту 8080.

~~~powershell
./scripts/start.ps1
docker compose ps
python scripts/verify.py
~~~

Скрипт сохраняет сгенерированное значение LAB_PASSWORD только в игнорируемом .env. Сохранить файл между запусками, роли БД создаются при первом запуске тома. Начальные данные из load-tests/seed.sql включают поездку Benchmark, двух участников и 300 расходов по 100. Вход по email load@example.test. Не использовать реальные данные. Скрипты опытов рассчитаны на стандартные имя БД, порт и пользователя из Compose. Остановка без удаления данных через docker compose down.

## Демонстрация

1. Открыть http://localhost:8080/ и http://localhost:8080/mirror/ в разных профилях браузера. Войти, выбрать Benchmark. Проверить расходы и расчет. На зеркале проверить префикс в форме и ссылках. Для записи создать отдельную поездку, чтобы не изменять контрольную выборку.
2. В PowerShell выполнить команды ниже. В первом выводе на спокойном стенде ожидаются 20/10/10, во втором видны две строки streaming. При одновременной нагрузке посторонние запросы тоже занимают места в общей очереди.
3. Показать заголовки статики и API, запрет прямой записи на читающем экземпляре. В scripts/verify.py есть проверка с действующим токеном и сверка суммы после отклоненного PATCH.
4. Открыть [Grafana](http://localhost:8080/monitoring/d/tripsplit/tripsplit) под admin, пароль из LAB_PASSWORD. В Explore выбрать Loki и запрос '{app="tripsplit"}'. Сравнить с метриками в Prometheus по up и rate(ts_requests_total[1m]). В счетчики входят служебные проверки, распределение API доказывает k6.
5. Запустить python scripts/verify.py --failure без параллельной нагрузки. Скрипт по очереди останавливает webui1 и webui, возвращает каждый в finally. Для истории переключений выполнить docker compose logs edge | Select-String 'DOWN|UP'. Сверить с [отчетом](load-test-report.md).

~~~powershell
1..40 | ForEach-Object { (Invoke-WebRequest http://localhost:8080/health).Headers['X-Instance'][0] } | Group-Object
docker compose exec -T postgres psql -U postgres -d tripsplit_db -c "select state,sync_state,pg_wal_lsn_diff(pg_current_wal_lsn(),replay_lsn) as bytes from pg_stat_replication"
docker compose exec -T replica1 psql -U postgres -d tripsplit_db -c "select pg_is_in_recovery(); update expenses set value=999 where false;"
docker compose exec -T postgres psql -U postgres -d tripsplit_db -c "set role reader; update expenses set value=999 where false;"
curl.exe -sD - -o NUL -H "Accept-Encoding: gzip" http://localhost:8080/site.css
curl.exe -sD - -o NUL http://localhost:8080/api/v1/trips
~~~

Два UPDATE без изменения строк намеренно возвращают ошибки. На standby запрещена сама транзакция записи, на primary доступ ограничен через GRANT.

## Архитектура и вопросы

~~~mermaid
flowchart LR
  Client --> HAProxy
  HAProxy -->|служебные маршруты| Nginx
  Nginx --> pgAdmin
  HAProxy -->|monitoring| Grafana
  HAProxy -->|основной| A[webui, webui1, webui2]
  HAProxy -->|mirror| B[mirror, mirror1, mirror2]
  A & B -->|writer| P[(PostgreSQL)]
  A & B -->|reader| R1[(Replica 1)] & R2[(Replica 2)]
  P -->|WAL| R1 & R2
  A & B --> MinIO
  A & B --> Loki
  Prometheus --> A & B
  Grafana --> Prometheus & Loki
~~~

**Почему два прокси?** HAProxy обеспечивает взвешенный round-robin, замену Server и активные пробы. Nginx сохраняет Basic Auth, документацию и старые пути WebLab 4. Приложения слушают 9090 в разных сетевых пространствах. Для локальной диагностики выделены порты 9101-9103 и 9104-9106, первый в каждой тройке пишет. Не публиковать их наружу.

**Как исключается отказавший узел?** Каждые 3 с HAProxy проверяет /health и /ready с проверкой БД и MinIO. Два неуспеха исключают узел, два успеха возвращают. В окне обнаружения возможна ошибка. В группе записи ровно один адрес. Автоматического повышения PostgreSQL standby нет.

**Всегда ли 2:1:1?** Для GET/HEAD без привязки на здоровом пуле. Контроллеры изменения данных используют POST/PUT/PATCH/DELETE. После успешной записи cookie ts_recent на 2 с направляет клиента к writer. Это снижает риск устаревшего чтения, но не гарантирует свежесть при долгом отставании или без cookie. Асинхронная репликация допускает потерю последних транзакций при потере самого primary. Отказ приложения и потеря БД различаются.

**Как работает MVC?** UsePathBase обрабатывает /mirror. Общий том ключей Data Protection и файлов сессий нужен всем процессам на этом Docker-хосте. Первый webui стартует раньше остальных. Ключи на диске не шифруются, том предназначен для локальной лабораторной. Файлы просроченных сессий удаляются при обращении. Это не распределенное хранилище для нескольких хостов.

**Что кешируется?** Только успешные ответы site.css и logo_ts.png без Set-Cookie на час. Остальное получает no-store. gzip согласуется по Accept-Encoding. Метрики читаются Prometheus внутри сети раз в 5 с. Логи отправляются батчами через ограниченную очередь без Docker socket. Потери при недоступности Loki видны в ts_lost_logs_total.

## Серверный кеш HAProxy

В infra/edge.cfg секция cache assets выделяет до 16 МиБ оперативной памяти, до 2 МиБ на объект, срок до 3600 с. http-request cache-use ищет ответ до маршрутизации. http-response cache-store сохраняет успешные ответы GET для site.css и img/logo_ts.png на обоих входах. Проверяются MIME-тип и отсутствие Set-Cookie. Запросы с Authorization, Range, no-store или no-cache обходят кеш прокси. После перезапуска edge кеш пуст. При изменении файлов используйте версию в URL.

~~~powershell
$url = "http://localhost:8080/site.css?demo=$([guid]::NewGuid())"
1..2 | ForEach-Object { curl.exe -sD - -o NUL $url | Select-String 'X-Cache|Age:|X-Instance' }
curl.exe -sD - -o NUL http://localhost:8080/ready
~~~

curl не использует браузерный кеш. Для нового URL первый ответ имеет X-Cache MISS и X-Instance. При повторе HAProxy возвращает HIT и Age без обращения к приложению. Заголовок HIT основан на res.cache_hit. Для API, служебных и персональных страниц ожидается BYPASS и Cache-Control no-store. Проверка python scripts/verify.py дополнительно сравнивает содержимое файлов при MISS и HIT на обоих входах.
