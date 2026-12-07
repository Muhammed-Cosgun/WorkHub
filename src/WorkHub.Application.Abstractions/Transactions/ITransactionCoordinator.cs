namespace WorkHub.Application.Abstractions.Transactions;

/// <summary>
/// Defines the transaction boundary used by application workflows without exposing persistence types.
/// </summary>
public interface ITransactionCoordinator
{
    Task<T> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default);
}
