using SmartPS.Services.Localization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.IO;

namespace SmartPS.Data;

/// <summary>
/// Tạo/cấu hình database, áp dụng migrations rồi nạp dữ liệu mặc định bằng script seed có thể chạy lại.
/// </summary>
public static class DbInitializer
{
    public static async Task InitializeAsync(SmartPsDbContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var connectionString = context.Database.GetConnectionString()
            ?? throw new InvalidOperationException(AppText.Get("Msg_Db_NoConnectionString"));

        // Đóng mọi kết nối đang mở trên context và xoá pool trước khi đổi Collation/RCSI
        await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        SqlConnection.ClearAllPools();

        await EnsureDatabaseConfiguredAsync(connectionString, cancellationToken).ConfigureAwait(false);

        // Chạy migration với pool sạch để không gặp lỗi "session is in the kill state"
        await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        await context.Database.CloseConnectionAsync().ConfigureAwait(false);
        SqlConnection.ClearAllPools();

        var seedPath = Path.Combine(AppContext.BaseDirectory, "seed_data.sql");
        if (!File.Exists(seedPath))
            throw new FileNotFoundException(AppText.Get("Msg_Db_SeedMissing"), seedPath);

        var seedSql = await File.ReadAllTextAsync(seedPath, cancellationToken).ConfigureAwait(false);

        // Thực thi script seed trên một kết nối mới không dùng pool để tránh lỗi reset trạng thái kết nối cũ
        var seedBuilder = new SqlConnectionStringBuilder(connectionString) { Pooling = false };
        await using var seedConnection = new SqlConnection(seedBuilder.ConnectionString);
        await seedConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var seedCommand = new SqlCommand(seedSql, seedConnection) { CommandTimeout = 120 };
        await seedCommand.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Tạo database với collation của model (nếu chưa có) và bật READ_COMMITTED_SNAPSHOT trước khi migrate.
    /// Gộp việc đổi collation và RCSI vào duy nhất một phiên SINGLE_USER để không kill phiên vừa mở lại.
    /// </summary>
    public static async Task EnsureDatabaseConfiguredAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        var databaseName = target.InitialCatalog;
        if (string.IsNullOrEmpty(databaseName))
        {
            return;
        }

        SqlConnection.ClearAllPools();

        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", Pooling = false };
        await using (var connection = new SqlConnection(master.ConnectionString))
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = new SqlCommand(ConfigureDatabaseSql, connection) { CommandTimeout = 120 };
            command.Parameters.AddWithValue("db", databaseName);
            command.Parameters.AddWithValue("collation", SmartPsDbContext.DatabaseCollation);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        SqlConnection.ClearAllPools();
    }

    // Gộp đổi collation và bật RCSI trong một lần SINGLE_USER duy nhất khi cần thiết
    private const string ConfigureDatabaseSql = """
        DECLARE @name nvarchar(260) = QUOTENAME(@db);
        IF DB_ID(@db) IS NULL
            EXEC(N'CREATE DATABASE ' + @name + N' COLLATE ' + @collation);

        DECLARE @needCollation bit = CASE WHEN CONVERT(nvarchar(128), DATABASEPROPERTYEX(@db, 'Collation')) <> @collation THEN 1 ELSE 0 END;
        DECLARE @needRcsi bit = CASE WHEN (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = @db) = 0 THEN 1 ELSE 0 END;

        IF @needCollation = 1 OR @needRcsi = 1
        BEGIN
            DECLARE @sql nvarchar(max) = N'ALTER DATABASE ' + @name + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; ';
            IF @needCollation = 1
                SET @sql += N'ALTER DATABASE ' + @name + N' COLLATE ' + @collation + N'; ';
            IF @needRcsi = 1
                SET @sql += N'ALTER DATABASE ' + @name + N' SET READ_COMMITTED_SNAPSHOT ON; ';
            SET @sql += N'ALTER DATABASE ' + @name + N' SET MULTI_USER;';
            EXEC(@sql);
        END
        """;
}
