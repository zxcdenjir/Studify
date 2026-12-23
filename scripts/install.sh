#!/usr/bin/env bash
# Studify — установщик для Linux без Docker (systemd + PostgreSQL).
#
# Быстрый запуск:
#   curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash
#
# По умолчанию скрипт скачивает готовый self-contained релиз с GitHub, устанавливает
# PostgreSQL локально (если его нет), создаёт базу и роль, раскладывает приложение в
# /opt/studify, данные — в /var/lib/studify, конфигурацию — в /etc/studify/studify.env
# и включает systemd-службу studify.
#
# Внешняя БД:
#   curl -fsSL .../scripts/install.sh | sudo bash -s -- \
#     --db-mode external \
#     --connection-string "Host=db.example.ru;Port=5432;Database=studify;Username=studify;Password=..."
#
# Скрипт рассчитан на запуск от root (sudo) и не задаёт интерактивных вопросов,
# поэтому его можно безопасно запускать через curl | sudo bash.

set -Eeuo pipefail

REPO_DEFAULT="zxcdenjir/Studify"
SERVICE_NAME="studify"
INSTALL_DIR="/opt/studify"
DATA_DIR="/var/lib/studify"
CONFIG_DIR="/etc/studify"
SERVICE_USER="studify"
SERVICE_GROUP="studify"
PORT="8080"
VERSION="latest"
REPO="${STUDIFY_REPO:-$REPO_DEFAULT}"
TARBALL="${STUDIFY_TARBALL:-}"
DB_MODE="auto"
CONNECTION_STRING="${STUDIFY_CONNECTION_STRING:-}"
DB_HOST="127.0.0.1"
DB_PORT="5432"
DB_NAME="studify"
DB_USER="studify"
DB_PASSWORD="${STUDIFY_DB_PASSWORD:-}"
TMP_DIR=""
ENV_FILE=""
INSTALL_DIR_SET=0
DATA_DIR_SET=0
CONFIG_DIR_SET=0
PORT_SET=0
USER_SET=0
DB_MODE_SET=0
EXISTING_CONFIG=0
LOCAL_DB=0
BACKUP_DIR=""

info() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*" >&2; }
die() { printf '\033[1;31mОШИБКА:\033[0m %s\n' "$*" >&2; exit 1; }

cleanup() {
    if [[ -n "$TMP_DIR" && -d "$TMP_DIR" ]]; then
        rm -rf "$TMP_DIR"
    fi
}

trap cleanup EXIT

usage() {
    cat <<'EOF'
Установщик Studify для Linux (systemd, без Docker)

Использование:
  curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash
  sudo bash install.sh [параметры]

Параметры:
  --version TAG          Версия релиза (тег v1.2.3 или latest). По умолчанию latest.
  --repo OWNER/REPO      GitHub-репозиторий с релизами. По умолчанию zxcdenjir/Studify.
  --tarball PATH|URL     Готовый архив studify-linux-<arch>.tar.gz (локальный путь или URL).
  --port PORT            HTTP-порт приложения. По умолчанию 8080.
  --install-dir DIR      Каталог приложения. По умолчанию /opt/studify.
  --data-dir DIR         Каталог данных (загрузки, ключи, миниатюры). По умолчанию /var/lib/studify.
  --config-dir DIR       Каталог конфигурации. По умолчанию /etc/studify.
  --user USER            Системный пользователь службы. По умолчанию studify.

База данных:
  --db-mode local        Установить/использовать локальный PostgreSQL и создать роль и БД.
                         Это режим по умолчанию, если не указаны параметры внешней БД.
  --db-mode external     Не устанавливать PostgreSQL, использовать внешнюю БД.
  --connection-string S  Строка подключения Npgsql (Host=...;Port=...;Database=...;Username=...;Password=...).
  --db-host HOST         Хост внешней БД (по умолчанию 127.0.0.1).
  --db-port PORT         Порт внешней БД (по умолчанию 5432).
  --db-name NAME         Имя базы (по умолчанию studify).
  --db-user USER         Пользователь БД (по умолчанию studify).
  --db-password PASS     Пароль БД (для внешнего режима; лучше передавать через
                         переменную STUDIFY_DB_PASSWORD или --connection-string).

Переменные окружения:
  STUDIFY_REPO, STUDIFY_TARBALL, STUDIFY_CONNECTION_STRING, STUDIFY_DB_PASSWORD,
  STUDIFY_SHA256 (ожидаемый SHA-256 архива).

Обновление: запустите скрипт ещё раз без параметров (или с теми же --port,
--data-dir, --user). Существующие /etc/studify/studify.env и /var/lib/studify
сохраняются, обновляются только файлы приложения и systemd-служба; если новая
версия не запустилась, установщик вернёт предыдущую. Для смены БД удалите
studify.env и запустите установщик заново (данные в /var/lib/studify при этом
не удаляются).

После установки доступна команда восстановления доступа главного администратора:
  sudo studify-recover-admin [--email admin@example.ru] [--password "новый пароль"]
(если пароль не указан, он генерируется и показывается один раз).

Примеры:
  # Локальный PostgreSQL (автоматически)
  curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash

  # Внешняя база
  curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash -s -- \
    --db-mode external \
    --connection-string "Host=db.example.ru;Port=5432;Database=studify;Username=studify;Password=секрет"

  # Свой порт и версия
  curl -fsSL https://raw.githubusercontent.com/zxcdenjir/Studify/main/scripts/install.sh | sudo bash -s -- \
    --version v1.0.0 --port 5080
EOF
}

