using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.DTOs.Payment;
using SmartPS.Models.Audit;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.GateControl;
using SmartPS.Services.Payment.PayOS;
using SmartPS.Services.Shifts;
using SmartPS.Models.Shifts;
using SmartPS.Services.Localization;

namespace SmartPS.Services.Payment;

public class PaymentService : IPaymentService
{
    private readonly IDbContextFactory<SmartPsDbContext> _dbContextFactory;
    private readonly IPaymentGateway _gateway;
    private readonly IParkingFeeCalculator _feeCalculator;
    private readonly IAuthorizationGuard _guard;
    private readonly IAuditService _audit;
    private readonly IPermissionService _permissions;
    private readonly ICurrentUserContext _currentUser;
    private readonly IGateControlService? _gateControlService;
    private readonly SemaphoreSlim _webhookLock = new(1, 1);

    public PaymentService(
        IDbContextFactory<SmartPsDbContext> dbContextFactory,
        IPaymentGateway gateway,
        IParkingFeeCalculator feeCalculator,
        IAuthorizationGuard guard,
        IAuditService audit,
        IPermissionService permissions,
        ICurrentUserContext currentUser,
        IGateControlService? gateControlService = null)
    {
        _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _feeCalculator = feeCalculator ?? throw new ArgumentNullException(nameof(feeCalculator));
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _permissions = permissions ?? throw new ArgumentNullException(nameof(permissions));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
        _gateControlService = gateControlService;
    }

