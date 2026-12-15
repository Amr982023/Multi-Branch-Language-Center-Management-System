using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace LinguaCore.Application.DTOs.Request.Filters
{
    public record PaymentFilterRequest(
    Guid BranchId,
    DateTime From,
    DateTime To,
    int Page = 1,
    int PageSize = 20,
    string? Search = null,
    Guid? LanguageId = null,
    Guid? LevelId = null,
    Guid? PaymentMethodId = null,
    Guid? GroupId = null,
    Guid? PeriodLabelId = null,            // NEW: Filter by period label (e.g., "June 2024")
    string? Status = null // "paid" | "unpaid" | null
);

    /// <summary>
    /// Filter + paging for the paged debts endpoint.
    /// OverdueOnly: true = overdue rows only, false = outstanding (not yet overdue) rows only,
    /// null = both.
    /// </summary>
    public record PaymentDebtFilterRequest(
        Guid BranchId,
        DateTime? From = null,
        DateTime? To = null,
        int Page = 1,
        int PageSize = 20,
        string? Search = null,
        Guid? LanguageId = null,
        Guid? LevelId = null,
        bool? OverdueOnly = null,
        Guid? GroupId = null,
        Guid? PeriodLabelId = null
    );

    public record RefundFilterRequest(
        Guid BranchId,
        DateTime? From = null,
        DateTime? To = null,
        int Page = 1,
        int PageSize = 20,
        string? Search = null,
        Guid? LanguageId = null,
        Guid? LevelId = null,
        Guid? GroupId = null,
        Guid? PeriodLabelId = null
    );
}
