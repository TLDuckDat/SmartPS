namespace SmartPS.Constants;

/// <summary>Mã loại xe mặc định của hệ thống (khớp seed_data.sql).</summary>
public static class VehicleTypeIds
{
    /// <summary>Loại 3 "Xe đạp / Xe điện": được phép gửi không biển số.</summary>
    public const int Bicycle = 3;

    public static bool IsBicycle(int vehicleTypeId) => vehicleTypeId == Bicycle;
}
