param(
    [string]$ConnectionString = $env:ConnectionStrings__DefaultConnection,
    [string]$OutputDirectory = (Join-Path (Get-Location) "backups")
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($ConnectionString)) {
    throw "Укажите -ConnectionString или переменную окружения ConnectionStrings__DefaultConnection."
}

if (-not (Get-Command pg_dump -ErrorAction SilentlyContinue)) {
    throw "pg_dump не найден в PATH. Установите PostgreSQL client tools."
}

$builder = [System.Data.Common.DbConnectionStringBuilder]::new()
$builder.ConnectionString = $ConnectionString

$hostValue = $builder["Host"]
$portValue = if ($builder["Port"]) { $builder["Port"] } else { "5432" }
$databaseValue = $builder["Database"]
$userValue = $builder["Username"]
$passwordValue = $builder["Password"]

if (-not $hostValue -or -not $databaseValue -or -not $userValue) {
    throw "В строке подключения должны быть Host, Database и Username."
}

if (-not (Test-Path -LiteralPath $OutputDirectory)) {
    New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$outputPath = Join-Path $OutputDirectory "studify-$timestamp.dump"

$previousPassword = $env:PGPASSWORD
try {
    if ($passwordValue) {
        $env:PGPASSWORD = [string]$passwordValue
    }

    & pg_dump -h ([string]$hostValue) -p ([string]$portValue) -U ([string]$userValue) -d ([string]$databaseValue) -Fc -f $outputPath
    if ($LASTEXITCODE -ne 0) {
        throw "pg_dump завершился с кодом $LASTEXITCODE."
    }
}
finally {
    if ($null -eq $previousPassword) {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    } else {
        $env:PGPASSWORD = $previousPassword
    }
}

if (-not (Test-Path -LiteralPath $outputPath) -or (Get-Item -LiteralPath $outputPath).Length -eq 0) {
    throw "Дамп не создан или пуст: $outputPath"
}

Write-Output "Резервная копия: $outputPath"
