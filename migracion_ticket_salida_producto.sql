-- Ticket de salida de inventario (tienda): número correlativo SIP-0001... y responsable.
-- Idempotente. Ejecutar en producción antes de desplegar este cambio.
-- OJO: también necesita salidas_producto.motivo (pendiente en prod); se incluye por seguridad.
ALTER TABLE inventario.salidas_producto ADD COLUMN IF NOT EXISTS motivo character varying(100);
ALTER TABLE inventario.salidas_producto ADD COLUMN IF NOT EXISTS ticket_numero integer;
ALTER TABLE inventario.salidas_producto ADD COLUMN IF NOT EXISTS registrado_por character varying(100);

-- Las salidas de insumos también llevan ticket (el correlativo SIP-#### se comparte con las de tienda).
ALTER TABLE inventario.salidas_insumo ADD COLUMN IF NOT EXISTS ticket_numero integer;
