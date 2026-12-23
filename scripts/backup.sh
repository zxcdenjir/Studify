#!/usr/bin/env bash
# Studify — резервная копия для Linux (systemd-установка или Docker/внешняя БД).
#
# Создаёт каталог studify-backup-YYYYMMDD-HHMMSS:
#   database.dump   — дамп PostgreSQL (pg_dump -Fc)
#   data.tar.gz     — каталог данных STUDIFY_DATA_DIR (загрузки, ключи, миниатюры)
#   manifest.txt    — сведения о копии
#   SHA256SUMS      — контрольные суммы файлов
#
# Примеры:
#   sudo studify-backup.sh
#   sudo studify-backup.sh --output /mnt/backups/studify --keep 14
#   studify-backup.sh --env-file /etc/studify/studify.env --no-data

set -Eeuo pipefail

ENV_FILE="${STUDIFY_ENV_FILE:-/etc/studify/studify.env}"
CONNECTION_STRING="${ConnectionStrings__DefaultConnection:-}"
DATA_DIR="${STUDIFY_DATA_DIR:-}"
OUTPUT_DIR=""
KEEP="7"
INCLUDE_DATA=1
TIMESTAMP="$(date -u +%Y%m%d-%H%M%S)"

DB_HOST=""
DB_PORT="5432"
DB_NAME=""
DB_USER=""
DB_PASSWORD=""

info() { printf '\033[1;34m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m[!]\033[0m %s\n' "$*" >&2; }
die() { printf '\033[1;31mОШИБКА:\033[0m %s\n' "$*" >&2; exit 1; }

usage() {
    cat <<'EOF'
Резервная копия Studify (PostgreSQL + каталог данных)

Использование:
  sudo ./scripts/backup.sh [параметры]

Параметры:
  --env-file PATH   Файл конфигурации Studify (по умолчанию /etc/studify/studify.env).
  --output DIR      Каталог для резервных копий (по умолчанию /var/backups/studify).
  --keep N          Сколько последних копий хранить (по умолчанию 7; 0 — не удалять).
  --no-data         Не архивировать каталог данных, только базу данных.
  -h, --help        Эта справка.

Строка подключения берётся из ConnectionStrings__DefaultConnection в env-файле
или из переменных окружения. Для локального PostgreSQL достаточно запустить от root:
  sudo ./scripts/backup.sh
EOF
}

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

parse_args() {
    while [[ $# -gt 0 ]]; do
        case "$1" in
            --env-file)
                [[ $# -ge 2 ]] || die "Для --env-file требуется значение."
                ENV_FILE="$2"
                shift 2
                ;;
            --output)
                [[ $# -ge 2 ]] || die "Для --output требуется значение."
                OUTPUT_DIR="$2"
                shift 2
                ;;
            --keep)
                [[ $# -ge 2 ]] || die "Для --keep требуется значение."
                KEEP="$2"
                shift 2
                ;;
            --no-data)
                INCLUDE_DATA=0
                shift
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

load_config() {
    if [[ -z "$CONNECTION_STRING" && -f "$ENV_FILE" ]]; then
        CONNECTION_STRING="$(read_env_value "$ENV_FILE" "ConnectionStrings__DefaultConnection")"
    fi
    if [[ -z "$DATA_DIR" && -f "$ENV_FILE" ]]; then
        DATA_DIR="$(read_env_value "$ENV_FILE" "STUDIFY_DATA_DIR")"
    fi
    if [[ -z "$CONNECTION_STRING" ]]; then
        die "Не найдена строка подключения. Укажите --env-file с ConnectionStrings__DefaultConnection или задайте переменную окружения."
    fi

    local part key value parts
    IFS=';' read -ra parts <<< "$CONNECTION_STRING"
    for part in "${parts[@]}"; do
        [[ "$part" == *=* ]] || continue
        key="$(printf '%s' "${part%%=*}" | tr '[:upper:]' '[:lower:]' | tr -d ' ')"
        value="${part#*=}"
        case "$key" in
            host|server) DB_HOST="$value" ;;
            port) DB_PORT="$value" ;;
            database|db) DB_NAME="$value" ;;
            username|user|userid) DB_USER="$value" ;;
            password|pwd) DB_PASSWORD="$value" ;;
        esac
    done

    [[ -n "$DB_HOST" ]] || die "В строке подключения не найден Host."
    [[ -n "$DB_NAME" ]] || die "В строке подключения не найден Database."
    [[ -n "$DB_USER" ]] || die "В строке подключения не найден Username."
    [[ "$KEEP" =~ ^[0-9]+$ ]] || die "Параметр --keep должен быть целым числом."
}

