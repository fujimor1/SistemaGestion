using Termales.DAL.UnitOfWork;

namespace Termales.BLL.Services.Inventario;

/// <summary>Correlativo único de los tickets de salida de inventario (SIP-0001...): lo comparten las salidas
/// de tienda y las de insumos, para que un número nunca se repita entre los dos historiales.</summary>
public static class TicketInventario
{
    public static async Task<int> SiguienteAsync(IUnitOfWork uow) =>
        Math.Max(await uow.SalidasProducto.UltimoTicketAsync(), await uow.SalidasInsumo.UltimoTicketAsync()) + 1;
}
