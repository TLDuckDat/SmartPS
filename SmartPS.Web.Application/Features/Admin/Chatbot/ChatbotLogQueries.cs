using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Common.Paging;

namespace SmartPS.Web.Application.Features.Admin.Chatbot;

public sealed record ChatQuestionItem(
    long Id, DateTime AskedAtUtc, bool SignedIn, string Language, ChatQuestionSource Source, string Question, string Intent, ChatAnsweredBy AnsweredBy);

/// <param name="FromDate">Ngày theo giờ Việt Nam.</param>
/// <param name="ToDate">Ngày theo giờ Việt Nam (tính cả ngày này).</param>
public sealed record ChatQuestionSearchQuery(
    DateOnly? FromDate, DateOnly? ToDate, ChatQuestionSource? Source, ChatAnsweredBy? AnsweredBy, string? Search, int? Page, int? PageSize);

public sealed class ChatQuestionSearchValidator : AbstractValidator<ChatQuestionSearchQuery>
{
    public ChatQuestionSearchValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100);
        RuleFor(x => x.ToDate).GreaterThanOrEqualTo(x => x.FromDate).When(x => x.FromDate.HasValue && x.ToDate.HasValue);
    }
}

/// <summary>Danh sách câu hỏi khách đã hỏi chatbot (cần quyền xem nhật ký: Audit.View).</summary>
public sealed class ChatbotLogQueries(IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard)
{
    public async Task<PagedResult<ChatQuestionItem>> SearchAsync(ChatQuestionSearchQuery request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        await guard.DemandAsync(Permissions.AuditView, "ChatQuestionLog", cancellationToken: ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var query = db.ChatQuestionLogs.AsNoTracking();
        if (request.FromDate is { } from)
        {
            var start = VietnamTime.DateStartUtc(from);
            query = query.Where(x => x.AskedAt >= start);
        }

        if (request.ToDate is { } to)
        {
            var end = VietnamTime.DateStartUtc(to.AddDays(1));
            query = query.Where(x => x.AskedAt < end);
        }

        if (request.Source is { } source)
        {
            query = query.Where(x => x.Source == source);
        }

        if (request.AnsweredBy is { } by)
        {
            query = query.Where(x => x.AnsweredBy == by);
        }

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var text = request.Search.Trim();
            query = query.Where(x => x.Question.Contains(text));
        }

        return await query.OrderByDescending(x => x.AskedAt).ThenByDescending(x => x.ChatQuestionLogId)
            .Select(x => new ChatQuestionItem(x.ChatQuestionLogId, x.AskedAt, x.CustomerAccountId != null, x.Language, x.Source, x.Question, x.Intent, x.AnsweredBy))
            .ToPagedResultAsync(new PageRequest(request.Page, request.PageSize), ct);
    }
}
