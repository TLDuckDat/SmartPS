using System.Text;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.DTOs.Customers;
using SmartPS.Models.Parking;
using SmartPS.Services.Customers;

namespace SmartPS.Tests.Integration;

/// <summary>
/// Nhập hộ dân và phương tiện từ CSV/XLSX: đọc tệp (BOM, dấu phân cách, ô có ngoặc kép, tiêu đề tiếng Việt), kiểm tra từng dòng
/// (bắt buộc, độ dài, loại xe, trùng biển số, xung đột chủ xe, giới hạn xe mỗi hộ), và lưu trong một giao dịch.
/// </summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class CustomerImportServiceTests : IClassFixture<SqlServerDatabaseFixture>, IDisposable
{
    private const string Header = "ApartmentCode,FullName,PhoneNumber,LicensePlate,VehicleType,Email,IdentityCard,Color,Brand,MaxVehicles,Notes";

    private sealed class SyncProgress<T> : IProgress<T>
    {
        public List<T> Reports { get; } = new();
        public void Report(T value) => Reports.Add(value);
    }

    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smartps-import-" + Guid.NewGuid().ToString("N"));

    public CustomerImportServiceTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        foreach (var sp in _providers)
        {
            sp.Dispose();
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private readonly List<ServiceProvider> _providers = new();

    /// <summary>Dịch vụ nhập chạy dưới tài khoản Admin (có Parking.Configure) với guard/audit thật.</summary>
    private CustomerImportService Service()
    {
        var sp = IntegrationServices.Create(_db);
        _providers.Add(sp);
        sp.LoginAdminAsync().GetAwaiter().GetResult();
        return new CustomerImportService(sp.DbFactory(), sp.GetRequiredService<IAuthorizationGuard>(), sp.GetRequiredService<IAuditService>());
    }

    private async Task<CustomerImportService> ServiceForRoleAsync(string roleName)
    {
        var user = await TestUsers.CreateAsync(_db.Factory, roleName);
        var sp = IntegrationServices.Create(_db);
        _providers.Add(sp);
        await sp.LoginAsync(user.Username);
        return new CustomerImportService(sp.DbFactory(), sp.GetRequiredService<IAuthorizationGuard>(), sp.GetRequiredService<IAuditService>());
    }

    private string WriteCsv(string content, string name = "import.csv", bool bom = false)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content, new UTF8Encoding(bom));
        return path;
    }

    private string CsvFile(params string[] rows) => WriteCsv(Header + "\n" + string.Join("\n", rows) + "\n");

    private static string Row(string apartment, string name, string phone, string plate, string type = "Xe máy",
        string email = "", string identity = "", string color = "", string brand = "", string max = "", string notes = "")
        => string.Join(",", apartment, name, phone, plate, type, email, identity, color, brand, max, notes);

    private static string NewPlate() => GateTestData.Raw(GateTestData.UniqueNormalizedPlate());

    private static string NewApartment() => GateTestData.UniqueApartment();

    private static string NewPhone() => GateTestData.UniquePhone();

    // ---- reading files ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Valid_rows_are_previewed_with_normalised_plate_and_resolved_vehicle_type()
    {
        _db.RequireAvailable();
        var plate = NewPlate();
        var path = CsvFile(Row(NewApartment(), "Nguyễn Văn An", NewPhone(), plate, "xe máy", color: "Đỏ"));

        var preview = await Service().PreviewAsync(path);

        var row = Assert.Single(preview.Rows);
        Assert.Equal(CustomerImportRowStatus.Valid, row.Status);
        Assert.Equal(2, row.RowNumber);
        Assert.Equal(plate.Replace("-", "").Replace(".", ""), row.LicensePlate);
        Assert.Equal("Xe máy", row.Record!.VehicleTypeName);
        Assert.True(row.Record.VehicleTypeId > 0);
        Assert.Equal("Đỏ", row.Record.Color);
        Assert.True(preview.CanSave);
        Assert.Equal((1, 1, 0, 0), (preview.TotalRows, preview.ValidRows, preview.ErrorRows, preview.WarningRows));
    }

    [Fact]
    public async Task Vietnamese_headers_semicolons_and_bom_are_understood()
    {
        _db.RequireAvailable();
        var content = "Mã căn hộ;Họ tên;SDT;Biển số;Loại xe\n" +
                      $"{NewApartment()};Trần Thị Bình;{NewPhone()};{NewPlate()};Xe máy\n";
        var path = WriteCsv(content, bom: true);

        var preview = await Service().PreviewAsync(path);

        Assert.Equal(CustomerImportRowStatus.Valid, Assert.Single(preview.Rows).Status);
        Assert.Equal("Trần Thị Bình", preview.Rows[0].OwnerName);
    }

    [Fact]
    public async Task Vietnamese_phone_header_with_d_stroke_is_recognised()
    {
        _db.RequireAvailable();
        var content = "Mã căn hộ,Họ tên,Số điện thoại,Biển số,Loại xe\n" +
                      $"{NewApartment()},Trần Thị Bình,{NewPhone()},{NewPlate()},Xe máy\n";

        var preview = await Service().PreviewAsync(WriteCsv(content, bom: true));

        Assert.Equal(CustomerImportRowStatus.Valid, Assert.Single(preview.Rows).Status);
    }

    [Fact]
    public async Task Tab_delimited_file_is_detected()
    {
        _db.RequireAvailable();
        var content = "ApartmentCode\tFullName\tPhoneNumber\tLicensePlate\tVehicleType\n" +
                      $"{NewApartment()}\tLê Văn Cường\t{NewPhone()}\t{NewPlate()}\tXe máy\n";

        var preview = await Service().PreviewAsync(WriteCsv(content));

        Assert.Equal(CustomerImportRowStatus.Valid, Assert.Single(preview.Rows).Status);
    }

    [Fact]
    public async Task Quoted_fields_with_commas_quotes_and_line_breaks_are_kept_whole()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var content = Header + "\n" +
                      $"{apartment},\"Nguyễn, Văn \"\"Tí\"\"\",{NewPhone()},{NewPlate()},Xe máy,,,,,,\"dòng 1\ndòng 2\"\n";

        var preview = await Service().PreviewAsync(WriteCsv(content));

        var record = Assert.Single(preview.Records);
        Assert.Equal("Nguyễn, Văn \"Tí\"", record.FullName);
        Assert.Equal("dòng 1\ndòng 2", record.Notes);
    }

    [Fact]
    public async Task Blank_lines_are_skipped_and_row_numbers_follow_the_file_lines()
    {
        _db.RequireAvailable();
        var content = Header + "\n" +
                      Row(NewApartment(), "A", NewPhone(), NewPlate()) + "\n" +
                      ",,,,\n" +
                      "\n" +
                      Row(NewApartment(), "B", NewPhone(), NewPlate()) + "\n";

        var preview = await Service().PreviewAsync(WriteCsv(content));

        Assert.Equal(new[] { 2, 5 }, preview.Rows.Select(r => r.RowNumber).ToArray());
    }

    [Fact]
    public async Task Windows_line_endings_are_supported()
    {
        _db.RequireAvailable();
        var content = (Header + "\n" + Row(NewApartment(), "A", NewPhone(), NewPlate()) + "\n").Replace("\n", "\r\n");

        var preview = await Service().PreviewAsync(WriteCsv(content));

        Assert.Single(preview.Rows);
    }

    [Fact]
    public async Task Missing_required_column_is_a_format_error_naming_it()
    {
        _db.RequireAvailable();
        var path = WriteCsv("ApartmentCode,FullName,PhoneNumber,LicensePlate\nA-1,An,0912345678,51F12345\n");

        var ex = await Assert.ThrowsAsync<FormatException>(() => Service().PreviewAsync(path));

        Assert.Contains("VehicleType", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData(Header + "\n")]
    [InlineData(Header + "\n\n,,,,,\n")]
    public async Task File_without_data_rows_is_rejected(string content)
    {
        _db.RequireAvailable();
        await Assert.ThrowsAsync<FormatException>(() => Service().PreviewAsync(WriteCsv(content)));
    }

    [Fact]
    public async Task Unsupported_extension_missing_file_and_blank_path_are_rejected()
    {
        _db.RequireAvailable();
        var txt = Path.Combine(_dir, "data.txt");
        File.WriteAllText(txt, "x");

        await Assert.ThrowsAsync<NotSupportedException>(() => Service().PreviewAsync(txt));
        await Assert.ThrowsAsync<FileNotFoundException>(() => Service().PreviewAsync(Path.Combine(_dir, "nope.csv")));
        await Assert.ThrowsAsync<FileNotFoundException>(() => Service().PreviewAsync(" "));
    }

    [Fact]
    public async Task Cancelled_token_aborts_the_preview()
    {
        _db.RequireAvailable();
        var path = CsvFile(Row(NewApartment(), "A", NewPhone(), NewPlate()));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().PreviewAsync(path, null, cts.Token));
    }

    [Fact]
    public async Task Excel_file_is_read_like_csv()
    {
        _db.RequireAvailable();
        var path = Path.Combine(_dir, "import.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.AddWorksheet("Residents");
            var headers = new[] { "ApartmentCode", "FullName", "PhoneNumber", "LicensePlate", "VehicleType" };
            for (var i = 0; i < headers.Length; i++)
            {
                sheet.Cell(1, i + 1).Value = headers[i];
            }

            sheet.Cell(2, 1).Value = NewApartment();
            sheet.Cell(2, 2).Value = "Phạm Văn Dũng";
            sheet.Cell(2, 3).Value = NewPhone();
            sheet.Cell(2, 4).Value = NewPlate();
            sheet.Cell(2, 5).Value = "Xe máy";
            workbook.SaveAs(path);
        }

        var preview = await Service().PreviewAsync(path);

        var row = Assert.Single(preview.Rows);
        Assert.Equal(CustomerImportRowStatus.Valid, row.Status);
        Assert.Equal("Phạm Văn Dũng", row.OwnerName);
        Assert.Equal(2, row.RowNumber);
    }

    [Fact]
    public async Task Preview_reports_progress_up_to_the_last_row()
    {
        _db.RequireAvailable();
        var path = CsvFile(
            Row(NewApartment(), "A", NewPhone(), NewPlate()),
            Row(NewApartment(), "B", NewPhone(), NewPlate()),
            Row(NewApartment(), "C", NewPhone(), NewPlate()));
        var progress = new SyncProgress<CustomerImportProgress>();

        await Service().PreviewAsync(path, progress);

        Assert.NotEmpty(progress.Reports);
        var last = progress.Reports.Last();
        Assert.Equal(3, last.TotalRows);
        Assert.Equal(3, last.ProcessedRows);
        Assert.Equal(100, last.Percent);
    }

    // ---- row validation -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Missing_required_values_are_reported_per_field()
    {
        _db.RequireAvailable();
        var path = CsvFile(",,,,");
        // dòng toàn trống bị bỏ qua nên thêm một ô có giá trị để dòng được đọc
        path = CsvFile(",An,,,");

        var preview = await Service().PreviewAsync(path);

        var row = Assert.Single(preview.Rows);
        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
        Assert.Contains("Mã căn hộ", row.Message);
        Assert.Contains("Số điện thoại", row.Message);
        Assert.Contains("Biển số", row.Message);
        Assert.Contains("Loại phương tiện", row.Message);
        Assert.DoesNotContain("Họ tên", row.Message);
        Assert.False(preview.CanSave);
    }

    [Fact]
    public async Task Too_long_values_are_reported()
    {
        _db.RequireAvailable();
        var path = CsvFile(Row(new string('A', 21), new string('N', 101), new string('9', 21), NewPlate(), email: new string('e', 101)));

        var row = Assert.Single((await Service().PreviewAsync(path)).Rows);

        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
        Assert.Contains("Mã căn hộ", row.Message);
        Assert.Contains("Họ tên", row.Message);
        Assert.Contains("Số điện thoại", row.Message);
        Assert.Contains("Email", row.Message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("21")]
    [InlineData("abc")]
    [InlineData("-1")]
    public async Task Invalid_max_vehicles_is_an_error(string max)
    {
        _db.RequireAvailable();
        var row = Assert.Single((await Service().PreviewAsync(CsvFile(Row(NewApartment(), "A", NewPhone(), NewPlate(), max: max)))).Rows);
        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("20")]
    public async Task Max_vehicles_boundaries_are_accepted(string max)
    {
        _db.RequireAvailable();
        var row = Assert.Single((await Service().PreviewAsync(CsvFile(Row(NewApartment(), "A", NewPhone(), NewPlate(), max: max)))).Rows);
        Assert.Equal(CustomerImportRowStatus.Valid, row.Status);
        Assert.Equal(int.Parse(max), row.Record!.MaxVehicles);
    }

    [Fact]
    public async Task Unknown_vehicle_type_is_an_error_naming_the_type()
    {
        _db.RequireAvailable();
        var row = Assert.Single((await Service().PreviewAsync(CsvFile(Row(NewApartment(), "A", NewPhone(), NewPlate(), "Máy bay")))).Rows);

        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
        Assert.Contains("Máy bay", row.Message);
    }

    [Fact]
    public async Task Same_plate_twice_in_the_file_marks_the_second_row_only()
    {
        _db.RequireAvailable();
        var plate = NewPlate();
        var path = CsvFile(
            Row(NewApartment(), "A", NewPhone(), plate),
            Row(NewApartment(), "B", NewPhone(), plate.ToLowerInvariant().Replace("-", " ")));

        var preview = await Service().PreviewAsync(path);

        Assert.Equal(CustomerImportRowStatus.Valid, preview.Rows[0].Status);
        Assert.Equal(CustomerImportRowStatus.Error, preview.Rows[1].Status);
        Assert.Contains("2", preview.Rows[1].Message);
        Assert.False(preview.CanSave);
        Assert.Equal(1, preview.ErrorRows);
        Assert.Equal(1, preview.ValidRows);
    }

    [Fact]
    public async Task Same_household_and_phone_with_a_different_name_is_a_conflict()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        var path = CsvFile(
            Row(apartment, "Nguyễn An", phone, NewPlate()),
            Row(apartment, "Trần Bình", phone, NewPlate()));

        var preview = await Service().PreviewAsync(path);

        Assert.Equal(CustomerImportRowStatus.Valid, preview.Rows[0].Status);
        Assert.Equal(CustomerImportRowStatus.Error, preview.Rows[1].Status);
    }

    [Fact]
    public async Task Same_owner_with_two_vehicles_is_fine_within_the_household_limit()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        var path = CsvFile(
            Row(apartment, "Nguyễn An", phone, NewPlate()),
            Row(apartment, "nguyễn an", phone, NewPlate()));

        var preview = await Service().PreviewAsync(path);

        Assert.All(preview.Rows, r => Assert.Equal(CustomerImportRowStatus.Valid, r.Status));
    }

    [Fact]
    public async Task Different_max_vehicles_for_the_same_household_is_a_conflict()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var path = CsvFile(
            Row(apartment, "An", NewPhone(), NewPlate(), max: "3"),
            Row(apartment, "Bình", NewPhone(), NewPlate(), max: "4"));

        var preview = await Service().PreviewAsync(path);

        Assert.Equal(CustomerImportRowStatus.Valid, preview.Rows[0].Status);
        Assert.Equal(CustomerImportRowStatus.Error, preview.Rows[1].Status);
    }

    [Fact]
    public async Task Household_over_the_default_limit_of_two_vehicles_flags_the_third_row()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var path = CsvFile(
            Row(apartment, "An", NewPhone(), NewPlate()),
            Row(apartment, "Bình", NewPhone(), NewPlate()),
            Row(apartment, "Cường", NewPhone(), NewPlate()));

        var preview = await Service().PreviewAsync(path);

        Assert.Equal(new[] { CustomerImportRowStatus.Valid, CustomerImportRowStatus.Valid, CustomerImportRowStatus.Error },
            preview.Rows.Select(r => r.Status).ToArray());
        Assert.False(preview.CanSave);
    }

    [Fact]
    public async Task Explicit_max_vehicles_raises_the_household_limit()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var path = CsvFile(
            Row(apartment, "An", NewPhone(), NewPlate(), max: "3"),
            Row(apartment, "Bình", NewPhone(), NewPlate(), max: "3"),
            Row(apartment, "Cường", NewPhone(), NewPlate(), max: "3"));

        var preview = await Service().PreviewAsync(path);

        Assert.All(preview.Rows, r => Assert.Equal(CustomerImportRowStatus.Valid, r.Status));
        Assert.True(preview.CanSave);
    }

    // ---- saving -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Save_creates_household_resident_customer_and_normalised_vehicle()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        var plate = NewPlate();
        var preview = await Service().PreviewAsync(CsvFile(
            Row(apartment, "Nguyễn Văn An", phone, plate, email: "an@example.com", identity: "012345678901", color: "Xanh", brand: "Honda", max: "3", notes: "Căn góc")));

        var result = await Service().SaveAsync(preview);

        Assert.Equal((1, 1, 1, 0), (result.CreatedHouseholds, result.CreatedCustomers, result.CreatedVehicles, result.SkippedVehicles));
        await using var ctx = _db.CreateContext();
        var household = await ctx.Households.SingleAsync(h => h.ApartmentCode == apartment);
        Assert.True(household.IsActive);
        Assert.Equal(3, household.MaxVehicles);
        Assert.Equal("Căn góc", household.Notes);
        var customer = await ctx.Customers.SingleAsync(c => c.HouseholdId == household.HouseholdId);
        Assert.Equal("Nguyễn Văn An", customer.FullName);
        Assert.Equal(CustomerType.Resident, customer.Type);
        Assert.Equal(phone, customer.PhoneNumber);
        Assert.Equal("an@example.com", customer.Email);
        Assert.True(customer.IsActive);
        var vehicle = await ctx.Vehicles.SingleAsync(v => v.OwnerCustomerId == customer.CustomerId);
        Assert.Equal(plate.Replace("-", "").Replace(".", ""), vehicle.LicensePlate);
        Assert.Equal("Xanh", vehicle.Color);
        Assert.Equal("Honda", vehicle.Brand);
        Assert.True(vehicle.IsActive);
    }

    [Fact]
    public async Task Save_does_not_throw_when_the_database_has_apartments_that_differ_only_by_the_stroked_d()
    {
        _db.RequireAvailable();
        var suffix = NewApartment().Replace("-", "");
        var withStroke = "Đ" + suffix;
        var plain = "D" + suffix;
        await using (var seed = _db.CreateContext())
        {
            seed.Households.Add(new Household { ApartmentCode = withStroke, MaxVehicles = 2 });
            seed.Households.Add(new Household { ApartmentCode = plain, MaxVehicles = 2 });
            await seed.SaveChangesAsync();
        }

        var preview = await Service().PreviewAsync(CsvFile(Row(plain, "An", NewPhone(), NewPlate())));
        var result = await Service().SaveAsync(preview);

        Assert.Equal(0, result.CreatedHouseholds);
        Assert.Equal(1, result.CreatedVehicles);
        await using var ctx = _db.CreateContext();
        var household = await ctx.Households.SingleAsync(h => h.ApartmentCode == plain);
        Assert.Single(await ctx.Customers.Where(c => c.HouseholdId == household.HouseholdId).ToListAsync());
    }

    [Fact]
    public async Task Household_without_max_vehicles_takes_the_default_from_settings()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate())));

        await Service().SaveAsync(preview);

        await using var ctx = _db.CreateContext();
        Assert.Equal(2, (await ctx.Households.SingleAsync(h => h.ApartmentCode == apartment)).MaxVehicles);
    }

    [Fact]
    public async Task One_owner_with_two_vehicles_creates_one_customer()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        var preview = await Service().PreviewAsync(CsvFile(
            Row(apartment, "An", phone, NewPlate()),
            Row(apartment, "An", phone, NewPlate())));

        var result = await Service().SaveAsync(preview);

        Assert.Equal((1, 1, 2), (result.CreatedHouseholds, result.CreatedCustomers, result.CreatedVehicles));
    }

    [Fact]
    public async Task Importing_the_same_file_twice_skips_existing_vehicles_without_duplicates()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var path = CsvFile(Row(apartment, "An", NewPhone(), NewPlate()));
        await Service().SaveAsync(await Service().PreviewAsync(path));

        var second = await Service().PreviewAsync(path);
        var row = Assert.Single(second.Rows);
        Assert.Equal(CustomerImportRowStatus.Warning, row.Status);
        Assert.True(second.CanSave);
        Assert.Equal(1, second.WarningRows);

        var result = await Service().SaveAsync(second);

        Assert.Equal((0, 0, 0, 1), (result.CreatedHouseholds, result.CreatedCustomers, result.CreatedVehicles, result.SkippedVehicles));
        await using var ctx = _db.CreateContext();
        Assert.Equal(1, await ctx.Households.CountAsync(h => h.ApartmentCode == apartment));
        Assert.Equal(1, await ctx.Vehicles.CountAsync(v => v.OwnerCustomer!.Household!.ApartmentCode == apartment));
    }

    [Fact]
    public async Task Plate_already_owned_by_another_customer_is_an_error()
    {
        _db.RequireAvailable();
        var plate = NewPlate();
        await Service().SaveAsync(await Service().PreviewAsync(CsvFile(Row(NewApartment(), "An", NewPhone(), plate))));

        var preview = await Service().PreviewAsync(CsvFile(Row(NewApartment(), "Bình", NewPhone(), plate)));

        var row = Assert.Single(preview.Rows);
        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
        Assert.Contains("chủ xe khác", row.Message);
        Assert.False(preview.CanSave);
    }

    [Fact]
    public async Task Existing_owner_with_a_different_name_is_an_error()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        await Service().SaveAsync(await Service().PreviewAsync(CsvFile(Row(apartment, "Nguyễn An", phone, NewPlate()))));

        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "Người Khác", phone, NewPlate())));

        Assert.Equal(CustomerImportRowStatus.Error, Assert.Single(preview.Rows).Status);
    }

    [Fact]
    public async Task Adding_vehicles_to_an_existing_household_counts_the_vehicles_it_already_has()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var phone = NewPhone();
        await Service().SaveAsync(await Service().PreviewAsync(CsvFile(
            Row(apartment, "An", phone, NewPlate()),
            Row(apartment, "An", phone, NewPlate()))));

        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", phone, NewPlate())));

        var row = Assert.Single(preview.Rows);
        Assert.Equal(CustomerImportRowStatus.Error, row.Status);
        Assert.Contains("2", row.Message);
    }

    [Fact]
    public async Task Explicit_max_vehicles_that_differs_from_the_stored_household_limit_is_an_error()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        await Service().SaveAsync(await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate(), max: "3"))));

        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "Bình", NewPhone(), NewPlate(), max: "5")));

        Assert.Equal(CustomerImportRowStatus.Error, Assert.Single(preview.Rows).Status);
    }

    [Fact]
    public async Task Save_refuses_a_preview_with_errors_and_a_null_preview()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate(), "Máy bay")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().SaveAsync(preview));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Service().SaveAsync(null!));
        await using var ctx = _db.CreateContext();
        Assert.False(await ctx.Households.AnyAsync(h => h.ApartmentCode == apartment));
    }

    [Fact]
    public async Task Empty_preview_cannot_be_saved()
    {
        _db.RequireAvailable();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().SaveAsync(new CustomerImportPreview()));
    }

    [Fact]
    public async Task Save_is_all_or_nothing_when_a_later_row_fails()
    {
        _db.RequireAvailable();
        var goodApartment = NewApartment();
        var badApartment = NewApartment();
        var vehicleTypeId = await _data.MotorbikeTypeIdAsync();
        var good = new CustomerImportRecord(2, goodApartment, "An", NewPhone(), null, null,
            GateTestData.UniqueNormalizedPlate(), "Xe máy", vehicleTypeId, null, null, null, null);
        var bad = new CustomerImportRecord(3, badApartment, "Bình", NewPhone(), null, null,
            GateTestData.UniqueNormalizedPlate(), "Loại không tồn tại", 0, null, null, null, null);
        var preview = new CustomerImportPreview
        {
            Rows = new[]
            {
                new CustomerImportRowResult { RowNumber = 2, Status = CustomerImportRowStatus.Valid, Record = good },
                new CustomerImportRowResult { RowNumber = 3, Status = CustomerImportRowStatus.Valid, Record = bad }
            },
            Records = new[] { good, bad }
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => Service().SaveAsync(preview));

        await using var ctx = _db.CreateContext();
        Assert.False(await ctx.Households.AnyAsync(h => h.ApartmentCode == goodApartment));
        Assert.False(await ctx.Households.AnyAsync(h => h.ApartmentCode == badApartment));
        Assert.False(await ctx.Vehicles.AnyAsync(v => v.LicensePlate == good.LicensePlate));
    }

    [Fact]
    public async Task Save_reports_progress_ending_at_one_hundred_percent()
    {
        _db.RequireAvailable();
        var preview = await Service().PreviewAsync(CsvFile(
            Row(NewApartment(), "An", NewPhone(), NewPlate()),
            Row(NewApartment(), "Bình", NewPhone(), NewPlate())));
        var progress = new SyncProgress<CustomerImportProgress>();

        await Service().SaveAsync(preview, progress);

        Assert.Equal(100, progress.Reports.Last().Percent);
        Assert.Equal(2, progress.Reports.Last().TotalRows);
    }

    [Fact]
    public async Task Cancelled_token_aborts_the_save_without_writing()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate())));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().SaveAsync(preview, null, cts.Token));

        await using var ctx = _db.CreateContext();
        Assert.False(await ctx.Households.AnyAsync(h => h.ApartmentCode == apartment));
    }

    [Fact]
    public void Constructor_rejects_a_null_factory()
    {
        var sp = IntegrationServices.Create(_db);
        _providers.Add(sp);
        Assert.Throws<ArgumentNullException>(() => new CustomerImportService(
            null!, sp.GetRequiredService<IAuthorizationGuard>(), sp.GetRequiredService<IAuditService>()));
    }

    [Fact]
    public async Task Save_without_Parking_Configure_is_denied_and_logs_ACCESS_DENIED()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate())));
        var denied = await ServiceForRoleAsync("Operator");
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        await Assert.ThrowsAsync<PermissionDeniedException>(() => denied.SaveAsync(preview));

        Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.AccessDenied));
        await using var ctx = _db.CreateContext();
        Assert.False(await ctx.Households.AnyAsync(h => h.ApartmentCode == apartment));
    }

    [Fact]
    public async Task Preview_without_Parking_Configure_is_denied()
    {
        _db.RequireAvailable();
        var denied = await ServiceForRoleAsync("Operator");

        await Assert.ThrowsAsync<PermissionDeniedException>(() => denied.PreviewAsync(CsvFile(Row(NewApartment(), "An", NewPhone(), NewPlate()))));
    }

    [Fact]
    public async Task Save_writes_audit_rows_for_created_households_customers_and_vehicles()
    {
        _db.RequireAvailable();
        var apartment = NewApartment();
        var preview = await Service().PreviewAsync(CsvFile(Row(apartment, "An", NewPhone(), NewPlate())));
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        await Service().SaveAsync(preview);

        Assert.NotEmpty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.HouseholdCreate));
        Assert.NotEmpty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.CustomerCreate));
        Assert.NotEmpty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.VehicleCreate));
    }
}
