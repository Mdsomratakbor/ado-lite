using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AdoLite.Core.Base;
using AdoLite.Core.Interfaces;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;
using Newtonsoft.Json;

namespace AdoLite.MySql
{
    public partial class DataQuery : IDataTransaction
    {
        public IQueryPattern? _queryPattern;


        public Dictionary<string, object> AddParameters(string[] values = null)
        {
            var parameter = new Dictionary<string, object>();
            int i = 1;
            if (values != null && values.Length > 0)
            {
                foreach (var data in values)
                {
                    parameter.Add($"@param{i}", data); // MySQL also uses '@' for named parameters
                    i++;
                }
            }
            return parameter;
        }

        public IQueryPattern AddQuery(string query, Dictionary<string, object> parameters)
        {
            _queryPattern = new QueryPattern();
            _queryPattern.Query = query;
            _queryPattern.Parameters.Add(parameters);
            return _queryPattern;
        }

        public bool SaveChanges(List<IQueryPattern> queryPatterns)
        {
            if (queryPatterns == null) throw new ArgumentNullException(nameof(queryPatterns));
            using var activity = StartActivity(nameof(SaveChanges), string.Join(";", queryPatterns.Select(q => q.Query)));
            return ExecuteWrite(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var transaction = connection.BeginTransaction();
                var sw = Stopwatch.StartNew();
                try
                {
                    using var cmd = connection.CreateCommand();
                    cmd.Transaction = transaction;

                    foreach (var data in queryPatterns)
                    {
                        cmd.CommandText = data.Query;
                        cmd.Parameters.Clear();

                        if (data.Parameters != null && data.Parameters.Count > 0)
                        {
                            foreach (var parameterDict in data.Parameters)
                            {
                                foreach (var param in parameterDict)
                                {
                                    if (param.Value is MySqlParameter myParam)
                                    {
                                        var p = cmd.Parameters.Add(myParam.ParameterName ?? param.Key, myParam.MySqlDbType);
                                        p.Direction = myParam.Direction;
                                        p.Size = myParam.Size;
                                        p.Value = myParam.Value ?? DBNull.Value;
                                    }
                                    else
                                    {
                                        cmd.Parameters.AddWithValue(param.Key, param.Value ?? DBNull.Value);
                                    }
                                }
                            }
                        }

                        cmd.ExecuteNonQuery();
                    }

                    transaction.Commit();
                    sw.Stop();
                    _logger?.LogInformation(
                        "{Operation} executed {Count} statements in {ElapsedMs}ms | SqlBatch={@Batch}",
                        nameof(SaveChanges),
                        queryPatterns.Count,
                        sw.ElapsedMilliseconds,
                        queryPatterns.Select(q => TrimSqlForLog(q.Query)).ToList());
                    activity?.SetTag("db.operation", nameof(SaveChanges));
                    activity?.SetTag("db.statement", string.Join(";", queryPatterns.Select(q => TrimSqlForLog(q.Query))));
                    activity?.SetTag("db.row_count", queryPatterns.Count);
                    activity?.SetStatus(ActivityStatusCode.Ok);
                    return true;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    try
                    {
                        transaction.Rollback();
                    }
                    catch (Exception rollbackEx)
                    {
                        _logger?.LogError(rollbackEx, "Failed to rollback transaction for {Operation}", nameof(SaveChanges));
                    }

                    _logger?.LogError(
                        ex,
                        "{Operation} failed in {ElapsedMs}ms | SqlBatch={@Batch}",
                        nameof(SaveChanges),
                        sw.ElapsedMilliseconds,
                        queryPatterns?.Select(q => TrimSqlForLog(q.Query)).ToList());
                    activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                    throw;
                }
            });
        }
        public void ExecuteRawSql(string query)
        {
            using var activity = StartActivity(nameof(ExecuteRawSql), query);
            ExecuteWrite(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var cmd = connection.CreateCommand();
                cmd.CommandText = query;
                var sw = Stopwatch.StartNew();
                try
                {
                    cmd.ExecuteNonQuery();
                    sw.Stop();
                    LogSuccess(nameof(ExecuteRawSql), query, null, sw.ElapsedMilliseconds, 0);
                    activity?.SetStatus(ActivityStatusCode.Ok);
                    return true;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    LogFailure(nameof(ExecuteRawSql), query, null, sw.ElapsedMilliseconds, ex);
                    activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                    throw;
                }
            });
        }

        public void BulkInsert(string tableName, DataTable dataTable)
        {
            if (string.IsNullOrWhiteSpace(tableName)) throw new ArgumentNullException(nameof(tableName));
            if (dataTable == null || dataTable.Columns.Count == 0 || dataTable.Rows.Count == 0) return;

            using var activity = StartActivity(nameof(BulkInsert), tableName);
            ExecuteWrite(() =>
            {
                using var connection = CreateAndOpenConnection();
                using var transaction = connection.BeginTransaction();
                try
                {
                    var columnNames = string.Join(", ", dataTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
                    var paramNames = dataTable.Columns.Cast<DataColumn>().Select((c, i) => $"@p{i}");
                    var paramList = string.Join(", ", paramNames);
                    var insertSql = $"INSERT INTO {tableName} ({columnNames}) VALUES ({paramList});";

                    using var cmd = connection.CreateCommand();
                    cmd.Transaction = transaction;

                    foreach (DataRow row in dataTable.Rows)
                    {
                        cmd.CommandText = insertSql;
                        cmd.Parameters.Clear();
                        for (int i = 0; i < dataTable.Columns.Count; i++)
                        {
                            var value = row[i] ?? DBNull.Value;
                        cmd.Parameters.AddWithValue($"@p{i}", value);
                    }
                    cmd.ExecuteNonQuery();
                }

                transaction.Commit();
                activity?.SetTag("db.row_count", dataTable.Rows.Count);
                activity?.SetStatus(ActivityStatusCode.Ok);
                return true;
            }
            catch
            {
                transaction.Rollback();
                throw;
                }
            });
        }

        public void BulkInsert<T>(string tableName, List<T> dataList)
        {
            if (dataList == null || dataList.Count == 0) return;
            var table = ToDataTable(dataList);
            BulkInsert(tableName, table);
        }

        public void BulkInsertFromJson<T>(string tableName, string jsonFilePath)
        {
            var jsonData = File.ReadAllText(jsonFilePath);
            var dataList = JsonConvert.DeserializeObject<List<T>>(jsonData) ?? new List<T>();
            BulkInsert(tableName, ToDataTable(dataList));
        }

        public void BulkInsertFromCsv(string tableName, string csvFilePath)
        {
            var table = CsvToDataTable(csvFilePath);
            BulkInsert(tableName, table);
        }

        private DataTable ToDataTable<T>(List<T> data)
        {
            var dataTable = new DataTable(typeof(T).Name);
            var properties = typeof(T).GetProperties();

            foreach (var prop in properties)
            {
                dataTable.Columns.Add(prop.Name, Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType);
            }

            foreach (var item in data)
            {
                var values = new object[properties.Length];
                for (int i = 0; i < properties.Length; i++)
                {
                    values[i] = properties[i].GetValue(item);
                }
                dataTable.Rows.Add(values);
            }

            return dataTable;
        }

        private DataTable CsvToDataTable(string csvFilePath)
        {
            var dt = new DataTable();
            using (var reader = new StreamReader(csvFilePath))
            {
                bool isHeader = true;
                string[] headers = null;

                while (!reader.EndOfStream)
                {
                    var line = reader.ReadLine();
                    var values = line.Split(',');

                    if (isHeader)
                    {
                        headers = values;
                        foreach (var header in headers)
                        {
                            dt.Columns.Add(header);
                        }
                        isHeader = false;
                    }
                    else
                    {
                        dt.Rows.Add(values);
                    }
                }
            }
            return dt;
        }
    }
}
