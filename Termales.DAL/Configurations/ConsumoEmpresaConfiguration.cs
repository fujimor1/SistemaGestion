using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Termales.Entities.Models;

namespace Termales.DAL.Configurations;

public class ConsumoEmpresaConfiguration : IEntityTypeConfiguration<ConsumoEmpresa>
{
    public void Configure(EntityTypeBuilder<ConsumoEmpresa> builder)
    {
        builder.ToTable("consumos_empresa");
        builder.HasKey(c => c.ConsumoEmpresaId);
        builder.Property(c => c.ConsumoEmpresaId).HasColumnName("consumo_empresa_id");
        builder.Property(c => c.ClienteId).HasColumnName("cliente_id");
        builder.Property(c => c.Fecha).HasColumnName("fecha");
        builder.Property(c => c.Area).HasColumnName("area").HasMaxLength(20).IsRequired();
        builder.Property(c => c.ReferenciaTipo).HasColumnName("referencia_tipo").HasMaxLength(20).IsRequired();
        builder.Property(c => c.ReferenciaId).HasColumnName("referencia_id");
        builder.Property(c => c.Descripcion).HasColumnName("descripcion").HasMaxLength(300).IsRequired();
        builder.Property(c => c.Cantidad).HasColumnName("cantidad");
        builder.Property(c => c.PrecioUnitario).HasColumnName("precio_unitario").HasPrecision(12, 2);
        builder.Property(c => c.Total).HasColumnName("total").HasPrecision(12, 2);
        builder.Property(c => c.RegistradoPor).HasColumnName("registrado_por").HasMaxLength(150).IsRequired();
        builder.Property(c => c.FechaRegistro).HasColumnName("fecha_registro").HasDefaultValueSql("now()");
        builder.Property(c => c.Anulado).HasColumnName("anulado").HasDefaultValue(false);
        builder.Property(c => c.MotivoAnulacion).HasColumnName("motivo_anulacion").HasMaxLength(500);
        builder.Property(c => c.AnuladoPor).HasColumnName("anulado_por").HasMaxLength(150);
        builder.Property(c => c.FechaAnulacion).HasColumnName("fecha_anulacion");

        // Restrict: una empresa con consumo registrado no se borra sin decidirlo a propósito.
        builder.HasOne(c => c.Cliente)
               .WithMany()
               .HasForeignKey(c => c.ClienteId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.Property(c => c.SalidaProductoId).HasColumnName("salida_producto_id");
        // Restrict: la salida del kardex que descontó el stock no se borra mientras la línea la referencie.
        builder.HasOne(c => c.SalidaProducto)
               .WithMany()
               .HasForeignKey(c => c.SalidaProductoId)
               .OnDelete(DeleteBehavior.Restrict);

        // El reporte siempre filtra por empresa y rango de fechas.
        builder.HasIndex(c => new { c.ClienteId, c.Fecha });
    }
}
