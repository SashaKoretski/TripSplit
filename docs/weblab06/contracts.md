# Контракты и последовательность

Публичные маршруты, DTO и JWT из src/openapi/openapi.yaml сохранены за Gateway. Дополнительный необязательный заголовок Idempotency-Key поддерживается на POST /api/v1/trips/{tripId}/expenses, в том числе через зеркало. Без него повтор клиентом считается новой операцией. Сквозной идентификатор в ответе X-Correlation-ID совпадает с W3C trace ID. Маршруты ниже доступны по внутренней сети через edge:8081 с X-Internal-Key. Типы, маршруты и обработчики находятся в src/TripSplit.WebUI/Services.

| Кто и куда | REST и данные | Частота и размер |
|---|---|---|
| Gateway, Trips → Users | GET /users/{id}, GET /users/email или /users/google с value, POST /users/ с Name, Email, GoogleId | Профиль или Match, один на проверку. Регистрация без автоматического повтора |
| Gateway, Expenses → Trips | GET /trips/{id}, GET /trips/?userId, POST /trips/ с Name, Currency, OrganizerId, POST /trips/{id}/participants с UserId, POST /trips/{id}/finish | На проверку одна поездка со списком участников. Размер O(участники). Создание и добавление участника синхронно проверяют Users |
| Gateway → Expenses | GET /expenses/{id}, GET /expenses/?tripId, POST /expenses/ с Creation, PUT и DELETE /expenses/{id}, PUT /expenses/{id}/receipt/{receiptId}, DELETE /expenses/{id}/receipt | DTO Item, потребители и суммы. Список O(расходы + потребители), пагинация пока в Gateway |
| Gateway → Expenses | GET /expenses/settlement/{id} возвращает TripStatistics. Expenses сам читает Trips | Один запрос расчета, ответ с балансами и переводами. Повторная проверка поездки на границе сервиса возвращает часть затрат WebLab 5 |
| Gateway → Expenses | POST /expenses/receipts/, GET по tripId, GET/DELETE по id, GET/PUT/DELETE по /{id}/image, GET по /{id}/url | Один чек или список. Для каждого чека возможен отдельный запрос метаданных. Файл до 10 МиБ, base64 в JSON увеличивает объем примерно на треть |

Read-after-write внутри изменяющего запроса обеспечивается X-Primary для вложенных GET. Для последующих запросов браузера есть короткая привязка из WebLab 5. Вне этого окна возможна задержка. На каждом сервисе свой пул чтения с весами 2/1/1. Внутренние запросы на изменение направляются к одному writer. Статусы 400/404/409/422 преобразуются в доменные ошибки или контролируемый отказ. Внешние клиенты сохраняют обычную модель HTTP.

Все взаимодействия требуют ответа в рамках текущего действия. REST выбран вместо gRPC ради совместимости типов и простоты диагностики. Подписок и задач отложенной доставки нет. Для GET до 3 попыток при 502, 503, 504, транспортной ошибке или истечении времени. Паузы 100 и 200 мс. Тайм-аут одной попытки 2 с, для путей с окончанием /image 15 с. Клиент может прервать ожидание. Граница обычного GET без учета накладных расходов 6,3 с. При исчерпании возвращается 503 или 504. Внешний вызов может истечь раньше вложенного. Для изменяющих команд только одна попытка. Повтор создания контролирует клиент.

~~~mermaid
sequenceDiagram
  actor C as Клиент
  participant G as HAProxy + Gateway
  participant T as Trips
  participant U as Users
  participant E as Expenses
  participant P as PostgreSQL primary
  participant R as Standby
  C->>G: POST расход, JWT, Idempotency-Key
  G->>T: GET поездка
  T->>P: Поездка и участники
  T-->>G: Trip
  G->>G: Проверка членства
  loop До 3 GET по 2 с при временной ошибке
    G->>U: GET профиль, паузы 100/200 мс
  end
  alt Users недоступен
    G-->>C: 503 или 504, записи нет
  else Профиль получен
    G->>E: POST /expenses/ с ключом
    E->>P: INSERT operations ON CONFLICT
    alt Новый ключ
      E->>T: GET актуальная поездка
      T->>P: Проверка на primary
      T-->>E: Состав и статус
      E->>P: Расход, потребители, результат, COMMIT
      P-->>R: WAL асинхронно
    else Повтор
      E->>P: Проверка fingerprint и чтение результата
    end
    E-->>G: Item или 409 при несовпадении
    G-->>C: 201 либо 409
  end
  C->>G: GET расчет после репликации
  G->>T: GET состав
  G->>E: GET settlement
  E->>T: GET поездка
  E->>R: Расходы при выборе reader
  E-->>G: TripStatistics
  G-->>C: 200
~~~

Хеш ключа ограничен пользователем и поездкой. Уникальный ключ operations сериализует конкурирующие создания. Транзакция ReadCommitted охватывает запись ключа, расхода, потребителей и JSON результата в одной БД. Npgsql последовательно использует подключение в TransactionScope. Исключение откатывает всю операцию. Таблица не очищается автоматически. Для реального развертывания нужен период хранения. Смена порядка потребителей также меняет fingerprint.
