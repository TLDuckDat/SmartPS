using SmartPS.Models.Portal;

namespace SmartPS.Tests.Unit;

/// <summary>Máy trạng thái đơn đăng ký online (DATA-MODEL.md §3, PLAN 4.2): mọi chuyển hợp lệ và không hợp lệ.</summary>
public class RegistrationRequestStateMachineTests
{
    private static readonly DateTime Now = new(2026, 11, 24, 3, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Hold = TimeSpan.FromHours(24);

    private static RegistrationRequest NewRequest(RegistrationType type = RegistrationType.NewTicket)
        => new() { Type = type, SubmittedAt = Now, UpdatedAt = Now };

    /// <summary>Đưa đơn tới đúng trạng thái cần kiểm tra bằng các bước hợp lệ.</summary>
    private static RegistrationRequest At(RegistrationStatus status, RegistrationType type = RegistrationType.NewTicket)
    {
        var r = NewRequest(type);
        switch (status)
        {
            case RegistrationStatus.Submitted:
                break;
            case RegistrationStatus.UnderReview:
                Assert.Null(r.StartReview(1, Now));
                break;
            case RegistrationStatus.NeedsMoreInfo:
                Assert.Null(r.RequestMoreInfo(1, Now, "Thiếu giấy tờ"));
                break;
            case RegistrationStatus.AwaitingPayment:
                Assert.Null(r.Approve(1, Now, Hold, null));
                break;
            case RegistrationStatus.Paid:
                Assert.Null(r.Approve(1, Now, Hold, null));
                Assert.Null(r.MarkPaid(Now.AddHours(1)));
                break;
            case RegistrationStatus.Completed:
                Assert.Null(r.Approve(1, Now, Hold, null));
                Assert.Null(r.MarkPaid(Now.AddHours(1)));
                Assert.Null(r.Complete(10, Now.AddHours(1)));
                break;
            case RegistrationStatus.Rejected:
                Assert.Null(r.Reject(1, Now, "Blacklisted", null));
                break;
            case RegistrationStatus.Cancelled:
                Assert.Null(r.Cancel(Now));
                break;
            case RegistrationStatus.Expired:
                Assert.Null(r.Approve(1, Now, Hold, null));
                Assert.Null(r.Expire(Now + Hold));
                break;
        }

        Assert.Equal(status, r.Status);
        return r;
    }

    public static TheoryData<RegistrationStatus> AllStatuses()
    {
        var data = new TheoryData<RegistrationStatus>();
        foreach (var s in Enum.GetValues<RegistrationStatus>())
        {
            data.Add(s);
        }

        return data;
    }

    private static void AssertOnlyFrom(Func<RegistrationRequest, string?> action, RegistrationStatus status, RegistrationStatus target,
        params RegistrationStatus[] allowed)
    {
        var request = At(status);
        var error = action(request);
        if (Array.IndexOf(allowed, status) >= 0)
        {
            Assert.Null(error);
            Assert.Equal(target, request.Status);
        }
        else
        {
            Assert.Equal(RegistrationRequest.InvalidTransition, error);
            Assert.Equal(status, request.Status);
        }
    }

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void StartReview_only_from_submitted(RegistrationStatus status)
        => AssertOnlyFrom(r => r.StartReview(2, Now), status, RegistrationStatus.UnderReview, RegistrationStatus.Submitted);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Approve_from_submitted_or_under_review(RegistrationStatus status)
        => AssertOnlyFrom(r => r.Approve(2, Now, Hold, "ok"), status, RegistrationStatus.AwaitingPayment,
            RegistrationStatus.Submitted, RegistrationStatus.UnderReview);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void RequestMoreInfo_from_submitted_or_under_review(RegistrationStatus status)
        => AssertOnlyFrom(r => r.RequestMoreInfo(2, Now, "Bổ sung"), status, RegistrationStatus.NeedsMoreInfo,
            RegistrationStatus.Submitted, RegistrationStatus.UnderReview);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Resubmit_only_from_needs_more_info(RegistrationStatus status)
        => AssertOnlyFrom(r => r.Resubmit(Now, "Đã bổ sung"), status, RegistrationStatus.Submitted, RegistrationStatus.NeedsMoreInfo);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Reject_before_approval_only(RegistrationStatus status)
        => AssertOnlyFrom(r => r.Reject(2, Now, "Other", null), status, RegistrationStatus.Rejected,
            RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Customer_can_cancel_until_paid(RegistrationStatus status)
        => AssertOnlyFrom(r => r.Cancel(Now), status, RegistrationStatus.Cancelled,
            RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo, RegistrationStatus.AwaitingPayment);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void MarkPaid_only_while_awaiting_payment(RegistrationStatus status)
        => AssertOnlyFrom(r => r.MarkPaid(Now.AddHours(1)), status, RegistrationStatus.Paid, RegistrationStatus.AwaitingPayment);

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Complete_only_after_payment(RegistrationStatus status)
        => AssertOnlyFrom(r => r.Complete(7, Now.AddHours(1)), status, RegistrationStatus.Completed, RegistrationStatus.Paid);

    [Fact]
    public void Approval_sets_the_payment_deadline_and_reviewer()
    {
        var r = At(RegistrationStatus.AwaitingPayment);

        Assert.Equal(Now + Hold, r.ExpiresAt);
        Assert.Equal(1, r.ReviewedByUserId);
        Assert.False(r.AutoApproved);
    }

    [Fact]
    public void Payment_after_the_deadline_is_refused_and_the_request_expires()
    {
        var r = At(RegistrationStatus.AwaitingPayment);

        Assert.Equal(RegistrationRequest.InvalidTransition, r.Expire(Now + Hold - TimeSpan.FromSeconds(1)));
        Assert.Equal(RegistrationRequest.InvalidTransition, r.MarkPaid(Now + Hold));
        Assert.Null(r.Expire(Now + Hold));
        Assert.Equal(RegistrationStatus.Expired, r.Status);
    }

    [Fact]
    public void Online_payment_started_in_time_is_accepted_even_if_the_bank_confirms_late()
    {
        var late = At(RegistrationStatus.AwaitingPayment);
        Assert.Null(late.MarkPaidOnline(Now.AddHours(23), Now + Hold + TimeSpan.FromMinutes(5)));
        Assert.Equal(RegistrationStatus.Paid, late.Status);

        var tooLate = At(RegistrationStatus.AwaitingPayment);
        Assert.Equal(RegistrationRequest.InvalidTransition, tooLate.MarkPaidOnline(Now + Hold, Now + Hold));
    }

    [Theory]
    [InlineData(RegistrationType.NewCustomer)]
    [InlineData(RegistrationType.NewTicket)]
    [InlineData(RegistrationType.ChangePlate)]
    public void Only_renewals_can_be_auto_approved(RegistrationType type)
    {
        var r = NewRequest(type);

        Assert.Equal(RegistrationRequest.InvalidTransition, r.AutoApprove(Now, Hold));
        Assert.Equal(RegistrationStatus.Submitted, r.Status);
    }

    [Fact]
    public void A_submitted_renewal_is_auto_approved_with_a_deadline()
    {
        var r = NewRequest(RegistrationType.Renew);

        Assert.Null(r.AutoApprove(Now, Hold));
        Assert.Equal(RegistrationStatus.AwaitingPayment, r.Status);
        Assert.True(r.AutoApproved);
        Assert.Null(r.ReviewedByUserId);
        Assert.Equal(Now + Hold, r.ExpiresAt);
    }

    [Fact]
    public void Completion_records_the_resulting_ticket()
    {
        var r = At(RegistrationStatus.Completed);

        Assert.Equal(10, r.ResultTicketId);
        Assert.False(r.IsOpen);
    }
}
