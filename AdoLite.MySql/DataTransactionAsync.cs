using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AdoLite.Core.Interfaces;
using Microsoft.Extensions.Logging;
using MySql.Data.MySqlClient;

namespace AdoLite.MySql
{
    public partial class DataQuery : IDataTransactionAsync
    {
        public Task BulkInsertAsync(string tableName, DataTable dataTable)
        {
            return Task.Run(() => BulkInsert(tableName, dataTable));
        }

        public Task BulkInsertAsync<T>(string tableName, List<T> dataList)
        {
            return Task.Run(() => BulkInsert(tableName, dataList));
        }

        public Task BulkInsertFromCsvAsync(string tableName, string csvFilePath)
        {
            return Task.Run(() => BulkInsertFromCsv(tableName, csvFilePath));
        }

        public Task BulkInsertFromJsonAsync<T>(string tableName, string jsonFilePath)
        {
            return Task.Run(() => BulkInsertFromJson<T>(tableName, jsonFilePath));
        }


        /// <summary>
        /// Executes a series of database queries within a transaction and commits them asynchronously.
        /// </summary>
        /// <param name="queryPatterns">A list of queries to be executed.</param>
        /// <returns>True if all queries were successfully executed and committed.</returns>
        public async Task<bool> SaveChangesAsync(
            List<IQueryPattern> queryPatterns,
            int commandTimeoutSeconds = 30,
            CancellationToken cancellationToken = default)
        {
            if (queryPatterns == null) throw new ArgumentNullException(nameof(queryPatterns));
            return await ExecuteWriteAsync(async () =>
            {
                await using var connection = CreateAndOpenConnection();
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                var sw = Stopwatch.StartNew();
                try
                {
                    await using var cmd = connection.CreateCommand();
                    cmd.Transaction = transaction;
                    cmd.CommandTimeout = commandTimeoutSeconds;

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

                        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }

                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    sw.Stop();
                    _logger?.LogInformation(
                        "{Operation} executed {Count} statements in {ElapsedMs}ms | SqlBatch={@Batch}",
                        nameof(SaveChangesAsync),
                        queryPatterns.Count,
                        sw.ElapsedMilliseconds,
                        queryPatterns.Select(q => TrimSqlForLog(q.Query)).ToList());
                    return true;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    try
                    {
                        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception rollbackEx)
                    {
                        _logger?.LogError(rollbackEx, "Failed to rollback transaction for {Operation}", nameof(SaveChangesAsync));
                    }

                    _logger?.LogError(
                        ex,
                        "{Operation} failed in {ElapsedMs}ms | SqlBatch={@Batch}",
                        nameof(SaveChangesAsync),
                        sw.ElapsedMilliseconds,
                        queryPatterns?.Select(q => TrimSqlForLog(q.Query)).ToList());
                    throw;
                }
            }, cancellationToken);
        }
    }
}
