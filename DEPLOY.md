# Деплой Studify

Пошаговый порядок установки, обновления приложения и базы данных. Для Linux без Docker есть установщик `scripts/install.sh` (systemd + локальный PostgreSQL или внешняя БД): он включает автоматические миграции при старте (`Database__ApplyMigrationsOnStartup=true`). В Docker Compose миграции тоже применяются автоматически при старте контейнера. При ручной установке (systemd/supervisor без скрипта) миграции по-прежнему накатываются вручную. В любом случае перед обновлением сделайте резервную копию базы и файлов.

## 1. Подготовка

- Остановите приложение (systemd/supervisor) или выполните обновление контейнера после резервной копии, чтобы не было записи в БД во время миграции. Установщик `scripts/install.sh` останавливает службу сам.
- Проверьте строку подключения: `ConnectionStrings__DefaultConnection` или user secrets (`dotnet user-secrets list --project Studify`). Пароль БД в репозитории не хранится. При установке через `install.sh` строка подключения и остальные переменные лежат в `/etc/studify/studify.env` (права `0640`, владелец `root:studify`).
- Убедитесь, что на сервере доступны `dotnet` (SDK для миграций или заранее собранный `dotnet ef`), `pg_dump`/`psql` и достаточно места на диске. Для миниатюр изображений шагов желательно установить ImageMagick (`magick`/`convert`); без него приложение работает, но отдаёт оригиналы изображений. Установщик пытается поставить ImageMagick пакетом дистрибутива.
- Загруженные файлы лежат вне БД: в ручной установке — в `App_Data` рядом с приложением, в Docker — в томе `studify-data` (`/app/App_Data`), при установке `install.sh` — в `/var/lib/studify` (`STUDIFY_DATA_DIR`). Там же хранятся ключи Data Protection (`keys/`) и кэш миниатюр (`thumbnails/`). Эти файлы стоит сохранять перед крупными обновлениями или импортом в режиме замены: при потере `keys/` пользователи просто заново войдут в систему, но антифоржери-формы и сессии станут недействительны.

## 2. Установка на Linux без Docker (systemd)

Требуется Linux с systemd (x86_64 или aarch64), root/sudo, `curl`, `tar`, `gzip` и пакетный менеджер (`apt`, `dnf`/`yum`, `pacman` или `zypper`) для автоматической установки PostgreSQL и ImageMagick.

```bash
curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash
```

Для форка используйте свой URL к `scripts/install.sh` и параметр `--repo OWNER/REPO`. Что делает установщик:

1. скачивает `studify-linux-<arch>.tar.gz` последнего релиза с GitHub (если стабильных релизов ещё нет — последнего pre-release) и проверяет SHA-256 по файлу `.sha256` (релизы собирает `.github/workflows/release.yml` по тегам `v*`);
2. устанавливает PostgreSQL пакетом дистрибутива, включает службу, создаёт роль `studify` со случайным паролем и базу `studify`; существующую конфигурацию и базу повторный запуск не пересоздаёт;
3. по возможности устанавливает ImageMagick;
4. создаёт системного пользователя `studify`, раскладывает приложение в `/opt/studify`, данные — в `/var/lib/studify`, конфигурацию — в `/etc/studify/studify.env`;
5. создаёт `studify.service` (`Restart=always`, `NoNewPrivileges=true`, для локальной БД — зависимость от `postgresql.service`), включает автозапуск после перезагрузки, запускает службу и ждёт `200` от `http://127.0.0.1:<port>/health` (до 60 секунд). Приложение применяет миграции при старте.

Внешняя база данных (PostgreSQL на другом сервере или управляемый сервис):

```bash
curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash -s -- \
  --db-mode external \
  --connection-string "Host=db.example.ru;Port=5432;Database=studify;Username=studify;Password=секрет"
```

Вместо строки подключения можно указать `--db-host`, `--db-port`, `--db-name`, `--db-user` и пароль через `--db-password` или переменную `STUDIFY_DB_PASSWORD`. Пользователю БД нужно право создавать таблицы в схеме `public` (миграции применяет само приложение). Studify работает только с PostgreSQL (встроенного SQLite, как у Gitea, нет), поэтому установщик либо поднимает локальный сервер, либо подключается к внешнему.

