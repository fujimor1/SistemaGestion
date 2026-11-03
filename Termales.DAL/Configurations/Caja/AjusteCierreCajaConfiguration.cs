using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Termales.Entities.Models.Caja;

namespace Termales.DAL.Configurations.Caja;

public class AjusteCierreCajaConfiguration : IEntityTypeConfiguration<AjusteCierreCaja>
{
    public void Configure(EntityTypeBuilder<AjusteCierreCaja> builder)
    {
        builder.ToTable("ajustes_cierre_caja", "caja");
        builder.HasKey(a => a.AjusteCierreCajaId);
        builder.Property(a => a.AjusteCierreCajaId).HasColumnName("ajuste_cierre_caja_id");
        builder.Property(a => a.CierreCajaId).HasColumnName("cierre_caja_id");
        builder.Property(a => a.FechaAjuste).HasColumnName("fecha_ajuste").HasDefaultValueSql("now()");
        builder.Property(a => a.Usuario).HasColumnName("usuario").HasMaxLength(150).IsRequired();
        builder.Property(a => a.Motivo).HasColumnName("motivo").HasMaxLength(500).IsRequired();
        builder.Property(a => a.EfectivoFisicoAntes).HasColumnName("efectivo_fisico_antes").HasPrecision(12, 2);
        builder.Property(a => a.EfectivoFisicoDespues).HasColumnName("efectivo_fisico_despues").HasPrecision(12, 2);
        builder.Property(a => a.YapeFisicoAntes).HasColumnName("yape_fisico_antes").HasPrecision(12, 2);
        builder.Property(a => a.YapeFisicoDespues).HasColumnName("yape_fisico_despues").HasPrecision(12, 2);
        builder.Property(a => a.DiferenciaAntes).HasColumnName("diferencia_antes").HasPrecision(12, 2);
        builder.Property(a => a.DiferenciaDespues).HasColumnName("diferencia_despues").HasPrecision(12, 2);

        // Restrict: un cierre con historial de correcciones no se borra sin decidirlo a propósito.
        builder.HasOne(a => a.CierreCaja)
               .WithMany()
               .HasForeignKey(a => a.CierreCajaId)
               .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => a.CierreCajaId);
    }
}
