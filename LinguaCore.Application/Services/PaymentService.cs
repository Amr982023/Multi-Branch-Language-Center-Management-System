using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Request.Filters;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Application.Services.Money;
using LinguaCore.Domain.Common;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Application.Services;

public class PaymentService : IPaymentService
{
    private readonly IUnitOfWork _uow;
    private readonly IHttpContextAccessor _httpContext;
    public PaymentService(IUnitOfWork uow, IHttpContextAccessor httpContext)
    { _uow = uow; _httpContext = httpContext; }

    // FIX: same Npgsql constraint as in DashboardService — any DateTime bound
    // to a "timestamp with time zone" column must be Kind=Utc. `from`/`to`
    // values arriving here come from request DTOs (model binding / JSON
    // deserialization), which produce Kind=Unspecified unless the client sent
    // an explicit "Z"/offset. Normalize before they touch a query.
    private static DateTime AsUtc(DateTime d) =>
        d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static DateTime? AsUtc(DateTime? d) => d.HasValue ? AsUtc(d.Value) : null;

    // ── Create ────────────────────────────────────────────────────────────────

    // LinguaCore.Application.Services/PaymentService.cs — CreateAsync replacement
    private static readonly HashSet<string> _financiallyExpectedStatuses =
       new(StringComparer.OrdinalIgnoreCase)
       {
        "PENDING",    // enrolled, not yet paid — still a group member
        "ACTIVE",     // enrolled and attending
        "PARTIAL",    // partially paid — still a group member
        "SUSPENDED",  // temporarily paused — still a group member
       };

    private static readonly HashSet<string> _excludedFromExpected =
      new(StringComparer.OrdinalIgnoreCase)
      {
        "DROPPED",
        "EXITED_REFUNDED",
        "CANCELLED",
        "COMPLETED",
      };

    /// <summary>
    /// Returns the count of enrollments that are still financially expected
    /// to pay for this group. Does NOT depend on whether they have paid yet.
    /// </summary>
    private static int GetExpectedPayerCount(IEnumerable<Enrollment> groupEnrollments)
        => groupEnrollments.Count(
            e => e.EnrollStatus?.Name is not null &&
                 !_excludedFromExpected.Contains(e.EnrollStatus.Name));
    private static int GetExpectedPaymentCount(IEnumerable<Enrollment> groupEnrollments)
    => groupEnrollments.Count(
        e => e.EnrollStatus?.Name is not null &&
             _financiallyExpectedStatuses.Contains(e.EnrollStatus.Name));
    /// <summary>
    /// Amount guards for a new payment. Returns null when the amounts are usable.
    /// Kept static and pure so the rules can be tested without a database.
    /// </summary>
    public static string? ValidateAmounts(decimal amountDue, decimal amountPaid)
    {
        if (amountDue < 0)
            return "Amount due cannot be negative.";
        if (amountPaid < 0)
            return "Amount paid cannot be negative.";
        if (amountPaid > amountDue)
            return $"Amount paid ({amountPaid:0.##}) cannot exceed the amount due ({amountDue:0.##}).";
        return null;
    }

