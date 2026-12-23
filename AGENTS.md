# AGENTS.md

Краткий гид по репозиторию Studify для разработчиков и AI-агентов. Пользовательские инструкции и конкретные задачи приоритетнее этого файла.

## О проекте

Studify — self-hosted учебная платформа (CMS + элементы LMS) с русскоязычным интерфейсом: предметы и разделы, темы с теорией и шагами, видеоролики, задания и практические работы со сдачей файлов, проверка, оценки, успеваемость, журналы, личные кабинеты и администрирование.

| | |
|---|---|
| Платформа | .NET 10, ASP.NET Core **Blazor Web App** (Windows/Linux/macOS) |
| Рендеринг | Static SSR по умолчанию, `InteractiveServer` — per-page |
| БД / ORM | PostgreSQL (Npgsql) + EF Core 10, миграции в `Studify/Migrations`; SQLite не поддерживается |
| Аутентификация | ASP.NET Core Identity (cookies, passkeys, 2FA), роли: администратор, преподаватель, студент |
| UI | Bootstrap 5, Bootstrap Icons, CSS-изоляция компонентов, локальный `qrcodejs` |
| Поставка | `scripts/install.sh` (Linux, systemd + локальный PostgreSQL или внешняя БД), `compose.yaml` + `compose.dev.yaml` (PostgreSQL 17 + app), `Studify/Dockerfile`, образ `ghcr.io/zxcdenjir/studify`, релизы `linux-x64`/`linux-arm64` по тегам `v*` |
| Тесты / CI | xUnit + EF InMemory, GitHub Actions: `.github/workflows/ci.yml`, `docker.yml`, `release.yml` |

## Быстрый старт и разработка

Разработка не требует Linux: приложение запускается на любой ОС с .NET 10 SDK. Нужен только PostgreSQL — локальный, в Docker или внешний. Linux/systemd-установщик нужен для поставки, а не для разработки.

Самый удобный вариант для Windows/Linux/macOS — PostgreSQL в Docker, само приложение через `dotnet run`:

```powershell
# 1. Поднять только базу (порт 127.0.0.1:5432; .env задаёт пароль)
Copy-Item .env.example .env
# отредактируйте POSTGRES_PASSWORD в .env
docker compose -f compose.yaml -f compose.dev.yaml up -d postgres

# 2. Строка подключения (пароль тот же, что в .env)
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Port=5432;Database=studify;Username=studify;Password=..." --project Studify

# 3. Миграции, сборка, тесты и запуск
dotnet ef database update --project Studify --startup-project Studify
dotnet build Studify.slnx
dotnet test Studify.Tests/Studify.Tests.csproj
dotnet run --project Studify --launch-profile http
```

Приложение откроется на `http://localhost:5055`. Профиль `https` дополнительно поднимает `https://localhost:7014`.

Другие варианты:
- **Локальный PostgreSQL на Windows/Linux**: создайте роль и БД (`CREATE ROLE studify LOGIN PASSWORD '...'; CREATE DATABASE studify OWNER studify;`), затем те же user-secrets, миграции и `dotnet run`. Пароль в репозиторий не пишется.
- **Всё в Docker Compose**: `Copy-Item .env.example .env`, задать `POSTGRES_PASSWORD`, затем `docker compose up -d --build`; приложение на `http://localhost:8080`. Это же окружение используется для E2E.
- **E2E Playwright**: на чистой базе (первый запуск проходит мастер `/setup`) выполните `cd e2e`, `npm install`, `npx playwright install chromium`, затем в PowerShell `$env:BASE_URL='http://localhost:5055'; npx playwright test` (в bash — `BASE_URL=http://localhost:5055 npx playwright test`).

Строка подключения — `ConnectionStrings:DefaultConnection` в `Studify/appsettings.json` (по умолчанию `Host=localhost;Port=5432;Database=studify;Username=studify`, без пароля). Пароль задаётся через user secrets или переменную `ConnectionStrings__DefaultConnection`. Сервер может стартовать без доступной БД, но Identity, мастер `/setup`, настройки и `/health` (поле БД) требуют PostgreSQL.

Миграции при старте по умолчанию не применяются. В Docker Compose (`Database__ApplyMigrationsOnStartup=true`) и установщике Linux они накатываются автоматически; в разработке выполняйте `dotnet ef database update`.

## Структура

```
Studify/
├─ Program.cs                  # DI, Identity, middleware, /health, файловые endpoints, CLI восстановления админа
├─ Data/                       # ApplicationDbContext, сущности, роли, политики, RegistrationMode, TerminologyMode
├─ Services/                   # настройки, видимость, терминология, журнал, импорт/экспорт, восстановление админа
│  └─ Transfer/                # экспорт/импорт ZIP и DTO обмена
├─ Migrations/                 # миграции EF Core (генерировать dotnet ef, не править вручную)
├─ Components/
│  ├─ Account/                 # вход, регистрация, профиль, 2FA, passkeys (без почты и восстановления по email)
│  ├─ Layout/                  # MainLayout, NavMenu
│  ├─ Pages/                   # Setup, Settings, Users, Groups, Tasks, Review, Posts, Videos, Transfer, Audit и др.
│  └─ Shared/                  # общие компоненты
└─ wwwroot/                    # app.css, JS-модули, локальные библиотеки
Studify.Tests/                 # тесты xUnit (104 теста)
scripts/                       # install.sh, backup.sh, restore.sh, backup-database.ps1
e2e/                           # Playwright-сценарии
.github/workflows/             # CI, Docker/GHCR, релизы
docs/screenshots/              # скриншоты для README
compose.yaml, compose.dev.yaml # Docker Compose и dev-override для PostgreSQL на localhost
```

