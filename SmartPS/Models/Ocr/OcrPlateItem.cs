using System.Text.Json.Serialization;

namespace SmartPS.Models.Ocr;

public class OcrPlateItem
{
    [JsonPropertyName("plate_text")]
    public string PlateText { get; set; } = string.Empty;

    [JsonPropertyName("detection_confidence")]
    public double DetectionConfidence { get; set; }

    [JsonPropertyName("ocr_confidence")]
    public double OcrConfidence { get; set; }

    [JsonPropertyName("crop_path")]
    public string? CropPath { get; set; }

    /// <summary>Loại xe engine nhận ra (car, motorcycle, bus, truck, unknown); null nếu không có dữ liệu.</summary>
    [JsonPropertyName("vehicle_type")]
    public string? VehicleType { get; set; }

    [JsonPropertyName("vehicle_confidence")]
    public double VehicleConfidence { get; set; }

    /// <summary>Khung biển số [x1, y1, x2, y2] theo điểm ảnh của ảnh gốc; null nếu engine không trả về.</summary>
    [JsonIgnore]
    public int[]? PlateBox { get; set; }
}
