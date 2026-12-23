#!/usr/bin/env bash
# Studify — восстановление из резервной копии, созданной scripts/backup.sh.
#
# Восстанавливает базу данных PostgreSQL и (если есть) каталог данных
# STUDIFY_DATA_DIR, затем запускает systemd-службу и проверяет /health.
# Перед восстановлением текущие данные сохраняются рядом:
#   БД  -> /var/backups/studify/pre-restore-<время>.dump
#   данные -> <STUDIFY_DATA_DIR>.pre-restore-<время>
#
# Пример:
#   sudo ./scripts/restore.sh --from /var/backups/studify/studify-backup-20260101-030000

set -Eeuo pipefail

ENV_FILE="${STUDIFY_ENV_FILE:-/etc/studify/studify.env}"
CONNECTION_STRING="${ConnectionStrings__DefaultConnection:-}"
DATA_DIR="${STUDIFY_DATA_DIR:-}"
SERVICE_NAME="${STUDIFY_SERVICE_NAME:-studify}"
BACKUP_DIR=""
ASSUME_YES=0
START_SERVICE=1
RESTORE_DATA=1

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
Восстановление Studify из резервной копии (scripts/backup.sh)

Использование:
  sudo ./scripts/restore.sh --from DIR [параметры]

Параметры:
  --from DIR        Каталог резервной копии studify-backup-YYYYMMDD-HHMMSS.
  --env-file PATH   Файл конфигурации Studify (по умолчанию /etc/studify/studify.env).
  --service NAME    Имя systemd-службы (по умолчанию studify; пустое — не управлять службой).
  --db-only         Восстановить только базу данных, каталог данных не трогать.
  --no-start        Не запускать службу после восстановления.
  --yes             Не задавать вопросов (для cron/автоматизации).
  -h, --help        Эта справка.

ВНИМАНИЕ: текущие данные в БД и каталоге данных будут заменены данными из копии.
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
            --from)
                [[ $# -ge 2 ]] || die "Для --from требуется значение."
                BACKUP_DIR="$2"
                shift 2
                ;;
            --env-file)
                [[ $# -ge 2 ]] || die "Для --env-file требуется значение."
                ENV_FILE="$2"
                shift 2
                ;;
            --service)
                [[ $# -ge 2 ]] || die "Для --service требуется значение."
                SERVICE_NAME="$2"
                shift 2
                ;;
            --db-only)
                RESTORE_DATA=0
                shift
                ;;
            --no-start)
                START_SERVICE=0
                shift
                ;;
            --yes|-y)
                ASSUME_YES=1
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
    [[ -n "$BACKUP_DIR" ]] || die "Укажите каталог резервной копии: --from DIR."
    [[ -d "$BACKUP_DIR" ]] || die "Каталог резервной копии не найден: ${BACKUP_DIR}"
    [[ -s "${BACKUP_DIR}/database.dump" ]] || die "В копии нет файла database.dump."

    if [[ -z "$CONNECTION_STRING" && -f "$ENV_FILE" ]]; then
        CONNECTION_STRING="$(read_env_value "$ENV_FILE" "ConnectionStrings__DefaultConnection")"
    fi
    if [[ -z "$DATA_DIR" && -f "$ENV_FILE" ]]; then
        DATA_DIR="$(read_env_value "$ENV_FILE" "STUDIFY_DATA_DIR")"
    fi
    if [[ -z "$DATA_DIR" && -d "/var/lib/studify" ]]; then
        DATA_DIR="/var/lib/studify"
    fi
    [[ -n "$CONNECTION_STRING" ]] || die "Не найдена строка подключения. Укажите --env-file или задайте ConnectionStrings__DefaultConnection."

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

    if [[ "$RESTORE_DATA" -eq 1 && ! -f "${BACKUP_DIR}/data.tar.gz" ]]; then
        warn "В копии нет data.tar.gz — восстанавливаем только базу данных."
        RESTORE_DATA=0
    fi
    if [[ "$RESTORE_DATA" -eq 1 && -z "$DATA_DIR" ]]; then
        die "Не удалось определить STUDIFY_DATA_DIR для восстановления каталога данных."
    fi
}

verify_checksums() {
    [[ -f "${BACKUP_DIR}/SHA256SUMS" ]] || { warn "Файл SHA256SUMS отсутствует — пропускаем проверку."; return 0; }
    command -v sha256sum >/dev/null 2>&1 || command -v shasum >/dev/null 2>&1 \
        || { warn "Нет sha256sum/shasum — пропускаем проверку."; return 0; }
    info "Проверяем контрольные суммы резервной копии..."
    if command -v sha256sum >/dev/null 2>&1; then
        (cd "$BACKUP_DIR" && sha256sum -c SHA256SUMS >/dev/null) || die "Контрольные суммы не совпали — копия повреждена."
    else
        (cd "$BACKUP_DIR" && shasum -a 256 -c SHA256SUMS >/dev/null) || die "Контрольные суммы не совпали — копия повреждена."
    fi
}

confirm() {
    if [[ "$ASSUME_YES" -eq 1 ]]; then
        return 0
    fi
    printf 'Текущие данные в БД %s и каталоге %s будут заменены.\n' "$DB_NAME" "${DATA_DIR:-—}"
    printf 'Продолжить? [y/N]: '
    local answer
    read -r answer || true
    case "$answer" in
        y|Y|yes|YES|д|Д|да|ДА) return 0 ;;
        *) die "Восстановление отменено." ;;
    esac
}

stop_service() {
    if [[ -n "$SERVICE_NAME" ]] && command -v systemctl >/dev/null 2>&1 \
        && systemctl cat "${SERVICE_NAME}.service" >/dev/null 2>&1; then
        info "Останавливаем службу ${SERVICE_NAME}..."
        systemctl stop "$SERVICE_NAME" || true
    fi
}