## Соглашения

- C#: file-scoped namespaces, primary constructors, `nullable enable`, collection expressions `[]`, implicit usings.
- Razor: `@page` + `@inject`; приватный вложенный `InputModel` с `DataAnnotations`; формы — `EditForm`/`InputText`; `PageTitle` на каждой странице.
- Весь пользовательский текст — на русском.
- Стили: глобальные — `wwwroot/app.css`, компонентные — `Имя.razor.css`. Цвета — только токены `--*` (с тёмными значениями в `[data-theme="dark"]`), без хардкода hex/rgba в компонентных стилях. Внешние CSS/JS-фреймворки и CDN не подключать.
- JS-модули подключаются через `@Assets["..."]` с `type="module"`. Для страниц с SSR/InteractiveServer используйте делегирование событий на `document` (`closest(...)`), а не прямые слушатели на элементах: они теряются после гидратации.
- Новые сущности: модель + конфигурация в `ApplicationDbContext.OnModelCreating` → миграция генератором (`dotnet ef migrations add Name --project Studify --startup-project Studify`) → UI. Снапшот вручную не править.
- Настройки системы — singleton `SystemSetting` (`Id=1`) через `SystemSettingsService`: лимиты загрузок, `RegistrationMode` (`Open`/`InviteOnly`/`Closed`), `RegistrationInviteCode`, терминология, признак завершённого `/setup`. Старый код обновления настроек должен передавать и поля регистрации.
- Все лимиты загрузок — из `SystemSetting` через `SystemSettingsService`; лимиты ZIP-обмена — из `TransferLimits`.
- Временные пароли — только `PasswordGenerator.Generate()`. MIME файлов — через `UploadedFileStorage.ResolveContentType`/`ResolveImageContentType`/`ResolveVideoContentType`.
- Терминология: подписи с «группа/класс», «преподаватель/учитель», «студент/ученик» оборачивайте в `T.S("...")`; значения из БД, роли и URL не переводите.
- Даты в БД — UTC. Npgsql принимает `DateTimeOffset` только с нулевым смещением: перед сохранением `ToUniversalTime()`.
- Формы с загрузкой файлов и статические POST-формы — `[ExcludeFromInteractiveRouting]`, `Enhance="false"`, `enctype="multipart/form-data"`; файлы читаются из `HttpContext.Request.Form.Files`.
- В интерактивных формах указывайте уникальный `FormName`. Коллекции чекбоксов в статической форме читайте из `HttpContext.Request.Form[...]`.
- Первый запуск: пока `SetupCompleted=false`, все страницы ведут в `/setup`; после создания главного администратора мастер доступен только под ним, после завершения `/setup` закрыт.
- Не коммитьте: `bin/`, `obj/`, `.idea/`, `.internal/`, `Studify/App_Data/`, `backups/`, `.env`, `dist/`, `publish/`, `e2e/node_modules/`, `*.docx`.
- Shell-скрипты `scripts/*.sh` должны иметь LF-переводы строк и исполняемый бит в git (`git update-index --chmod=+x`).

## Безопасность и данные

- Пароль БД и другие секреты в репозитории не хранятся и не попадают в git.
- Проверки прав должны быть и в UI, и в серверных обработчиках. Преподаватель видит только свои предметы/темы/видео/задания; студент — только доступное его группе.
- Главный администратор (`ApplicationUser.IsPrimaryAdmin`) один: только он создаёт администраторов, меняет их роли, удаляет и сбрасывает пароли; главного администратора нельзя удалить или снять с роли.
- Самостоятельная регистрация управляется `SystemSetting.RegistrationMode` (`Open`, `InviteOnly`, `Closed`) и кодом `RegistrationInviteCode`; режим проверяется на сервере в `Register.razor`.
- Ключи Data Protection лежат в `App_Data/keys` (или `STUDIFY_DATA_DIR/keys`), временные файлы — в `App_Data/.tmp`. Путь к данным смотрите в `StudifyDataDirectory.Resolve`.
- Восстановление главного администратора: `Studify --recover-primary-admin [--email ...] [--password ...]`; в установке `install.sh` — `studify-recover-admin`. Сбрасывает пароль и блокировку, назначает/создаёт главного администратора, пишет аудит.
- Резервное копирование/восстановление на Linux: `scripts/backup.sh` и `scripts/restore.sh`; перед обновлением и импортом с заменой делайте копию БД и каталога данных. Для Windows/PowerShell есть `scripts/backup-database.ps1`.
- Почта не используется: подтверждение email отключено, пароль сбрасывает администратор.

## Проверки перед завершением работы

```powershell
dotnet build Studify.slnx
dotnet test Studify.Tests/Studify.Tests.csproj
dotnet ef migrations has-pending-model-changes --project Studify --startup-project Studify --no-build
dotnet list Studify.slnx package --vulnerable --include-transitive
```

Также проверьте отсутствие символа замены `U+FFFD` в `.cs`/`.razor`/`.md` и, если менялись скрипты, выполните `bash -n scripts/install.sh scripts/backup.sh scripts/restore.sh` (на Windows — через Git Bash/WSL).

Сборка и тесты должны проходить без ошибок и предупреждений. Для изменений схемы данных — добавить миграцию и проверить `has-pending-model-changes`. Для UI-изменений — проверить страницы в браузере (светлая/тёмная темы, мобильная ширина). На Windows нельзя проверить systemd-установщик — его полный прогон (установка, `/health`, восстановление админа, backup/restore, обновление, откат) выполняет CI `native-install-smoke`; Docker Compose и E2E проверяет `docker.yml`. Подробности деплоя, резервных копий и локальной сети — в `DEPLOY.md`.
