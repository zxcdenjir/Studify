# AGENTS.md

Краткий гид по репозиторию Studify для разработчиков и AI-агентов. Пользовательские инструкции и конкретные задачи приоритетнее этого файла.

## О проекте

Studify — self-hosted учебная платформа (CMS + элементы LMS) с русскоязычным интерфейсом: предметы, темы с теорией и шагами, видеоролики, задания и практические работы со сдачей файлов, проверка, оценки, успеваемость, личные кабинеты и администрирование.

| | |
|---|---|
| Платформа | .NET 10, ASP.NET Core **Blazor Web App** |
| Рендеринг | Static SSR по умолчанию, `InteractiveServer` — per-page |
| БД / ORM | PostgreSQL (Npgsql) + EF Core 10, миграции в `Studify/Migrations` |
| Аутентификация | ASP.NET Core Identity (cookies, passkeys, 2FA), роли: администратор, преподаватель, студент |
| UI | Bootstrap 5, Bootstrap Icons, CSS-изоляция компонентов, локальный `qrcodejs` |
| Поставка | `scripts/install.sh` (Linux, systemd + PostgreSQL), `compose.yaml` (PostgreSQL 17 + app), `Studify/Dockerfile`, релизы `linux-x64`/`linux-arm64` по тегам `v*` |
| Тесты / CI | xUnit + EF InMemory, GitHub Actions: `.github/workflows/ci.yml`, `docker.yml`, `release.yml` |

## Быстрый старт

```powershell
# сборка и тесты
dotnet build Studify.slnx
dotnet test Studify.Tests/Studify.Tests.csproj

# миграции (нужна строка подключения через user secrets или переменную окружения)
dotnet ef database update --project Studify --startup-project Studify
dotnet ef migrations has-pending-model-changes --project Studify --startup-project Studify

# локальный запуск: http://localhost:5055, https://localhost:7014
dotnet run --project Studify --launch-profile https
```

Строка подключения — `ConnectionStrings:DefaultConnection` в `appsettings.json` (локальный `localhost` по умолчанию, без пароля). Пароль задаётся через user secrets или `ConnectionStrings__DefaultConnection`. Для запуска сервера БД не нужна, но сценарии с Identity/группами без PostgreSQL не работают.

Миграции по умолчанию не применяются при старте. В Docker Compose (`Database__ApplyMigrationsOnStartup=true`) и установщике Linux они применяются автоматически.

## Структура

```
Studify/
├─ Program.cs                  # DI, Identity, middleware, health, файловые endpoints, CLI восстановления админа
├─ Data/                       # ApplicationDbContext, сущности, роли, политики
├─ Services/                   # настройки, видимость, терминология, журнал, импорт/экспорт, восстановление админа
├─ Migrations/                 # миграции EF Core
├─ Components/
│  ├─ Account/                 # страницы Identity (вход, регистрация, профиль, 2FA, passkeys)
│  ├─ Layout/                  # MainLayout, NavMenu
│  ├─ Pages/                   # страницы приложения (предметы, темы, задания, проверка, администрирование)
│  └─ Shared/                  # общие компоненты
└─ wwwroot/                    # app.css, JS-модули, локальные библиотеки
Studify.Tests/                 # тесты xUnit
scripts/                       # install.sh, backup.sh, restore.sh, backup-database.ps1
e2e/                           # Playwright-сценарии
.github/workflows/             # CI, Docker/GHCR, релизы
```

## Соглашения