main() {
    parse_args "$@"
    load_config

    if [[ -z "$OUTPUT_DIR" ]]; then
        if [[ "${EUID:-$(id -u)}" -eq 0 ]]; then
            OUTPUT_DIR="/var/backups/studify"
        else
            OUTPUT_DIR="$(pwd)/backups"
        fi
    fi

    command -v pg_dump >/dev/null 2>&1 || die "Не найден pg_dump. Установите postgresql-client."
    if [[ "$INCLUDE_DATA" -eq 1 && -n "$DATA_DIR" && ! -d "$DATA_DIR" ]]; then
        warn "Каталог данных не найден (${DATA_DIR}) — архивируем только базу данных."
        INCLUDE_DATA=0
    fi

    install -d -m 0700 "$OUTPUT_DIR"
    local work_dir target_dir
    work_dir="$(mktemp -d "${OUTPUT_DIR}/.backup-${TIMESTAMP}.XXXXXX")"
    target_dir="${OUTPUT_DIR}/studify-backup-${TIMESTAMP}"

    cleanup() {
        if [[ -n "${work_dir:-}" && -d "$work_dir" ]]; then
            rm -rf "$work_dir"
        fi
    }
    trap cleanup EXIT

    info "Сохраняем базу данных ${DB_NAME} (${DB_HOST}:${DB_PORT})..."
    local previous_password="${PGPASSWORD:-}"
    if [[ -n "$DB_PASSWORD" ]]; then
        export PGPASSWORD="$DB_PASSWORD"
    fi
    if ! pg_dump --host="$DB_HOST" --port="$DB_PORT" --username="$DB_USER" --dbname="$DB_NAME" \
        --format=custom --no-owner --no-privileges --file="${work_dir}/database.dump"; then
        if [[ -n "$previous_password" ]]; then export PGPASSWORD="$previous_password"; else unset PGPASSWORD || true; fi
        die "pg_dump завершился с ошибкой."
    fi
    if [[ -n "$previous_password" ]]; then export PGPASSWORD="$previous_password"; else unset PGPASSWORD || true; fi
    [[ -s "${work_dir}/database.dump" ]] || die "Дамп базы данных пуст."

    if [[ "$INCLUDE_DATA" -eq 1 ]]; then
        info "Архивируем каталог данных ${DATA_DIR}..."
        local data_parent data_base
        data_parent="$(dirname "$DATA_DIR")"
        data_base="$(basename "$DATA_DIR")"
        tar --exclude="${DATA_DIR}/.tmp" -czf "${work_dir}/data.tar.gz" -C "$data_parent" "$data_base" \
            || die "Не удалось архивировать каталог данных."
    fi

    {
        printf 'Studify backup\n'
        printf 'Created (UTC): %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
        printf 'Database host: %s\n' "$DB_HOST"
        printf 'Database port: %s\n' "$DB_PORT"
        printf 'Database name: %s\n' "$DB_NAME"
        printf 'Database user: %s\n' "$DB_USER"
        printf 'Data dir: %s\n' "${DATA_DIR:-"—"}"
        printf 'Data included: %s\n' "$([[ "$INCLUDE_DATA" -eq 1 ]] && echo yes || echo no)"
        printf 'Hostname: %s\n' "$(hostname 2>/dev/null || echo unknown)"
    } > "${work_dir}/manifest.txt"

    (
        cd "$work_dir"
        : > SHA256SUMS
        for file in database.dump data.tar.gz manifest.txt; do
            [[ -f "$file" ]] || continue
            if command -v sha256sum >/dev/null 2>&1; then
                sha256sum "$file" >> SHA256SUMS
            elif command -v shasum >/dev/null 2>&1; then
                shasum -a 256 "$file" >> SHA256SUMS
            else
                rm -f SHA256SUMS
                break
            fi
        done
        chmod 0600 database.dump manifest.txt SHA256SUMS 2>/dev/null || true
        if [[ -f data.tar.gz ]]; then
            chmod 0600 data.tar.gz
        fi
    )

    if [[ -e "$target_dir" ]]; then
        die "Каталог резервной копии уже существует: ${target_dir}. Повторите через секунду."
    fi
    mv "$work_dir" "$target_dir"
    work_dir=""
    chmod 0700 "$target_dir"

    if [[ "$KEEP" -gt 0 ]]; then
        local count=0 dir
        while IFS= read -r dir; do
            [[ -n "$dir" ]] || continue
            count=$((count + 1))
            if (( count > KEEP )); then
                info "Удаляем старую копию: ${dir}"
                rm -rf "$dir"
            fi
        done < <(find "$OUTPUT_DIR" -maxdepth 1 -mindepth 1 -type d -name 'studify-backup-*' -printf '%T@ %p\n' 2>/dev/null \
            | sort -rn | cut -d' ' -f2-)
    fi

    info "Резервная копия создана: ${target_dir}"
}

main "$@"
