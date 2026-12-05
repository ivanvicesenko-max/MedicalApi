# Как показать домашнее задание на паре

Всё делается в браузере через GitHub Codespaces: на ноутбуке ничего ставить не нужно. Нужны только вход в свой GitHub и телефон с Google Authenticator или Microsoft Authenticator.

Пароль для всех учебных учётных записей ниже: `Zelenyi-Chai-2026`. Токены удобно складывать в Блокнот: их будет пять.

Номера пациентов, справок и учётных записей ниже (1, 2) верны для пустой базы. Если в базе уже были данные, берите `id` из ответов сервера.

## 0. Запуск (за 10 минут до пары)

1. Открыть https://github.com/ivanvicesenko-max/MedicalApi, войти в GitHub.
2. Зелёная кнопка **Code** → вкладка **Codespaces** → **Create codespace on main**.
   Если Codespace уже был создан раньше, открыть его и в терминале выполнить:
   ```bash
   git pull
   dotnet ef database update
   dotnet run --launch-profile http
   ```
3. Первый запуск 3–5 минут: ставится .NET, поднимается PostgreSQL, применяются миграции, заполняется каталог справок, запускается сервер.
4. Внизу вкладка **Ports** → порт 5036 → значок глобуса. Откроется адрес вида `https://...-5036.app.github.dev`, он сам перейдёт в Swagger (`/swagger`).

Как пользоваться токеном в Swagger: `POST /api/auth/login` → скопировать токен из ответа (без кавычек) → кнопка **Authorize** справа вверху → вставить **без слова Bearer** → Authorize → Close. Сменить пользователя: Authorize → **Logout** → вставить другой токен.

## 1. Учётные записи и роли

1. Без токена `GET /api/patients` → **401**. Без входа закрыто всё.
2. `POST /api/auth/register` пять раз, меняя логин: `glavvrach`, `registrator`, `doctor`, `chief2`, `test`:
   ```json
   { "login": "glavvrach", "password": "Zelenyi-Chai-2026" }
   ```
   Показать правила: пароль `1` → 400 с объяснением; логин `Glavvrach` второй раз → 400 «логин занят» (регистр не важен).
3. Показать, что роль из запроса не берётся: регистрация `{ "login": "hacker", "password": "Zelenyi-Chai-2026", "role": "ChiefDoctor" }` → в базе роль Patient.
4. Первого главврача назначаем в базе. Внизу вкладка **Terminal** (`Ctrl+C`, если там работает сервер, открыть второй терминал через **+**):
   ```bash
   PGPASSWORD=postgres psql -h localhost -U postgres -d medical -c "UPDATE \"Accounts\" SET \"Role\" = 'ChiefDoctor' WHERE \"Login\" = 'glavvrach';"
   PGPASSWORD=postgres psql -h localhost -U postgres -d medical -c 'SELECT "Id", "Login", "Role", "PasswordHash" FROM "Accounts";'
   ```
   Второй запрос показывает: в базе хеши, а не пароли.
5. Войти `glavvrach`, Authorize. `GET /api/accounts` → список с id. `PUT /api/accounts/{id}/role` для остальных:
   ```json
   { "role": "Registrator" }
   ```
   `registrator` → Registrator, `doctor` → Doctor, `chief2` → ChiefDoctor.
   Показать: роль `chiefDoctor` → 400; главврач меняет роль сам себе → 400 (так в клинике всегда есть главврач).
6. Токен на https://jwt.io: видны `sub`, `role`, `ver`. Поменять там `role` на `ChiefDoctor`, отправить → **401**, в заголовках ответа `www-authenticate: ... invalid_token`.

## 2. Регистрация пациента и почему одного ИИН мало

1. Под `registrator` `POST /api/patients` два раза:
   ```json
   { "name": "Асанов Айбек", "birthDate": "1995-03-10", "iin": "950310300111", "phone": "+77011234567" }
   ```
   ```json
   { "name": "Токтогулова Нургуль", "birthDate": "1996-04-10", "iin": "960410400222", "phone": "+77017654321" }
   ```
2. Попытка злоумышленника: Logout, `POST /api/auth/register` с чужим ИИН без кода:
   ```json
   { "login": "aibek", "password": "Zelenyi-Chai-2026", "iin": "950310300111" }
   ```
   → **400**. ИИН есть в паспорте и справках, его знают родственники и работодатель, поэтому одного ИИН мало.
