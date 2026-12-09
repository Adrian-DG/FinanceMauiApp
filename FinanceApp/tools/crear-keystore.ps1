# Crea la clave unica de firma de Android de Mis Finanzas y la configura para compilar.
# Ejecutelo UNA sola vez (y guarde copia del keystore y de su clave en un lugar seguro):
#   powershell -ExecutionPolicy Bypass -File tools\crear-keystore.ps1
#
# - El keystore queda en %USERPROFILE%\.misfinanzas\misfinanzas.keystore (fuera del repositorio).
# - La clave se guarda en variables de entorno de su usuario (MISFINANZAS_KEYSTORE_PASS / MISFINANZAS_KEY_PASS).
# - Crea android-signing.props (ignorado por git) a partir de la plantilla.

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$dir = Join-Path $env:USERPROFILE '.misfinanzas'
$keystore = Join-Path $dir 'misfinanzas.keystore'
$alias = 'misfinanzas'

# ---- keytool (JDK)
$keytool = $null
$cmd = Get-Command keytool -ErrorAction SilentlyContinue
if ($cmd) { $keytool = $cmd.Source }
if (-not $keytool -and $env:JAVA_HOME -and (Test-Path (Join-Path $env:JAVA_HOME 'bin\keytool.exe'))) { $keytool = Join-Path $env:JAVA_HOME 'bin\keytool.exe' }
if (-not $keytool) {
    $found = Get-ChildItem 'C:\Program Files\Microsoft', 'C:\Program Files\Java', 'C:\Program Files\Eclipse Adoptium', 'C:\Program Files\Android' -Recurse -Filter keytool.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { $keytool = $found.FullName }
}
if (-not $keytool) { throw 'No se encontro keytool.exe. Instale un JDK (por ejemplo Microsoft OpenJDK 17) o agregue su carpeta bin al PATH.' }
Write-Host "Usando keytool: $keytool"

# ---- Keystore
if (Test-Path $keystore) {
    Write-Host "Ya existe $keystore : no se crea otro (reemplazarlo impediria actualizar la app instalada)." -ForegroundColor Yellow
} else {
    New-Item -ItemType Directory -Force $dir | Out-Null
    Write-Host ''
    Write-Host 'keytool le pedira una contrasena (minimo 6 caracteres) y sus datos (nombre, organizacion, pais: DO).' -ForegroundColor Cyan
    Write-Host 'Use una contrasena que no olvide: sin ella no podra publicar actualizaciones.' -ForegroundColor Cyan
    & $keytool -genkeypair -v -storetype PKCS12 -keystore $keystore -alias $alias -keyalg RSA -keysize 2048 -validity 10000
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $keystore)) { throw 'No se creo el keystore.' }
    Write-Host "Keystore creado: $keystore" -ForegroundColor Green
}

# ---- Clave en variables de entorno del usuario (PKCS12: la misma para el almacen y la llave)
Write-Host ''
$secure = Read-Host 'Escriba la contrasena del keystore para guardarla en sus variables de entorno (Enter para omitir)' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try { $plain = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
if ($plain) {
    [Environment]::SetEnvironmentVariable('MISFINANZAS_KEYSTORE_PASS', $plain, 'User')
    [Environment]::SetEnvironmentVariable('MISFINANZAS_KEY_PASS', $plain, 'User')
    Write-Host 'Variables MISFINANZAS_KEYSTORE_PASS y MISFINANZAS_KEY_PASS guardadas (cierre y vuelva a abrir Visual Studio / la terminal).' -ForegroundColor Green
}
$plain = $null

# ---- android-signing.props
$props = Join-Path $project 'android-signing.props'
if (-not (Test-Path $props)) {
    Copy-Item (Join-Path $project 'android-signing.props.example') $props
    Write-Host "Configuracion creada: $props" -ForegroundColor Green
}

Write-Host ''
Write-Host 'Listo. Desde ahora todas las compilaciones de Android (Debug y Release) se firman con esta clave.' -ForegroundColor Green
Write-Host "IMPORTANTE: guarde una copia de $keystore y de su contrasena (por ejemplo en un gestor de contrasenas)." -ForegroundColor Yellow
Write-Host 'Si la pierde, las nuevas versiones no podran instalarse encima de la actual.' -ForegroundColor Yellow