service_user() {
    local unit_file="/etc/systemd/system/${SERVICE_NAME}.service" user
    if [[ -n "$SERVICE_NAME" && -f "$unit_file" ]]; then
        user="$(sed -n 's/^User=//p' "$unit_file" | head -n1)"
        if [[ -n "$user" ]]; then
            printf '%s' "$user"
            return 0
        fi
    fi
    printf '%s' "${STUDIFY_SERVICE_USER:-studify}"
}

restore_database() {
    info "Восстанавливаем базу данных ${DB_NAME} (${DB_HOST}:${DB_PORT})..."
    command -v pg_restore >/dev/null 2>&1 || die "Не найден pg_restore. Установите postgresql-client."

    local previous_password="${PGPASSWORD:-}"
    if [[ -n "$DB_PASSWORD" ]]; then
        export PGPASSWORD="$DB_PASSWORD"
    fi

    local db_ok=1
    if command -v pg_dump >/dev/null 2>&1; then
        local safety_dir="/var/backups/studify"
        if install -d -m 0700 "$safety_dir" 2>/dev/null; then
            local safety_dump="${safety_dir}/pre-restore-$(date -u +%Y%m%d-%H%M%S).dump"
            if pg_dump --host="$DB_HOST" --port="$DB_PORT" --username="$DB_USER" --dbname="$DB_NAME" \
                --format=custom --no-owner --no-privileges --file="$safety_dump" 2>/dev/null; then
                info "Текущая БД сохранена: ${safety_dump}"
            else
                warn "Не удалось сохранить текущую БД перед восстановлением (продолжаем)."
                rm -f "$safety_dump"
            fi
        fi
    fi

    if ! pg_restore --host="$DB_HOST" --port="$DB_PORT" --username="$DB_USER" --dbname="$DB_NAME" \
        --clean --if-exists --no-owner --no-privileges --single-transaction --exit-on-error \
        "${BACKUP_DIR}/database.dump"; then
        db_ok=0
    fi

    if [[ -n "$previous_password" ]]; then export PGPASSWORD="$previous_password"; else unset PGPASSWORD || true; fi
    [[ "$db_ok" -eq 1 ]] || die "pg_restore завершился с ошибкой. Текущие данные не изменены (транзакция отменена)."
}

restore_files() {
    [[ "$RESTORE_DATA" -eq 1 ]] || return 0
    info "Восстанавливаем каталог данных ${DATA_DIR}..."

    local parent base ts extracted old_dir
    parent="$(dirname "$DATA_DIR")"
    base="$(basename "$DATA_DIR")"
    ts="$(date -u +%Y%m%d-%H%M%S)"
    extracted="$(mktemp -d "${parent}/.studify-restore-${ts}.XXXXXX")"

    if ! tar -xzf "${BACKUP_DIR}/data.tar.gz" -C "$extracted"; then
        rm -rf "$extracted"
        die "Не удалось распаковать data.tar.gz."
    fi
    if [[ ! -d "${extracted}/${base}" ]]; then
        # Архив мог быть создан из другого имени каталога — берём единственный каталог верхнего уровня.
        local entry
        entry="$(find "$extracted" -mindepth 1 -maxdepth 1 -type d | head -n1)"
        if [[ -n "$entry" ]]; then
            mv "$entry" "${extracted}/${base}"
        else
            rm -rf "$extracted"
            die "В архиве данных нет каталога."
        fi
    fi

    if [[ -d "$DATA_DIR" ]]; then
        old_dir="${DATA_DIR}.pre-restore-${ts}"
        mv "$DATA_DIR" "$old_dir"
        info "Прежний каталог данных сохранён: ${old_dir}"
    fi
    mv "${extracted}/${base}" "$DATA_DIR"
    rmdir "$extracted" 2>/dev/null || rm -rf "$extracted"

    local user group
    user="$(service_user)"
    if id -u "$user" >/dev/null 2>&1; then
        group="$(id -gn "$user")"
        chown -R "${user}:${group}" "$DATA_DIR"
        chmod 0750 "$DATA_DIR"
    else
        warn "Пользователь службы ${user} не найден — владелец каталога данных не изменён."
    fi
}

start_and_check() {
    if [[ "$START_SERVICE" -ne 1 || -z "$SERVICE_NAME" ]] \
        || ! command -v systemctl >/dev/null 2>&1 \
        || ! systemctl cat "${SERVICE_NAME}.service" >/dev/null 2>&1; then
        return 0
    fi

    info "Запускаем службу ${SERVICE_NAME}..."
    systemctl restart "$SERVICE_NAME"
    local port health_url i
    port="$(read_env_value "$ENV_FILE" "ASPNETCORE_URLS" 2>/dev/null | sed -n 's/.*:\([0-9][0-9]*\)\/\{0,1\}$/\1/p' | head -n1)"
    [[ -n "$port" ]] || port="8080"
    health_url="http://127.0.0.1:${port}/health"
    for i in $(seq 1 60); do
        if curl -fsS --max-time 2 "$health_url" >/dev/null 2>&1; then
            info "Служба запущена, ${health_url} отвечает."
            return 0
        fi
        sleep 1
    done
    warn "Служба не ответила на ${health_url} за 60 секунд. Проверьте: journalctl -u ${SERVICE_NAME} -n 80"
    return 1
}

main() {
    parse_args "$@"
    load_config
    verify_checksums
    confirm
    stop_service
    restore_database
    restore_files
    start_and_check || exit 1
    info "Восстановление завершено."
}

main "$@"