3. Под `registrator`: `POST /api/patients/1/registration-code` → код. Регистратор выдаёт его лично, проверив удостоверение.
4. Тот же запрос с кодом → **200**:
   ```json
   { "login": "aibek", "password": "Zelenyi-Chai-2026", "iin": "950310300111", "registrationCode": "КОД" }
   ```
   Повторная регистрация на этот ИИН → 400. ИИН без карточки (`000000000000`) → 400.
5. Так же зарегистрировать Нургуль (`/api/patients/2/registration-code`, логин `nurgul`).
6. Войти `aibek`, на jwt.io в токене виден `patientId`.

От чего спасает и от чего нет: [auth-homework.md](auth-homework.md), раздел 2.

## 3. Таблица ролей: где 200, где 403

Под `doctor` или `registrator` выписать справки обоим пациентам: `POST /api/spravki` с `{ "patientId": 1, "spravkaTypeId": 1 }` и `{ "patientId": 2, "spravkaTypeId": 1 }`.

Пройтись по [roles.md](../roles.md), например:

| Кто | Запрос | Ответ |
| --- | --- | --- |
| aibek | `GET /api/patients` | 403 |
| registrator | `GET /api/patients` | 200 |
| registrator | `GET /api/stats` | 403 |
| doctor | `DELETE /api/spravki/1` | 403 |
| doctor | `POST /api/patients` | 403 |
| glavvrach | `GET /api/stats` | 200 |
| aibek | `GET /api/spravkatypes` | 200 |
| aibek | `POST /api/spravkatypes` | 403 |

## 4. Чужие данные под пациентом: везде 403

Войти `aibek` (карточка 1). Чужое (карточка 2) → **403**:

- `GET /api/patients/2`
- `GET /api/patients/2/spravki`
- `GET /api/patients/2/appointments`
- `GET /api/spravki/2`
- `GET /api/spravki?patientId=2`
- `GET /api/appointments?patientId=2`

Своё → 200: `GET /api/patients/1/spravki`, `GET /api/me`, `GET /api/me/spravki`. `GET /api/spravki` без фильтра показывает только свои справки.

## 5. Блокировка после неверных паролей

`POST /api/auth/login` для `nurgul` с неверным паролем 5 раз → 401. Шестой раз с **верным** паролем → 401 «Слишком много неудачных попыток. Попробуйте через 15 мин.»

## 6. 2FA на своём телефоне

1. Войти `aibek`, Authorize.
2. `POST /api/auth/2fa/setup` с `{ "password": "Zelenyi-Chai-2026" }` → секрет. 2FA ещё **не** включена.
3. `GET /api/auth/2fa/qr` → Swagger показывает QR-код. Сканировать в Google Authenticator: «+» → «Сканировать QR-код».
4. Показать подтверждение: `POST /api/auth/2fa/confirm` с `{ "code": "000000" }` → 400, 2FA не включилась. С кодом из телефона → 200 и 10 резервных кодов.
5. Logout. Вход:
   - без кода `{ "login": "aibek", "password": "Zelenyi-Chai-2026" }` → **401** «Введите код»;
   - с неверным кодом `"code": "123456"` → **401**;
   - с кодом из телефона → **200**;
   - тот же код второй раз → 401 (код одноразовый);
   - резервный код вместо кода из телефона → 200.

## 7. Своё улучшение: увольнение сотрудника

1. Войти `doctor`, сохранить токен, `GET /api/patients` → 200.
2. Под `glavvrach`: `PUT /api/accounts/{id doctor}/blocked`, тело `true`.
3. Старый токен врача → `GET /api/patients` → **401** сразу, а не через час. Вход `doctor` → 401 «Учётная запись заблокирована».

Ещё: QR-код рисует сам сервер, резервные коды хранятся хешами, смена пароля `POST /api/auth/password` (старые токены перестают работать).

## 8. Баги

Объяснения в [auth-homework.md](auth-homework.md), раздел 8. Коротко:

1. **Блокировка не работает**: нет `SaveChangesAsync()`, счётчик не попадает в базу.
2. **Свои справки закрыты, чужие открыты**: сравнивали `sub` (номер учётной записи) с номером карточки. Нужно `patientId`. У первых пациентов номера совпадали случайно.
3. **Вход без кода**: `&& request.Code != null` пропускает проверку, если поле `code` не прислать. Если 2FA включена, код обязателен.

## Если что-то пошло не так

- Swagger пишет 401 с токеном: токен вставлен со словом Bearer, или истёк час, или у учётной записи сменилась роль (войдите заново).
- `relation "Accounts" does not exist`: в терминале `dotnet ef database update`.
- Код из телефона не подходит: часы на телефоне должны идти точно (автоматическое время в настройках).
- Сервер не запущен: в терминале `dotnet run --launch-profile http`.
