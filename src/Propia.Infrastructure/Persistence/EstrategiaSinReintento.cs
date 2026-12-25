using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Propia.Infrastructure.Persistence;

/// <summary>
/// La misma estrategia por defecto de Npgsql (no reintenta y lanza InvalidOperationException si la base no responde),
/// pero con el mensaje en espanol: los controladores devuelven ese texto al usuario y el de la libreria sale en ingles.
/// </summary>
public sealed class EstrategiaSinReintento : IExecutionStrategy
{
    public const string Mensaje = "El sistema tard\u00f3 demasiado en responder y no se complet\u00f3 la operaci\u00f3n. Espera un momento e int\u00e9ntalo de nuevo.";
    private readonly ExecutionStrategyDependencies _deps;

    public EstrategiaSinReintento(ExecutionStrategyDependencies deps) => _deps = deps;

    public bool RetriesOnFailure => false;

    public TResult Execute<TState, TResult>(TState state, Func<DbContext, TState, TResult> operation,
        Func<DbContext, TState, ExecutionResult<TResult>>? verifySucceeded)
    {
        try { return operation(_deps.CurrentContext.Context, state); }
        catch (Exception ex) when (ExecutionStrategy.CallOnWrappedException(ex, EsPasajera)) { throw new InvalidOperationException(Mensaje, ex); }
    }

    public async Task<TResult> ExecuteAsync<TState, TResult>(TState state, Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
        Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded, CancellationToken cancellationToken = default)
    {
        try { return await operation(_deps.CurrentContext.Context, state, cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ExecutionStrategy.CallOnWrappedException(ex, EsPasajera)) { throw new InvalidOperationException(Mensaje, ex); }
    }

    private static bool EsPasajera(Exception? ex) => ex is NpgsqlException { IsTransient: true } or TimeoutException;
}
