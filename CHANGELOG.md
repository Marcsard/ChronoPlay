# Registro de cambios de ChronoPlay

## [1.1.1] - 2026-12-01

- Seguridad: contraseñas almacenadas con PBKDF2-HMAC-SHA256 y una sal única por usuario; conversión compatible con cuentas existentes.
- Historial: consulta por día, filtros y totales diarios; se pueden eliminar registros de origen con ajustes de caja e inventario protegidos.
- Inventario: reposición registrada junto con stock y caja; las ventas guardan producto y cantidad, incluidas las ventas de varias unidades.
- Datos: migración aditiva compatible con SQLite y LocalDB, precedida de respaldo verificado.
- Interfaz: se refinó la distribución de Configuración y se aclaró el costo unitario inicial del producto.

## [1.1.0] - 2026-11-30

- Nuevo: transferir tiempo entre estaciones respetando la tarifa de cada una.
- Nuevo: controles extra con precio configurable.
- Nuevo: reportes por día; se conserva la vista mensual.
- Mejora: las sesiones ya no se eliminan automáticamente a los 30 días; el Historial solo filtra la vista.
- Mejora: actualización segura de la base de datos con respaldo automático verificado.
- Corrección: los cronómetros ya no se congelan al terminar una sesión de tiempo fijo.

## [1.0.0] - 2026-11-24

- Primera versión publicada para administrar consolas, sesiones, usuarios, inventario, proveedores, ventas y movimientos de caja.
- Incluyó historial de actividad, reportes mensuales, cortes diarios y base local SQLite.
- Instalador por usuario para Windows x64 y ejecutable autónomo.
