using Propia.Application.Documentos;
using Propia.Domain.Enums;
using Xunit;

namespace Propia.Application.Tests;

/// <summary>Expedientes Ola 3: resolucion del acceso del equipo interno por carpeta.</summary>
public class FolderAccesoReglasTests
{
    private static readonly Guid Raiz = Guid.NewGuid(), Hijo = Guid.NewGuid(), Nieto = Guid.NewGuid();
    private static readonly Guid[] Cadena = { Raiz, Hijo, Nieto };

    private static Dictionary<Guid, NivelAccesoFolder> R(params (Guid, NivelAccesoFolder)[] x) => x.ToDictionary(p => p.Item1, p => p.Item2);

    [Fact]
    public void Sin_reglas_es_null_y_decide_la_matriz()
    {
        Assert.Null(FolderAccesoReglas.NivelEfectivo(Cadena, R(), R()));
        // Ver queda abierto al tenant (como los GET de siempre); el resto sale de la matriz.
        Assert.True(FolderAccesoReglas.Puede(null, AccionFolder.Ver, _ => false));
        Assert.False(FolderAccesoReglas.Puede(null, AccionFolder.Subir, _ => false));
        Assert.True(FolderAccesoReglas.Puede(null, AccionFolder.Subir, a => a == AccionPermiso.Crear));
        Assert.True(FolderAccesoReglas.Puede(null, AccionFolder.Administrar, a => a == AccionPermiso.Editar));
        Assert.False(FolderAccesoReglas.Puede(null, AccionFolder.Eliminar, a => a == AccionPermiso.Editar));
    }

    [Fact]
    public void La_regla_del_rol_mas_cercana_se_hereda()
    {
        var rol = R((Raiz, NivelAccesoFolder.Subir), (Hijo, NivelAccesoFolder.Editar));
        Assert.Equal(NivelAccesoFolder.Editar, FolderAccesoReglas.NivelEfectivo(Cadena, R(), rol));
        Assert.Equal(NivelAccesoFolder.Subir, FolderAccesoReglas.NivelEfectivo(new[] { Raiz }, R(), rol));
    }

    [Fact]
    public void La_excepcion_del_usuario_gana_sobre_el_rol_aunque_este_mas_arriba()
    {
        var usuario = R((Raiz, NivelAccesoFolder.Ver));
        var rol = R((Nieto, NivelAccesoFolder.Administrar));
        Assert.Equal(NivelAccesoFolder.Ver, FolderAccesoReglas.NivelEfectivo(Cadena, usuario, rol));
        // ...y le devuelve el acceso que el rol le quita.
        Assert.Equal(NivelAccesoFolder.Ver, FolderAccesoReglas.NivelEfectivo(Cadena, R((Hijo, NivelAccesoFolder.Ver)), R((Hijo, NivelAccesoFolder.SinAcceso))));
    }

    [Fact]
    public void Sin_acceso_oculta_todo_lo_que_contiene()
    {
        var rol = R((Hijo, NivelAccesoFolder.SinAcceso), (Nieto, NivelAccesoFolder.Administrar));
        Assert.Equal(NivelAccesoFolder.SinAcceso, FolderAccesoReglas.NivelEfectivo(Cadena, R(), rol));
        Assert.False(FolderAccesoReglas.Puede(NivelAccesoFolder.SinAcceso, AccionFolder.Ver, _ => true));
    }

    [Theory]
    [InlineData(NivelAccesoFolder.Ver, AccionFolder.Ver, true)]
    [InlineData(NivelAccesoFolder.Ver, AccionFolder.Subir, false)]
    [InlineData(NivelAccesoFolder.Subir, AccionFolder.Subir, true)]
    [InlineData(NivelAccesoFolder.Subir, AccionFolder.Editar, false)]
    [InlineData(NivelAccesoFolder.Editar, AccionFolder.Editar, true)]
    [InlineData(NivelAccesoFolder.Editar, AccionFolder.Eliminar, false)]
    [InlineData(NivelAccesoFolder.Administrar, AccionFolder.Eliminar, true)]
    [InlineData(NivelAccesoFolder.Administrar, AccionFolder.Administrar, true)]
    public void Con_regla_manda_el_nivel_y_no_la_matriz(NivelAccesoFolder nivel, AccionFolder accion, bool esperado)
    {
        Assert.Equal(esperado, FolderAccesoReglas.Puede(nivel, accion, _ => !esperado));
    }

    [Fact]
    public void Contexto_poda_el_arbol_y_el_administrador_ve_todo()
    {
        var padres = new Dictionary<Guid, Guid?> { [Raiz] = null, [Hijo] = Raiz, [Nieto] = Hijo };
        var ctx = new AccesoFoldersContexto(false, _ => false, padres, R(), R((Hijo, NivelAccesoFolder.SinAcceso)));
        FolderNodoDto N(Guid id, Guid? p, params FolderNodoDto[] h) => new(id, p, "f", null, null, 0, 0, 0, h.Length, Array.Empty<FolderCampoDto>(), h);
        var arbol = new[] { N(Raiz, null, N(Hijo, Raiz, N(Nieto, Hijo))) };

        var podado = ctx.Podar(arbol);
        Assert.Empty(Assert.Single(podado).Hijos);
        Assert.False(ctx.PuedeVer(Nieto));
        Assert.True(ctx.PuedeVer(Raiz));
        Assert.False(ctx.Acceso(Raiz).Subir);

        Assert.Same(arbol, AccesoFoldersContexto.Total().Podar(arbol));
        Assert.True(AccesoFoldersContexto.Total().Puede(Nieto, AccionFolder.Administrar));
    }
}