Параметры: `--version v1.2.3` (или `latest`), `--port`, `--install-dir`, `--data-dir`, `--config-dir`, `--user`, `--tarball PATH|URL`, `--repo OWNER/REPO`; переменные `STUDIFY_REPO`, `STUDIFY_TARBALL`, `STUDIFY_CONNECTION_STRING`, `STUDIFY_DB_PASSWORD`, `STUDIFY_SHA256`; справка — `bash scripts/install.sh --help`.

Служба и журнал:

```bash
sudo systemctl status studify
sudo journalctl -u studify -f
sudo systemctl restart studify
```

Конфигурация читается из `/etc/studify/studify.env`: `ASPNETCORE_URLS=http://0.0.0.0:8080`, `ConnectionStrings__DefaultConnection`, `Database__ApplyMigrationsOnStartup=true`, `HttpsRedirection__Enabled=false`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, `STUDIFY_DATA_DIR=/var/lib/studify`. После правки файла перезапустите службу: `sudo systemctl restart studify`. Приложение слушает HTTP; для локальной сети этого достаточно. Если сервер доступен из интернета или нужен HTTPS, поставьте перед приложением reverse proxy (Caddy, Nginx, Traefik) и передавайте `X-Forwarded-Proto`/`X-Forwarded-For`.

### Локальная сеть: практические рекомендации

- Приложение по умолчанию слушает `0.0.0.0:8080`. Открывайте пользователям адрес `http://<IP-сервера>:8080`; при необходимости ограничьте порт правилом firewall только для подсети учебного заведения (например, `ufw allow from 192.168.0.0/16 to any port 8080 proto tcp`).
- Для больших видео и вложений следите за свободным местом в `/var/lib/studify` и `/var/backups/studify`. Лимиты загрузок меняются в `/settings`; приложение принимает тела запросов до 4200 МБ, поэтому reverse proxy (если он есть) должен иметь не меньший лимит (`client_max_body_size 4200m` в Nginx, `request_body` в Caddy задаётся по умолчанию достаточно большим).
- Порт 8080 по HTTP подходит для доверенной локальной сети. Если нужен HTTPS внутри сети, self-signed сертификат можно выпустить, например, через `mkcert`/корпоративный CA и тот же reverse proxy; без прокси приложение по `http://` работает как есть.

Обновление — повторный запуск той же команды (без параметров или с теми же `--port`/`--data-dir`/`--user`):

```bash
curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash
# конкретная версия:
curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash -s -- --version v1.2.3
```

Существующие `/etc/studify/studify.env` (БД, пароль, порт) и `/var/lib/studify` сохраняются, обновляются файлы в `/opt/studify` и `studify.service`. Если новая версия не ответила на `/health`, установщик возвращает предыдущую версию из `/opt/studify.old` и запускает её. Явно указанные `--port`, `--data-dir` или `--user`, отличающиеся от сохранённых, установщик отклонит с подсказкой изменить env-файл вручную. Смену БД делают удалением `studify.env` и повторной установкой (данные в `/var/lib/studify` не удаляются) или правкой `ConnectionStrings__DefaultConnection` с перезапуском.

Удаление (сначала сделайте резервную копию):

```bash
sudo systemctl disable --now studify
sudo rm /etc/systemd/system/studify.service
sudo systemctl daemon-reload
sudo rm -rf /opt/studify /var/lib/studify /etc/studify
# локальная БД, если больше не нужна:
sudo -u postgres dropdb studify
sudo -u postgres dropuser studify
```

## 3. Резервное копирование и восстановление

Перед любой миграцией и обновлением сделайте резервную копию: в ней должны быть и база, и каталог данных (загрузки, ключи Data Protection, миниатюры).

### Linux: готовые скрипты `scripts/backup.sh` и `scripts/restore.sh`

Для установки через `scripts/install.sh` скрипты читают `/etc/studify/studify.env` сами:

```bash
# одна резервная копия (БД + /var/lib/studify) в /var/backups/studify
sudo ./scripts/backup.sh
# хранить 14 последних копий в своём каталоге:
sudo ./scripts/backup.sh --output /mnt/backups/studify --keep 14
```

Копия — каталог `studify-backup-YYYYMMDD-HHMMSS` с `database.dump` (`pg_dump -Fc`), `data.tar.gz`, `manifest.txt` и `SHA256SUMS`. Файлы доступны только root. Для внешней БД или другой установки укажите `--env-file PATH` либо переменные `ConnectionStrings__DefaultConnection`/`STUDIFY_DATA_DIR`.

Восстановление (служба останавливается, текущая БД и каталог данных предварительно сохраняются рядом, затем запускается служба и проверяется `/health`):