need_value() {
    [[ $# -ge 2 && -n "${2:-}" ]] || die "Для параметра $1 требуется значение."
}

parse_args() {
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --version)
                need_value "$@"
                VERSION="$2"
                shift 2
                ;;
            --repo)
                need_value "$@"
                REPO="$2"
                shift 2
                ;;
            --tarball)
                need_value "$@"
                TARBALL="$2"
                shift 2
                ;;
            --port)
                need_value "$@"
                PORT="$2"
                PORT_SET=1
                shift 2
                ;;
            --install-dir)
                need_value "$@"
                INSTALL_DIR="$2"
                INSTALL_DIR_SET=1
                shift 2
                ;;
            --data-dir)
                need_value "$@"
                DATA_DIR="$2"
                DATA_DIR_SET=1
                shift 2
                ;;
            --config-dir)
                need_value "$@"
                CONFIG_DIR="$2"
                CONFIG_DIR_SET=1
                shift 2
                ;;
            --user)
                need_value "$@"
                SERVICE_USER="$2"
                USER_SET=1
                shift 2
                ;;
            --db-mode)
                need_value "$@"
                DB_MODE="$2"
                DB_MODE_SET=1
                shift 2
                ;;
            --connection-string)
                need_value "$@"
                CONNECTION_STRING="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --db-host)
                need_value "$@"
                DB_HOST="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --db-port)
                need_value "$@"
                DB_PORT="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --db-name)
                need_value "$@"
                DB_NAME="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --db-user)
                need_value "$@"
                DB_USER="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --db-password)
                need_value "$@"
                DB_PASSWORD="$2"
                if [[ "$DB_MODE_SET" -eq 0 ]]; then
                    DB_MODE="external"
                fi
                shift 2
                ;;
            --help|-h)
                usage
                exit 0
                ;;
            *)
                die "Неизвестный параметр: $1 (см. --help)"
                ;;
        esac
    done
}

validate_no_whitespace() {
    local name="$1" value="$2"
    [[ -n "$value" ]] || die "Параметр ${name} не должен быть пустым."
    if [[ "$value" =~ [[:space:]] ]]; then
        die "Параметр ${name} не должен содержать пробелы и переводы строк: ${value}"
    fi
}

validate_path() {
    local name="$1" value="$2"
    validate_no_whitespace "$name" "$value"
    [[ "$value" == /* ]] || die "Параметр ${name} должен быть абсолютным путём: ${value}"
    [[ "$value" != "/" ]] || die "Параметр ${name} не может быть корнем /."
}

validate_args() {
    validate_no_whitespace "--install-dir" "$INSTALL_DIR"
    validate_path "--install-dir" "$INSTALL_DIR"
    validate_path "--data-dir" "$DATA_DIR"
    validate_path "--config-dir" "$CONFIG_DIR"
    validate_no_whitespace "--repo" "$REPO"
    [[ "$REPO" == */* ]] || die "Параметр --repo должен быть в формате OWNER/REPO."
    [[ "$PORT" =~ ^[0-9]+$ ]] && (( PORT >= 1 && PORT <= 65535 )) \
        || die "Порт должен быть числом от 1 до 65535: ${PORT}"
    [[ "$SERVICE_USER" =~ ^[a-z_][a-z0-9_-]*$ ]] \
        || die "Недопустимое имя пользователя службы: ${SERVICE_USER}"
    case "$DB_MODE" in
        auto|local|external) ;;
        *) die "Параметр --db-mode должен быть local или external: ${DB_MODE}" ;;
    esac
    ENV_FILE="${CONFIG_DIR}/studify.env"
}

need_command() {
    command -v "$1" >/dev/null 2>&1 || die "Не найдена команда $1. Установите её и повторите запуск."
}

check_runtime() {
    [[ "$(uname -s)" == "Linux" ]] || die "Установщик предназначен для Linux."
    [[ "${EUID:-$(id -u)}" -eq 0 ]] || die "Запустите установщик от root: sudo bash ..."
    command -v systemctl >/dev/null 2>&1 || die "Не найден systemctl: установщик требует systemd."
    [[ -d /run/systemd/system ]] || die "systemd не запущен как PID 1 (неподдерживаемое окружение)."
    need_command curl
    need_command tar
    need_command gzip
}

