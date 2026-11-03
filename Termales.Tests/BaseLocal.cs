using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Termales.DAL.Context;

namespace Termales.Tests.Caja;

/// <summary>Fact que se omite sola si no hay base local con las migraciones al día
/// (ajustes de cierre, consumo de empresas y canje por lote).</summary>
public sealed class BaseLocalFactAttribute : FactAttribute
{
    public BaseLocalFactAttribute()
    {
        try
        {
            using var c = new NpgsqlConnection(BaseLocal.ConnectionString());
            c.Open();
            using var cmd = new NpgsqlCommand(
                "select count(*) from information_schema.tables " +
                "where table_name in ('ajustes_cierre_caja', 'consumos_empresa', 'canje_lote_lineas')", c);
            if ((long)cmd.ExecuteScalar()! < 3) Skip = "La base local no tiene las migraciones al día (migration.sql)";
        }
        catch (Exception e)
        {
            Skip = "Sin base local disponible: " + e.GetType().Name;
        }
    }
}

/// <summary>Igual que BaseLocalFact, para pruebas con varios casos (Theory).</summary>
public sealed class BaseLocalTheoryAttribute : TheoryAttribute
{
    public BaseLocalTheoryAttribute()
    {
        var comprobacion = new BaseLocalFactAttribute();
        if (comprobacion.Skip is not null) Skip = comprobacion.Skip;
    }
}

internal static class BaseLocal
{
    // Mismo interruptor que Termales.API/Program.cs: sin él Npgsql rechaza los DateTime
    // Kind=Unspecified que los reportes usan para rangos de día.
    static BaseLocal() => AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    private static readonly object Activar = new();

    /// <summary>Cadena de conexión de desarrollo (la misma que usa la API en local).</summary>
    public static string ConnectionString()
    {
        _ = Activar; // fuerza el constructor estático antes de abrir cualquier conexión
        var env = Environment.GetEnvironmentVariable("COLLPA_TEST_DB");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var file = Path.Combine(dir.FullName, "Termales.API", "appsettings.Development.json");
            if (!File.Exists(file)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.GetProperty("ConnectionStrings").GetProperty("TermalesDb").GetString()!;
        }
        throw new FileNotFoundException("No se encontró appsettings.Development.json");
    }

    public static TermalesDbContext NuevoContexto() =>
        new(new DbContextOptionsBuilder<TermalesDbContext>().UseNpgsql(ConnectionString()).Options);
}