```bash
sudo ./scripts/restore.sh --from /var/backups/studify/studify-backup-20260101-030000
# без вопросов (cron/автоматизация):
sudo ./scripts/restore.sh --from <каталог> --yes
# только БД, без каталога данных:
sudo ./scripts/restore.sh --from <каталог> --db-only --yes
```

Скрипты требуют `bash`, `pg_dump`/`pg_restore` (пакет `postgresql-client`), `tar`, `gzip`, `sha256sum`. Для регулярного резервного копирования добавьте cron от root, например ежедневно в 03:00:

```cron
0 3 * * * /opt/studify-backup.sh >> /var/log/studify-backup.log 2>&1
```

(скопируйте `scripts/backup.sh` в `/opt/studify-backup.sh`, `chmod +x`). Проверяйте восстановление на тестовой базе минимум раз в месяц.

### Windows/PowerShell и Docker

```powershell
# Windows/PowerShell: только база (файлы App_Data сохраните отдельно)
.\scripts\backup-database.ps1
# или явно:
.\scripts\backup-database.ps1 -ConnectionString "Host=...;Port=5432;Database=studify;Username=...;Password=..." -OutputDirectory D:\backups
```

Для Docker Compose:

```bash
mkdir -p backups
docker compose exec -T postgres pg_dump -U "${POSTGRES_USER:-studify}" -d "${POSTGRES_DB:-studify}" \
  -Fc > "backups/studify-$(date +%Y%m%d-%H%M%S).dump"
docker compose cp studify:/app/App_Data "backups/app-data-$(date +%Y%m%d-%H%M%S)"
```

Проверьте, что дамп создан и не пуст. Для ручного восстановления без скриптов используйте `pg_restore --clean --if-exists --no-owner --single-transaction -h ... -U ... -d studify database.dump` при остановленном приложении.

## 4. Миграции

### Ручная установка и локальный запуск

Установка через `scripts/install.sh` применяет миграции автоматически при старте (`Database__ApplyMigrationsOnStartup=true`); ручной `dotnet ef` нужен для установки без скрипта или для отката миграций.

```powershell
# из корня репозитория
dotnet build Studify.slnx
dotnet ef migrations list --project Studify --startup-project Studify
dotnet ef database update --project Studify --startup-project Studify
dotnet ef migrations has-pending-model-changes --project Studify --startup-project Studify --no-build
```

Последняя команда должна ответить `No changes have been made to the model since the last migration.`

Миграция `20261223181834_AddSetupAndTerminology` добавляет `SetupCompleted` и `TerminologyMode`. На существующей установке с администратором она сразу помечает первичную настройку завершённой. Стартовые группы колледжа удаляются только из чистых установок, где настройка ещё не завершена и группы никем не используются.

Миграция `AddPrimaryAdmin` добавляет `ApplicationUser.IsPrimaryAdmin` и назначает главным администратором существующего `admin@studify.local` (если его нет — первого администратора по данным на момент миграции). На чистой установке главным становится администратор, созданный в мастере. Остальные администраторы смогут управлять только преподавателями и студентами; создание других администраторов и управление ими доступно только главному администратору.

Миграция `AddRegistrationControl` добавляет в `SystemSettings` режим самостоятельной регистрации (`RegistrationMode`: открытая, по коду приглашения, закрытая) и код приглашения. На существующих установках сохраняется открытая регистрация; режим меняется в `/settings` → «Доступ и регистрация».

### Docker Compose

При запуске контейнера `studify` с `Database__ApplyMigrationsOnStartup=true` приложение само применяет ожидающие миграции, повторяя попытки, пока PostgreSQL не станет доступен. Журнал контейнера должен содержать «Миграции базы данных применены».

## 5. Запуск в Docker Compose

Требуется Docker с Compose v2.

```bash
cp .env.example .env
# откройте .env и задайте длинный случайный POSTGRES_PASSWORD
docker compose up -d --build
```