detect_arch() {
    case "$(uname -m)" in
        x86_64|amd64) printf 'x64' ;;
        aarch64|arm64) printf 'arm64' ;;
        *) die "Неподдерживаемая архитектура: $(uname -m). Доступны linux-x64 и linux-arm64." ;;
    esac
}

normalize_version() {
    local value="$1"
    if [[ "$value" == "latest" || "$value" == v* ]]; then
        printf '%s' "$value"
    else
        printf 'v%s' "$value"
    fi
}

sha256_file() {
    local file="$1"
    if command -v sha256sum >/dev/null 2>&1; then
        sha256sum "$file" | awk '{print $1}'
    elif command -v shasum >/dev/null 2>&1; then
        shasum -a 256 "$file" | awk '{print $1}'
    else
        die "Не найдена утилита sha256sum/shasum для проверки контрольной суммы."
    fi
}

verify_sha256() {
    local file="$1" expected="$2"
    expected="$(printf '%s' "$expected" | tr '[:upper:]' '[:lower:]' | tr -d '[:space:]')"
    [[ ${#expected} -eq 64 && "$expected" =~ ^[0-9a-f]+$ ]] \
        || die "Некорректная контрольная сумма SHA-256."
    local actual
    actual="$(sha256_file "$file")"
    if [[ "$actual" != "$expected" ]]; then
        die "Контрольная сумма архива не совпала: ожидалось ${expected}, получено ${actual}."
    fi
}

fetch_text() {
    local url="$1" output="$2"
    curl -fsSL --retry 3 --connect-timeout 20 --max-time 900 -o "$output" "$url"
}

resolve_latest_release_tag() {
    local repo="$1" response tag
    response="$(curl -fsSL --retry 2 --connect-timeout 20 --max-time 60 \
        -H 'Accept: application/vnd.github+json' \
        "https://api.github.com/repos/${repo}/releases?per_page=1" 2>/dev/null)" || return 1
    tag="$(printf '%s' "$response" | tr -d '\r\n' \
        | sed -n 's/.*"tag_name"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' | head -n1)"
    [[ -n "$tag" ]] || return 1
    printf '%s' "$tag"
}

prepare_archive() {
    local arch tag
    arch="$(detect_arch)"
    TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/studify-install.XXXXXX")"
    chmod 0700 "$TMP_DIR"

    local archive_path="$TMP_DIR/studify-linux-${arch}.tar.gz"
    local expected_sha="${STUDIFY_SHA256:-}"
    local from_github=0

    if [[ -n "$TARBALL" ]]; then
        info "Используется архив: ${TARBALL}"
        if [[ "$TARBALL" == http://* || "$TARBALL" == https://* ]]; then
            fetch_text "$TARBALL" "$archive_path" \
                || die "Не удалось скачать архив: ${TARBALL}"
        else
            local local_path="$TARBALL"
            if [[ "$local_path" == file://* ]]; then
                local_path="${local_path#file://}"
            fi
            [[ -f "$local_path" ]] || die "Файл архива не найден: ${local_path}"
            archive_path="$local_path"
        fi
        if [[ -z "$expected_sha" && -f "${archive_path}.sha256" ]]; then
            expected_sha="$(awk '{print $1; exit}' "${archive_path}.sha256")"
        fi
    else
        tag="$(normalize_version "$VERSION")"
        if [[ "$tag" == "latest" ]]; then
            ARCHIVE_URL="https://github.com/${REPO}/releases/latest/download/studify-linux-${arch}.tar.gz"
        else
            ARCHIVE_URL="https://github.com/${REPO}/releases/download/${tag}/studify-linux-${arch}.tar.gz"
        fi
        from_github=1
        info "Скачиваем Studify (${VERSION}, linux-${arch})..."
        if ! fetch_text "$ARCHIVE_URL" "$archive_path" 2>/dev/null; then
            if [[ "$tag" == "latest" ]]; then
                local fallback_tag
                if fallback_tag="$(resolve_latest_release_tag "$REPO")"; then
                    warn "Стабильный релиз не найден — используем последний опубликованный тег ${fallback_tag}."
                    tag="$fallback_tag"
                    ARCHIVE_URL="https://github.com/${REPO}/releases/download/${tag}/studify-linux-${arch}.tar.gz"
                    fetch_text "$ARCHIVE_URL" "$archive_path" \
                        || die "Не удалось скачать релиз: ${ARCHIVE_URL}. Проверьте, что тег опубликован и есть ассет studify-linux-${arch}.tar.gz."
                else
                    die "Не удалось скачать релиз: ${ARCHIVE_URL}. Проверьте, что релиз опубликован и есть ассет studify-linux-${arch}.tar.gz."
                fi
            else
                die "Не удалось скачать релиз: ${ARCHIVE_URL}. Проверьте, что тег опубликован и есть ассет studify-linux-${arch}.tar.gz."
            fi
        fi
        if [[ -z "$expected_sha" ]]; then
            local checksum_path="$TMP_DIR/studify-linux-${arch}.tar.gz.sha256"
            if fetch_text "${ARCHIVE_URL}.sha256" "$checksum_path"; then
                expected_sha="$(awk '{print $1; exit}' "$checksum_path")"
            fi
        fi
    fi

    if [[ -n "$expected_sha" ]]; then
        info "Проверяем контрольную сумму SHA-256..."
        verify_sha256 "$archive_path" "$expected_sha"
    elif [[ "$from_github" -eq 1 ]]; then
        die "Не удалось получить контрольную сумму архива (${ARCHIVE_URL}.sha256)."
    else
        warn "Контрольная сумма архива не задана — пропускаем проверку."
    fi

    info "Распаковываем архив..."
    mkdir -p "$TMP_DIR/stage"
    tar -xzf "$archive_path" -C "$TMP_DIR/stage" \
        || die "Не удалось распаковать архив ${archive_path}."
    if [[ ! -f "$TMP_DIR/stage/Studify" ]]; then
        die "В архиве нет исполняемого файла Studify."
    fi
    if [[ ! -d "$TMP_DIR/stage/wwwroot" ]]; then
        die "В архиве нет каталога wwwroot."
    fi
    chmod +x "$TMP_DIR/stage/Studify"
}

install_packages() {
    if command -v apt-get >/dev/null 2>&1; then
        DEBIAN_FRONTEND=noninteractive apt-get update -qq
        DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends "$@"
    elif command -v dnf >/dev/null 2>&1; then
        dnf install -y "$@"
    elif command -v yum >/dev/null 2>&1; then
        yum install -y "$@"
    elif command -v pacman >/dev/null 2>&1; then
        pacman -Sy --noconfirm --needed "$@"
    elif command -v zypper >/dev/null 2>&1; then
        zypper --non-interactive --quiet install "$@"
    else
        return 1
    fi
}

install_optional_imagemagick() {
    if command -v magick >/dev/null 2>&1 || command -v convert >/dev/null 2>&1; then
        return 0
    fi
    info "Устанавливаем ImageMagick для миниатюр изображений (необязательно)..."
    local ok=0
    if command -v apt-get >/dev/null 2>&1; then
        install_packages imagemagick >/dev/null 2>&1 && ok=1
    elif command -v dnf >/dev/null 2>&1 || command -v yum >/dev/null 2>&1; then
        install_packages ImageMagick >/dev/null 2>&1 && ok=1
    elif command -v pacman >/dev/null 2>&1; then
        install_packages imagemagick >/dev/null 2>&1 && ok=1
    elif command -v zypper >/dev/null 2>&1; then
        install_packages ImageMagick >/dev/null 2>&1 && ok=1
    fi
    if [[ "$ok" -eq 1 ]]; then
        info "ImageMagick установлен."
    else
        warn "ImageMagick не установлен: приложение будет отдавать оригиналы изображений вместо миниатюр."
    fi
}

run_as_postgres() {
    if command -v runuser >/dev/null 2>&1; then
        runuser -u postgres -- "$@"
    else
        local shell="/bin/sh"
        [[ -x /bin/bash ]] && shell="/bin/bash"
        su -s "$shell" postgres -c "$(printf '%q ' "$@")"
    fi
}

ensure_postgres_running() {
    systemctl enable --now postgresql >/dev/null 2>&1 \
        || systemctl start postgresql >/dev/null 2>&1 \
        || true
    local i
    for i in $(seq 1 30); do
        if run_as_postgres psql -tAc 'SELECT 1' >/dev/null 2>&1; then
            return 0
        fi
        sleep 1
    done
    return 1
}

install_local_postgres() {
    info "PostgreSQL не найден или не запущен — устанавливаем локальный сервер..."
    if command -v apt-get >/dev/null 2>&1; then
        install_packages postgresql postgresql-client \
            || die "Не удалось установить PostgreSQL через apt. Установите его вручную или используйте --db-mode external."
    elif command -v dnf >/dev/null 2>&1 || command -v yum >/dev/null 2>&1; then
        install_packages postgresql-server postgresql \
            || die "Не удалось установить PostgreSQL. Установите его вручную или используйте --db-mode external."
        if [[ ! -s /var/lib/pgsql/data/PG_VERSION ]]; then
            if command -v postgresql-setup >/dev/null 2>&1; then
                postgresql-setup --initdb \
                    || die "Не удалось инициализировать PostgreSQL (postgresql-setup --initdb)."
            else
                die "Не найден postgresql-setup для инициализации PostgreSQL."
            fi
        fi
    elif command -v pacman >/dev/null 2>&1; then
        install_packages postgresql \
            || die "Не удалось установить PostgreSQL через pacman."
        if [[ ! -s /var/lib/postgres/data/PG_VERSION ]]; then
            install -d -o postgres -g postgres -m 0700 /var/lib/postgres/data
            run_as_postgres initdb -D /var/lib/postgres/data \
                --auth-local=peer --auth-host=scram-sha-256 \
                || die "Не удалось инициализировать PostgreSQL (initdb)."
        fi
    elif command -v zypper >/dev/null 2>&1; then
        install_packages postgresql-server postgresql \
            || die "Не удалось установить PostgreSQL через zypper."
    else
        die "Не удалось автоматически установить PostgreSQL: неизвестный пакетный менеджер. Установите PostgreSQL вручную или используйте --db-mode external."
    fi
}

gen_password() {
    if command -v od >/dev/null 2>&1 && [[ -r /dev/urandom ]]; then
        od -An -N24 -tx1 /dev/urandom | tr -d ' \n'
    elif command -v openssl >/dev/null 2>&1; then
        openssl rand -hex 24
    else
        die "Не удалось сгенерировать пароль (нет od или openssl)."
    fi
}

validate_db_identifier() {
    local name="$1" value="$2"
    [[ "$value" =~ ^[A-Za-z_][A-Za-z0-9_]*$ ]] \
        || die "Недопустимое имя ${name} для PostgreSQL: ${value}. Допустимы латинские буквы, цифры и _."
}

setup_local_database() {
    validate_db_identifier "базы данных" "$DB_NAME"
    validate_db_identifier "пользователя БД" "$DB_USER"

    if ! command -v psql >/dev/null 2>&1 || ! systemctl cat postgresql.service >/dev/null 2>&1; then
        install_local_postgres
    fi
    if ! ensure_postgres_running; then
        install_local_postgres
        ensure_postgres_running \
            || die "PostgreSQL установлен, но не запустился. Проверьте: systemctl status postgresql"
    fi
    LOCAL_DB=1

    DB_HOST="127.0.0.1"
    DB_PORT="5432"
    DB_PASSWORD="$(gen_password)"

    info "Создаём роль и базу данных PostgreSQL (${DB_USER} / ${DB_NAME})..."
    local role_exists db_exists
    role_exists="$(run_as_postgres psql -tAc "SELECT 1 FROM pg_roles WHERE rolname='${DB_USER}'" | tr -d '[:space:]')"
    if [[ "$role_exists" == "1" ]]; then
        run_as_postgres psql -v ON_ERROR_STOP=1 \
            -c "ALTER ROLE \"${DB_USER}\" WITH LOGIN PASSWORD '${DB_PASSWORD}';" >/dev/null \
            || die "Не удалось обновить роль ${DB_USER}."
    else
        run_as_postgres psql -v ON_ERROR_STOP=1 \
            -c "CREATE ROLE \"${DB_USER}\" WITH LOGIN PASSWORD '${DB_PASSWORD}';" >/dev/null \
            || die "Не удалось создать роль ${DB_USER}."
    fi

    db_exists="$(run_as_postgres psql -tAc "SELECT 1 FROM pg_database WHERE datname='${DB_NAME}'" | tr -d '[:space:]')"
    if [[ "$db_exists" != "1" ]]; then
        run_as_postgres createdb -O "$DB_USER" "$DB_NAME" \
            || die "Не удалось создать базу данных ${DB_NAME}."
    fi

    CONNECTION_STRING="Host=${DB_HOST};Port=${DB_PORT};Database=${DB_NAME};Username=${DB_USER};Password=${DB_PASSWORD}"
    if ! PGPASSWORD="$DB_PASSWORD" psql -h "$DB_HOST" -p "$DB_PORT" -U "$DB_USER" -d "$DB_NAME" \
        -tAc 'SELECT 1' >/dev/null 2>&1; then
        die "Не удалось подключиться к локальному PostgreSQL от имени ${DB_USER}. Проверьте pg_hba.conf и запуск службы postgresql."
    fi
    info "Локальная база данных готова."
}

setup_external_database() {
    if [[ -z "$CONNECTION_STRING" ]]; then
        if [[ -z "$DB_PASSWORD" ]]; then
            die "Для внешней БД укажите --connection-string или --db-password (можно через STUDIFY_DB_PASSWORD)."
        fi
        validate_db_identifier "базы данных" "$DB_NAME"
        validate_db_identifier "пользователя БД" "$DB_USER"
        validate_no_whitespace "--db-host" "$DB_HOST"
        [[ "$DB_PORT" =~ ^[0-9]+$ ]] || die "Порт БД должен быть числом: ${DB_PORT}"
        CONNECTION_STRING="Host=${DB_HOST};Port=${DB_PORT};Database=${DB_NAME};Username=${DB_USER};Password=${DB_PASSWORD}"
    fi
    if [[ "$CONNECTION_STRING" == *$'\n'* || "$CONNECTION_STRING" == *$'\r'* ]]; then
        die "Строка подключения не должна содержать переводы строк."
    fi
    info "Используется внешняя база данных (PostgreSQL)."
}

env_quote() {
    local value="$1"
    if [[ "$value" == *$'\n'* || "$value" == *$'\r'* ]]; then
        die "Значение не должно содержать переводы строк."
    fi
    value="${value//\\/\\\\}"
    value="${value//\"/\\\"}"
    printf '"%s"' "$value"
}

ensure_service_user() {
    if ! id -u "$SERVICE_USER" >/dev/null 2>&1; then
        local shell
        shell="$(command -v nologin || command -v false || printf '/bin/false')"
        info "Создаём системного пользователя ${SERVICE_USER}..."
        useradd --system --user-group --home-dir "$DATA_DIR" --no-create-home \
            --shell "$shell" "$SERVICE_USER" \
            || die "Не удалось создать пользователя ${SERVICE_USER}."
    fi
    SERVICE_GROUP="$(id -gn "$SERVICE_USER")"
}

write_env_file() {
    info "Записываем конфигурацию ${ENV_FILE}..."
    install -d -m 0750 -o root -g "$SERVICE_GROUP" "$CONFIG_DIR"
    local tmp_file="${ENV_FILE}.tmp.$$"
    (
        umask 027
        {
            printf '# Конфигурация Studify (создана установщиком)\n'
            printf 'ASPNETCORE_ENVIRONMENT=Production\n'
            printf 'ASPNETCORE_URLS=http://0.0.0.0:%s\n' "$PORT"
            printf 'ASPNETCORE_FORWARDEDHEADERS_ENABLED=true\n'
            printf 'HttpsRedirection__Enabled=false\n'
            printf 'Database__ApplyMigrationsOnStartup=true\n'
            printf 'STUDIFY_DATA_DIR=%s\n' "$(env_quote "$DATA_DIR")"
            printf 'ConnectionStrings__DefaultConnection=%s\n' "$(env_quote "$CONNECTION_STRING")"
        } > "$tmp_file"
    )
    chown root:"$SERVICE_GROUP" "$tmp_file"
    chmod 0640 "$tmp_file"
    mv -f "$tmp_file" "$ENV_FILE"
}

read_env_value() {
    local file="$1" key="$2" line value
    line="$(grep -m1 "^${key}=" "$file" || true)"
    value="${line#*=}"
    if [[ "$value" == \"*\" && "$value" == *\" ]]; then
        value="${value:1:${#value}-2}"
        value="${value//\\\"/\"}"
        value="${value//\\\\/\\}"
    fi
    printf '%s' "$value"
}

parse_http_port() {
    local url="$1"
    if [[ "$url" =~ ^[A-Za-z][A-Za-z0-9+.-]*://[^/:]+:([0-9]+) ]]; then
        printf '%s' "${BASH_REMATCH[1]}"
    fi
}

detect_existing_config() {
    if [[ ! -f "$ENV_FILE" ]]; then
        return 0
    fi

    EXISTING_CONFIG=1
    info "Найдена существующая конфигурация ${ENV_FILE} — сохраняем БД и данные."

    local saved_data_dir
    saved_data_dir="$(read_env_value "$ENV_FILE" "STUDIFY_DATA_DIR")"
    if [[ "$DATA_DIR_SET" -eq 0 ]]; then
        if [[ -n "$saved_data_dir" ]]; then
            DATA_DIR="$saved_data_dir"
        fi
    elif [[ -n "$saved_data_dir" && "$saved_data_dir" != "$DATA_DIR" ]]; then
        die "Каталог данных уже настроен: ${saved_data_dir}. Чтобы перенести данные, остановите службу, скопируйте каталог, измените STUDIFY_DATA_DIR в ${ENV_FILE} и запустите установщик без --data-dir."
    fi

    local saved_urls saved_port
    saved_urls="$(read_env_value "$ENV_FILE" "ASPNETCORE_URLS")"
    saved_port="$(parse_http_port "$saved_urls")"
    if [[ "$PORT_SET" -eq 0 ]]; then
        if [[ -n "$saved_port" ]]; then
            PORT="$saved_port"
        fi
    elif [[ -n "$saved_port" && "$saved_port" != "$PORT" ]]; then
        die "Порт уже настроен: ${saved_port}. Чтобы сменить порт, измените ASPNETCORE_URLS в ${ENV_FILE} и перезапустите studify (systemctl restart studify)."
    fi

    local unit_file="/etc/systemd/system/${SERVICE_NAME}.service"
    if [[ "$USER_SET" -eq 1 && -f "$unit_file" ]]; then
        local saved_user
        saved_user="$(sed -n 's/^User=//p' "$unit_file" | head -n1)"
        if [[ -n "$saved_user" && "$saved_user" != "$SERVICE_USER" ]]; then
            die "Служба уже работает от пользователя ${saved_user}; менять пользователя при обновлении нельзя."
        fi
    fi

    if [[ "$INSTALL_DIR_SET" -eq 0 && -f "$unit_file" ]]; then
        local saved_dir
        saved_dir="$(sed -n 's/^WorkingDirectory=//p' "$unit_file" | head -n1)"
        if [[ -n "$saved_dir" ]]; then
            INSTALL_DIR="$saved_dir"
        fi
    fi

    local saved_connection
    saved_connection="$(read_env_value "$ENV_FILE" "ConnectionStrings__DefaultConnection")"
    if [[ "$saved_connection" =~ Host=(127\.0\.0\.1|localhost|\[::1\])([;]|$) ]]; then
        LOCAL_DB=1
    fi
}

install_application() {
    local parent
    parent="$(dirname "$INSTALL_DIR")"
    install -d -m 0755 "$parent"

    local stage_dir
    stage_dir="$(mktemp -d "${parent}/.studify-stage.XXXXXX")"
    cp -a "$TMP_DIR/stage/." "$stage_dir/"
    chmod +x "${stage_dir}/Studify"
    chown -R "root:${SERVICE_GROUP}" "$stage_dir"
    chmod -R o-rwx "$stage_dir"
    chmod -R g+rX "$stage_dir"
    chmod 0750 "$stage_dir"

    if systemctl cat "${SERVICE_NAME}.service" >/dev/null 2>&1; then
        info "Останавливаем службу ${SERVICE_NAME} перед обновлением файлов..."
        systemctl stop "$SERVICE_NAME" || true
    fi

    if [[ -d "$INSTALL_DIR" ]]; then
        BACKUP_DIR="${INSTALL_DIR}.old"
        rm -rf "$BACKUP_DIR"
        mv "$INSTALL_DIR" "$BACKUP_DIR"
    fi
    mv "$stage_dir" "$INSTALL_DIR"
}

rollback_application() {
    if [[ -n "$BACKUP_DIR" && -d "$BACKUP_DIR" ]]; then
        warn "Новая версия не запустилась — возвращаем предыдущую версию..."
        rm -rf "$INSTALL_DIR"
        mv "$BACKUP_DIR" "$INSTALL_DIR"
        BACKUP_DIR=""
        systemctl restart "$SERVICE_NAME" || true
    fi
}

install_helper_commands() {
    local bin_dir="/usr/local/bin"
    install -d -m 0755 "$bin_dir"
    local wrapper="${bin_dir}/studify-recover-admin"
    {
        printf '#!/usr/bin/env bash\n'
        printf 'set -Eeuo pipefail\n'
        printf 'ENV_FILE=%q\n' "$ENV_FILE"
        printf 'APP_BIN=%q\n' "${INSTALL_DIR}/Studify"
        cat <<'EOF'
read_env_value() {
    local file="$1" key="$2" line value
    [[ -f "$file" ]] || return 0
    line="$(grep -m1 "^${key}=" "$file" || true)"
    value="${line#*=}"
    if [[ "$value" == \"*\" && "$value" == *\" ]]; then
        value="${value:1:${#value}-2}"
        value="${value//\\\"/\"}"
        value="${value//\\\\/\\}"
    fi
    printf '%s' "$value"
}
[[ -f "$ENV_FILE" ]] || { echo "Не найден ${ENV_FILE}. Сначала установите Studify." >&2; exit 1; }
CONNECTION_STRING="$(read_env_value "$ENV_FILE" "ConnectionStrings__DefaultConnection")"
DATA_DIR="$(read_env_value "$ENV_FILE" "STUDIFY_DATA_DIR")"
export ConnectionStrings__DefaultConnection="$CONNECTION_STRING"
export STUDIFY_DATA_DIR="$DATA_DIR"
export ASPNETCORE_ENVIRONMENT=Production
cd "$(dirname "$APP_BIN")"
exec "$APP_BIN" --recover-primary-admin "$@"
EOF
    } > "$wrapper"
    chown root:root "$wrapper"
    chmod 0755 "$wrapper"
}

write_service_unit() {
    info "Настраиваем systemd-службу ${SERVICE_NAME}.service..."
    local unit_file="/etc/systemd/system/${SERVICE_NAME}.service"
    local pg_dependency=0
    if [[ "$LOCAL_DB" -eq 1 ]] && systemctl cat postgresql.service >/dev/null 2>&1; then
        pg_dependency=1
    fi
    {
        printf '[Unit]\n'
        printf 'Description=Studify - учебная веб-платформа\n'
        if [[ "$pg_dependency" -eq 1 ]]; then
            printf 'After=network-online.target postgresql.service\n'
            printf 'Wants=network-online.target postgresql.service\n'
        else
            printf 'After=network-online.target\n'
            printf 'Wants=network-online.target\n'
        fi
        printf '\n[Service]\n'
        printf 'Type=simple\n'
        printf 'User=%s\n' "$SERVICE_USER"
        printf 'Group=%s\n' "$SERVICE_GROUP"
        printf 'WorkingDirectory=%s\n' "$INSTALL_DIR"
        printf 'EnvironmentFile=%s\n' "$ENV_FILE"
        printf 'ExecStart=%s/Studify\n' "$INSTALL_DIR"
        printf 'Restart=always\n'
        printf 'RestartSec=3\n'
        printf 'NoNewPrivileges=true\n'
        printf 'LimitNOFILE=65536\n'
        printf '\n[Install]\n'
        printf 'WantedBy=multi-user.target\n'
    } > "$unit_file"
    chown root:root "$unit_file"
    chmod 0644 "$unit_file"
    systemctl daemon-reload
    systemctl enable "${SERVICE_NAME}.service" >/dev/null
}

start_and_wait() {
    info "Запускаем Studify..."
    systemctl restart "$SERVICE_NAME"
    local health_url="http://127.0.0.1:${PORT}/health"
    local i
    for i in $(seq 1 60); do
        if curl -fsS --max-time 2 "$health_url" >/dev/null 2>&1; then
            return 0
        fi
        sleep 1
    done
    printf '\nОШИБКА: Studify не ответил на %s за 60 секунд.\n' "$health_url" >&2
    systemctl status "$SERVICE_NAME" --no-pager >&2 || true
    journalctl -u "$SERVICE_NAME" -n 80 --no-pager >&2 || true
    return 1
}

main() {
    parse_args "$@"
    validate_args
    check_runtime
    ENV_FILE="${CONFIG_DIR}/studify.env"
    detect_existing_config

    if [[ "$EXISTING_CONFIG" -eq 1 ]]; then
        if [[ "$DB_MODE_SET" -eq 1 || -n "$CONNECTION_STRING" || -n "$DB_PASSWORD" ]]; then
            warn "Конфигурация уже существует: параметры БД игнорируются. Для перенастройки удалите ${ENV_FILE} и запустите установщик снова."
        fi
    fi

    prepare_archive
    ensure_service_user

    if [[ "$EXISTING_CONFIG" -eq 0 ]]; then
        case "$DB_MODE" in
            auto|local)
                setup_local_database
                ;;
            external)
                setup_external_database
                ;;
        esac
        install -d -o "$SERVICE_USER" -g "$SERVICE_GROUP" -m 0750 "$DATA_DIR"
        write_env_file
    else
        install -d -o "$SERVICE_USER" -g "$SERVICE_GROUP" -m 0750 "$DATA_DIR"
    fi

    install_optional_imagemagick
    install_application
    install_helper_commands
    write_service_unit
    if ! start_and_wait; then
        rollback_application
        exit 1
    fi
    if [[ -n "$BACKUP_DIR" && -d "$BACKUP_DIR" ]]; then
        rm -rf "$BACKUP_DIR"
    fi

    printf '\n'
    info "Studify успешно установлен и запущен."
    printf '  Приложение:    %s\n' "$INSTALL_DIR"
    printf '  Данные:        %s\n' "$DATA_DIR"
    printf '  Конфигурация:  %s\n' "$ENV_FILE"
    printf '  Служба:        systemctl status %s (журнал: journalctl -u %s -f)\n' "$SERVICE_NAME" "$SERVICE_NAME"
    printf '  Адрес:         http://<IP-сервера>:%s  (откройте в браузере и пройдите /setup)\n' "$PORT"
    if [[ "$EXISTING_CONFIG" -eq 0 ]]; then
        if [[ "$DB_MODE" == "external" ]]; then
            printf '  База данных:   внешний PostgreSQL (строка подключения в %s)\n' "$ENV_FILE"
        else
            printf '  База данных:   локальный PostgreSQL, БД %s, пользователь %s (пароль в %s)\n' "$DB_NAME" "$DB_USER" "$ENV_FILE"
        fi
    fi
    printf '  Обновление:    повторный запуск этого же скрипта сохранит конфигурацию и данные.\n'
    printf '  Сброс пароля:  sudo studify-recover-admin (главный администратор)\n'
    printf '  Резервные копии: scripts/backup.sh и scripts/restore.sh из репозитория (см. DEPLOY.md).\n'
    printf '  Для HTTPS поставьте reverse proxy перед портом %s.\n' "$PORT"
}

# При запуске через `curl ... | bash` BASH_SOURCE пуст, а $0 равен bash —
# в этом случае main тоже нужно вызвать (при source скрипта из тестов — нет).
if [[ -z "${BASH_SOURCE[0]:-}" || "${BASH_SOURCE[0]}" == "$0" ]]; then
    main "$@"
fi