    public async Task<PaymentCreationResult> CreatePaymentAsync(
        CreatePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _guard.DemandActorAsync(request.ActorUserId, Permissions.ParkingCheckOut, "Payment", null, cancellationToken);
        }
        catch (PermissionDeniedException ex)
        {
            return new PaymentCreationResult { Success = false, IsPermissionDenied = true, Message = ex.Message };
        }

        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var shiftReservation = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken);
        var shift = await ShiftAccounting.FindActiveShiftAsync(db, request.ActorUserId, cancellationToken);
        if (shift == null) return FailCreate(AppText.Get("Msg_Payment_OpenShiftFirst"));
        var session = await db.ParkingSessions
            .Include(s => s.Customer)
            .FirstOrDefaultAsync(s => s.SessionId == request.SessionId, cancellationToken);

        if (session == null)
        {
            return FailCreate(AppText.Get("Msg_Payment_SessionNotFound"));
        }

        if (session.Status != SessionStatus.Active)
        {
            return FailCreate(AppText.Get("Msg_Payment_SessionNotActive"));
        }

        var now = DateTime.UtcNow;
        var pricing = await Pricing.PricingContextResolver.ResolveAsync(db, session, now, null, cancellationToken);
        var fee = _feeCalculator.CalculateFee(session, pricing.Policy, now, pricing.MonthlyPass, pricing.IsOverQuota);

        if (fee.IsMonthlyTicket || fee.TotalFee <= 0)
        {
            return FailCreate(AppText.Get("Msg_Payment_NoQrForZeroFee"));
        }

        session.TotalFee = fee.TotalFee;
        session.PricingPolicyVersionId = fee.PolicyVersionId;
        session.FeeBreakdownJson = fee.FeeBreakdownJson;
        if (session.TotalFee <= 0 || session.TotalFee != fee.TotalFee)
        {
            return FailCreate(AppText.Get("Msg_Payment_InvalidAmount"));
        }

        var active = await db.Payments
            .Include(p => p.Transactions)
            .Where(p => p.SessionId == session.SessionId &&
                        (p.Status == PaymentStatus.Created || p.Status == PaymentStatus.Pending))
            .OrderByDescending(p => p.PaymentId)
            .FirstOrDefaultAsync(cancellationToken);

        if (active != null)
        {
            if (active.ShiftId != shift.ShiftId || active.CheckoutUserId != request.ActorUserId)
                return FailCreate(AppText.Get("Msg_Payment_PendingOtherShift"));
            var activeExpired = active.ExpiredAt.HasValue && active.ExpiredAt.Value <= now;
            if (activeExpired)
            {
                EnsureCanTransition(active.Status, PaymentStatus.Expired);
                active.Status = PaymentStatus.Expired;
                active.UpdatedAt = now;
                PaymentLog.Event("PaymentExpired", $"Payment #{active.PaymentId} đã hết hạn trước khi tạo lại QR.");
            }
            else if (active.Amount == fee.TotalFee)
            {
                var existingTx = active.Transactions.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
                if (existingTx != null && !string.IsNullOrWhiteSpace(existingTx.QrCodePayload))
                {
                    PaymentLog.Event("PaymentPending", $"Tái sử dụng payment #{active.PaymentId} cho session {session.SessionId}.");
                    return new PaymentCreationResult
                    {
                        Success = true,
                        Message = AppText.Get("Msg_Payment_WaitingQr"),
                        PaymentId = active.PaymentId,
                        PaymentTransactionId = existingTx.PaymentTransactionId,
                        TransactionReference = existingTx.TransactionReference,
                        Amount = active.Amount,
                        Currency = active.Currency,
                        Status = active.Status,
                        QrCodePayload = existingTx.QrCodePayload,
                        QrImagePng = TransactionReferenceGenerator.CreateQrPng(existingTx.QrCodePayload),
                        CheckoutUrl = existingTx.CheckoutUrl,
                        AccountNumber = existingTx.AccountNumber ?? VietQrGenerator.DefaultAccountNumber,
                        AccountName = existingTx.AccountName ?? VietQrGenerator.DefaultAccountName,
                        BankCode = existingTx.BankCode ?? "MBBank",
                        Description = active.Description ?? existingTx.TransactionReference
                    };
                }
                else
                {
                    EnsureCanTransition(active.Status, PaymentStatus.Cancelled);
                    active.Status = PaymentStatus.Cancelled;
                    active.UpdatedAt = now;
                }
            }
            else
            {
                EnsureCanTransition(active.Status, PaymentStatus.Cancelled);
                active.Status = PaymentStatus.Cancelled;
                active.UpdatedAt = now;
            }
        }

        var reference = TransactionReferenceGenerator.Create(session.SessionId);
        var orderCode = TransactionReferenceGenerator.CreateOrderCode();

        var payment = new Models.Payment.Payment
        {
            SessionId = session.SessionId,
            ShiftId = shift.ShiftId,
            CheckoutUserId = request.ActorUserId,
            Amount = fee.TotalFee,
            Currency = "VND",
            Status = PaymentStatus.Created,
            PaymentMethod = PaymentMethod.VietQR,
            Description = $"Thu phí gửi xe {session.LicensePlate} {reference}",
            CheckoutImagePath = request.CheckoutImagePath,
            CreatedAt = now,
            UpdatedAt = now,
            ExpiredAt = now.AddMinutes(15)
        };

        var transaction = new PaymentTransaction
        {
            TransactionReference = reference,
            GatewayOrderCode = orderCode.ToString(),
            Amount = payment.Amount,
            Currency = "VND",
            Status = PaymentTransactionStatus.Created,
            CreatedAt = now,
            UpdatedAt = now
        };
        payment.Transactions.Add(transaction);

        db.Payments.Add(payment);
        await db.SaveChangesAsync(cancellationToken);
        PaymentLog.Event("PaymentCreated", $"Payment #{payment.PaymentId} session {session.SessionId} amount {payment.Amount} ref {reference}");

        var attemptNumber = 1;
        var attempt = new PaymentAttempt
        {
            PaymentTransactionId = transaction.PaymentTransactionId,
            AttemptNumber = attemptNumber,
            Gateway = _gateway.ProviderName,
            Status = PaymentAttemptStatus.Started,
            CreatedAt = now
        };
        db.PaymentAttempts.Add(attempt);
        await db.SaveChangesAsync(cancellationToken);
        await shiftReservation.CommitAsync(cancellationToken);

        var cleanPlate = new string((session.LicensePlate ?? "").Where(char.IsLetterOrDigit).ToArray());
        var paymentDescription = string.IsNullOrWhiteSpace(cleanPlate)
            ? $"SMARTPS P{session.SessionId}"
            : $"SMARTPS {cleanPlate}";
        if (paymentDescription.Length > 25) paymentDescription = paymentDescription[..25];

        PaymentGatewayCreateResult gatewayResult;
        try
        {
            gatewayResult = await _gateway.CreatePaymentAsync(new PaymentGatewayCreateRequest
            {
                TransactionReference = reference,
                OrderCode = orderCode,
                Amount = payment.Amount,
                Currency = payment.Currency,
                Description = paymentDescription,
                BuyerName = session.LicensePlate
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            gatewayResult = new PaymentGatewayCreateResult
            {
                Success = false,
                ErrorCode = "GATEWAY_EXCEPTION",
                ErrorMessage = "Không thể kết nối cổng thanh toán PayOS.",
                SanitizedResponsePayload = PaymentPayloadSanitizer.Redact($"{{\"error\":\"{ex.Message}\"}}")
            };
            PaymentLog.Event("PaymentGatewayException", ex.Message);
        }

        attempt.RequestPayload = PaymentPayloadSanitizer.Redact(gatewayResult.SanitizedRequestPayload);
        attempt.ResponsePayload = PaymentPayloadSanitizer.Redact(gatewayResult.SanitizedResponsePayload);
        attempt.CompletedAt = DateTime.UtcNow;

        if (!gatewayResult.Success)
        {
            attempt.Status = PaymentAttemptStatus.Failed;
            attempt.ErrorCode = gatewayResult.ErrorCode;
            attempt.ErrorMessage = gatewayResult.ErrorMessage;
            EnsureCanTransition(payment.Status, PaymentStatus.Failed);
            payment.Status = PaymentStatus.Failed;
            payment.UpdatedAt = DateTime.UtcNow;
            transaction.Status = PaymentTransactionStatus.Failed;
            transaction.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            PaymentLog.Event("PaymentFailed", $"Payment #{payment.PaymentId} {gatewayResult.ErrorMessage}");
            return FailCreate(gatewayResult.ErrorMessage ?? AppText.Get("Msg_Payment_CreateFailed"));
        }

        attempt.Status = PaymentAttemptStatus.Succeeded;
        transaction.GatewayTransactionId = gatewayResult.GatewayTransactionId;
        transaction.GatewayOrderCode = gatewayResult.GatewayOrderCode ?? transaction.GatewayOrderCode;
        transaction.QrCodePayload = gatewayResult.QrCodePayload;
        transaction.CheckoutUrl = gatewayResult.CheckoutUrl;
        transaction.AccountNumber = gatewayResult.AccountNumber;
        transaction.AccountName = gatewayResult.AccountName;
        transaction.BankCode = gatewayResult.BankCode;
        transaction.Status = PaymentTransactionStatus.Pending;
        transaction.UpdatedAt = DateTime.UtcNow;
        EnsureCanTransition(payment.Status, PaymentStatus.Pending);
        payment.Status = PaymentStatus.Pending;
        payment.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        PaymentLog.Event("PaymentPending", $"Payment #{payment.PaymentId} ref {reference} amount {payment.Amount}");

        return new PaymentCreationResult
        {
            Success = true,
            Message = AppText.Get("Msg_Payment_QrCreated"),
            PaymentId = payment.PaymentId,
            PaymentTransactionId = transaction.PaymentTransactionId,
            TransactionReference = reference,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = payment.Status,
            QrCodePayload = transaction.QrCodePayload,
            QrImagePng = TransactionReferenceGenerator.CreateQrPng(transaction.QrCodePayload),
            CheckoutUrl = transaction.CheckoutUrl,
            AccountNumber = transaction.AccountNumber ?? VietQrGenerator.DefaultAccountNumber,
            AccountName = transaction.AccountName ?? VietQrGenerator.DefaultAccountName,
            BankCode = transaction.BankCode ?? "MBBank",
            Description = paymentDescription
        };
    }

    /// <summary>Xem trạng thái thanh toán: cần quyền thu tiền ở cổng (Parking.CheckOut) hoặc xem báo cáo (Report.View).</summary>
    public async Task<PaymentStatusResult> GetPaymentStatusAsync(int paymentId, CancellationToken cancellationToken = default)
    {
        await DemandPaymentReadAsync(paymentId, cancellationToken);
        return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
    }

    private Task DemandPaymentReadAsync(int paymentId, CancellationToken cancellationToken)
        => _guard.DemandAnyAsync(new[] { Permissions.ParkingCheckOut, Permissions.ReportView }, "Payment", paymentId.ToString(), cancellationToken);

    private async Task<PaymentStatusResult> GetPaymentStatusCoreAsync(int paymentId, CancellationToken cancellationToken)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var payment = await db.Payments
            .Include(p => p.Session)
            .Include(p => p.Transactions)
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

        if (payment == null)
        {
            return new PaymentStatusResult { Success = false, Message = AppText.Get("Msg_Payment_NotFound") };
        }

        if ((payment.Status == PaymentStatus.Created || payment.Status == PaymentStatus.Pending) &&
            payment.ExpiredAt.HasValue && payment.ExpiredAt.Value <= DateTime.UtcNow)
        {
            EnsureCanTransition(payment.Status, PaymentStatus.Expired);
            payment.Status = PaymentStatus.Expired;
            payment.UpdatedAt = DateTime.UtcNow;
            foreach (var pendingTx in payment.Transactions.Where(t =>
                         t.Status == PaymentTransactionStatus.Created || t.Status == PaymentTransactionStatus.Pending))
            {
                pendingTx.Status = PaymentTransactionStatus.Cancelled;
                pendingTx.UpdatedAt = DateTime.UtcNow;
            }
            await db.SaveChangesAsync(cancellationToken);
            PaymentLog.Event("PaymentExpired", $"Payment #{payment.PaymentId} đã hết hạn.");
        }

        var tx = payment.Transactions.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
        return new PaymentStatusResult
        {
            Success = true,
            PaymentId = payment.PaymentId,
            Status = payment.Status,
            TransactionReference = tx?.TransactionReference ?? string.Empty,
            Amount = payment.Amount,
            PaidAt = payment.PaidAt,
            CheckoutCompleted = payment.Session?.Status == SessionStatus.Completed,
            Message = payment.Status.ToString()
        };
    }

    public async Task<PaymentStatusResult> RefreshFromGatewayAsync(int paymentId, CancellationToken cancellationToken = default)
    {
        await DemandPaymentReadAsync(paymentId, cancellationToken);
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var payment = await db.Payments
            .Include(p => p.Transactions)
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

        if (payment == null)
        {
            return new PaymentStatusResult { Success = false, Message = AppText.Get("Msg_Payment_NotFound") };
        }

        if ((payment.Status == PaymentStatus.Created || payment.Status == PaymentStatus.Pending) &&
            payment.ExpiredAt.HasValue && payment.ExpiredAt.Value <= DateTime.UtcNow)
        {
            EnsureCanTransition(payment.Status, PaymentStatus.Expired);
            payment.Status = PaymentStatus.Expired;
            payment.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
        }

        var tx = payment.Transactions.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
        if (tx == null)
        {
            return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
        }

        var verify = await _gateway.VerifyPaymentAsync(new PaymentGatewayVerifyRequest
        {
            TransactionReference = tx.TransactionReference,
            ExpectedAmount = payment.Amount,
            GatewayTransactionId = tx.GatewayTransactionId,
            GatewayOrderCode = tx.GatewayOrderCode
        }, cancellationToken);

        if (verify.Success && verify.IsPaid)
        {
            var verifiedAmount = verify.Amount ?? tx.Amount;
            if (Math.Round(verifiedAmount, 0) != Math.Round(payment.Amount, 0))
            {
                PaymentLog.Event("PaymentAmountMismatch", $"Gateway verify amount {verifiedAmount} != {payment.Amount}");
                return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
            }

            try
            {
                bool paid;
                await using (var dbTx = await _audit.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.Serializable, cancellationToken))
                {
                    paid = await TryMarkPaidAndCheckoutAsync(db, payment, tx, "gatewayVerify", cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    await dbTx.CommitAsync(cancellationToken);
                }

                if (paid)
                {
                    var session = await db.ParkingSessions.Include(s => s.Slot)
                        .FirstOrDefaultAsync(s => s.SessionId == payment.SessionId, cancellationToken);
                    if (session != null)
                    {
                        _gateControlService?.NotifySessionCompleted(session);
                    }
                    PaymentLog.Event("PaymentPaid", $"Payment #{payment.PaymentId} confirmed by gateway verify");
                }
            }
            catch (Exception ex)
            {
                PaymentLog.Event("PaymentProcessingError", ex.Message);
            }
        }

        return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
    }

    public async Task<PaymentStatusResult> CancelPaymentAsync(int paymentId, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        // Tiền kiểm tra chỉ đọc, chưa giữ khoá nhật ký
        var snapshot = await db.Payments
            .AsNoTracking()
            .Where(p => p.PaymentId == paymentId)
            .Select(p => new { p.Status, p.CheckoutUserId })
            .FirstOrDefaultAsync(cancellationToken);

        if (snapshot == null)
        {
            return new PaymentStatusResult { Success = false, Message = AppText.Get("Msg_Payment_NotFound") };
        }

        // Huỷ thanh toán cần Payment.Refund; riêng QR VietQR đang chờ do chính mình tạo chỉ cần Parking.CheckOut
        var currentUserId = _currentUser.User?.UserId;
        var byOwner = currentUserId.HasValue && snapshot.CheckoutUserId == currentUserId;
        var ownerMayCancel = byOwner
            && (snapshot.Status == PaymentStatus.Created || snapshot.Status == PaymentStatus.Pending)
            && _permissions.HasPermission(Permissions.ParkingCheckOut);
        if (!_permissions.HasPermission(Permissions.PaymentRefund) && !ownerMayCancel)
        {
            try
            {
                await _guard.DenyAsync(
                    new[] { Permissions.PaymentRefund },
                    _currentUser.User is null ? "NotAuthenticated" : "MissingPermission",
                    "Payment",
                    paymentId.ToString(),
                    cancellationToken);
            }
            catch (PermissionDeniedException ex)
            {
                return new PaymentStatusResult { Success = false, IsPermissionDenied = true, PaymentId = paymentId, Message = ex.Message };
            }
        }

        PaymentStatusResult? failure = null;
        await using (var dbTx = await _audit.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.ReadCommitted, cancellationToken))
        {
            var payment = await db.Payments
                .Include(p => p.Transactions)
                .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

            if (payment == null)
            {
                failure = new PaymentStatusResult { Success = false, Message = AppText.Get("Msg_Payment_NotFound") };
            }
            else
            {
                try
                {
                    EnsureCanTransition(payment.Status, PaymentStatus.Cancelled);
                }
                catch (InvalidOperationException ex)
                {
                    failure = new PaymentStatusResult { Success = false, Message = ex.Message, Status = payment.Status, PaymentId = payment.PaymentId };
                }

                if (failure == null)
                {
                    var previousStatus = payment.Status;
                    payment.Status = PaymentStatus.Cancelled;
                    payment.UpdatedAt = DateTime.UtcNow;
                    foreach (var tx in payment.Transactions.Where(t => t.Status == PaymentTransactionStatus.Pending || t.Status == PaymentTransactionStatus.Created))
                    {
                        tx.Status = PaymentTransactionStatus.Cancelled;
                        tx.UpdatedAt = DateTime.UtcNow;
                    }

                    await _audit.AppendAsync(db, new AuditEntry(
                        AuditActions.PaymentCancel,
                        AuditOutcome.Success,
                        "Payment",
                        payment.PaymentId.ToString(),
                        new
                        {
                            PaymentId = payment.PaymentId,
                            Amount = payment.Amount,
                            PreviousStatus = previousStatus.ToString(),
                            ByOwner = byOwner
                        }), cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                    await dbTx.CommitAsync(cancellationToken);
                }
            }
        }

        if (failure != null)
        {
            return failure;
        }

        return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
    }

    public async Task<PaymentStatusResult> ConfirmPaymentReceivedAsync(
        int paymentId,
        int actorUserId = 0,
        CancellationToken cancellationToken = default)
    {
        // Xác nhận đã nhận tiền cần quyền Parking.CheckOut (chạy trước giao dịch có khoá nhật ký). Người thao tác luôn là
        // người đang đăng nhập; tham số actorUserId chỉ còn để tương thích: nếu truyền (>0) mà khác người đăng nhập thì bị từ chối.
        try
        {
            if (actorUserId > 0)
            {
                await _guard.DemandActorAsync(actorUserId, Permissions.ParkingCheckOut, "Payment", paymentId.ToString(), cancellationToken);
            }
            else
            {
                await _guard.DemandAsync(Permissions.ParkingCheckOut, "Payment", paymentId.ToString(), cancellationToken);
            }
        }
        catch (PermissionDeniedException ex)
        {
            return new PaymentStatusResult { Success = false, IsPermissionDenied = true, PaymentId = paymentId, Message = ex.Message };
        }

        actorUserId = _currentUser.User?.UserId ?? 0;

        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var payment = await db.Payments
            .Include(p => p.Transactions)
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

        if (payment == null)
        {
            return new PaymentStatusResult { Success = false, Message = AppText.Get("Msg_Payment_NotFound") };
        }

        if (payment.Status == PaymentStatus.Paid)
        {
            return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
        }

        var tx = payment.Transactions.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
        if (tx == null)
        {
            return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
        }

        try
        {
            bool paid;
            await using (var dbTx = await _audit.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.Serializable, cancellationToken))
            {
                paid = await TryMarkPaidAndCheckoutAsync(db, payment, tx, "manualConfirm", cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await dbTx.CommitAsync(cancellationToken);
            }

            if (paid)
            {
                var session = await db.ParkingSessions.Include(s => s.Slot)
                    .FirstOrDefaultAsync(s => s.SessionId == payment.SessionId, cancellationToken);
                if (session != null)
                {
                    _gateControlService?.NotifySessionCompleted(session);
                }
                PaymentLog.Event("PaymentPaid", $"Payment #{payment.PaymentId} confirmed received by cashier (User #{actorUserId})");
            }
        }
        catch (Exception ex)
        {
            PaymentLog.Event("PaymentProcessingError", ex.Message);
            return new PaymentStatusResult { Success = false, Message = ex.Message };
        }

        return await GetPaymentStatusCoreAsync(paymentId, cancellationToken);
    }

    public async Task<PaymentStatusResult> ConfirmManualRefundAsync(
        int paymentId,
        string? reason = null,
        int actorUserId = 0,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _guard.DemandActorAsync(actorUserId, Permissions.PaymentRefund, "Payment", paymentId.ToString(), cancellationToken);
        }
        catch (PermissionDeniedException ex)
        {
            return new PaymentStatusResult { Success = false, IsPermissionDenied = true, PaymentId = paymentId, Message = ex.Message };
        }

        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        PaymentStatusResult refundResult;
        string refundLog;
        await using (var dbTransaction = await _audit.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.Serializable, cancellationToken))
        {
            var activeShift = await ShiftAccounting.FindActiveShiftAsync(db, actorUserId, cancellationToken);
            if (activeShift == null)
                return new PaymentStatusResult { Success = false, PaymentId = paymentId, Message = AppText.Get("Msg_Payment_OpenShiftForRefund") };
            var payment = await db.Payments
                .Include(p => p.Transactions)
                .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

            if (payment == null)
            {
                return new PaymentStatusResult
                {
                    Success = false,
                    PaymentId = paymentId,
                    Message = AppText.Get("Msg_Payment_TransactionNotFound")
                };
            }

            if (payment.Status != PaymentStatus.Paid)
            {
                return new PaymentStatusResult
                {
                    Success = false,
                    PaymentId = payment.PaymentId,
                    Status = payment.Status,
                    Message = AppText.Get("Msg_Payment_OnlyPaidRefundable", payment.Status)
                };
            }

            {
                try
                {
                    EnsureCanTransition(payment.Status, PaymentStatus.Refunded);
                }
                catch (InvalidOperationException ex)
                {
                    return new PaymentStatusResult
                    {
                        Success = false,
                        PaymentId = payment.PaymentId,
                        Status = PaymentStatus.Paid,
                        Message = ex.Message
                    };
                }

                payment.Status = PaymentStatus.Refunded;
                payment.UpdatedAt = DateTime.UtcNow;

                foreach (var tx in payment.Transactions.Where(t => t.Status == PaymentTransactionStatus.Completed))
                {
                    tx.UpdatedAt = DateTime.UtcNow;
                }

                var txRef = payment.Transactions
                    .OrderByDescending(t => t.PaymentTransactionId)
                    .Select(t => t.TransactionReference)
                    .FirstOrDefault() ?? $"PAYMENT-{payment.PaymentId}";

                if (await db.FinancialTransactions.AnyAsync(t =>
                    t.Type == FinancialTransactionType.Refund && t.ReferenceCode == $"PAYMENT-{payment.PaymentId}", cancellationToken))
                    return new PaymentStatusResult
                    {
                        Success = false,
                        PaymentId = payment.PaymentId,
                        Status = PaymentStatus.Paid,
                        Message = AppText.Get("Msg_Payment_AlreadyRefunded")
                    };

                var refundCode = await ShiftAccounting.NewCodeAsync(db, DateTime.UtcNow, cancellationToken);
                db.FinancialTransactions.Add(new FinancialTransaction
                {
                    TransactionCode = refundCode,
                    ShiftId = activeShift.ShiftId,
                    ParkingSessionId = payment.SessionId,
                    CreatedByUserId = actorUserId,
                    Type = FinancialTransactionType.Refund,
                    PaymentMethod = payment.PaymentMethod,
                    Amount = -payment.Amount,
                    ReferenceCode = $"PAYMENT-{payment.PaymentId}",
                    Note = reason,
                    CreatedAt = DateTime.UtcNow
                });
                await _audit.AppendAsync(db, new AuditEntry(
                    AuditActions.PaymentRefund,
                    AuditOutcome.Success,
                    "Payment",
                    payment.PaymentId.ToString(),
                    new
                    {
                        PaymentId = payment.PaymentId,
                        SessionId = payment.SessionId,
                        Amount = payment.Amount,
                        PaymentMethod = payment.PaymentMethod.ToString(),
                        Reason = reason,
                        TransactionReference = txRef
                    }), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
                await dbTransaction.CommitAsync(cancellationToken);

                refundLog = $"Payment #{payment.PaymentId} ref {txRef} amount {payment.Amount}. Reason={reason ?? "Không ghi rõ lý do"}";
                refundResult = new PaymentStatusResult
                {
                    Success = true,
                    PaymentId = payment.PaymentId,
                    Status = PaymentStatus.Refunded,
                    Amount = payment.Amount,
                    PaidAt = payment.PaidAt,
                    TransactionReference = txRef,
                    Message = AppText.Get("Msg_Payment_RefundRecorded")
                };
            }
        }

        PaymentLog.Event("PaymentRefunded", refundLog);
        return refundResult;
    }

    public async Task<WebhookProcessResult> ProcessWebhookAsync(
        string rawPayload,
        string? signature,
        string provider,
        CancellationToken cancellationToken = default)
    {
        await _webhookLock.WaitAsync(cancellationToken);
        try
        {
            return await ProcessWebhookInternalAsync(rawPayload, signature, provider, cancellationToken);
        }
        finally
        {
            _webhookLock.Release();
        }
    }

    private async Task<WebhookProcessResult> ProcessWebhookInternalAsync(
        string rawPayload,
        string? signature,
        string provider,
        CancellationToken cancellationToken = default)
    {
        PaymentLog.Event("PaymentWebhookReceived", $"Provider={provider} bytes={(rawPayload?.Length ?? 0)}");

        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            return new WebhookProcessResult { Accepted = false, HttpStatusCode = 400, Message = "Payload rỗng." };
        }

        if (!string.Equals(provider, _gateway.ProviderName, StringComparison.OrdinalIgnoreCase))
        {
            return new WebhookProcessResult { Accepted = false, HttpStatusCode = 400, Message = $"Provider không được hỗ trợ: {provider}." };
        }

        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);

        var parsed = _gateway.ParseWebhook(rawPayload);
        var eventId = string.IsNullOrWhiteSpace(parsed.EventId)
            ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawPayload)))
            : parsed.EventId;
        var webhookSignature = signature ?? parsed.Signature;

        var existing = await db.PaymentWebhooks
            .FirstOrDefaultAsync(w => w.Provider == provider && w.EventId == eventId, cancellationToken);
        if (existing?.IsProcessed == true)
        {
            existing.IsDuplicate = true;
            existing.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            PaymentLog.Event("WebhookDuplicate", $"EventId={eventId}");
            return new WebhookProcessResult
            {
                Accepted = true,
                IsDuplicate = true,
                HttpStatusCode = 200,
                Message = "Webhook trùng, bỏ qua.",
                PaymentPaid = false
            };
        }

        var webhook = existing ?? new PaymentWebhook
        {
            Provider = provider,
            EventId = eventId,
            TransactionReference = parsed.TransactionReference,
            Payload = rawPayload,
            Signature = webhookSignature,
            ReceivedAt = DateTime.UtcNow,
            IsValid = false,
            IsProcessed = false,
            IsDuplicate = false
        };

        if (existing == null)
        {
            db.PaymentWebhooks.Add(webhook);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                PaymentLog.Event("WebhookDuplicate", $"Unique constraint EventId={eventId}");
                return new WebhookProcessResult
                {
                    Accepted = true,
                    IsDuplicate = true,
                    HttpStatusCode = 200,
                    Message = "Webhook trùng (ràng buộc CSDL)."
                };
            }
        }

        var signatureOk = await _gateway.VerifyWebhookSignatureAsync(rawPayload, webhookSignature ?? string.Empty, cancellationToken);
        if (!signatureOk)
        {
            webhook.IsValid = false;
            webhook.ErrorMessage = "Chữ ký webhook không hợp lệ.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            PaymentLog.Event("WebhookSignatureInvalid", $"EventId={eventId}");
            return new WebhookProcessResult
            {
                Accepted = false,
                HttpStatusCode = 400,
                Message = "Chữ ký webhook không hợp lệ."
            };
        }

        webhook.IsValid = true;

        if (!parsed.Success)
        {
            webhook.ErrorMessage = parsed.ErrorMessage ?? "Không phân tích được webhook.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return new WebhookProcessResult { Accepted = false, HttpStatusCode = 400, Message = webhook.ErrorMessage };
        }

        // Đối soát với cổng thanh toán TRƯỚC khi mở giao dịch giữ khoá nhật ký (không gọi mạng khi đang giữ khoá)
        var preVerify = await PreVerifyWebhookAsync(parsed, cancellationToken);

        var run = new WebhookRun();
        WebhookProcessResult result;
        try
        {
            await using (var dbTx = await _audit.BeginAuditedTransactionAsync(db, System.Data.IsolationLevel.Serializable, cancellationToken))
            {
                result = await ApplyWebhookAsync(db, dbTx, parsed, webhook, preVerify, run, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            db.ChangeTracker.Clear();
            try
            {
                var savedWebhook = await db.PaymentWebhooks.FindAsync(new object[] { webhook.PaymentWebhookId }, cancellationToken);
                if (savedWebhook != null)
                {
                    savedWebhook.ErrorMessage = "Lỗi xử lý webhook.";
                    savedWebhook.ProcessedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            catch
            {
                // ignore secondary save errors
            }

            PaymentLog.Event("PaymentProcessingError", ex.Message);
            return new WebhookProcessResult
            {
                Accepted = false,
                HttpStatusCode = 500,
                Message = "Lỗi xử lý webhook."
            };
        }

        // Sau khi đã nhả khoá: ghi log tệp và thông báo hoàn tất phiên
        foreach (var (eventName, message) in run.Events)
        {
            PaymentLog.Event(eventName, message);
        }

        if (run.PaidPayment != null)
        {
            var session = await db.ParkingSessions
                .Include(s => s.Slot)
                .FirstOrDefaultAsync(s => s.SessionId == run.PaidPayment.SessionId, cancellationToken);
            if (session != null)
            {
                _gateControlService?.NotifySessionCompleted(session);
            }

            PaymentLog.Event("PaymentPaid", $"Payment #{run.PaidPayment.PaymentId} ref {run.PaidReference}");
            if (run.CheckoutCompleted)
            {
                PaymentLog.Event("PaymentCheckoutCompleted", $"Session {run.PaidPayment.SessionId} completed after payment #{run.PaidPayment.PaymentId}");
            }
        }

        return result;
    }

    private sealed class WebhookRun
    {
        public List<(string Name, string Message)> Events { get; } = new();
        public Models.Payment.Payment? PaidPayment { get; set; }
        public string? PaidReference { get; set; }
        public bool CheckoutCompleted { get; set; }
    }

    private sealed record WebhookPreVerify(PaymentGatewayVerifyResult? Result, Exception? Error);

    /// <summary>Gọi cổng thanh toán (nếu webhook đủ điều kiện) bằng truy vấn chỉ đọc, ngoài mọi giao dịch.</summary>
    private async Task<WebhookPreVerify?> PreVerifyWebhookAsync(
        PaymentGatewayWebhookParseResult parsed,
        CancellationToken cancellationToken)
    {
        if (!parsed.ProviderReportsSuccess)
        {
            return null;
        }

        try
        {
            await using var preDb = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
            var paymentTx = await FindTransactionAsync(preDb, parsed, cancellationToken, asNoTracking: true);
            if (paymentTx == null)
            {
                return null;
            }

            var payment = await preDb.Payments.AsNoTracking()
                .FirstOrDefaultAsync(p => p.PaymentId == paymentTx.PaymentId, cancellationToken);
            if (payment == null)
            {
                return null;
            }

            var pending = payment.Status == PaymentStatus.Created || payment.Status == PaymentStatus.Pending;
            var expired = payment.ExpiredAt.HasValue && payment.ExpiredAt.Value <= DateTime.UtcNow;
            var referenceOk = string.Equals(parsed.TransactionReference?.Trim(), paymentTx.TransactionReference, StringComparison.OrdinalIgnoreCase);
            var orderCodeOk = string.IsNullOrWhiteSpace(parsed.GatewayOrderCode) ||
                              string.Equals(parsed.GatewayOrderCode, paymentTx.GatewayOrderCode, StringComparison.Ordinal);
            var amountOk = Math.Round(parsed.Amount, 0) == Math.Round(payment.Amount, 0) &&
                           Math.Round(parsed.Amount, 0) == Math.Round(paymentTx.Amount, 0);
            if (!pending || expired || !referenceOk || !orderCodeOk || !amountOk)
            {
                return null;
            }

            var verify = await _gateway.VerifyPaymentAsync(new PaymentGatewayVerifyRequest
            {
                TransactionReference = paymentTx.TransactionReference,
                ExpectedAmount = payment.Amount,
                GatewayTransactionId = parsed.GatewayTransactionId,
                GatewayOrderCode = parsed.GatewayOrderCode
            }, cancellationToken);
            return new WebhookPreVerify(verify, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WebhookPreVerify(null, ex);
        }
    }

    /// <summary>Xử lý webhook bên trong giao dịch nhật ký; mọi nhánh đều tự commit trước khi trả kết quả.</summary>
    private async Task<WebhookProcessResult> ApplyWebhookAsync(
        SmartPsDbContext db,
        AuditedTransaction dbTx,
        PaymentGatewayWebhookParseResult parsed,
        PaymentWebhook webhook,
        WebhookPreVerify? preVerify,
        WebhookRun run,
        CancellationToken cancellationToken)
    {
        var paymentTx = await FindTransactionAsync(db, parsed, cancellationToken);
        if (paymentTx == null)
        {
            webhook.ErrorMessage = "Không tìm thấy giao dịch theo mã tham chiếu.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentTransactionNotFound", $"ref={parsed.TransactionReference} order={parsed.GatewayOrderCode}"));
            return new WebhookProcessResult
            {
                Accepted = true,
                HttpStatusCode = 200,
                Message = webhook.ErrorMessage
            };
        }

        webhook.PaymentTransactionId = paymentTx.PaymentTransactionId;
        webhook.TransactionReference = paymentTx.TransactionReference;

        await db.Entry(paymentTx).Reference(t => t.Payment).LoadAsync(cancellationToken);
        var payment = paymentTx.Payment;
        if (payment == null)
        {
            webhook.ErrorMessage = "Giao dịch không gắn với payment.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        if (!string.Equals(parsed.TransactionReference?.Trim(), paymentTx.TransactionReference, StringComparison.OrdinalIgnoreCase))
        {
            webhook.ErrorMessage = $"Sai payment reference. Expected={paymentTx.TransactionReference}, Actual={parsed.TransactionReference ?? "<trống>"}";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentReferenceMismatch", webhook.ErrorMessage));
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        if ((payment.Status == PaymentStatus.Created || payment.Status == PaymentStatus.Pending) &&
            payment.ExpiredAt.HasValue && payment.ExpiredAt.Value <= DateTime.UtcNow)
        {
            EnsureCanTransition(payment.Status, PaymentStatus.Expired);
            payment.Status = PaymentStatus.Expired;
            payment.UpdatedAt = DateTime.UtcNow;
            paymentTx.Status = PaymentTransactionStatus.Cancelled;
            paymentTx.UpdatedAt = DateTime.UtcNow;
            webhook.ErrorMessage = "Payment đã hết hạn, không thể xác nhận thanh toán.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentExpired", $"Webhook đến sau thời hạn payment #{payment.PaymentId}."));
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        if (payment.Status == PaymentStatus.Paid)
        {
            webhook.IsProcessed = true;
            webhook.IsDuplicate = true;
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("WebhookDuplicate", $"Payment #{payment.PaymentId} đã Paid."));
            return new WebhookProcessResult
            {
                Accepted = true,
                IsDuplicate = true,
                PaymentPaid = true,
                HttpStatusCode = 200,
                Message = "Thanh toán đã được xử lý trước đó."
            };
        }

        if (!string.IsNullOrWhiteSpace(parsed.GatewayOrderCode) &&
            !string.Equals(parsed.GatewayOrderCode, paymentTx.GatewayOrderCode, StringComparison.Ordinal))
        {
            webhook.ErrorMessage = $"Sai GatewayOrderCode. Expected={paymentTx.GatewayOrderCode}, Actual={parsed.GatewayOrderCode}.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentOrderCodeMismatch", webhook.ErrorMessage));
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        if (Math.Round(parsed.Amount, 0) != Math.Round(payment.Amount, 0) ||
            Math.Round(parsed.Amount, 0) != Math.Round(paymentTx.Amount, 0))
        {
            webhook.ErrorMessage = $"Số tiền không khớp. Expected={payment.Amount}, Actual={parsed.Amount}";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentAmountMismatch", webhook.ErrorMessage));
            return new WebhookProcessResult
            {
                Accepted = true,
                HttpStatusCode = 200,
                Message = webhook.ErrorMessage
            };
        }

        if (!parsed.ProviderReportsSuccess)
        {
            webhook.ErrorMessage = "Nhà cung cấp báo thanh toán không thành công.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        if (preVerify?.Error != null)
        {
            // Giữ hành vi cũ: lỗi khi gọi cổng thanh toán là lỗi xử lý webhook (HTTP 500, cổng sẽ gửi lại)
            throw new InvalidOperationException("Đối soát với cổng thanh toán thất bại.", preVerify.Error);
        }

        if (preVerify?.Result == null)
        {
            // Trạng thái thay đổi giữa tiền kiểm tra và giao dịch: báo lỗi tạm thời để cổng thanh toán gửi lại
            throw new InvalidOperationException("Trạng thái thay đổi trong lúc xử lý, vui lòng gửi lại.");
        }

        var verifyResult = preVerify.Result;

        if (!verifyResult.Success || !verifyResult.IsPaid ||
            !verifyResult.Amount.HasValue ||
            Math.Round(verifyResult.Amount.Value, 0) != Math.Round(payment.Amount, 0))
        {
            webhook.ErrorMessage = verifyResult.ErrorMessage ?? "Đối soát với cổng thanh toán không xác nhận giao dịch Paid hoặc sai số tiền.";
            webhook.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await dbTx.CommitAsync(cancellationToken);
            run.Events.Add(("PaymentProviderVerificationFailed", webhook.ErrorMessage));
            return new WebhookProcessResult { Accepted = true, HttpStatusCode = 200, Message = webhook.ErrorMessage };
        }

        var checkoutCompleted = await TryMarkPaidAndCheckoutAsync(db, payment, paymentTx, "webhook", cancellationToken);
        if (!string.IsNullOrWhiteSpace(parsed.GatewayTransactionId))
        {
            paymentTx.GatewayTransactionId = parsed.GatewayTransactionId;
        }

        webhook.IsProcessed = true;
        webhook.ProcessedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await dbTx.CommitAsync(cancellationToken);

        run.PaidPayment = payment;
        run.PaidReference = paymentTx.TransactionReference;
        run.CheckoutCompleted = checkoutCompleted;

        return new WebhookProcessResult
        {
            Accepted = true,
            PaymentPaid = true,
            CheckoutCompleted = checkoutCompleted,
            HttpStatusCode = 200,
            Message = "Thanh toán hợp lệ, đã hoàn tất phiên gửi xe."
        };
    }

    public async Task<List<PaymentHistoryItem>> GetPaymentHistoryAsync(
        PaymentHistoryFilterRequest? filter = null,
        CancellationToken cancellationToken = default)
    {
        await _guard.DemandAsync(Permissions.ReportView, "Payment", null, cancellationToken);
        filter ??= new PaymentHistoryFilterRequest();
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = db.Payments
            .AsNoTracking()
            .Include(p => p.Session)
            .Include(p => p.Transactions)
                .ThenInclude(t => t.Attempts)
            .AsQueryable();

        if (filter.CheckoutUserId.HasValue)
            query = query.Where(p => p.CheckoutUserId == filter.CheckoutUserId.Value);
        if (filter.FromUtc.HasValue)
            query = query.Where(p => p.CreatedAt >= filter.FromUtc.Value);
        if (filter.ToUtc.HasValue)
            query = query.Where(p => p.CreatedAt < filter.ToUtc.Value);
        if (filter.Status.HasValue)
            query = query.Where(p => p.Status == filter.Status.Value);

        var rows = await query
            .OrderByDescending(p => p.CreatedAt)
            .Take(Math.Clamp(filter.Limit, 1, 2000))
            .ToListAsync(cancellationToken);

        return rows.Select(ToHistoryItem).ToList();
    }

    public async Task<PaymentDetailsResult?> GetPaymentDetailsAsync(int paymentId, CancellationToken cancellationToken = default)
    {
        await _guard.DemandAsync(Permissions.ReportView, "Payment", paymentId.ToString(), cancellationToken);
        await using var db = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var payment = await db.Payments
            .AsNoTracking()
            .Include(p => p.Session)
            .Include(p => p.Transactions)
                .ThenInclude(t => t.Attempts)
            .Include(p => p.Transactions)
                .ThenInclude(t => t.Webhooks)
            .FirstOrDefaultAsync(p => p.PaymentId == paymentId, cancellationToken);

        if (payment == null)
        {
            return null;
        }

        var tx = payment.Transactions.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
        return new PaymentDetailsResult
        {
            Payment = ToHistoryItem(payment),
            Attempts = tx?.Attempts.OrderBy(a => a.AttemptNumber).ToList() ?? new List<PaymentAttempt>(),
            Webhooks = tx?.Webhooks.OrderByDescending(w => w.ReceivedAt).ToList() ?? new List<PaymentWebhook>(),
            QrCodePayload = tx?.QrCodePayload,
            GatewayTransactionId = tx?.GatewayTransactionId
        };
    }

    private static async Task<PaymentTransaction?> FindTransactionAsync(
        SmartPsDbContext db,
        PaymentGatewayWebhookParseResult parsed,
        CancellationToken cancellationToken,
        bool asNoTracking = false)
    {
        PaymentTransaction? tx = null;
        var transactions = asNoTracking ? db.PaymentTransactions.AsNoTracking() : db.PaymentTransactions;

        if (!string.IsNullOrWhiteSpace(parsed.GatewayOrderCode))
        {
            tx = await transactions
                .FirstOrDefaultAsync(t => t.GatewayOrderCode == parsed.GatewayOrderCode, cancellationToken);
        }

        if (tx == null && !string.IsNullOrWhiteSpace(parsed.GatewayTransactionId))
        {
            tx = await transactions
                .FirstOrDefaultAsync(t => t.GatewayTransactionId == parsed.GatewayTransactionId, cancellationToken);
        }

        if (tx == null && !string.IsNullOrWhiteSpace(parsed.TransactionReference))
        {
            var refText = parsed.TransactionReference.Trim();
            tx = await transactions
                .FirstOrDefaultAsync(t => t.TransactionReference == refText, cancellationToken);

            if (tx == null)
            {
                tx = await transactions
                    .Where(t => t.Status == PaymentTransactionStatus.Pending || t.Status == PaymentTransactionStatus.Created)
                    .OrderByDescending(t => t.PaymentTransactionId)
                    .FirstOrDefaultAsync(t => refText.Contains(t.TransactionReference), cancellationToken);
            }
        }

        return tx;
    }

    private async Task<bool> TryMarkPaidAndCheckoutAsync(
        SmartPsDbContext db,
        Models.Payment.Payment payment,
        PaymentTransaction paymentTx,
        string source,
        CancellationToken cancellationToken)
    {
        EnsureCanTransition(payment.Status, PaymentStatus.Paid);

        var paidAt = DateTime.UtcNow;
        payment.Status = PaymentStatus.Paid;
        payment.PaidAt = paidAt;
        payment.UpdatedAt = paidAt;
        paymentTx.Status = PaymentTransactionStatus.Completed;
        paymentTx.CompletedAt = paidAt;
        paymentTx.UpdatedAt = paidAt;

        return await CompleteParkingSessionAsync(db, payment, source, cancellationToken);
    }

    private async Task<bool> CompleteParkingSessionAsync(
        SmartPsDbContext db,
        Models.Payment.Payment payment,
        string source,
        CancellationToken cancellationToken)
    {
        var session = await db.ParkingSessions
            .Include(s => s.Slot)
            .FirstOrDefaultAsync(s => s.SessionId == payment.SessionId, cancellationToken);

        if (session == null)
        {
            throw new InvalidOperationException("Không tìm thấy phiên gửi xe cho payment.");
        }

        if (session.Status == SessionStatus.Completed)
        {
            throw new InvalidOperationException("Phiên gửi xe đã được checkout trước đó.");
        }

        var shift = payment.ShiftId.HasValue && payment.CheckoutUserId.HasValue
            ? await ShiftAccounting.FindActiveShiftAsync(db, payment.CheckoutUserId.Value, cancellationToken)
            : null;
        if (shift == null || shift.ShiftId != payment.ShiftId)
            throw new InvalidOperationException("Ca trực của người tạo VietQR không còn Active.");
        var reference = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.PaymentId == payment.PaymentId)
            .OrderByDescending(t => t.PaymentTransactionId)
            .Select(t => t.TransactionReference)
            .FirstOrDefaultAsync(cancellationToken);
        await ShiftAccounting.AddParkingFeeAsync(db, shift, payment.CheckoutUserId!.Value,
            session.SessionId, PaymentMethod.VietQR, payment.Amount, reference, cancellationToken);

        session.CheckOutTime = DateTime.UtcNow;
        session.TotalFee = payment.Amount;
        session.PaymentMethod = PaymentMethod.VietQR;
        session.Status = SessionStatus.Completed;
        if (!string.IsNullOrWhiteSpace(payment.CheckoutImagePath))
        {
            session.CheckOutImagePath = payment.CheckoutImagePath;
        }

        if (session.Slot != null)
        {
            session.Slot.Status = SlotStatus.Available;
            session.Slot.CurrentLicensePlate = null;
        }
        else if (session.SlotId.HasValue)
        {
            var slot = await db.ParkingSlots.FindAsync(new object[] { session.SlotId.Value }, cancellationToken);
            if (slot != null)
            {
                slot.Status = SlotStatus.Available;
                slot.CurrentLicensePlate = null;
            }
        }

        // Người thu tiền là người tạo VietQR, không phải người dùng đang đăng nhập (webhook không có phiên đăng nhập)
        var checkoutUser = await db.Users.AsNoTracking()
            .Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.UserId == payment.CheckoutUserId!.Value, cancellationToken);
        await _audit.AppendAsync(db, new AuditEntry(
            AuditActions.ParkingCheckOut,
            AuditOutcome.Success,
            "ParkingSession",
            session.SessionId.ToString(),
            new
            {
                SessionId = session.SessionId,
                LicensePlate = session.LicensePlate,
                TicketCode = session.TicketCode,
                Fee = payment.Amount,
                PaymentMethod = PaymentMethod.VietQR.ToString(),
                PaymentId = payment.PaymentId,
                ShiftId = shift.ShiftId,
                Source = source
            },
            checkoutUser is null ? null : AuditActor.FromUser(checkoutUser)), cancellationToken);

        return true;
    }

    private static PaymentHistoryItem ToHistoryItem(Models.Payment.Payment payment)
    {
        var tx = payment.Transactions?.OrderByDescending(t => t.PaymentTransactionId).FirstOrDefault();
        return new PaymentHistoryItem
        {
            PaymentId = payment.PaymentId,
            SessionId = payment.SessionId,
            TransactionReference = tx?.TransactionReference ?? string.Empty,
            LicensePlate = payment.Session?.LicensePlate ?? string.Empty,
            TicketCode = payment.Session?.TicketCode ?? string.Empty,
            Amount = payment.Amount,
            PaymentMethod = payment.PaymentMethod,
            Status = payment.Status,
            CreatedAt = payment.CreatedAt,
            PaidAt = payment.PaidAt,
            Gateway = tx?.Attempts?.LastOrDefault()?.Gateway ?? PayOSPaymentGateway.Provider
        };
    }

    private static void EnsureCanTransition(PaymentStatus from, PaymentStatus to)
    {
        if (from == to) return;

        var allowed = (from, to) switch
        {
            (PaymentStatus.Created, PaymentStatus.Pending) => true,
            (PaymentStatus.Created, PaymentStatus.Cancelled) => true,
            (PaymentStatus.Created, PaymentStatus.Failed) => true,
            (PaymentStatus.Created, PaymentStatus.Expired) => true,
            (PaymentStatus.Pending, PaymentStatus.Paid) => true,
            (PaymentStatus.Pending, PaymentStatus.Failed) => true,
            (PaymentStatus.Pending, PaymentStatus.Cancelled) => true,
            (PaymentStatus.Pending, PaymentStatus.Expired) => true,
            (PaymentStatus.Paid, PaymentStatus.Refunded) => true,
            _ => false
        };

        if (!allowed)
            throw new InvalidOperationException($"Không cho phép chuyển trạng thái thanh toán từ {from} sang {to}.");
    }

    private static PaymentCreationResult FailCreate(string message)
        => new() { Success = false, Message = message };
}