- C#: file-scoped namespaces, primary constructors, `nullable enable`, collection expressions `[]`, implicit usings.
- Razor: `@page` + `@inject`; приватный вложенный `InputModel` с `DataAnnotations`; формы — `EditForm`/`InputText`; `PageTitle` на каждой странице.
- Весь пользовательский текст — на русском.
- Стили: глобальные — `wwwroot/app.css`, компонентные — `Имя.razor.css`. Цвета — только токены `--*` (с тёмными значениями в `[data-theme="dark"]`), без хардкода hex/rgba в компонентных стилях. Внешние CSS/JS-фреймворки и CDN не подключать.
- JS-модули подключаются через `@Assets["..."]` с `type="module"`. Для страниц с SSR/InteractiveServer используйте делегирование событий на `document` (`closest(...)`), а не прямые слушатели на элементах: они теряются после гидратации.
- Новые сущности: модель + конфигурация в `ApplicationDbContext.OnModelCreating` → миграция генератором (`dotnet ef migrations add`) → UI. Снапшот вручную не править.
- Все лимиты загрузок — из `SystemSetting` через `SystemSettingsService`; лимиты ZIP-обмена — из `TransferLimits`.
- Временные пароли — только `PasswordGenerator.Generate()`. MIME файлов — через `UploadedFileStorage.ResolveContentType`/`ResolveImageContentType`/`ResolveVideoContentType`.
- Терминология: подписи с «группа/класс», «преподаватель/учитель», «студент/ученик» оборачивайте в `T.S("...")`; значения из БД, роли и URL не переводите.
- Даты в БД — UTC. Npgsql принимает `DateTimeOffset` только с нулевым смещением: перед сохранением `ToUniversalTime()`.
- Формы с загрузкой файлов и статические POST-формы — `[ExcludeFromInteractiveRouting]`, `Enhance="false"`, `enctype="multipart/form-data"`; файлы читаются из `HttpContext.Request.Form.Files`.
- В интерактивных формах указывайте уникальный `FormName`. Коллекции чекбоксов в статической форме читайте из `HttpContext.Request.Form[...]`.
- Не коммитьте: `bin/`, `obj/`, `.idea/`, `.internal/`, `Studify/App_Data/`, `backups/`, `.env`, `e2e/node_modules/`.
- Shell-скрипты `scripts/*.sh` должны иметь LF-переводы строк и исполняемый бит в git (`git update-index --chmod=+x`).

## Безопасность и данные

- Пароль БД в репозитории не хранится.
- Проверки прав должны быть и в UI, и в серверных обработчиках. Преподаватель видит только свои предметы/темы/видео/задания; студент — только доступное его группе.
- Главный администратор (`ApplicationUser.IsPrimaryAdmin`) один: только он создаёт администраторов, меняет их роли, удаляет и сбрасывает пароли; главного администратора нельзя удалить или снять с роли.
- Самостоятельная регистрация управляется `SystemSetting.RegistrationMode` (`Open`, `InviteOnly`, `Closed`) и кодом `RegistrationInviteCode`; режим проверяется на сервере в `Register.razor`.
- Ключи Data Protection лежат в `App_Data/keys` (или `STUDIFY_DATA_DIR/keys`), временные файлы — в `App_Data/.tmp`.
- Восстановление главного администратора: `Studify --recover-primary-admin [--email ...] [--password ...]`; в установке `install.sh` — `studify-recover-admin`.
- Резервное копирование/восстановление на Linux: `scripts/backup.sh` и `scripts/restore.sh`; перед обновлением и импортом с заменой делайте копию БД и каталога данных.
- Почта не используется: подтверждение email отключено, пароль сбрасывает администратор.

## Проверки перед завершением работы

```powershell
dotnet build Studify.slnx
dotnet test Studify.Tests/Studify.Tests.csproj
dotnet ef migrations has-pending-model-changes --project Studify --startup-project Studify --no-build
# поиск символа замены U+FFFD в .cs/.axaml/.razor
```

Сборка и тесты должны проходить без ошибок и предупреждений. Для изменений схемы данных — добавить миграцию и проверить `has-pending-model-changes`. Для UI-изменений — проверить страницы в браузере (светлая/тёмная темы, мобильная ширина). Для скриптов — `bash -n scripts/*.sh`; на Windows нет systemd/PostgreSQL, поэтому полный прогон установщика выполняет CI (`native-install-smoke`). Подробности деплоя, резервных копий и локальной сети — в `DEPLOY.md`.
