using System.Data;

namespace Darkraise.DataProvider.Repository;

/// <summary>
/// Provides raw SQL execution capabilities.
/// </summary>
public interface IDbExecutor
{
    /// <summary>
    /// Executes a SQL query and returns the result as a <see cref="DataTable"/>.
    /// </summary>
    /// <param name="sql">The SQL query to execute.</param>
    /// <returns>A <see cref="DataTable"/> containing the query results.</returns>
    /// <remarks>
    /// WARNING: This overload is vulnerable to SQL injection if user input is concatenated
    /// into the SQL string. Use the parameterized overload instead.
    /// </remarks>
    DataTable QueryTable(string sql);

    DataTable QueryTable(string sql, params (string name, object value)[] parameters);
    DataTable QueryTable(string sql, params IDbDataParameter[] parameters);

    /// <summary>
    /// Executes a SQL query and returns all result sets as a list of <see cref="DataTable"/> instances.
    /// </summary>
    /// <param name="sql">The SQL query to execute.</param>
    /// <returns>A list of <see cref="DataTable"/> instances, one per result set.</returns>
    /// <remarks>
    /// WARNING: This overload is vulnerable to SQL injection if user input is concatenated
    /// into the SQL string. Use the parameterized overload instead.
    /// </remarks>
    List<DataTable> QueryTables(string sql);

    List<DataTable> QueryTables(string sql, params (string name, object value)[] parameters);
    List<DataTable> QueryTables(string sql, params IDbDataParameter[] parameters);

    /// <summary>
    /// Executes a SQL query and maps each row to an instance of <typeparamref name="TEntity"/>.
    /// </summary>
    /// <typeparam name="TEntity">The entity type to map results to.</typeparam>
    /// <param name="sql">The SQL query to execute.</param>
    /// <returns>A list of <typeparamref name="TEntity"/> instances.</returns>
    /// <remarks>
    /// WARNING: This overload is vulnerable to SQL injection if user input is concatenated
    /// into the SQL string. Use the parameterized overload instead.
    /// </remarks>
    List<TEntity> QueryList<TEntity>(string sql);

    List<TEntity> QueryList<TEntity>(string sql, params (string name, object value)[] parameters);
    List<TEntity> QueryList<TEntity>(string sql, params IDbDataParameter[] parameters);

    /// <summary>
    /// Executes a SQL query and returns the first column of the first row, or <see langword="null"/>.
    /// </summary>
    /// <param name="sql">The SQL query to execute.</param>
    /// <returns>The scalar value, or <see langword="null"/> if no rows were returned.</returns>
    /// <remarks>
    /// WARNING: This overload is vulnerable to SQL injection if user input is concatenated
    /// into the SQL string. Use the parameterized overload instead.
    /// </remarks>
    object? QueryScalar(string sql);

    object? QueryScalar(string sql, params (string name, object value)[] parameters);
    object? QueryScalar(string sql, params IDbDataParameter[] parameters);

    /// <summary>
    /// Executes a non-query SQL statement and returns the number of rows affected.
    /// </summary>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <returns>The number of rows affected.</returns>
    /// <remarks>
    /// WARNING: This overload is vulnerable to SQL injection if user input is concatenated
    /// into the SQL string. Use the parameterized overload instead.
    /// </remarks>
    int Execute(string sql);

    int Execute(string sql, params (string name, object value)[] parameters);
    int Execute(string sql, params IDbDataParameter[] parameters);
}