- Приложение слушает порт `${STUDIFY_PORT:-8080}` (внутри контейнера — 8080).
- PostgreSQL 17 хранится в томе `studify-db`, загруженные файлы, миниатюры и ключи Data Protection — в томе `studify-data` (`/app/App_Data`). Не удаляйте этот том при обновлениях.
- Healthcheck приложения проверяет `/health` (доступность PostgreSQL и запись в `App_Data`). В образе установлен ImageMagick для миниатюр изображений.
- Для HTTPS поставьте перед приложением reverse proxy (Caddy, Nginx, Traefik) и передавайте `X-Forwarded-Proto`/`X-Forwarded-For`; в compose включён `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, а перенаправление на HTTPS отключено для работы за прокси. Передавайте реальный IP клиента: от него зависит ограничение частоты запросов (60 запросов/мин на IP для входа, регистрации, мастера и обмена).

Для обновления из готового образа GHCR укажите в `.env`:

```env
STUDIFY_IMAGE=ghcr.io/zxcdenjir/studify:latest
```

и выполните:

```bash
docker compose pull
docker compose up -d
```

Образы публикуются workflow `.github/workflows/docker.yml` при push в `main` и по тегам `v*` (теги `latest`, короткий SHA, имя тега).

## 6. Первый запуск и проверка

1. На чистой установке откройте корень сайта — приложение перенаправит на `/setup`. Создайте главного администратора; после этого мастер попросит войти под ним и вернуться к шагам. Пройдите мастер: администратор → терминология → преподаватели/учителя → группы/классы → импорт ZIP или завершение. Все шаги, кроме администратора, можно пропустить. До создания администратора мастер открыт анонимно, после — только вошедшему администратору; после завершения настройки `/setup` закрыт.
2. Проверьте health-check:

   ```bash
   curl -i http://<host>:8080/health
   # или за reverse proxy:
   curl -i https://<host>/health
   ```

   Ожидается `200 OK` и JSON с полями `status`, `version`, `database`, `storage` (`storage.appDataWritable: true`), например `{"status":"healthy","database":{"available":true,...},"storage":{"appDataWritable":true},...}`.
   Если БД недоступна или `App_Data` не доступна для записи — `503 Service Unavailable` и `status: "degraded"`.

   Дополнительно проверьте защитные заголовки: `curl -sS -D - -o /dev/null http://<host>:8080/` должен содержать `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` и `Content-Security-Policy`.
3. Проверьте вход под ролями (в зависимости от выбранной терминологии: группы/преподаватели/студенты или классы/учителя/ученики):
   - студент/ученик: `/tasks`, `/cabinet`, экспорт журнала `/cabinet/journal.csv`; самостоятельная регистрация на `/Account/Register` (если она открыта или включён режим по коду приглашения) сразу входит без подтверждения почты;
   - преподаватель/учитель: `/sections`, `/posts`, `/review`, `/performance`, `/performance/export.csv`;
   - администратор: `/users`, `/users/new-admin` (только главный администратор), `/users/bulk`, `/groups`, `/settings`, `/sections`, `/audit`, `/transfer`.
4. Администратору стоит открыть `/audit` — там должны быть записи о последних изменениях, включая завершение мастера настройки и импорт. В `/users/{id}` администратор может сбросить пароль пользователя (вручную или сгенерировать и показать один раз); пароли администраторов сбрасывает только главный администратор.
5. Терминологию можно переключить позже в `/settings` → «Термины интерфейса». Внутренние имена сущностей, роли в БД и URL не меняются.
   Там же в `/settings` → «Доступ и регистрация» настраивается самостоятельная регистрация: **открытая**, **по коду приглашения** (код хранится в настройках и проверяется на сервере) или **закрытая** (пользователей создаёт только администратор вручную, массово или импортом). По умолчанию после обновления остаётся открытая регистрация.
6. Для переноса данных используйте `/transfer` (экспорт/импорт ZIP: JSON + изображения, видео, вложения и сдачи). Кнопка «Проверить архив» делает dry-run-предпросмотр без изменения БД и файлов; затем импорт можно подтвердить без повторной загрузки. Лимиты архива: до 2 ГБ, 5000 записей, 8 ГБ распакованного объёма, манифест до 50 МБ. По умолчанию хэши паролей не экспортируются; если их не переносить, новые пользователи получают сгенерированные временные пароли в одноразовом отчёте импорта (с выгрузкой CSV). Режим «Заменить содержимое выбранных разделов» выполняется в транзакции, но необратим по смыслу — сначала сделайте резервную копию.

## 7. Откат

- При установке через `scripts/install.sh` неудачный запуск новой версии автоматически возвращает файлы из `/opt/studify.old` и перезапускает службу. Для ручного отката запустите установщик с `--version <предыдущий тег>` — конфигурация и данные сохранятся. Если новая версия уже применила несовместимые миграции, файлы кода недостаточно: восстановите дамп БД.
- Если проблема только в коде и миграция не меняла схему необратимо — верните предыдущий релиз или образ и при необходимости откатите миграцию:

  ```powershell
  dotnet ef database update <ПредыдущаяМиграция> --project Studify --startup-project Studify
  ```

  Для Docker: остановите контейнеры, при необходимости выполните `dotnet ef` с той же строкой подключения к БД или используйте отдельный контейнер с SDK.