    public async Task<ApiResponse<PaymentResponse>> CreateAsync(
   CreatePaymentRequest req, Guid recordedBy)
    {
        // ── 1. Validate enrollment ────────────────────────────────────────────
        var enrollment = await _uow.Enrollments.GetWithDetailsAsync(req.EnrollmentId);
        if (enrollment is null)
            return ApiResponse<PaymentResponse>.Fail("Enrollment not found.");

        // ── 2. Validate PeriodLabel ───────────────────────────────────────────
        var periodLabel = await _uow.Repository<PeriodLabel>().GetByIdAsync(req.PeriodLabelId);
        if (periodLabel is null)
            return ApiResponse<PaymentResponse>.Fail(
                "PeriodLabel not found. Select a valid period from Lookups.");

        // ── 2.1 Amount validation ─────────────────────────────────────────────
        // A payment used to be written with whatever numbers arrived, so a negative
        // amount or a payment above the amount due silently produced impossible
        // ledgers. Reject it at the door instead.
        var amountError = ValidateAmounts(req.AmountDue, req.AmountPaid);
        if (amountError is not null)
            return ApiResponse<PaymentResponse>.Fail(amountError);

        // ── 2.5 Guard: only ONE payment allowed per enrollment + period ────────
        // Prevents duplicate submissions (double-click, retry, etc.) from creating
        // two separate Payment rows for the same enrollment+period, which would
        // also double up the commission-ledger distribution logic in step 5.
        // The database carries a matching unique index; this check just gives a
        // readable message instead of a constraint violation.
        var duplicatePayment = (await _uow.Payments.FindAsync(p =>
                p.EnrollmentId == req.EnrollmentId &&
                p.PeriodLabelId == req.PeriodLabelId))
            .Any();

        if (duplicatePayment)
            return ApiResponse<PaymentResponse>.Fail(
                $"A payment already exists for this enrollment in period '{periodLabel.Name}'. " +
                "Use Settle Balance to add an additional amount to the existing payment instead.");

        var groupId = enrollment.GroupId;

        // ── 3. Resolve ExpectedSessionsCount ─────────────────────────────────
        // GroupPeriod is the source of truth. Falls back to Group.SessionsPerMonth
        // when no sessions have been created for this group+period yet.
        var group = await _uow.Groups.GetWithDetailsAsync(groupId);
        if (group is null)
            return ApiResponse<PaymentResponse>.Fail("Group not found.");

        var groupPeriod = await _uow.GroupPeriods.GetAsync(groupId, req.PeriodLabelId);
        var expectedCount = groupPeriod?.ExpectedSessionsCount ?? group.SessionsPerMonth;

        // A zero session count used to divide by zero below and take the whole request
        // down with a 500. Refuse the payment and say what is missing.
        if (expectedCount <= 0)
            return ApiResponse<PaymentResponse>.Fail(
                "The expected session count for this group and period is not set. " +
                "Set it on the group period before taking a payment.");

        // The commission split is frozen here, at payment time. DistributeCommission
        // used to re-read the group's live percentage and the period's live session
        // count at every completion, so editing either one later silently changed the
        // split on money that had already been taken.
        var commissionPct = group.InstructorCommissionPct;

        // ── 4. Create Payment ─────────────────────────────────────────────────
        // FIX: req.DueDate comes straight from the request DTO and can be
        // Kind=Unspecified. It's stored on a "timestamp with time zone" column,
        // so normalize it before assigning to the entity.
        var payment = new Payment
        {
            EnrollmentId = req.EnrollmentId,
            PaymentMethodId = req.PaymentMethodId,
            RecordedBy = recordedBy,
            PeriodLabelId = req.PeriodLabelId,
            AmountDue = req.AmountDue,
            AmountPaid = req.AmountPaid,
            PaymentDate = DateTime.UtcNow,
            DueDate = AsUtc(req.DueDate),
            Notes = req.Notes,
            ProcessedSessionsCount = 0,
            CommissionDistributionCompleted = false,
            CommissionPct = commissionPct,
            ExpectedSessionsCountAtPayment = expectedCount,
        };

        await _uow.BeginTransactionAsync();
        try
        {
            await _uow.Payments.AddAsync(payment);
            try
            {
                await _uow.SaveChangesAsync(); // flush to get payment.Id
            }
            catch (DbUpdateException)
            {
                // The unique index on (EnrollmentId, PeriodLabelId) fired: another
                // request created this payment between our check and our insert.
                await _uow.RollbackTransactionAsync();
                return ApiResponse<PaymentResponse>.Fail(
                    $"A payment already exists for this enrollment in period '{periodLabel.Name}'. " +
                    "Use Settle Balance to add an additional amount to the existing payment instead.");
            }

            // ── 4.5 Receipt: the money that actually arrived, on the date it arrived ──
            // Income reporting and the cash drawer read Receipts, not PaymentDate, so a
            // balance collected later lands in the month it was collected.
            var receipt = req.AmountPaid == 0m
                ? null
                : await ReceiptWriter.RecordAsync(
                    _uow, payment, req.AmountPaid, payment.PaymentDate,
                    ReceiptKinds.Collection, recordedBy);

            // ── 5. Catch-up: distribute commission for sessions already held ───────
            //
            // When a student pays late, sessions may already have been held for this
            // period. We generate one CommissionLedger entry per HELD session now.
            //
            // The status filter is the whole fix here. It used to be
            // `s.Status != "CANCELLED"`, which also matched every future session that
            // had merely been scheduled — so paying for the month booked commission on
            // the whole month in one go, including sessions that had not happened and
            // might never happen.
            //
            // Flat amount only — NO remainder adjustment in the loop.
            // The rounding remainder is applied to the LAST session the payment covers
            // (see the block after the loop), matching SessionService's final-session rule.
            var existingSessions = (await _uow.Sessions.FindAsync(
                    s => s.GroupId == groupId &&
                         s.PeriodLabelId == req.PeriodLabelId &&
                         s.Status == "COMPLETED"))
                .OrderBy(s => s.SessionNumber)
                .ToList();

            var ledgersToAdd = new List<CommissionLedger>();
            var perSessionGross = CommissionMath.FlatPerSessionGross(req.AmountPaid, expectedCount);

            foreach (var session in existingSessions)
            {
                // Duplicate guard — mirrors DB unique index (PaymentId, SessionId).
                var alreadyExists = (await _uow.CommissionLedgers
                    .FindAsync(l => l.PaymentId == payment.Id && l.SessionId == session.Id))
                    .Any();

                if (alreadyExists) continue;

                var commissionAmount = CommissionMath.CommissionFor(perSessionGross, commissionPct);

                ledgersToAdd.Add(new CommissionLedger
                {
                    PaymentId = payment.Id,
                    SessionId = session.Id,
                    InstructorId = session.InstructorId,
                    GroupId = groupId,
                    CommissionPct = commissionPct,
                    GrossPayment = perSessionGross,
                    CommissionAmount = commissionAmount,
                    CentreAmount = perSessionGross - commissionAmount,
                    PeriodLabel = periodLabel.Name,
                    IsAdjustment = false,
                    // One recognition date for income and commission: the date the
                    // money was collected (see RecognitionDateResolver).
                    RecognizedAt = receipt?.CollectedAt ?? ReceiptWriter.AsUtc(payment.PaymentDate),
                });

                payment.ProcessedSessionsCount++;
            }

            // Complete only if every expected session had already been held.
            if (payment.ProcessedSessionsCount >= expectedCount)
                payment.CommissionDistributionCompleted = true;

            // The payment is fully distributed inside this catch-up, so no later session
            // will ever run the final-session remainder step. Apply it here instead,
            // otherwise SUM(gross) would drift from AmountPaid by the rounding cents.
            if (payment.CommissionDistributionCompleted && ledgersToAdd.Count > 0)
            {
                var last = ledgersToAdd[^1];
                var othersGross = ledgersToAdd.Where(l => !ReferenceEquals(l, last)).Sum(l => l.GrossPayment);
                var target = CommissionMath.RemainderGross(req.AmountPaid, othersGross);

                last.GrossPayment = target;
                last.CommissionAmount = CommissionMath.CommissionFor(target, commissionPct);
                last.CentreAmount = target - last.CommissionAmount;
            }

            if (ledgersToAdd.Count > 0)
                await _uow.CommissionLedgers.AddRangeAsync(ledgersToAdd);

            _uow.Payments.Update(payment);

            // ── 6. Re-evaluate IsCommissionFullyDistributed on affected sessions ──
            //
            // This late payment adds a new ledger entry to each held session.
            // Re-check whether any of those sessions are now fully distributed.
            //
            // Uses the same rule as SessionService step 8:
            //   LedgerCountForSession >= ExpectedPayerCount (enrollment-based, not payment-based)
            //
            // We load all enrollments now — AFTER the payment is saved but BEFORE the
            // enrollment status is changed from PENDING → ACTIVE in step 7. This is
            // correct because the paying student is still PENDING at this point and
            // is already included in GetExpectedPayerCount (PENDING is an expected status).
            // Their new ledger entry (in ledgersToAdd) accounts for them, so the math
            // is correct without any special-casing of the status transition.
            if (existingSessions.Count > 0)
            {
                var allGroupEnrollments = await _uow.Enrollments.GetByGroupAsync(groupId);
                var expectedPayerCount = GetExpectedPayerCount(allGroupEnrollments);

                foreach (var session in existingSessions)
                {
                    // Ledger entries already in DB for this session (from prior payments)
                    var existingLedgerCount = (await _uow.CommissionLedgers
        .FindAsync(l => l.SessionId == session.Id && !l.IsAdjustment))
        .Count();

                    // +1 for the entry we just created for this session (not yet saved)
                    var newEntry = ledgersToAdd.Any(l => l.SessionId == session.Id) ? 1 : 0;
                    var totalForSession = existingLedgerCount + newEntry;

                    if (totalForSession >= expectedPayerCount && expectedPayerCount > 0)
                    {
                        session.IsCommissionFullyDistributed = true;
                        _uow.Sessions.Update(session);
                    }
                }
            }

            // ── 7. Activate enrollment on first payment if still PENDING ──────────
            if (enrollment.EnrollStatus?.Name == "PENDING" && req.AmountPaid > 0)
            {
                var activeStatus = await _uow.Repository<EnrollStatus>()
                    .FirstOrDefaultAsync(s => s.Name == "ACTIVE");
                if (activeStatus is not null)
                {
                    enrollment.EnrollStatusId = activeStatus.Id;
                    _uow.Enrollments.Update(enrollment);
                }
            }

            await _uow.SaveChangesAsync();
            await _uow.CommitTransactionAsync();
        }
        catch
        {
            await _uow.RollbackTransactionAsync();
            throw;
        }

        // ── 8. Map and return response ────────────────────────────────────────
        var pm = await _uow.Repository<PaymentMethod>().GetByIdAsync(req.PaymentMethodId);
        var student = await _uow.Students.GetWithDetailsAsync(enrollment.StudentId);

        return ApiResponse<PaymentResponse>.Ok(new PaymentResponse(
            payment.Id,
            payment.EnrollmentId,
            enrollment.StudentId,
            student?.Person is null
                ? ""
                : $"{student.Person.FirstName} {student.Person.LastName}",
            enrollment.Group?.Name ?? "",
            enrollment.Group?.PaymentStrategy ?? "MONTHLY",
            pm?.Name ?? "",
            payment.AmountDue,
            payment.AmountPaid,
            payment.PaymentDate,
            payment.DueDate,
            payment.PeriodLabelId,
            periodLabel.Name,
            payment.Notes,
            payment.CreatedAt,
            payment.ModifiedAt,
            enrollment.Group?.LanguageLevel?.Language?.Name ?? "",
            enrollment.Group?.LanguageLevel?.Level?.Code ?? ""));
    }

