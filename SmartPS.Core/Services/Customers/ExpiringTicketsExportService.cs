using System.IO;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace SmartPS.Services.Customers;

public sealed record ExpiringTicketExportRow(
    string TicketCode,
    string CustomerName,
    string ApartmentCode,
    string PhoneNumber,
    string LicensePlate,
    string VehicleTypeName,
    DateTime EndDateLocal,
    int DaysRemaining);

public interface IExpiringTicketsExportService
{
    Task ExportExcelAsync(IReadOnlyList<ExpiringTicketExportRow> rows, string outputPath, CancellationToken cancellationToken = default);
    Task ExportPdfAsync(IReadOnlyList<ExpiringTicketExportRow> rows, string outputPath, CancellationToken cancellationToken = default);
}

public sealed class ExpiringTicketsExportService : IExpiringTicketsExportService
{
    public Task ExportExcelAsync(
        IReadOnlyList<ExpiringTicketExportRow> rows,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add("VeSapHetHan");

            ws.Cell(1, 1).Value = "DANH SÁCH VÉ THÁNG SẮP HẾT HẠN - NHẮC GIA HẠN";
            ws.Range(1, 1, 1, 9).Merge();
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;
            ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(2, 1).Value = $"Ngày xuất: {DateTime.Now:dd/MM/yyyy HH:mm}  ·  Tổng số vé: {rows.Count}";
            ws.Range(2, 1, 2, 9).Merge();
            ws.Cell(2, 1).Style.Font.Italic = true;
            ws.Cell(2, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            var headers = new[]
            {
                "STT", "Mã vé", "Họ và tên", "Căn hộ", "Số điện thoại",
                "Biển số", "Loại xe", "Ngày hết hạn", "Còn lại (ngày)"
            };

            for (var c = 0; c < headers.Length; c++)
            {
                var cell = ws.Cell(4, c + 1);
                cell.Value = headers[c];
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#FDF2E4");
                cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            }

            for (var i = 0; i < rows.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var r = rows[i];
                var rowIdx = 5 + i;
                ws.Cell(rowIdx, 1).Value = i + 1;
                ws.Cell(rowIdx, 2).Value = r.TicketCode;
                ws.Cell(rowIdx, 3).Value = r.CustomerName;
                ws.Cell(rowIdx, 4).Value = r.ApartmentCode;
                ws.Cell(rowIdx, 5).Value = r.PhoneNumber;
                ws.Cell(rowIdx, 6).Value = r.LicensePlate;
                ws.Cell(rowIdx, 7).Value = r.VehicleTypeName;
                ws.Cell(rowIdx, 8).Value = r.EndDateLocal.ToString("dd/MM/yyyy");
                ws.Cell(rowIdx, 9).Value = r.DaysRemaining;

                for (var c = 1; c <= 9; c++)
                {
                    ws.Cell(rowIdx, c).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
                }

                if (r.DaysRemaining <= 3)
                {
                    ws.Range(rowIdx, 1, rowIdx, 9).Style.Fill.BackgroundColor = XLColor.FromHtml("#FEF2F2");
                }
                else if (r.DaysRemaining <= 7)
                {
                    ws.Range(rowIdx, 1, rowIdx, 9).Style.Fill.BackgroundColor = XLColor.FromHtml("#FFFBEB");
                }
            }

            ws.Columns().AdjustToContents();
            workbook.SaveAs(outputPath);
        }, cancellationToken);
    }

    public Task ExportPdfAsync(
        IReadOnlyList<ExpiringTicketExportRow> rows,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            QuestPDF.Settings.License = LicenseType.Community;

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            var generatedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

            Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(28);
                    page.DefaultTextStyle(x => x.FontSize(9.5f).FontFamily("Segoe UI"));

                    page.Header().Column(col =>
                    {
                        col.Item().Text("DANH SÁCH VÉ THÁNG SẮP HẾT HẠN (NHẮC GIA HẠN)")
                            .FontSize(15).Bold().FontColor("#3F2862");
                        col.Item().PaddingTop(2).Text($"SmartPS · Ngày xuất: {generatedAt} · Tổng số vé cần nhắc: {rows.Count}")
                            .FontSize(9.5f).FontColor("#64748B");
                        col.Item().PaddingTop(8).LineHorizontal(1).LineColor("#E2E8F0");
                    });

                    page.Content().PaddingTop(10).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(32);
                            cols.RelativeColumn(1.2f);
                            cols.RelativeColumn(1.8f);
                            cols.RelativeColumn(0.9f);
                            cols.RelativeColumn(1.2f);
                            cols.RelativeColumn(1.1f);
                            cols.RelativeColumn(1.0f);
                            cols.RelativeColumn(1.0f);
                            cols.ConstantColumn(68);
                        });

                        var headers = new[] { "STT", "Mã vé", "Khách hàng", "Căn hộ", "Điện thoại", "Biển số", "Loại xe", "Hết hạn", "Còn (ngày)" };
                        table.Header(h =>
                        {
                            foreach (var text in headers)
                            {
                                h.Cell().Background("#FDF2E4").Border(0.5f).BorderColor("#CBD5E1")
                                    .Padding(5).Text(text).Bold().FontSize(9);
                            }
                        });

                        for (var i = 0; i < rows.Count; i++)
                        {
                            var r = rows[i];
                            var bg = r.DaysRemaining <= 3 ? "#FEF2F2" : r.DaysRemaining <= 7 ? "#FFFBEB" : "#FFFFFF";
                            void AddCell(string val, bool bold = false)
                            {
                                var cell = table.Cell().Background(bg).Border(0.5f).BorderColor("#E2E8F0").Padding(5).Text(val);
                                if (bold) cell.Bold();
                            }

                            AddCell((i + 1).ToString());
                            AddCell(r.TicketCode, bold: true);
                            AddCell(r.CustomerName);
                            AddCell(r.ApartmentCode);
                            AddCell(r.PhoneNumber);
                            AddCell(r.LicensePlate, bold: true);
                            AddCell(r.VehicleTypeName);
                            AddCell(r.EndDateLocal.ToString("dd/MM/yyyy"));
                            AddCell(r.DaysRemaining.ToString(), bold: true);
                        }
                    });

                    page.Footer().AlignRight().Text(x =>
                    {
                        x.Span("Trang ");
                        x.CurrentPageNumber();
                        x.Span(" / ");
                        x.TotalPages();
                    });
                });
            }).GeneratePdf(outputPath);
        }, cancellationToken);
    }
}
