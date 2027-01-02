using System.Data;
using System.Globalization;
using System.Reflection;
using Darkraise.DataProvider.Repository;

namespace Darkraise.DataProvider.EFCore.Repository;

/// <summary>
/// Implementation of IDbExecutor using ADO.NET.
/// </summary>
public class DbExecutor : IDbExecutor, IDisposable
{
    private readonly IDbConnection _dbConnection;
    private readonly IDbTransaction? _dbTransaction;
    private bool _openedConnection;
    private bool _disposed;

    public DbExecutor(IDbConnection dbConnection)
    {
        _dbConnection = dbConnection;
    }

    public DbExecutor(IDbTransaction dbTransaction)
    {
        _dbConnection = dbTransaction.Connection!;
        _dbTransaction = dbTransaction;
    }

    public DataTable QueryTable(string sql)
    {
        return InternalQueryTable(sql, null);
    }

    public DataTable QueryTable(string sql, params (string name, object value)[] parameters)
    {
        return InternalQueryTable(sql, AddParameters(parameters));
    }

    public DataTable QueryTable(string sql, params IDbDataParameter[] parameters)
    {
        return InternalQueryTable(sql, AddParameters(parameters));
    }

    private DataTable InternalQueryTable(string sql, Action<IDbCommand>? addParameters)
    {
        using var cmd = BuildCommand(sql, addParameters);

        using var reader = cmd.ExecuteReader();
        return LoadTable(reader);
    }

    public List<DataTable> QueryTables(string sql)
    {
        return InternalQueryTables(sql, null);
    }

    public List<DataTable> QueryTables(string sql, params (string name, object value)[] parameters)
    {
        return InternalQueryTables(sql, AddParameters(parameters));
    }

    public List<DataTable> QueryTables(string sql, params IDbDataParameter[] parameters)
    {
        return InternalQueryTables(sql, AddParameters(parameters));
    }

    private List<DataTable> InternalQueryTables(string sql, Action<IDbCommand>? addParameters)
    {
        using var cmd = BuildCommand(sql, addParameters);

        var tables = new List<DataTable>();

        using (var reader = cmd.ExecuteReader())
        {
            do
            {
                tables.Add(LoadTable(reader));
            } while (reader.NextResult());
        }

        return tables;
    }

    public List<TEntity> QueryList<TEntity>(string sql)
    {
        return Internal<TEntity>(sql, null);
    }

    public List<TEntity> QueryList<TEntity>(string sql, params (string name, object value)[] parameters)
    {
        return Internal<TEntity>(sql, AddParameters(parameters));
    }

    public List<TEntity> QueryList<TEntity>(string sql, params IDbDataParameter[] parameters)
    {
        return Internal<TEntity>(sql, AddParameters(parameters));
    }

    private List<TEntity> Internal<TEntity>(string sql, Action<IDbCommand>? addParameters)
    {
        using var cmd = BuildCommand(sql, addParameters);
        return LoadList<TEntity>(cmd);
    }

    public object? QueryScalar(string sql)
    {
        return InternalQueryScalar(sql, null);
    }

    public object? QueryScalar(string sql, params (string name, object value)[] parameters)
    {
        return InternalQueryScalar(sql, AddParameters(parameters));
    }

    public object? QueryScalar(string sql, params IDbDataParameter[] parameters)
    {
        return InternalQueryScalar(sql, AddParameters(parameters));
    }

    private object? InternalQueryScalar(string sql, Action<IDbCommand>? addParameters)
    {
        using var cmd = BuildCommand(sql, addParameters);
        return cmd.ExecuteScalar();
    }

    public int Execute(string sql)
    {
        return InternalExecute(sql, null);
    }

    public int Execute(string sql, params (string name, object value)[] parameters)
    {
        return InternalExecute(sql, AddParameters(parameters));
    }

    public int Execute(string sql, params IDbDataParameter[] parameters)
    {
        return InternalExecute(sql, AddParameters(parameters));
    }

