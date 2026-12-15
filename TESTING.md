# Validación del piloto v3

## Autoprueba sin ERP
`.\build.ps1` compila y ejecuta `Recepcionador.exe --autoprueba`. Comprueba coincidencias únicas, duplicadas, ya recibidas, cantidades no unitarias, cobertura parcial y cambios inesperados en casillas/cantidades. No inicia el ERP ni registra mercancía.

## Validación pendiente en un ERP de pruebas autorizado
- [ ] Desde la ventana habitual, verifica manualmente que la búsqueda completa ubique seriales de dos traslados distintos, incluido un serial ausente. Prueba también con otra sede y bodega.
- [ ] Intenta recibir con otro traslado activo, un filtro aplicado y un borrador previo. Cada caso debe abortar antes de marcar o guardar.
- [ ] En un traslado ficticio con dos coincidencias exactas y una unidad ajena, confirma el lote y comprueba que solo queden marcadas las dos filas del plan, que la ajena quede sin tocar y que el comprobante registre exactamente las dos unidades.
- [ ] Comprueba el caso de una tabla con desplazamiento. Si el ERP no expone un total verificable, el programa debe detenerse sin marcar.
- [ ] Comprueba fallos antes y después de Guardar; nunca se debe repetir automáticamente. Si queda un borrador, revísalo o cancélalo manualmente.
- [ ] Cierra el comprobante sin imprimir y repite la búsqueda. Las unidades ya recibidas no deben volver a quedar elegibles. Repite en otro traslado.
- [ ] Usa solo capturas anonimizadas y datos sintéticos; no adjuntes información de inventario ni de acceso al repositorio.
