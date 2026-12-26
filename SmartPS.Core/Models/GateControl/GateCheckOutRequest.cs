using SmartPS.Models.Parking;

namespace SmartPS.Models.GateControl;

public class GateCheckOutRequest
{
    public string? ObservedPlate { get; set; }
    public bool Automatic { get; set; }
    public string? ExitCode { get; set; }
    public int SessionId { get; set; }
    public int ActorUserId { get; set; }
    public string? CheckOutImagePath { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;
    public decimal TotalFee { get; set; }
}
