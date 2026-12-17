using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using YardLedger.Infrastructure.Persistence;

namespace YardLedger.Infrastructure.Banking;

internal static class BankOwnerLock
{
    public static async Task LockAsync(RentalDbContext database, IDbContextTransaction transaction,
        Guid landlordId, CancellationToken token)
    {
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT pg_advisory_xact_lock(hashtextextended(@owner, 0))";
        var parameter = command.CreateParameter(); parameter.ParameterName = "owner";
        parameter.Value = landlordId.ToString("N"); command.Parameters.Add(parameter);
        await command.ExecuteScalarAsync(token);
    }
}