- Если схема повреждена или данные нужно вернуть к состоянию до обновления — остановите приложение и восстановите дамп:

  ```bash
  pg_restore --clean --if-exists -h "$PGHOST" -p "${PGPORT:-5432}" -U "$PGUSER" -d "$PGDATABASE" backups/studify-YYYYMMDD-HHMMSS.dump
  ```

  Для Docker:

  ```bash
  docker compose stop studify
  docker compose exec -T postgres pg_restore --clean --if-exists -U studify -d studify < backup-YYYYMMDD-HHMMSS.dump
  docker compose start studify
  ```

- Файлы `App_Data` восстанавливаются из архива тома; если БД и файлы откатываются вместе, останавливайте приложение на время восстановления. На Linux с установщиком используйте `sudo ./scripts/restore.sh --from <каталог>`, либо вручную:
  ```bash
  sudo systemctl stop studify
  PGPASSWORD='...' pg_restore --clean --if-exists --no-owner --single-transaction -h 127.0.0.1 -U studify -d studify database.dump
  sudo rm -rf /var/lib/studify && sudo tar -xzf data.tar.gz -C /var/lib && sudo chown -R studify:studify /var/lib/studify
  sudo systemctl start studify
  ```

## 7.1. Восстановление доступа главного администратора

Почта не используется, поэтому если забыт пароль главного администратора (или потерян доступ к его аккаунту), сбросьте его с сервера:

```bash
# установка через scripts/install.sh — готовая команда:
sudo studify-recover-admin
# сменить пароль на заданный и/или назначить/создать другого главного администратора:
sudo studify-recover-admin --email admin@example.ru --password "НовыйНадёжныйПароль1!"
```

Без `--password` генерируется новый пароль и выводится один раз. Команда снимает блокировку, подтверждает email, гарантирует роль администратора, назначает аккаунт главным администратором (снимая признак с прежнего) и пишет запись `user.primary_admin_recovered` в журнал действий. Если установка ручная/Docker, вызовите то же самое напрямую:

```bash
ConnectionStrings__DefaultConnection="Host=...;..." /opt/studify/Studify --recover-primary-admin
# или в контейнере:
docker compose exec studify ./Studify --recover-primary-admin --email admin@example.ru
```

Если администратора в базе нет совсем, укажите `--email` — будет создана новая учётная запись главного администратора. После восстановления войдите и смените пароль в профиле, если он был передан небезопасным каналом.

## 8. Регулярное обслуживание

- Раз в неделю делайте дамп БД и проверяйте восстановление на тестовой базе.
- Следите за `/health` и свободным местом в файлах загрузок: `App_Data` при ручной установке, том `studify-data` в Docker, `/var/lib/studify` (или `--data-dir`) при установке через `scripts/install.sh`.
- После обновления зависимостей запускайте `dotnet test Studify.Tests/Studify.Tests.csproj` (сейчас 104 теста) и `dotnet list Studify.slnx package --vulnerable --include-transitive`.
- Установщик Linux проверяется в CI (`native-install-smoke` в `.github/workflows/ci.yml`): публикация self-contained архива, установка с локальным PostgreSQL и systemd, `/health`, редирект на `/setup`, `studify-recover-admin`, `backup.sh`/`restore.sh` с проверкой контрольных сумм, повторный запуск-обновление и откат при сбое запуска новой версии.
- В мастере установки и импорте ZIP не предусмотрены антивирусная проверка и анализ содержимого файлов: MIME и допустимые расширения проверяются, но файл не сканируется. Ограничивайте доступ к `/setup`, `/transfer` и загрузкам.
- Приложение не отправляет почту: подтверждение email не требуется, самостоятельный сброс пароля по почте отсутствует. Пароли сбрасывает администратор; смена почты/логина выполняется в профиле без писем.
- Встроенное ограничение частоты запросов (60 запросов/мин на IP для `/Account/Login`, `/Account/Register`, `/setup`, `/transfer`) рассчитано на один экземпляр приложения. При горизонтальном масштабировании и за несколькими прокси проверьте передачу реального IP и при необходимости вынесите ограничение на reverse proxy.
