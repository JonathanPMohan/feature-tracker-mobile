using Npgsql;

namespace FeatureTracker.Api.Tests.Integration;

/// <summary>
/// Plain SQL against the test database, through Npgsql (the Postgres driver)
/// with no EF Core in between. The data model tests use it because they
/// test the DATABASE rules, which must hold even for code that bypasses
/// the API and its entities.
/// </summary>
/// <remarks>
/// Why not EF Core's SqlQueryRaw, as AuthHelpers uses: it wraps the query
/// in a SELECT so LINQ can add to it, and Postgres can't put an
/// <c>INSERT … RETURNING</c> inside a SELECT. Npgsql runs the SQL exactly
/// as written.
/// </remarks>
internal static class Sql
{
    /// <summary>Runs a statement (INSERT, UPDATE, DELETE) and returns the rows it changed.</summary>
    public static async Task<int> ExecuteAsync(string connectionString, string sql)
    {
        // `await using`: the connection is closed when the method ends, even
        // if the SQL throws.
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Runs SQL that returns one value (a SELECT, or an INSERT … RETURNING)
    /// and returns it as <typeparamref name="T"/>, or <c>default</c> for no row or NULL.
    /// </summary>
    public static async Task<T?> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default : (T)value;
    }
}
