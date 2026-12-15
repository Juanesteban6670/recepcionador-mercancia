# Recepcionador de mercancía para Windows

Piloto v3.1. Busca coincidencias exactas en **En Tránsito** y agrega recepción por traslado, previa confirmación. No usa ChatGPT, redes ni credenciales guardadas. **Pasa autopruebas con datos ficticios; el flujo de Guardar requiere validación en un ERP de pruebas antes de usarlo con inventario real.**

## Uso en un entorno de pruebas autorizado

1. En General Ledger, abre **CMI Traslados entre Dependencias → En Tránsito** y consulta las fechas correspondientes. Maximiza la ventana, quita los filtros de texto y deja visibles las columnas de **Documentos** y **Artículos**. No dejes una recepción iniciada.
2. Abre `Recepcionador.exe`. Pega los seriales completos como texto, uno por línea, y pulsa **Buscar en En Tránsito**. El programa busca en los traslados de tu sesión; no hay que indicarle dónde buscar ni cambiar la sede o bodega en el programa. No uses el ERP mientras busca.
3. Con una búsqueda **completa**, selecciona un resultado del traslado que quieres recibir. Deja ese traslado activo también en General Ledger; en **Documentos** haz clic en su número. Pulsa **Recibir traslado seleccionado…** y coteja el traslado, el destino, el número de unidades y los seriales. Si todo coincide, pulsa **Guardar recepción**; si no, cancela.
4. El programa vuelve a cotejar el traslado y las cantidades, marca una unidad por coincidencia elegible, comprueba todas las casillas y usa **Recibir Traslado → Guardar**. No cambia fecha, remisión ni flete. Revisa el comprobante y cierra **Vista previa** sin imprimir. Verifica el estado en General Ledger antes de volver a buscar o continuar con otro traslado.
5. La búsqueda parcial bloquea el guardado. Los seriales ausentes, ambiguos, ya recibidos, con formato inválido o con cantidades distintas de una unidad pendiente no entran en el guardado. Si el ERP no expone todas las filas de Artículos para comprobarlas, amplía esa tabla o usa el flujo manual.

**Si hubo un error después de marcar:** no cambies de traslado con casillas pendientes. Si no se intentó guardar, revisa o cancela el borrador en el ERP antes de reiniciar el programa. Si ya se pulsó Guardar y el resultado es incierto, no lo repitas: comprueba el registro o el comprobante primero.

## Verificar sin modificar inventario

Ejecuta `.\dist\Recepcionador.exe --solo-validar` desde PowerShell. Haz una búsqueda, selecciona el traslado y usa **Validar traslado seleccionado…**. Este modo verifica las filas y el enlace de recepción, pero no marca casillas, no abre el diálogo de recepción y no pulsa Guardar.

## Compilar

En Windows, desde la carpeta del proyecto ejecuta `.\build.ps1` en PowerShell. Requiere .NET Framework 4.x con compilador y bibliotecas de UI Automation. El comando genera `dist\Recepcionador.exe` y ejecuta autopruebas que no abren ni modifican el ERP. El ejecutable no está firmado; consulta con TI antes de distribuirlo. No desactives las protecciones de Windows.

La [lista de validación](TESTING.md) es obligatoria antes de usar el guardado con inventario real.
