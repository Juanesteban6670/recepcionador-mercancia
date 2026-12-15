# Recepcionador de mercancía

Piloto de escritorio para Windows. Busca seriales exactos en los traslados **En Tránsito** que muestra la sesión abierta de General Ledger. No usa ChatGPT, no guarda credenciales y no envía seriales a internet.

> **Estado: piloto 2.1, no apto para distribuir todavía.** La versión compila y pasa sus autopruebas. Falta validar con datos de prueba del ERP que cada coincidencia pertenece al traslado correcto. El programa no registra mercancía ni modifica inventario.

## Uso

1. Entra a General Ledger con tu propia cuenta. Abre **CMI Traslados entre Dependencias → En Tránsito**, maximiza la ventana, consulta las fechas y quita los filtros de texto en las tablas.
2. No dejes una recepción a medio marcar. Mantén visibles las columnas **N.º Traslado** y **Lote/Serial**.
3. Ejecuta `Recepcionador.exe` (o `dist\Recepcionador.exe` si lo compilaste), pega un serial por línea y pulsa **Buscar en En Tránsito**. No uses General Ledger mientras busca.
4. Revisa el número de traslado, el destino y las cantidades. Si hay varias coincidencias o la búsqueda fue parcial, verifica manualmente antes de actuar. Usa **Detener** si necesitas interrumpirla.

No se configura una sede en el programa. Usa la vista y los permisos que ya tiene el usuario. Si esa vista incluye varias bodegas, puede incluirlas en el resultado. No cambia permisos, fechas ni filtros. **No encontrado en la vista** se limita a las filas verificadas; una búsqueda parcial no descarta un serial.

Pega los seriales como texto, con los ceros iniciales. Los códigos en notación científica, por ejemplo `4,71027E+12`, deben pegarse completos desde la fuente que conserva el valor original.

## Compilar en Windows

Desde PowerShell, en la raíz del repositorio:

```powershell
.\build.ps1
```

Requiere .NET Framework 4.x con compilador de Windows y bibliotecas UI Automation. No instala dependencias ni cambia la configuración del equipo. Genera `dist\Recepcionador.exe` y ejecuta autopruebas locales con valores ficticios.

Consulta [el plan de pruebas](TESTING.md) antes de compartirlo con otra sede. El ejecutable no está firmado: TI debe revisarlo y aprobarlo antes de distribuirlo. No desactives las protecciones de Windows.

