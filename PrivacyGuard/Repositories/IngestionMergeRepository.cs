using System.Data;
using Microsoft.Data.SqlClient;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;

namespace PrivacyGuard.Repositories
{
    /// <summary>
    /// Set-based upsert into the main database: rows go to a #temp table with SqlBulkCopy, then the statements in
    /// <see cref="IngestionMainSql"/> match, update and insert in one transaction.
    /// </summary>
    public sealed class IngestionMergeRepository : IIngestionMergeRepository
    {
        private readonly IngestionRuntime _runtime;

        public IngestionMergeRepository(IngestionRuntime runtime)
        {
            _runtime = runtime;
        }

        public async Task<IngestionMergeResult> MergeAsync(Guid organizationId, Guid? orgUnitId, Guid? dataSourceId,
            List<CleanRow> rows, CancellationToken ct)
        {
            await using var conn = await _runtime.OpenMainAsync(ct);
            await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
            var p = new Params(organizationId, orgUnitId, dataSourceId, null);

            await using (var roleCmd = new SqlCommand(IngestionMainSql.FindPrincipalRole, conn, tx))
            {
                roleCmd.Parameters.AddWithValue("@org", organizationId);
                var value = await roleCmd.ExecuteScalarAsync(ct);
                p = p with { RoleId = value is Guid g ? g : null };
            }

            await Exec(conn, tx, IngestionMainSql.CreateIncoming, p, ct);

            using (var table = BuildIncomingTable(rows))
            using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tx))
            {
                bulk.DestinationTableName = "#IncomingBatch";
                bulk.BatchSize = rows.Count;
                bulk.BulkCopyTimeout = 120;
                foreach (DataColumn column in table.Columns)
                    bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
                await bulk.WriteToServerAsync(table, ct);
            }

            // 1. Same source, same key: the same record.
            if (dataSourceId.HasValue)
            {
                await Exec(conn, tx, IngestionMainSql.ReviewErasedKeys, p, ct);
                await Exec(conn, tx, IngestionMainSql.MatchBySourceKey, p, ct);
            }

            // 2. E-mail / mobile across sources, with the review rules.
            await Exec(conn, tx, IngestionMainSql.FindCandidates, p, ct);
            await Exec(conn, tx, IngestionMainSql.DropOtherFirstNames, p, ct);
            await Exec(conn, tx, IngestionMainSql.ReviewManyCandidates, p, ct);
            if (dataSourceId.HasValue)
                await Exec(conn, tx, IngestionMainSql.ReviewAlreadyLinkedInSource, p, ct);
            await Exec(conn, tx, IngestionMainSql.MatchByContact, p, ct);
            await Exec(conn, tx, IngestionMainSql.ReviewSamePersonTwice, p, ct);

            // 3. Write.
            var updated = await Exec(conn, tx, IngestionMainSql.UpdateBySourceKey, p, ct);
            updated += await Exec(conn, tx, IngestionMainSql.FillByContact, p, ct);
            var inserted = await Exec(conn, tx, IngestionMainSql.InsertNew, p, ct);
            var linked = dataSourceId.HasValue ? await Exec(conn, tx, IngestionMainSql.LinkSourceKeys, p, ct) : 0;

            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Mobile", "Mobile", "CASE WHEN b.MatchId IS NULL THEN 1 ELSE 0 END"), p, ct);
            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Email", "Email", "0"), p, ct);
            await Exec(conn, tx, IngestionMainSql.InsertIdentifier("Consumer No", "ConsumerNo", "0"), p, ct);

            var review = new List<(long TempId, string Reason)>();
            await using (var select = new SqlCommand(IngestionMainSql.SelectReview, conn, tx))
            await using (var reader = await select.ExecuteReaderAsync(ct))
            {
                while (await reader.ReadAsync(ct)) review.Add((reader.GetInt64(0), reader.GetString(1)));
            }

            await Exec(conn, tx, IngestionMainSql.DropIncoming, p, ct);
            await tx.CommitAsync(ct);
            return new IngestionMergeResult(inserted, updated, linked, review);
        }

        private sealed record Params(Guid OrganizationId, Guid? OrgUnitId, Guid? DataSourceId, Guid? RoleId);

        private static async Task<int> Exec(SqlConnection conn, SqlTransaction tx, string sql, Params p, CancellationToken ct)
        {
            await using var cmd = new SqlCommand(sql, conn, tx) { CommandTimeout = 180 };
            if (sql.Contains("@org", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@org", SqlDbType.UniqueIdentifier) { Value = p.OrganizationId });
            if (sql.Contains("@unit", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@unit", SqlDbType.UniqueIdentifier) { Value = (object?)p.OrgUnitId ?? DBNull.Value });
            if (sql.Contains("@role", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@role", SqlDbType.UniqueIdentifier) { Value = (object?)p.RoleId ?? DBNull.Value });
            if (sql.Contains("@ds", StringComparison.Ordinal))
                cmd.Parameters.Add(new SqlParameter("@ds", SqlDbType.UniqueIdentifier) { Value = (object?)p.DataSourceId ?? DBNull.Value });
            return await cmd.ExecuteNonQueryAsync(ct);
        }

        private static DataTable BuildIncomingTable(List<CleanRow> rows)
        {
            var table = new DataTable();
            table.Columns.Add("RowNo", typeof(int));
            table.Columns.Add("TempId", typeof(long));
            table.Columns.Add("PrincipalKey", typeof(Guid));
            table.Columns.Add("KeyHash", typeof(string));
            table.Columns.Add("EncKey", typeof(string));
            table.Columns.Add("Email", typeof(string));
            table.Columns.Add("FullName", typeof(string));
            table.Columns.Add("FirstName", typeof(string));
            table.Columns.Add("Mobile", typeof(string));
            table.Columns.Add("ConsumerNo", typeof(string));
            table.Columns.Add("DateOfBirth", typeof(DateTime));
            table.Columns.Add("Class", typeof(string));
            table.Columns.Add("PreferredLocale", typeof(string));

            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                table.Rows.Add(
                    i + 1, r.TempId, r.PrincipalKey,
                    (object?)r.KeyHash ?? DBNull.Value,
                    (object?)r.EncryptedKey ?? DBNull.Value,
                    (object?)r.Email ?? DBNull.Value,
                    (object?)r.FullName ?? DBNull.Value,
                    (object?)r.FirstName ?? DBNull.Value,
                    (object?)r.Mobile ?? DBNull.Value,
                    (object?)r.ConsumerNo ?? DBNull.Value,
                    (object?)r.DateOfBirth ?? DBNull.Value,
                    (object?)r.Class ?? DBNull.Value,
                    (object?)r.PreferredLocale ?? DBNull.Value);
            }
            return table;
        }
    }
}