    private int InternalExecute(string sql, Action<IDbCommand>? addParameters)
    {
        using var cmd = BuildCommand(sql, addParameters);
        return cmd.ExecuteNonQuery();
    }

    private static DataTable LoadTable(IDataReader reader)
    {
        var table = new DataTable();
        for (int i = 0; i < reader.FieldCount; i++)
        {
            table.Columns.Add(new DataColumn(reader.GetName(i), reader.GetFieldType(i)));
        }

        while (reader.Read())
        {
            var row = table.NewRow();
            for (int i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.GetValue(i);
            }

            table.Rows.Add(row);
        }

        if (table.Columns.Count > 0)
        {
            table.AcceptChanges();
        }

        return table;
    }

    private static List<T> LoadList<T>(IDbCommand com)
    {
        var items = new List<T>();

        using (IDataReader read = com.ExecuteReader())
        {
            var type = typeof(T);
            var properties = new List<PropertyInfo>();

            for (int i = 0; i < read.FieldCount; i++)
            {
                var propertyName = read.GetName(i);
                var property =
                    type.GetProperty(propertyName)
                    ?? throw new InvalidOperationException($"Type {type.FullName} does not map DbColumn {propertyName}");
                properties.Add(property);
            }

            while (read.Read())
            {
                var instance = (T)Activator.CreateInstance(type)!;
                for (int i = 0; i < read.FieldCount; i++)
                {
                    PropertyInfo prop = properties[i];
                    object? val = FormatValue(read.GetValue(i), prop.PropertyType);
                    prop.SetValue(instance, val);
                }

                items.Add(instance);
            }
        }

        return items;
    }

    private IDbCommand BuildCommand(string sql, Action<IDbCommand>? addParameters)
    {
        if (_dbConnection.State != ConnectionState.Open)
        {
            _dbConnection.Open();
            _openedConnection = true;
        }

        var cmd = _dbConnection.CreateCommand();
        cmd.Transaction = _dbTransaction ?? cmd.Transaction;
        cmd.CommandText = sql;
        addParameters?.Invoke(cmd);

        return cmd;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_openedConnection && _dbConnection.State != ConnectionState.Closed)
        {
            _dbConnection.Close();
        }
    }

    private static Action<IDbCommand>? AddParameters(params (string name, object value)[] parameters)
    {
        return parameters == null
            ? null
            : cmd =>
            {
                foreach (var (name, value) in parameters)
                {
                    var para = cmd.CreateParameter();
                    para.ParameterName = name;
                    para.Value = value ?? DBNull.Value;
                    cmd.Parameters.Add(para);
                }
            };
    }

    private static Action<IDbCommand>? AddParameters(params IDbDataParameter[] parameters)
    {
        return parameters == null
            ? null
            : cmd =>
            {
                foreach (var e in parameters)
                {
                    cmd.Parameters.Add(e);
                }
            };
    }

    private static object? FormatValue(object val, Type propertyType)
    {
        if (val == DBNull.Value || val == null)
        {
            return null;
        }

        if (val.GetType() == propertyType)
        {
            return val;
        }

        var isNullable =
            propertyType.IsConstructedGenericType && propertyType.GetGenericTypeDefinition().Equals(typeof(Nullable<>));

        propertyType = isNullable ? Nullable.GetUnderlyingType(propertyType)! : propertyType;

        // The runtime converts a binary number to the decimal nearest its exact value, so a stored 19.99 would arrive as
        // 19.989999999999998436805981328. The digits a float or a double is sure to hold are the number that was stored.
        if (propertyType == typeof(decimal))
        {
            string? digits = val switch
            {
                double number when double.IsFinite(number) => number.ToString("G15", CultureInfo.InvariantCulture),
                float number when float.IsFinite(number) => number.ToString("G7", CultureInfo.InvariantCulture),
                _ => null,
            };
            if (digits is not null)
            {
                return decimal.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        return Convert.ChangeType(val, propertyType);
    }
}