    // ── Queries ───────────────────────────────────────────────────────────────

    public async Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByEnrollmentAsync(Guid enrollmentId)
    {
        var payments = await _uow.Payments.GetByEnrollmentAsync(enrollmentId);
        return ApiResponse<IEnumerable<PaymentResponse>>.Ok(payments.Select(MapToResponse));
    }

    public async Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByGroupAsync(Guid groupId)
    {
        var payments = await _uow.Payments.GetByGroupAsync(groupId);
        return ApiResponse<IEnumerable<PaymentResponse>>.Ok(payments.Select(MapToResponse));
    }

    public async Task<ApiResponse<PagedResults<PaymentResponse>>> GetByPeriodPagedAsync(
    PaymentFilterRequest req)
    {
        // FIX: req.From/req.To are bound from the incoming request (query
        // string / JSON body) and can be Kind=Unspecified. Normalize before
        // they reach the repository, which pushes them into a Postgres
        // "timestamp with time zone" comparison.
        var from = AsUtc(req.From);
        var to = AsUtc(req.To);

        // ── DTO unpacking happens here, at the service layer — the repository
        // only ever sees plain parameters. ─────────────────────────────────────
        var result = await _uow.Payments.GetByPeriodPagedAsync(
           req.BranchId,
           from,
           to,
           req.Page,
           req.PageSize,
           req.Search,
           req.LanguageId,
           req.LevelId,
           req.PaymentMethodId,
           req.GroupId,
           req.PeriodLabelId,
           req.Status);

        var mapped = new PagedResults<PaymentResponse>
        {
            Items = result.Items.Select(MapToResponse).ToList(),
            Page = result.Page,
            PageSize = result.PageSize,
            TotalCount = result.TotalCount,
        };

        return ApiResponse<PagedResults<PaymentResponse>>.Ok(mapped);
    }

    // ── Payments page: paging helpers + new paged / summary queries ───────────
    // These sit ON TOP of the existing queries. GetDebtsByBranchAsync (the debt /
    // overdue business rules) is reused unchanged; nothing below alters how a
    // payment, debt or refund is calculated.

    private const int MaxPageSize = 100;

    private static (int Page, int PageSize) NormalizePaging(int page, int pageSize)
        => (page < 1 ? 1 : page, pageSize < 1 ? 20 : Math.Min(pageSize, MaxPageSize));

    public async Task<ApiResponse<PaymentPeriodSummaryResponse>> GetPeriodSummaryAsync(
        Guid branchId, DateTime from, DateTime to,
        Guid? languageId = null, Guid? levelId = null,
        Guid? groupId = null, Guid? periodLabelId = null)
    {
        from = AsUtc(from);
        to = AsUtc(to);

        // Filters are passed through, so the stat cards and tab counts describe the
        // same rows the list is showing (they used to be month-wide).
        var payments = await _uow.Payments.GetPeriodTotalsAsync(
            branchId, from, to, languageId, levelId, groupId, periodLabelId);
        var refunds = await _uow.Refunds.GetPeriodTotalsAsync(
            branchId, from, to, languageId, levelId, groupId, periodLabelId);

        return ApiResponse<PaymentPeriodSummaryResponse>.Ok(new PaymentPeriodSummaryResponse(
            payments.TotalCount,
            payments.CollectedCount,
            payments.CollectedTotal,
            refunds.Count,
            refunds.TotalRefunded));
    }

