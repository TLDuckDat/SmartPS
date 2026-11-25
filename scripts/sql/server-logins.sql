-- ===================================================================================
-- SmartPS – tài khoản SQL quyền tối thiểu trên SQL Server Express của máy chủ (PLAN 6.3, 6.8; SEC-62, SEC-72; ADR-006)
-- Chạy bằng sqlcmd với quyền sysadmin, truyền mật khẩu qua biến (không ghi mật khẩu vào file):
--   sqlcmd -S localhost -E -i scripts\sql\server-logins.sql ^
--     -v WebPassword="..." DesktopPassword="..." MigratorPassword="..." DatabaseName="SmartPS"
-- Chạy lại nhiều lần được (chỉ tạo khi chưa có; luôn đặt lại quyền).
-- ===================================================================================
SET NOCOUNT ON;
SET XACT_ABORT ON;

USE [master];

IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'SmartPSWeb')
    EXEC (N'CREATE LOGIN [SmartPSWeb] WITH PASSWORD = N''$(WebPassword)'', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$(DatabaseName)]');
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'SmartPSDesktop')
    EXEC (N'CREATE LOGIN [SmartPSDesktop] WITH PASSWORD = N''$(DesktopPassword)'', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$(DatabaseName)]');
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'SmartPSMigrator')
    EXEC (N'CREATE LOGIN [SmartPSMigrator] WITH PASSWORD = N''$(MigratorPassword)'', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF, DEFAULT_DATABASE = [$(DatabaseName)]');

-- Vô hiệu tài khoản sa (SEC-91)
IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'sa' AND is_disabled = 0)
    ALTER LOGIN [sa] DISABLE;

USE [$(DatabaseName)];

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'SmartPSWeb')
    CREATE USER [SmartPSWeb] FOR LOGIN [SmartPSWeb];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'SmartPSDesktop')
    CREATE USER [SmartPSDesktop] FOR LOGIN [SmartPSDesktop];
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'SmartPSMigrator')
    CREATE USER [SmartPSMigrator] FOR LOGIN [SmartPSMigrator];

-- Web và desktop: chỉ đọc/ghi dữ liệu, không đổi schema
ALTER ROLE [db_datareader] ADD MEMBER [SmartPSWeb];
ALTER ROLE [db_datawriter] ADD MEMBER [SmartPSWeb];
ALTER ROLE [db_datareader] ADD MEMBER [SmartPSDesktop];
ALTER ROLE [db_datawriter] ADD MEMBER [SmartPSDesktop];
DENY ALTER ON SCHEMA::[dbo] TO [SmartPSWeb], [SmartPSDesktop];
DENY CREATE TABLE TO [SmartPSWeb], [SmartPSDesktop];

-- Nhật ký kiểm toán chỉ được thêm, không được sửa/xoá (SEC-72) – chặn ngay ở tầng CSDL
DENY UPDATE, DELETE ON [dbo].[AuditLogs] TO [SmartPSWeb], [SmartPSDesktop];

-- Migration + seed (scripts\deploy.ps1) chạy bằng tài khoản riêng
ALTER ROLE [db_owner] ADD MEMBER [SmartPSMigrator];

PRINT N'SmartPS logins configured for database $(DatabaseName).';
