# ChronoPlay

**ChronoPlay 1.1.0** es una aplicación de escritorio para administrar la operación diaria de un centro de entretenimiento con consolas.

## Funciones

- Administración de consolas, sesiones, tiempos de juego y tarifas.
- Inicio de sesión y administración de usuarios.
- Inventario de productos, proveedores, compras y ventas.
- Registro de movimientos de caja, gastos y cortes diarios.
- Historial de actividad y reportes diarios y mensuales.
- Base de datos local SQLite en la versión publicada.

## Requisitos

- Windows 10 o Windows 11 de 64 bits.
- Para ejecutar la publicación autónoma, no hace falta instalar .NET por separado.
- Para compilar desde el código fuente: .NET 10 SDK y Visual Studio 2026 con las herramientas de escritorio .NET/WPF.

## Descargar e instalar

Descarga el instalador minimalista, el paquete portátil ZIP para Windows x64 y sus sumas SHA-256 desde [Releases](https://github.com/KrizMet66/ChronoPlay/releases/latest). La instalación es por usuario y no requiere privilegios de administrador ni instalar .NET.

El instalador crea un acceso directo en el menú Inicio; el acceso directo del escritorio es opcional. Al desinstalar se quita la aplicación, pero se conservan los datos del usuario.

## Ejecutar y conservar los datos

La aplicación publicada guarda su base de datos en:

```text
%LOCALAPPDATA%\ChronoPlay\ChronoPlay.db
```

Esta ruta pertenece al usuario de Windows que inicia ChronoPlay. Para abrir una instalación y sus datos existentes, ejecuta la aplicación con la misma cuenta de Windows. Cambiar de cuenta cambia la carpeta `AppData\Local` utilizada.

Los registros no se guardan junto al ejecutable ni se eliminan al desinstalar. Antes de reemplazar una instalación, cierra ChronoPlay y conserva una copia de `ChronoPlay.db` y de la carpeta `%LOCALAPPDATA%\ChronoPlay`.

Al iniciar, la versión publicada comprueba `PRAGMA user_version` en modo de solo lectura antes de abrir o inicializar la base. Si la base es de una versión más nueva, muestra un aviso y cierra sin modificarla. Para versiones compatibles, aplica en orden las migraciones SQLite pendientes. La migración 1 agrega de forma idempotente tablas/columnas históricas que falten y crea índices de fecha; solo realiza cambios aditivos. Antes de migrar una base existente, obtiene un respaldo consistente mediante la API de backup de SQLite (también si la base usa WAL), lo vuelve a abrir, verifica `integrity_check` y contrasta las filas de las tablas principales. Conserva los cinco respaldos más recientes y ofrece restaurarlo si falla la migración. Los resultados y conteos verificados se registran en `%LOCALAPPDATA%\ChronoPlay\Logs\migrations.log`. Las futuras migraciones deben añadirse con el siguiente número, dentro de una transacción, sin borrar ni renombrar datos.

El límite de 30 días se aplica únicamente a lo que muestra la ventana Historial. Las sesiones y movimientos financieros no se eliminan automáticamente y permanecen disponibles para reportes diarios/mensuales y cortes de caja.

En el primer inicio de una instalación sin base de datos se crea la base local y se solicita crear la cuenta administradora inicial. No se configura una contraseña predeterminada. Las contraseñas se almacenan con PBKDF2-HMAC-SHA256, 600 000 iteraciones y una sal aleatoria única por usuario. Al iniciar, las contraseñas antiguas en texto claro se convierten en hashes sin eliminar usuarios ni otros datos; dejar vacío el campo de contraseña al editar un usuario conserva la contraseña actual.

> La configuración de desarrollo (`Debug`) usa SQL Server LocalDB. La publicación (`Release`) usa SQLite. No se asume que los datos de LocalDB se migran automáticamente a SQLite.

## Verificación automática

Desde la raíz del repositorio, ejecuta las verificaciones aisladas con:

```powershell
dotnet run --project .\tests\ChronoPlay.Verification\ChronoPlay.Verification.csproj
```

Usa bases temporales que se eliminan al terminar; no abre la base del usuario. Comprueba totales diarios contra ventas y corte de caja, día vacío, datos de más de 30 días, resultado mensual, respaldo WAL e integridad/conteos, idempotencia de migraciones, rechazo de una versión futura y comportamiento de reloj/diálogos de finalización ante ticks retrasados y expiraciones simultáneas.

## Compilar

Desde la raíz del repositorio:

```powershell
dotnet restore .\ChronoPlay\ChronoPlay.csproj
dotnet build .\ChronoPlay\ChronoPlay.csproj --configuration Release
```

Para publicar un ejecutable autónomo de Windows x64 con el icono de ChronoPlay:

```powershell
dotnet publish .\ChronoPlay\ChronoPlay.csproj --configuration Release -p:PublishProfile=Release-win-x64
```

El archivo generado queda en:

```text
ChronoPlay\bin\Release\net10.0-windows\win-x64\publish\ChronoPlay.exe
```

Para crear localmente el instalador (requiere [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DAppVersion=1.1.0 .\installer\ChronoPlay.iss
```

El instalador se genera en `artifacts\ChronoPlay-Setup-1.1.0-win-x64.exe`. El paquete se crea con [Inno Setup](https://jrsoftware.org/isinfo.php).

## Publicar una actualización

La rama `main` es la rama estable. Para cada versión:

1. Actualiza `Version`, `AssemblyVersion`, `FileVersion` e `InformationalVersion` en `ChronoPlay/ChronoPlay.csproj`.
2. Integra los cambios y envíalos a `main`.
3. Crea y sube una etiqueta que coincida exactamente con la versión, por ejemplo `v1.1.1`:

   ```powershell
   git tag -a v1.1.1 -m "ChronoPlay 1.1.1"
   git push origin v1.1.1
   ```

GitHub Actions compila con el perfil `Release-win-x64`, crea el instalador y el paquete `ChronoPlay-v<versión>-win-x64.zip`, y publica ambos, el ejecutable portátil y el manifiesto SHA-256 en GitHub Releases. El instalador solo actualiza el ejecutable en la carpeta de programas del usuario; la base permanece en `%LOCALAPPDATA%`. El flujo valida que la etiqueta y la versión del proyecto coincidan.

## Estructura

- `ChronoPlay/Views`: ventanas y pantallas WPF.
- `ChronoPlay/Controls`: controles reutilizables.
- `ChronoPlay/Services`: lógica de aplicación y acceso a datos.
- `ChronoPlay/Data`: configuración de base de datos y rutas locales.
- `ChronoPlay/Models`: entidades de la aplicación.
- `ChronoPlay/Migrations`: historial de cambios del modelo de datos.
- `ChronoPlay/Themes`: estilos, colores e iconos de interfaz.

## Fuentes

Las fuentes Orbitron, Chakra Petch y Share Tech Mono son opcionales. Consulta [`ChronoPlay/Fonts/README.txt`](ChronoPlay/Fonts/README.txt) para los requisitos de licencia e integración. Si no están instaladas, la interfaz utiliza fuentes de respaldo.
