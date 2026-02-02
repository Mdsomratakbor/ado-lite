using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AdoLite.Core.Base;
using AdoLite.Core.Interfaces;
using AdoLite.Core.Services;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace AdoLite.Postgres
{
    public partial class DataQuery : IDataQuery, IDisposable
    {
        private const string DbSystem = "postgresql";
        private readonly string _connectionString;
        private readonly ILogger<DataQuery>? _logger;
        private readonly ResiliencyPolicy _resiliency;
        private bool _disposed;

        public DataQuery(string connectionString, ILogger<DataQuery>? logger = null, ResiliencyOptions? resiliencyOptions = null)
        {
            _connectionString = connectionString ?? throw new ArgumentNullException(nameof(connectionString));
            _logger = logger;
            var options = resiliencyOptions ?? new ResiliencyOptions();
            _resiliency = new ResiliencyPolicy(options, IsTransient);
        }

        /// <summary>
        /// Gets a single row of data from the database.
        /// </summary>
        /// <param name="query">The SQL query.</param>
        /// <param name="parameter">Parameters for the query.</param>
        /// <returns>A DataRow object representing the retrieved row.</returns>
        public virtual DataRow GetDataRow(string query, Dictionary<string, string> parameter = null)
        {
            using var activity = StartActivity(nameof(GetDataRow), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var dataAdapter = new NpgsqlDataAdapter(query, connection);
                AddParameters(dataAdapter.SelectCommand, parameter);

                var sw = Stopwatch.StartNew();
                try
                {
                    DataTable dataTable = new DataTable();
                    dataAdapter.Fill(dataTable);
                    sw.Stop();
                    LogSuccess(nameof(GetDataRow), query, parameter, sw.ElapsedMilliseconds, dataTable.Rows.Count);
                    return dataTable.Rows.Count > 0 ? dataTable.Rows[0] : null;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetDataRow), query, parameter, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }

        /// <summary>
        /// Gets a DataSet from the database for the given query.
        /// </summary>
        /// <param name="query">The SQL query.</param>
        /// <param name="parameter">Parameters for the query.</param>
        /// <returns>A DataSet object containing the data.</returns>
        public virtual DataSet GetDataSet(string query, Dictionary<string, string> parameter)
        {
            using var activity = StartActivity(nameof(GetDataSet), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var dataAdapter = new NpgsqlDataAdapter(query, connection);
                AddParameters(dataAdapter.SelectCommand, parameter);

                var sw = Stopwatch.StartNew();
                try
                {
                    DataSet dataSet = new DataSet();
                    dataAdapter.Fill(dataSet);
                    sw.Stop();
                    LogSuccess(nameof(GetDataSet), query, parameter, sw.ElapsedMilliseconds, dataSet.Tables.Count);
                    return dataSet;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetDataSet), query, parameter, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }


        /// <summary>
        /// Gets a DataTable from the database for the given query.
        /// </summary>
        /// <param name="query">The SQL query.</param>
        /// <param name="parameter">Parameters for the query.</param>
        /// <returns>A DataTable object containing the data.</returns>
        public virtual DataTable GetDataTable(string query, Dictionary<string, string> parameter = null)
        {
            using var activity = StartActivity(nameof(GetDataTable), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var dataAdapter = new NpgsqlDataAdapter(query, connection);
                AddParameters(dataAdapter.SelectCommand, parameter);

                var sw = Stopwatch.StartNew();
                try
                {
                    DataTable dt = new DataTable();
                    dataAdapter.Fill(dt);
                    sw.Stop();
                    LogSuccess(nameof(GetDataTable), query, parameter, sw.ElapsedMilliseconds, dt.Rows.Count);
                    return dt;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetDataTable), query, parameter, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }
        public bool Exists(string query, Dictionary<string, string> parameters = null)
        {
            using var activity = StartActivity(nameof(Exists), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var command = new NpgsqlCommand(query, connection);
                AddParameters(command, parameters);

                var sw = Stopwatch.StartNew();
                try
                {
                    using var reader = command.ExecuteReader();
                    sw.Stop();
                    LogSuccess(nameof(Exists), query, parameters, sw.ElapsedMilliseconds, reader.HasRows ? 1 : 0);
                    return reader.HasRows;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(Exists), query, parameters, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }

        public int GetCount(string query, Dictionary<string, string> parameters = null)
        {
            return GetSingleValue<int>(query, parameters);
        }

        public Dictionary<TKey, TValue> GetDictionary<TKey, TValue>(string query, Dictionary<string, string> parameters = null) where TKey : notnull
        {

            var dict = new Dictionary<TKey, TValue>();
            var dt = GetDataTable(query, parameters);

            foreach (DataRow row in dt.Rows)
            {
                TKey key = row[0] == DBNull.Value ? default : (TKey)Convert.ChangeType(row[0], typeof(TKey));
                TValue value = row[1] == DBNull.Value ? default : (TValue)Convert.ChangeType(row[1], typeof(TValue));
                dict[key] = value;
            }

            return dict;
        }

        public List<T> GetList<T>(string query, Dictionary<string, string> parameters = null)
        {
            var list = new List<T>();
            var dt = GetDataTable(query, parameters);

            foreach (DataRow row in dt.Rows)
            {
                object val = row[0];
                list.Add(val == DBNull.Value ? default : (T)Convert.ChangeType(val, typeof(T)));
            }

            return list;
        }

        public List<T> GetMappedList<T>(string query, Func<DataRow, T> mapFunc, Dictionary<string, string> parameters = null)
        {
            if (mapFunc == null)
                throw new ArgumentNullException(nameof(mapFunc));

            using var activity = StartActivity(nameof(GetMappedList), query);
            var dt = GetDataTable(query, parameters);
            var list = new List<T>();
            foreach (DataRow row in dt.Rows)
                list.Add(mapFunc(row));

            return list;
        }

        public DataTable GetPagedDataTable(string query, Dictionary<string, string> parameters, int pageNumber, int pageSize)
        {
            if (pageNumber < 1) pageNumber = 1;
            if (pageSize < 1) pageSize = 10;

            int offset = (pageNumber - 1) * pageSize;
            string pagedQuery = $"{query} LIMIT @PageSize OFFSET @Offset";

            var paramObj = parameters?.ToDictionary(kvp => kvp.Key, kvp => (object)kvp.Value) ?? new();
            paramObj["@PageSize"] = pageSize;
            paramObj["@Offset"] = offset;

            using var activity = StartActivity(nameof(GetPagedDataTable), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var command = new NpgsqlCommand(pagedQuery, connection);
                foreach (var param in paramObj)
                    command.Parameters.AddWithValue(param.Key, param.Value ?? DBNull.Value);

                using var adapter = new NpgsqlDataAdapter(command);
                var sw = Stopwatch.StartNew();
                try
                {
                    var dataTable = new DataTable();
                    adapter.Fill(dataTable);
                    sw.Stop();
                    LogSuccess(nameof(GetPagedDataTable), pagedQuery, parameters, sw.ElapsedMilliseconds, dataTable.Rows.Count);
                    return dataTable;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetPagedDataTable), pagedQuery, parameters, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }


        /// <summary>
        /// Gets a single value from the database query.
        /// </summary>
        /// <typeparam name="T">The type of data to return.</typeparam>
        /// <param name="query">The SQL query.</param>
        /// <param name="parameter">Parameters for the query.</param>
        /// <returns>A single value of type T.</returns>
        public virtual T GetSingleValue<T>(string query, Dictionary<string, string> parameter = null)
        {
            using var activity = StartActivity(nameof(GetSingleValue), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var cmd = new NpgsqlCommand(query, connection);
                AddParameters(cmd, parameter);

                var sw = Stopwatch.StartNew();
                try
                {
                    object result = cmd.ExecuteScalar();
                    sw.Stop();
                    LogSuccess(nameof(GetSingleValue), query, parameter, sw.ElapsedMilliseconds, result == null || result == DBNull.Value ? 0 : 1);
                    return ConvertResult<T>(result);
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetSingleValue), query, parameter, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }

        public T GetSingleRecord<T>(string query, Dictionary<string, string> parameter = null) where T : new()
        {
            using var activity = StartActivity(nameof(GetSingleRecord), query);
            return ExecuteRead(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var dataAdapter = new NpgsqlDataAdapter(query, connection);
                AddParameters(dataAdapter.SelectCommand, parameter);

                var sw = Stopwatch.StartNew();
                try
                {
                    DataTable dataTable = new DataTable();
                    dataAdapter.Fill(dataTable);
                    if (dataTable.Rows.Count == 0)
                    {
                        sw.Stop();
                        LogSuccess(nameof(GetSingleRecord), query, parameter, sw.ElapsedMilliseconds, 0);
                        return default;
                    }

                    DataRow row = dataTable.Rows[0];
                    T result = new T();

                    foreach (DataColumn column in dataTable.Columns)
                    {
                        PropertyInfo prop = typeof(T).GetProperty(column.ColumnName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                        if (prop != null && row[column] != DBNull.Value)
                            prop.SetValue(result, Convert.ChangeType(row[column], prop.PropertyType));
                    }

                    sw.Stop();
                    LogSuccess(nameof(GetSingleRecord), query, parameter, sw.ElapsedMilliseconds, 1);
                    return result;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(GetSingleRecord), query, parameter, sw.ElapsedMilliseconds, ex);
                    throw;
                }
            });
        }

        public List<T> GetRecordList<T>(string query, Dictionary<string, string> parameter = null) where T : new()
        {
            return GetMappedList(query, row => {
                T obj = new T();
                foreach (var prop in typeof(T).GetProperties())
                {
                    if (row.Table.Columns.Contains(prop.Name) && row[prop.Name] != DBNull.Value)
                        prop.SetValue(obj, Convert.ChangeType(row[prop.Name], prop.PropertyType));
                }
                return obj;
            }, parameter);
        }
        /// <summary>
        /// Dispose and close shared connection
        /// </summary>
        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
            }
            GC.SuppressFinalize(this);
        }

        private static void AddParameters(NpgsqlCommand command, Dictionary<string, string> parameters)
        {
            if (parameters == null) return;
            foreach (var item in parameters)
            {
                command.Parameters.AddWithValue(item.Key, item.Value ?? (object)DBNull.Value);
            }
        }

        private NpgsqlConnection CreateAndOpenConnection()
        {
            var connection = new NpgsqlConnection(_connectionString);
            var sw = Stopwatch.StartNew();
            connection.Open();
            sw.Stop();
            Activity.Current?.SetTag("db.connection.open_ms", sw.ElapsedMilliseconds);
            return connection;
        }

        internal static string TrimSqlForLog(string sql, int maxLength = 500)
        {
            if (string.IsNullOrWhiteSpace(sql)) return string.Empty;
            if (sql.Length <= maxLength) return sql;
            return sql.Substring(0, maxLength) + "...";
        }

        internal static IReadOnlyDictionary<string, object> ToLoggableParameters(Dictionary<string, string> parameters)
        {
            if (parameters == null || parameters.Count == 0) return new Dictionary<string, object>();
            return parameters.ToDictionary(kvp => kvp.Key, kvp => (object)kvp.Value ?? "null");
        }

        private static T ConvertResult<T>(object result)
        {
            return (result != null && result != DBNull.Value)
                ? (T)Convert.ChangeType(result, typeof(T))
                : default;
        }

        private void LogSuccess(string operation, string query, Dictionary<string, string> parameters, long elapsedMs, int affectedRows)
        {
            _logger?.LogInformation(
                AdoLiteDiagnostics.Events.DbSuccess,
                "{Operation} executed in {ElapsedMs}ms | Rows={Rows} | Provider={Provider} | CmdType={CommandType} | Sql={Sql} | Params={@Params}",
                operation,
                elapsedMs,
                affectedRows,
                DbSystem,
                CommandType.Text,
                TrimSqlForLog(query),
                ToLoggableParameters(parameters));
            Activity.Current?.SetTag("db.row_count", affectedRows);
            Activity.Current?.SetStatus(ActivityStatusCode.Ok);
        }

        private void LogFailure(string operation, string query, Dictionary<string, string> parameters, long elapsedMs, Exception ex)
        {
            _logger?.LogError(
                AdoLiteDiagnostics.Events.DbFailure,
                ex,
                "{Operation} failed in {ElapsedMs}ms | Provider={Provider} | CmdType={CommandType} | ElapsedMs={ElapsedMs} | Sql={Sql} | Params={@Params}",
                operation,
                DbSystem,
                CommandType.Text,
                elapsedMs,
                TrimSqlForLog(query),
                ToLoggableParameters(parameters));
            Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
        }

        private T ExecuteRead<T>(Func<T> action) => _resiliency.Execute(action, isWrite: false);

        private T ExecuteWrite<T>(Func<T> action) => _resiliency.Execute(action, isWrite: true);

        private Task<T> ExecuteReadAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
            => _resiliency.ExecuteAsync(action, isWrite: false, cancellationToken);

        private Task<T> ExecuteWriteAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
            => _resiliency.ExecuteAsync(action, isWrite: true, cancellationToken);

        private static bool IsTransient(Exception ex)
        {
            if (ex == null) return false;
            if (ex is TimeoutException) return true;
            if (ex is IOException) return true;

            if (ex is PostgresException pgEx)
            {
                var transientStates = new HashSet<string>
                {
                    "40001", // serialization_failure
                    "40P01", // deadlock_detected
                    "53300", // too_many_connections
                    "53400", // configuration_limit_exceeded
                    "57P01", // admin_shutdown
                    "55P03", // lock_not_available
                    "08000", "08003", "08006" // connection issues
                };

                if (!string.IsNullOrWhiteSpace(pgEx.SqlState) && transientStates.Contains(pgEx.SqlState))
                    return true;
            }

            if (ex is NpgsqlException npgsqlEx && npgsqlEx.IsTransient)
                return true;

            return ex.InnerException != null && IsTransient(ex.InnerException);
        }

        private static Activity StartActivity(string operation, string sql)
        {
            var activity = AdoLiteDiagnostics.ActivitySource.StartActivity($"Postgres.{operation}", ActivityKind.Client);
            if (activity != null)
            {
                activity.SetTag("db.system", DbSystem);
                activity.SetTag("db.operation", operation);
                if (!string.IsNullOrWhiteSpace(sql))
                    activity.SetTag("db.statement", TrimSqlForLog(sql, 200));
            }
            return activity;
        }
    }
}
