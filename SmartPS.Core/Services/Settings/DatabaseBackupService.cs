using SmartPS.Services.Localization;
using System.IO;
using Microsoft.Data.SqlClient;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;

namespace SmartPS.Services.Settings;

public sealed record DatabaseBackupResult(
    bool Success,
    string Message,
    string? FilePath = null,
    long FileSizeBytes = 0,
    bool UsedCompression = false);

public interface IDatabaseBackupService
{
    Task<DatabaseBackupResult> BackupAsync(string targetBakPath, CancellationToken cancellationToken = default);
    Task<DatabaseBackupResult> RestoreAsync(string sourceBakPath, CancellationToken cancellationToken = default);
}

/// <summary>
/// Sao lưu và khôi phục cơ sở dữ liệu SQL Server trực tiếp từ màn hình Cài đặt.
/// Tự phát hiện phiên bản SQL Server (bỏ COMPRESSION trên Express / LocalDB) và kiểm tra tính toàn vẹn bằng RESTORE VERIFYONLY.
/// </summary>
public sealed class DatabaseBackupService : IDatabaseBackupService
{
    private readonly DatabaseConnectionInfo _connectionInfo;
    private readonly IAuthorizationGuard _guard;
    private readonly IAuditService _audit;

    public DatabaseBackupService(
        DatabaseConnectionInfo connectionInfo,
        IAuthorizationGuard guard,
        IAuditService audit)
    {
        _connectionInfo = connectionInfo ?? throw new ArgumentNullException(nameof(connectionInfo));
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    public static bool SupportsBackupCompression(string? sqlServerEdition)
    {
        if (string.IsNullOrWhiteSpace(sqlServerEdition)) return false;
        return !sqlServerEdition.Contains("Express", StringComparison.OrdinalIgnoreCase);
    }

    public static string BuildBackupSql(string databaseName, bool useCompression)
    {
        var safeDb = databaseName.Replace("]", "]]", StringComparison.Ordinal);
        var options = useCompression ? "COMPRESSION, CHECKSUM, INIT" : "CHECKSUM, INIT";
        return $"BACKUP DATABASE [{safeDb}] TO DISK = @path WITH {options};";
    }

    public async Task<DatabaseBackupResult> BackupAsync(string targetBakPath, CancellationToken cancellationToken = default)
    {
        await _guard.DemandAsync(Permissions.SettingsManage, "DatabaseBackup", null, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(targetBakPath))
        {
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_BackupPath"));
        }

        var fullPath = Path.GetFullPath(targetBakPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var csBuilder = new SqlConnectionStringBuilder(_connectionInfo.ConnectionString);
        var dbName = csBuilder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(dbName))
        {
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_DbName"));
        }

        var masterBuilder = new SqlConnectionStringBuilder(_connectionInfo.ConnectionString)
        {
            InitialCatalog = "master",
            Pooling = false
        };

        try
        {
            await using var conn = new SqlConnection(masterBuilder.ConnectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            string? edition;
            await using (var edCmd = new SqlCommand("SELECT CONVERT(nvarchar(128), SERVERPROPERTY('Edition'))", conn))
            {
                edition = (await edCmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))?.ToString();
            }

            var useCompression = SupportsBackupCompression(edition);
            var backupSql = BuildBackupSql(dbName, useCompression);

            await using (var cmd = new SqlCommand(backupSql, conn) { CommandTimeout = 300 })
            {
                cmd.Parameters.AddWithValue("@path", fullPath);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var verifyCmd = new SqlCommand("RESTORE VERIFYONLY FROM DISK = @path WITH CHECKSUM;", conn) { CommandTimeout = 300 })
            {
                verifyCmd.Parameters.AddWithValue("@path", fullPath);
                await verifyCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var size = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;

            await _audit.LogAsync(new AuditEntry(
                AuditActions.SettingsUpdate,
                AuditOutcome.Success,
                "DatabaseBackup",
                dbName,
                new { Action = "Backup", FilePath = fullPath, FileSizeBytes = size, UsedCompression = useCompression }),
                cancellationToken).ConfigureAwait(false);

            return new DatabaseBackupResult(
                true,
                AppText.Get("Str_UI_BackupOk", dbName, size / 1024.0 / 1024.0),
                fullPath,
                size,
                useCompression);
        }
        catch (Exception ex)
        {
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_BackupError", ex.Message));
        }
    }

    public async Task<DatabaseBackupResult> RestoreAsync(string sourceBakPath, CancellationToken cancellationToken = default)
    {
        await _guard.DemandAsync(Permissions.SettingsManage, "DatabaseRestore", null, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(sourceBakPath) || !File.Exists(sourceBakPath))
        {
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_MissingBackup"));
        }

        var fullPath = Path.GetFullPath(sourceBakPath);
        var csBuilder = new SqlConnectionStringBuilder(_connectionInfo.ConnectionString);
        var dbName = csBuilder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(dbName))
        {
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_DbName"));
        }

        var safeDb = dbName.Replace("]", "]]", StringComparison.Ordinal);
        var masterBuilder = new SqlConnectionStringBuilder(_connectionInfo.ConnectionString)
        {
            InitialCatalog = "master",
            Pooling = false
        };

        try
        {
            SqlConnection.ClearAllPools();

            await using var conn = new SqlConnection(masterBuilder.ConnectionString);
            await conn.OpenAsync(cancellationToken).ConfigureAwait(false);

            // Kiểm tra tệp .bak hợp lệ trước khi ngắt kết nối và ghi đè DB hiện tại
            await using (var verifyCmd = new SqlCommand("RESTORE VERIFYONLY FROM DISK = @path;", conn) { CommandTimeout = 300 })
            {
                verifyCmd.Parameters.AddWithValue("@path", fullPath);
                await verifyCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var restoreSql = $"""
                ALTER DATABASE [{safeDb}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                BEGIN TRY
                    RESTORE DATABASE [{safeDb}] FROM DISK = @path WITH REPLACE;
                    ALTER DATABASE [{safeDb}] SET MULTI_USER;
                END TRY
                BEGIN CATCH
                    IF DB_ID(@dbName) IS NOT NULL
                        ALTER DATABASE [{safeDb}] SET MULTI_USER;
                    THROW;
                END CATCH
                """;

            await using (var restoreCmd = new SqlCommand(restoreSql, conn) { CommandTimeout = 300 })
            {
                restoreCmd.Parameters.AddWithValue("@path", fullPath);
                restoreCmd.Parameters.AddWithValue("@dbName", dbName);
                await restoreCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            SqlConnection.ClearAllPools();

            try
            {
                await _audit.LogAsync(new AuditEntry(
                    AuditActions.SettingsUpdate,
                    AuditOutcome.Success,
                    "DatabaseRestore",
                    dbName,
                    new { Action = "Restore", SourceFile = fullPath }),
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Bản sao lưu cũ có thể khác chuỗi audit hash hiện tại — không làm thất bại khôi phục
            }

            return new DatabaseBackupResult(
                true,
                AppText.Get("Str_UI_RestoreOk", dbName),
                fullPath);
        }
        catch (Exception ex)
        {
            SqlConnection.ClearAllPools();
            return new DatabaseBackupResult(false, AppText.Get("Str_UI_RestoreError", ex.Message));
        }
    }
}