    public async Task<ApiResponse<PagedDebtResults>> GetDebtsPagedAsync(PaymentDebtFilterRequest req)
    {
        var (page, pageSize) = NormalizePaging(req.Page, req.PageSize);

        // Debts are DERIVED data (payments x sessions x attendance x enrollments),
        // so they cannot be paged in SQL. Run the existing calculation once, then
        // filter + page the result in memory and only send one page over the wire.
        var all = await GetDebtsByBranchAsync(req.BranchId, req.From, req.To);
        var debts = (all.Data ?? Enumerable.Empty<PaymentDebtResponse>()).ToList();

        IEnumerable<PaymentDebtResponse> query = debts;

        if (req.GroupId.HasValue)
            query = query.Where(d => d.GroupId == req.GroupId.Value);
        if (req.PeriodLabelId.HasValue)
            query = query.Where(d => d.PeriodLabelId == req.PeriodLabelId.Value);

        if (req.LanguageId.HasValue || req.LevelId.HasValue)
        {
            // The debt row only carries language/level NAMES, so resolve the matching
            // group ids with one small indexed query instead of comparing strings.
            var branchId = req.BranchId;
            var languageId = req.LanguageId;
            var levelId = req.LevelId;
            var groupIdsInScope = (await _uow.Groups.FindAsync(g =>
                    g.BranchId == branchId &&
                    (languageId == null || g.LanguageLevel.LanguageId == languageId) &&
                    (levelId == null || g.LanguageLevel.LevelId == levelId)))
                .Select(g => g.Id)
                .ToHashSet();

            query = query.Where(d => groupIdsInScope.Contains(d.GroupId));
        }

        if (!string.IsNullOrWhiteSpace(req.Search))
        {
            var term = req.Search.Trim();
            query = query.Where(d =>
                d.StudentName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                d.GroupName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        // Cards and tab counts follow the filters (language / level / group / period /
        // search) and are computed BEFORE the tab's own Outstanding/Overdue split, so
        // each tab still reports its own count under the current filters.
        var scoped = query.ToList();
        var outstandingRows = scoped.Where(d => !d.IsOverdue).ToList();
        var overdueRows = scoped.Where(d => d.IsOverdue).ToList();
        var summary = new DebtSummaryResponse(
            outstandingRows.Count, outstandingRows.Sum(d => d.Balance),
            overdueRows.Count, overdueRows.Sum(d => d.Balance));

        if (req.OverdueOnly.HasValue)
            query = query.Where(d => d.IsOverdue == req.OverdueOnly.Value);

        // The unpaged calculation has no defined order, so paging needs one:
        // longest-waiting first, with Id tie-breakers so pages never repeat/skip rows.
        var filtered = query
            .OrderByDescending(d => d.DaysSinceFirstSession)
            .ThenBy(d => d.StudentName)
            .ThenBy(d => d.GroupName)
            .ThenBy(d => d.PeriodLabelName)
            .ThenBy(d => d.EnrollmentId)
            .ThenBy(d => d.PeriodLabelId)
            .ToList();

        var result = new PagedDebtResults
        {
            Items = filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = filtered.Count,
            Summary = summary,
        };

        return ApiResponse<PagedDebtResults>.Ok(result);
    }

    public async Task<ApiResponse<PagedResults<RefundListResponse>>> GetRefundsPagedAsync(RefundFilterRequest req)
    {
        var (page, pageSize) = NormalizePaging(req.Page, req.PageSize);

        var paged = await _uow.Refunds.GetByBranchPagedAsync(
            req.BranchId,
            AsUtc(req.From),
            AsUtc(req.To),
            page,
            pageSize,
            req.Search,
            req.LanguageId,
            req.LevelId,
            req.GroupId,
            req.PeriodLabelId);

        // Same mapping as EnrollmentService.GetRefundsByBranchAsync.
        var mapped = new PagedResults<RefundListResponse>
        {
            Items = paged.Items.Select(r => new RefundListResponse(
                r.Id,
                r.StudentId,
                r.Student?.Person is null ? "" : $"{r.Student.Person.FirstName} {r.Student.Person.LastName}",
                r.PaymentId,
                r.Payment?.EnrollmentId ?? Guid.Empty,
                r.Payment?.Enrollment?.Group?.Name ?? "",
                r.Payment?.Enrollment?.Group?.LanguageLevel?.Language?.Name ?? "",
                r.Payment?.Enrollment?.Group?.LanguageLevel?.Level?.Code ?? "",
                r.PaymentMethod?.Name ?? "",
                r.SessionsAttended,
                r.SessionsTotal,
                r.AmountPaid,
                r.CalculatedRefundAmount,
                r.ActualRefundAmount,
                r.AdjustmentReason,
                r.RefundDate)).ToList(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalCount = paged.TotalCount,
        };

        return ApiResponse<PagedResults<RefundListResponse>>.Ok(mapped);
    }

    public async Task<ApiResponse<IEnumerable<PaymentResponse>>> GetByPeriodAsync(Guid branchId, DateTime from, DateTime to)
    {
        // FIX: `from`/`to` are method parameters that can arrive as
        // Kind=Unspecified from the caller/model binder. Normalize before
        // the repository call.
        from = AsUtc(from);
        to = AsUtc(to);

        var payments = await _uow.Payments.GetByPeriodAsync(from, to);
        var filtered = payments.Where(p =>
            p.Enrollment?.Group?.BranchId == branchId);
        return ApiResponse<IEnumerable<PaymentResponse>>.Ok(filtered.Select(MapToResponse));
    }

    public async Task<ApiResponse<PagedResults<CommissionLedgerResponse>>> GetCommissionByInstructorPagedAsync(
    CommissionLedgerFilterRequest req)
    {
        var (ledgers, totalCount) = await _uow.CommissionLedgers.GetByInstructorPagedAsync(
            req.InstructorId, AsUtc(req.From), AsUtc(req.To), req.Page, req.PageSize);

        var mapped = new PagedResults<CommissionLedgerResponse>
        {
            Items = ledgers.Select(l => new CommissionLedgerResponse(
                l.Id,
                l.Instructor?.Person is null ? "" : $"{l.Instructor.Person.FirstName} {l.Instructor.Person.LastName}",
                l.Group?.Name ?? "",
                l.Group?.PaymentStrategy ?? "MONTHLY",
                l.CommissionPct,
                l.GrossPayment,
                l.CommissionAmount,
                l.CentreAmount,
                l.Payment?.PeriodLabel?.Name ?? "",
                l.IsAdjustment,
                l.PeriodLabel,
                l.CreatedAt)).ToList(),
            Page = req.Page,
            PageSize = req.PageSize,
            TotalCount = totalCount,
        };

        return ApiResponse<PagedResults<CommissionLedgerResponse>>.Ok(mapped);
    }

    public async Task<ApiResponse<IEnumerable<CommissionLedgerResponse>>> GetCommissionByInstructorAsync(
        Guid instructorId, DateTime? from, DateTime? to)
    {
        var ledgers = await _uow.CommissionLedgers.GetByInstructorAsync(instructorId, AsUtc(from), AsUtc(to));
        return ApiResponse<IEnumerable<CommissionLedgerResponse>>.Ok(ledgers.Select(l =>
            new CommissionLedgerResponse(
                l.Id,
                l.Instructor?.Person is null ? "" : $"{l.Instructor.Person.FirstName} {l.Instructor.Person.LastName}",
                l.Group?.Name ?? "",
                l.Group?.PaymentStrategy ?? "MONTHLY",
                l.CommissionPct,
                l.GrossPayment,
                l.CommissionAmount,
                l.CentreAmount,
                l.Payment?.PeriodLabel?.Name ?? "",
                l.IsAdjustment,
                l.PeriodLabel,
                l.CreatedAt)));
    }

    // ── Manual commission correction ──────────────────────────────────────────

    /// <summary>
    /// Posts an adjustment ledger row instead of editing a booked one.
    /// Positive gross takes commission back, negative gross adds it.
    /// </summary>
    public async Task<ApiResponse<CommissionAdjustmentResponse>> AdjustCommissionAsync(
        AdjustCommissionRequest req, Guid recordedBy)
    {
        if (string.IsNullOrWhiteSpace(req.Reason))
            return ApiResponse<CommissionAdjustmentResponse>.Fail(
                "A reason is required for a manual commission correction.");
        if (req.GrossAmount == 0m)
            return ApiResponse<CommissionAdjustmentResponse>.Fail(
                "Adjustment amount cannot be zero.");

        var payment = await _uow.Payments.Query()
            .Include(p => p.Enrollment).ThenInclude(e => e.Group)
            .Include(p => p.PeriodLabel)
            .FirstOrDefaultAsync(p => p.Id == req.PaymentId);
        if (payment is null)
            return ApiResponse<CommissionAdjustmentResponse>.Fail("Payment not found.");

        var rows = (await _uow.CommissionLedgers
            .FindAsync(l => l.PaymentId == payment.Id)).ToList();

        var booked = rows.Where(l => !l.IsAdjustment).Sum(l => l.GrossPayment);
        var alreadyAdjusted = rows.Where(l => l.IsAdjustment).Sum(l => l.GrossPayment);
        var stillBooked = booked + alreadyAdjusted;

        if (req.GrossAmount > stillBooked)
            return ApiResponse<CommissionAdjustmentResponse>.Fail(
                $"Cannot take back {req.GrossAmount:0.##}: only {stillBooked:0.##} of commission gross is still booked on this payment.");

        await _uow.BeginTransactionAsync();
        try
        {
            var row = await CommissionAdjustmentWriter.ReverseAsync(
                _uow, payment, req.GrossAmount,
                req.Reason.Trim(), recordedBy, req.SessionId);

            await _uow.SaveChangesAsync();
            await _uow.CommitTransactionAsync();

            return ApiResponse<CommissionAdjustmentResponse>.Ok(
                new CommissionAdjustmentResponse(
                    payment.Id, row.Id, row.GrossPayment, row.CommissionAmount,
                    row.AdjustmentReason ?? string.Empty, row.RecognizedAt));
        }
        catch
        {
            await _uow.RollbackTransactionAsync();
            throw;
        }
    }

    // ── Private map ───────────────────────────────────────────────────────────

    public async Task<ApiResponse<IEnumerable<PaymentDebtResponse>>> GetDebtsByBranchAsync(
     Guid? branchId, DateTime? from = null, DateTime? to = null)
        => ApiResponse<IEnumerable<PaymentDebtResponse>>.Ok(
            await ComputeDebtsAsync(branchId, null, from, to));

    /// <summary>
    /// The same debt rows for one student only. Not a second definition: it is the
    /// branch read narrowed by StudentId, so the excluded statuses, AmountDue minus
    /// AmountPaid, PeriodDueDate.LateAfter and payment.overdue_days all stay the same.
    /// It loads only that student's groups, enrollments and payments.
    /// </summary>
    public async Task<ApiResponse<IEnumerable<PaymentDebtResponse>>> GetDebtsByStudentAsync(
        Guid studentId, DateTime? from = null, DateTime? to = null)
        => ApiResponse<IEnumerable<PaymentDebtResponse>>.Ok(
            await ComputeDebtsAsync(null, studentId, from, to));

    private async Task<List<PaymentDebtResponse>> ComputeDebtsAsync(
        Guid? branchId, Guid? studentId, DateTime? from, DateTime? to)
    {
        // NOTE: from/to are only used below in in-memory comparisons against
        // `referenceDate` (a value computed in C#, not translated to SQL), so
        // they never reach Npgsql directly in this method. Still normalized
        // here for consistency and in case future changes push them into a
        // query.
        from = AsUtc(from);
        to = AsUtc(to);

        // 1. Overdue threshold, read from Settings (payment.overdue_days, seeded as 6).
        //    It is part of the one definition below: a payment is overdue once its due
        //    date plus this many days has passed with money still owed.
        // One read per request, shared with the attendance screen through PeriodDueDate.
        var overdueDays = await PeriodDueDate.ReadGraceDaysAsync(_uow);

        // 2. Load ALL data for this branch in bulk.
        //    A null branch means "every branch" (the dashboard's default view),
        //    which used to be silently translated into Guid.Empty and returned nothing.
        List<Group> groups;
        if (studentId.HasValue)
        {
            // One student: only the groups he is enrolled in, never the whole branch.
            var studentGroupIds = (await _uow.Repository<Enrollment>()
                    .FindAsync(e => e.StudentId == studentId.Value))
                .Select(e => e.GroupId)
                .Distinct()
                .ToHashSet();

            groups = studentGroupIds.Count == 0
                ? new List<Group>()
                : (await _uow.Repository<Group>()
                    .FindAsync(g => studentGroupIds.Contains(g.Id))).ToList();
        }
        else
        {
            groups = (branchId.HasValue
                ? await _uow.Groups.GetByBranchAsync(branchId.Value)
                : await _uow.Repository<Group>().GetAllAsync()).ToList();
        }

        if (!groups.Any())
            return new List<PaymentDebtResponse>();

        var groupIds = groups.Select(g => g.Id).ToHashSet();

        var allSessions = (await _uow.Sessions.FindAsync(s =>
            groupIds.Contains(s.GroupId) && s.Status != "CANCELLED")).ToList();

        var allEnrollments = (await _uow.Enrollments.FindAsync(e =>
            groupIds.Contains(e.GroupId) &&
            (!studentId.HasValue || e.StudentId == studentId.Value) &&
            (e.EnrollStatus.Name == "ACTIVE" ||
             e.EnrollStatus.Name == "PENDING" ||
             e.EnrollStatus.Name == "PARTIAL"))).ToList();

        // Only load payments that still have an outstanding balance
        var allPayments = (await _uow.Payments.FindAsync(p =>
            groupIds.Contains(p.Enrollment.GroupId) &&
            (!studentId.HasValue || p.Enrollment.StudentId == studentId.Value))).ToList();

        var allPeriodLabels = (await _uow.Repository<PeriodLabel>().GetAllAsync())
            .ToDictionary(p => p.Id);

        var allGroupPeriods = (await _uow.Repository<GroupPeriod>().FindAsync(gp =>
            groupIds.Contains(gp.GroupId))).ToList();

        // 3. Lookups for O(1) access
        var sessionsByGroup = allSessions
            .GroupBy(s => s.GroupId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var enrollmentsByGroup = allEnrollments
            .GroupBy(e => e.GroupId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var paymentsByEnrollment = allPayments
            .GroupBy(p => p.EnrollmentId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var groupPeriodsByGroup = allGroupPeriods
            .GroupBy(gp => gp.GroupId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new List<PaymentDebtResponse>();
        var handledDebtKeys = new HashSet<(Guid EnrollmentId, Guid PeriodLabelId)>();

        // One rule, and one a member of staff can repeat: a payment is late when its due
        // date has passed with money still owed. The due date is the payment's own
        // DueDate; when that is missing, it is the later of the enrollment date and the
        // first session date of the period.
        //
        // This replaced a four-step chain (first attended session, then first scheduled
        // session, then the group period's creation date, then the enrollment date) that
        // nobody could explain and that moved the reference date whenever attendance was
        // edited.
        DateTime ResolveReferenceDate(Enrollment enrollment, List<Session>? periodSessions)
        {
            var enrollmentDate = enrollment.EnrollDate;

            if (periodSessions is null || periodSessions.Count == 0)
                return enrollmentDate;

            var firstSession = periodSessions.Min(s => s.ScheduledDate);
            return firstSession > enrollmentDate ? firstSession : enrollmentDate;
        }

        foreach (var group in groups)
        {
            if (!enrollmentsByGroup.TryGetValue(group.Id, out var enrollments) || !enrollments.Any())
                continue;

            var hasSessions = sessionsByGroup.TryGetValue(group.Id, out var sessions) && sessions.Any();
            groupPeriodsByGroup.TryGetValue(group.Id, out var groupPeriods);

            var periodIdsFromSessions = hasSessions
                ? sessions!.Select(s => s.PeriodLabelId).Distinct()
                : Enumerable.Empty<Guid>();

            var periodIdsFromGroupPeriods = groupPeriods?.Select(gp => gp.PeriodLabelId).Distinct()
                ?? Enumerable.Empty<Guid>();

            var periodIdsFromPayments = enrollments
                .SelectMany(e => paymentsByEnrollment.TryGetValue(e.Id, out var pmts) ? pmts : Enumerable.Empty<Payment>())
                .Select(p => p.PeriodLabelId)
                .Distinct();

            var allPeriodIdsForGroup = periodIdsFromSessions
                .Union(periodIdsFromGroupPeriods)
                .Union(periodIdsFromPayments)
                .Distinct()
                .ToList();

            foreach (var periodLabelId in allPeriodIdsForGroup)
            {
                var periodSessions = hasSessions
                    ? sessions!.Where(s => s.PeriodLabelId == periodLabelId).ToList()
                    : null;

                var groupPeriod = groupPeriods?.FirstOrDefault(gp => gp.PeriodLabelId == periodLabelId);

                allPeriodLabels.TryGetValue(periodLabelId, out var periodLabel);

                foreach (var enrollment in enrollments)
                {
                    var statusName = enrollment.EnrollStatus?.Name ?? "";
                    if (_excludedFromExpected.Contains(statusName)) continue;

                    // ── Drive balance from actual payments, not EffectiveFee ──────────
                    // Find the underpaid payment for this enrollment+period.
                    // This guarantees PeriodLabelId is always real and never Guid.Empty.
                    var enrollmentPeriodPayments = paymentsByEnrollment.TryGetValue(enrollment.Id, out var pmts)
                        ? pmts.Where(p => p.PeriodLabelId == periodLabelId).ToList()
                        : new List<Payment>();

                    // No payment at all for this enrollment+period. The month still
                    // exists because the group teaches it: its first session starts the
                    // debt for everyone who was already enrolled then. Nothing is written
                    // to Payments - this row is computed on read, so a student who has
                    // paid nothing never gets a phantom payment row.
                    if (!enrollmentPeriodPayments.Any())
                    {
                        if (periodSessions is null || periodSessions.Count == 0) continue;
                        if (enrollment.IsPartial) continue;
                        if (enrollment.EffectiveFee <= 0) continue;

                        // Every student enrolled in the month carries it, including one
                        // who joined after its first session: the month belongs to the
                        // group, not to the student, so a late joiner with nothing paid
                        // shows as overdue straight away.
                        var monthStart = periodSessions.Min(s => s.ScheduledDate);
                        if (from.HasValue && monthStart < from.Value) continue;
                        if (to.HasValue && monthStart > to.Value) continue;

                        // Same rule as every other row, from the shared helper: the later
                        // of the month's first session and his enrolment, plus grace.
                        var monthDueDate = PeriodDueDate.LateAfter(
                            null, monthStart, enrollment.EnrollDate, overdueDays)!.Value;
                        var monthDays = (int)Math.Floor((DateTime.UtcNow - monthStart).TotalDays);

                        handledDebtKeys.Add((enrollment.Id, periodLabelId));

                        result.Add(new PaymentDebtResponse(
                            enrollment.Id,
                            enrollment.StudentId,
                            enrollment.Student?.Person is null ? "" :
                                $"{enrollment.Student.Person.FirstName} {enrollment.Student.Person.LastName}",
                            group.Id,
                            group.Name,
                            group.PaymentStrategy ?? "MONTHLY",
                            group.LanguageLevel?.Language?.Name ?? "",
                            group.LanguageLevel?.Level?.Code ?? "",
                            periodLabelId,
                            periodLabel?.Name ?? "",
                            enrollment.EffectiveFee,
                            0m,
                            enrollment.EffectiveFee,
                            monthStart,
                            monthDays,
                            monthDueDate < DateTime.UtcNow,
                            monthDueDate));
                        continue;
                    }

                    var totalDue = enrollmentPeriodPayments.Sum(p => p.AmountDue);
                    var totalPaid = enrollmentPeriodPayments.Sum(p => p.AmountPaid);
                    var balance = totalDue - totalPaid;

                    // Fully paid → no debt
                    if (balance <= 0) continue;

                    // ── referenceDate: all branches now always resolve to a valid date ─
                    var referenceDate = ResolveReferenceDate(enrollment, periodSessions);

                    if (from.HasValue && referenceDate < from.Value) continue;
                    if (to.HasValue && referenceDate > to.Value) continue;

                    var daysSince = (int)Math.Floor((DateTime.UtcNow - referenceDate).TotalDays);

                    // One definition of overdue, and it starts from the invoice: late once
                    // the due date plus the configured grace days has passed with money
                    // still outstanding. A payment with no due date of its own falls back
                    // to the period's first session (or his enrolment, if later).
                    var earliestDue = enrollmentPeriodPayments.Min(p => p.DueDate);
                    var hasInvoiceDue = earliestDue != default(DateTime);

                    // What the row reports as its due date stays as it always was: the
                    // invoice's date, or the period reference date when it has none.
                    var effectiveDue = hasInvoiceDue ? earliestDue : referenceDate;

                    var overdueFrom = PeriodDueDate.LateAfter(
                        hasInvoiceDue ? earliestDue : null,
                        periodSessions is null || periodSessions.Count == 0
                            ? null
                            : periodSessions.Min(s => s.ScheduledDate),
                        enrollment.EnrollDate,
                        overdueDays) ?? referenceDate.AddDays(overdueDays);
                    var isOverdue = overdueFrom < DateTime.UtcNow;

                    handledDebtKeys.Add((enrollment.Id, periodLabelId));

                    result.Add(new PaymentDebtResponse(
                        enrollment.Id,
                        enrollment.StudentId,
                        enrollment.Student?.Person is null ? "" :
                            $"{enrollment.Student.Person.FirstName} {enrollment.Student.Person.LastName}",
                        group.Id,
                        group.Name,
                        group.PaymentStrategy ?? "MONTHLY",
                        group.LanguageLevel?.Language?.Name ?? "",
                        group.LanguageLevel?.Level?.Code ?? "",
                        periodLabelId,
                        periodLabel?.Name ?? "",
                        totalDue,
                        totalPaid,
                        balance,
                        referenceDate,
                        daysSince,
                        isOverdue,
                        effectiveDue));
                }
            }

            // ── Fallback: enrollments with NO payment in ANY period ───────────────
            // These are genuinely unassigned — no payment exists to derive a period from.
            // ── Fallback: enrollments with NO payment in ANY period ───────────────
            // These are genuinely unassigned — no payment exists to derive a period from.
            foreach (var enrollment in enrollments)
            {
                if (handledDebtKeys.Any(k => k.EnrollmentId == enrollment.Id)) continue;

                var statusName = enrollment.EnrollStatus?.Name ?? "";
                if (_excludedFromExpected.Contains(statusName)) continue;
                if (enrollment.IsPartial) continue;

                // PENDING is a debtor too: once the enrollment exists the student owes,
                // and stays owing until the first payment. It used to be skipped here,
                // which hid exactly the students who had paid nothing at all.

                // ── Skip scholarship enrollments (EffectiveFee = 0) — nothing owed ────
                if (enrollment.EffectiveFee <= 0) continue;

                // Only reach here if truly no payment exists at all
                var hasPaidAnything = paymentsByEnrollment.ContainsKey(enrollment.Id);
                if (hasPaidAnything) continue; // has payments but all fully paid → no debt

                var referenceDate = enrollment.EnrollDate;
                if (from.HasValue && referenceDate < from.Value) continue;
                if (to.HasValue && referenceDate > to.Value) continue;

                var daysSince = (int)Math.Floor((DateTime.UtcNow - referenceDate).TotalDays);

                result.Add(new PaymentDebtResponse(
                    enrollment.Id,
                    enrollment.StudentId,
                    enrollment.Student?.Person is null ? "" :
                        $"{enrollment.Student.Person.FirstName} {enrollment.Student.Person.LastName}",
                    group.Id,
                    group.Name,
                    group.PaymentStrategy ?? "MONTHLY",
                    group.LanguageLevel?.Language?.Name ?? "",
                    group.LanguageLevel?.Level?.Code ?? "",
                    Guid.Empty,
                    "No period assigned",
                    enrollment.EffectiveFee,
                    0,
                    enrollment.EffectiveFee,
                    referenceDate,
                    daysSince,
                    // No payment row means no invoice, so no due date to be late against.
                    false,
                    null));
            }
        }

        return result;
    }

    public async Task<ApiResponse<PaymentResponse>> SettleBalanceAsync(SettleOutstandingBalanceRequest req)
    {
        if (req.AdditionalAmount <= 0)
            return ApiResponse<PaymentResponse>.Fail("Additional amount must be greater than zero.");

        var enrollment = await _uow.Enrollments.GetWithDetailsAsync(req.EnrollmentId);
        if (enrollment is null)
            return ApiResponse<PaymentResponse>.Fail("Enrollment not found.");

        var statusName = enrollment.EnrollStatus?.Name ?? "";
        if (_excludedFromExpected.Contains(statusName))
            return ApiResponse<PaymentResponse>.Fail(
                $"Cannot settle a balance — enrollment status is '{statusName}'.");

        var periodPayments = enrollment.Payments
            .Where(p => p.PeriodLabelId == req.PeriodLabelId)
            .OrderByDescending(p => p.PaymentDate)
            .ToList();

        var payment = periodPayments.FirstOrDefault(p => p.AmountPaid < p.AmountDue)
                      ?? periodPayments.FirstOrDefault();

        if (payment is null)
            return ApiResponse<PaymentResponse>.Fail(
                "No payment found for this enrollment in the selected period.");

        if (payment.IsCommissionDistributionBlocked)
            return ApiResponse<PaymentResponse>.Fail(
                "Commission distribution is blocked for this payment (likely an early exit/refund already processed). Cannot settle balance.");

        var newAmountPaid = payment.AmountPaid + req.AdditionalAmount;
        if (newAmountPaid > payment.AmountDue)
            return ApiResponse<PaymentResponse>.Fail(
                $"Settling {req.AdditionalAmount:0.##} would bring the paid amount to {newAmountPaid:0.##}, " +
                $"which exceeds the amount due ({payment.AmountDue:0.##}).");

        var group = await _uow.Groups.GetWithDetailsAsync(enrollment.GroupId);
        if (group is null)
            return ApiResponse<PaymentResponse>.Fail("Group not found.");

        var groupPeriod = await _uow.GroupPeriods.GetAsync(enrollment.GroupId, payment.PeriodLabelId);
        // Frozen at payment time: settling later must not re-split the money over a
        // different number of sessions just because the group period was edited.
        var expectedCount = CommissionMath.ResolveExpectedSessions(
            payment.ExpectedSessionsCountAtPayment,
            groupPeriod?.ExpectedSessionsCount ?? group.SessionsPerMonth);

        var periodLabel = await _uow.Repository<PeriodLabel>().GetByIdAsync(payment.PeriodLabelId);

        // ── All financial writes happen inside a single transaction ───────────────
        await _uow.BeginTransactionAsync();
        try
        {
            // ── Retroactively correct the rate on sessions already distributed ────
            // We never insert new ledger rows here (PaymentId+SessionId is unique).
            // Instead we bump each existing row up to what it should have been paid
            // at the corrected AmountPaid. Any session not yet processed will simply
            // read the new (higher) AmountPaid when SessionService distributes it —
            // no special handling needed there.
            if (expectedCount > 0)
            {
                var existingLedgers = (await _uow.CommissionLedgers
                        .FindAsync(l => l.PaymentId == payment.Id && !l.IsAdjustment))
                    .OrderBy(l => l.CreatedAt)
                    .ToList();

                if (existingLedgers.Count > 0)
                {
                    var flatTarget = Math.Round(newAmountPaid / expectedCount, 2);

                    // If this payment's distribution is already fully closed
                    // (CommissionDistributionCompleted), no future session will run to
                    // absorb the rounding remainder — so the last existing row must.
                    // Otherwise, leave remainder absorption to whichever session
                    // actually turns out to be the period's final one, same as today.
                    var isClosed = payment.CommissionDistributionCompleted;

                    decimal runningTotal = 0m;
                    for (int i = 0; i < existingLedgers.Count; i++)
                    {
                        var row = existingLedgers[i];
                        var isLastExistingRow = i == existingLedgers.Count - 1;

                        var targetGross = (isClosed && isLastExistingRow)
                            ? newAmountPaid - runningTotal
                            : flatTarget;

                        runningTotal += targetGross;

                        row.GrossPayment = targetGross;
                        row.CommissionAmount = Math.Round(targetGross * row.CommissionPct / 100, 2);
                        row.CentreAmount = targetGross - row.CommissionAmount;
                        _uow.CommissionLedgers.Update(row);
                    }
                }
                // No sessions processed yet for this payment → nothing to correct;
                // the corrected AmountPaid is simply picked up going forward.
            }

            // ── Update the payment itself ──────────────────────────────────────────
            payment.AmountPaid = newAmountPaid;
            if (!string.IsNullOrWhiteSpace(req.Notes))
            {
                payment.Notes = string.IsNullOrWhiteSpace(payment.Notes)
                    ? req.Notes
                    : $"{payment.Notes} | Balance settled (+{req.AdditionalAmount:0.##}): {req.Notes}";
            }
            _uow.Payments.Update(payment);

            // ── Receipt for the balance that just came in ─────────────────────────
            // Dated today, not at the original PaymentDate. That is the whole point:
            // the old code bumped AmountPaid on the original row and left its date
            // alone, so money collected in March was filed under February and appeared
            // in no closing at all once February was confirmed.
            await ReceiptWriter.RecordAsync(
                _uow, payment, req.AdditionalAmount, DateTime.UtcNow,
                ReceiptKinds.Settle, payment.RecordedBy,
                notes: req.Notes);

            await _uow.SaveChangesAsync();
            await _uow.CommitTransactionAsync();
        }
        catch
        {
            await _uow.RollbackTransactionAsync();
            throw;
        }

        var pm = await _uow.Repository<PaymentMethod>().GetByIdAsync(payment.PaymentMethodId);
        var student = await _uow.Students.GetWithDetailsAsync(enrollment.StudentId);

        return ApiResponse<PaymentResponse>.Ok(new PaymentResponse(
            payment.Id, payment.EnrollmentId, enrollment.StudentId,
            student?.Person is null ? "" : $"{student.Person.FirstName} {student.Person.LastName}",
            enrollment.Group?.Name ?? "",
            enrollment.Group?.PaymentStrategy ?? "MONTHLY",
            pm?.Name ?? "",
            payment.AmountDue,
            payment.AmountPaid,
            payment.PaymentDate,
            payment.DueDate,
            payment.PeriodLabelId,
            periodLabel?.Name ?? "",
            payment.Notes,
            payment.CreatedAt,
            payment.ModifiedAt,
            enrollment.Group?.LanguageLevel?.Language?.Name ?? "",
            enrollment.Group?.LanguageLevel?.Level?.Code ?? ""));
    }
    private static PaymentResponse MapToResponse(Payment p) => new(
    p.Id,
    p.EnrollmentId,
    p.Enrollment?.StudentId ?? Guid.Empty,
    p.Enrollment?.Student?.Person is null ? "" :
        $"{p.Enrollment.Student.Person.FirstName} {p.Enrollment.Student.Person.LastName}",
    p.Enrollment?.Group?.Name ?? "",
    p.Enrollment?.Group?.PaymentStrategy ?? "MONTHLY",
    p.PaymentMethod?.Name ?? "",
    p.AmountDue,
    p.AmountPaid,
    p.PaymentDate,
    p.DueDate,
    p.PeriodLabelId,
    p.PeriodLabel?.Name ?? "",
    p.Notes,
    p.CreatedAt,
    p.ModifiedAt,
    p.Enrollment?.Group?.LanguageLevel?.Language?.Name ?? "",  // ← ADD
    p.Enrollment?.Group?.LanguageLevel?.Level?.Code ?? "");    // ← ADD
}