using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Services.GateControl;

namespace SmartPS.Web.Api.Jobs;

/// <summary>Cập nhật trang mã lấy xe dùng để demo; chỉ chạy khi cấu hình DemoCodes:Folder.</summary>
public sealed partial class DemoCodesJob(
    IDbContextFactory<SmartPsDbContext> factory, ILogger<DemoCodesJob> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!string.IsNullOrWhiteSpace(DemoCodes.Folder)) LogEnabled(logger);
        return DemoCodes.RunAsync(factory, stoppingToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "DemoCodes:Folder đang bật: mã lấy xe được ghi ra tệp. Chỉ dùng để demo.")]
    private static partial void LogEnabled(ILogger logger);
}
