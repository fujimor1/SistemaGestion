using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Termales.Entities.Enums;
using Termales.Entities.Models;

namespace Termales.DAL.Configurations;

public class ReservaHabitacionConfiguration : IEntityTypeConfiguration<ReservaHabitacion>
{
    public void Configure(EntityTypeBuilder<ReservaHabitacion> builder)
    {
        builder.ToTable("reservas_habitacion");
        builder.HasKey(r => r.ReservaHabitacionId);
        builder.Property(r => r.ReservaHabitacionId).HasColumnName("reserva_habitacion_id").ValueGeneratedOnAdd();
        builder.Property(r => r.Numero).HasColumnName("numero");
        builder.Property(r => r.HabitacionId).HasColumnName("habitacion_id");
        builder.Property(r => r.Dni).HasColumnName("dni").HasMaxLength(15).IsRequired();
        builder.Property(r => r.FechaIngreso).HasColumnName("fecha_ingreso");
        builder.Property(r => r.HoraIngreso).HasColumnName("hora_ingreso");
        builder.Property(r => r.FechaSalida).HasColumnName("fecha_salida");
        builder.Property(r => r.HoraSalida).HasColumnName("hora_salida");
        builder.Property(r => r.TarifaNoche).HasColumnName("tarifa_noche").HasPrecision(10, 2);
        builder.Property(r => r.Total).HasColumnName("total").HasPrecision(10, 2);
        builder.Property(r => r.Adelanto).HasColumnName("adelanto").HasPrecision(10, 2);
        builder.Property(r => r.Estado).HasColumnName("estado").HasConversion<int>();
        builder.Property(r => r.Observaciones).HasColumnName("observaciones").HasMaxLength(500);
        builder.Property(r => r.RegistradoPor).HasColumnName("registrado_por").HasMaxLength(100);
        builder.Property(r => r.FechaCreacion).HasColumnName("fecha_creacion").HasDefaultValueSql("now()");

        builder.HasIndex(r => r.Numero).IsUnique();
        builder.HasIndex(r => new { r.HabitacionId, r.FechaIngreso });

        builder.HasOne(r => r.Habitacion)
            .WithMany()
            .HasForeignKey(r => r.HabitacionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
