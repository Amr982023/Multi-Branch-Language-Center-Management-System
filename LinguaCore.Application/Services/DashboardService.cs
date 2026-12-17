using LinguaCore.Application.DTOs.Response;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Application.Services;

public class DashboardService : IDashboardService
{
    private readonly IUnitOfWork _uow;
    private readonly IPaymentService _paymentService;

    public DashboardService(IUnitOfWork uow, IPaymentService paymentService)
    {
        _uow = uow;
        _paymentService = paymentService;
    }

    // FIX: Npgsql requires DateTimeKind.Utc for any value bound to a
    // "timestamp with time zone" column/parameter. Every DateTime built with
    // `new DateTime(...)` (or arriving from model binding / another layer)
    // defaults to Kind=Unspecified, which throws:
    //   "Cannot write DateTime with Kind=Unspecified to PostgreSQL type
    //    'timestamp with time zone', only UTC is supported."
    // This helper normalizes any such value right before it's used in a query.
    private static DateTime AsUtc(DateTime d) =>
        d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    public async Task<ApiResponse<FinancialSummaryResponse>> GetFinancialSummaryAsync(
        Guid? branchId, DateTime from, DateTime to)
    {
        // FIX: `from`/`to` arrive as method parameters (ultimately from the
        // controller/model binder), which can carry Kind=Unspecified. Normalize
        // once at the top so every downstream query in this method is safe.
        from = AsUtc(from);
        to = AsUtc(to);

        var payments = await _uow.Payments.GetByPeriodAsync(from, to);
        if (branchId.HasValue)
            payments = payments.Where(p => p.Enrollment.Group.BranchId == branchId.Value);

        var paymentsList = payments.ToList();

        var total = paymentsList.Sum(p => p.AmountPaid);
        var expected = paymentsList.Sum(p => p.AmountDue);

        // FIX: was reading p.CommissionLedgers off each payment, which relies on
        // eager-loading that GetByPeriodAsync does not provide (nav prop is
        // effectively always empty). Query CommissionLedgers directly instead,
        // same pattern already used in GetPaymentSummaryRichAsync.
        var totalComm = (await _uow.CommissionLedgers.FindAsync(l =>
                !l.IsAdjustment &&
                l.CreatedAt >= from && l.CreatedAt <= to &&
                (!branchId.HasValue || l.Group.BranchId == branchId.Value)))
            .Sum(l => l.CommissionAmount);

        // FIX: was missing branch filtering entirely — refunds from every
        // branch were being summed regardless of the requested branchId.
        var refunds = await _uow.Repository<RefundRecord>().Query()
            .Include(r => r.Payment).ThenInclude(p => p.Enrollment).ThenInclude(e => e.Group)
            .Where(r => r.RefundDate >= from && r.RefundDate <= to &&
                        (!branchId.HasValue || r.Payment.Enrollment.Group.BranchId == branchId.Value))
            .ToListAsync();
        var totalRefunds = refunds.Sum(r => r.RefundAmount);

        // FIX: was using Enrollments.GetOverdueAsync() — a third, inconsistent
        // definition of "overdue" that doesn't match the reference-date/threshold
        // logic in GetDebtsByBranchAsync (the one the Payments page actually uses).
        // Delegate to the same source of truth instead.
        var debtsResult = await _paymentService.GetDebtsByBranchAsync(branchId, from, to);
        var debts = debtsResult.Data ?? Enumerable.Empty<PaymentDebtResponse>();
        var overdueCount = debts.Count(d => d.IsOverdue);

        var byMethod = paymentsList
            .GroupBy(p => p.PaymentMethod?.Name ?? "Unknown")
            .ToDictionary(g => g.Key, g => g.Sum(p => p.AmountPaid));

        return ApiResponse<FinancialSummaryResponse>.Ok(new FinancialSummaryResponse(
            total, expected, totalComm, total - totalComm,
            totalRefunds, 0, overdueCount, byMethod));
    }

    public async Task<ApiResponse<StudentSummaryResponse>> GetStudentSummaryAsync(Guid? branchId, DateTime? fromDate, DateTime? toDate)
    {
        var (from, to, _) = ResolveRange(fromDate, toDate);

        var all = branchId.HasValue
            ? await _uow.Students.GetByBranchAsync(branchId.Value)
            : await _uow.Students.GetAllAsync();

        var totalActive = all.Count(s => s.IsActive);
        var totalInactive = all.Count(s => !s.IsActive);

        var newThisMonth = all.Count(s =>
            s.CreatedAt.Month == DateTime.UtcNow.Month &&
            s.CreatedAt.Year == DateTime.UtcNow.Year);

        var scholarship = all.Count(s => s.Enrollments.Any(e => e.Scholarship));
        var discount = all.Count(s => s.Enrollments.Any(e => e.DiscountPct > 0));

        var gracePeriod = await _uow.Enrollments.GetOverdueAsync();

        var wl = branchId.HasValue
            ? await _uow.WaitingLists.GetByBranchAsync(branchId.Value)
            : await _uow.WaitingLists.GetAllAsync();
        var waitingCount = wl.Count(w => w.Status == "WAITING");

        // Early exit rate: enrollments that exited/were refunded within the
        // selected period, divided by all enrollments that existed by period end.
        var enrollments = (await _uow.Enrollments.FindAsync(e =>
                !branchId.HasValue || e.Group.BranchId == branchId.Value))
            .ToList();

        var totalEnrollments = enrollments.Count(e => e.CreatedAt <= to);
        var exitedInPeriod = enrollments.Count(e =>
            (e.EnrollStatus.Name == "EXITED_REFUNDED") &&
            e.ModifiedAt >= from && e.ModifiedAt <= to);

        var earlyExitRate = totalEnrollments > 0
            ? (double)exitedInPeriod / totalEnrollments
            : 0;

        return ApiResponse<StudentSummaryResponse>.Ok(new StudentSummaryResponse(
            totalActive, totalInactive, newThisMonth,
            gracePeriod.Count(), scholarship, discount,
            waitingCount, earlyExitRate));
    }

    public async Task<ApiResponse<GroupSummaryResponse>> GetGroupSummaryAsync(Guid? branchId)
    {
        var groups = branchId.HasValue
            ? await _uow.Groups.GetByBranchAsync(branchId.Value)
            : await _uow.Groups.GetAllAsync();

        return ApiResponse<GroupSummaryResponse>.Ok(new GroupSummaryResponse(
            groups.Count(g => g.GroupStatus?.Name == "ACTIVE"),
            groups.Count(g => g.GroupStatus?.Name == "COMPLETED"),
            groups.Count(g => g.GroupStatus?.Name == "SUSPENDED"),
            groups.Count(g => g.DeliveryMode?.Name == "ONLINE"),
            groups.Count(g => g.DeliveryMode?.Name == "OFFLINE")));
    }

    // Optional date range. No from/to => all time (no date restriction).
    // from/to arrive as UTC (the frontend sends ISO strings ending in "Z"); AsUtc
    // makes sure a Kind=Unspecified value can never reach Npgsql.
    private static (DateTime From, DateTime To, string Label) ResolveRange(DateTime? fromDate, DateTime? toDate)
    {
        var f = fromDate.HasValue ? AsUtc(fromDate.Value) : AsUtc(new DateTime(2000, 1, 1));
        var t = toDate.HasValue ? AsUtc(toDate.Value) : DateTime.UtcNow;

        // A bare date (midnight) as "to" means the whole of that day.
        if (toDate.HasValue && toDate.Value.TimeOfDay == TimeSpan.Zero)
            t = t.AddDays(1).AddTicks(-1);

        var label = !fromDate.HasValue && !toDate.HasValue
            ? "All time"
            : $"{(fromDate.HasValue ? f.ToString("dd MMM yyyy") : "Beginning")} - {(toDate.HasValue ? t.ToString("dd MMM yyyy") : "Today")}";

        return (f, t, label);
    }

    private static (List<T> Items, int Total, int Page, int PageSize) Paginate<T>(
        IEnumerable<T> source, int page, int pageSize)
    {
        pageSize = Math.Clamp(pageSize, 1, 100);
        page = Math.Max(page, 1);
        var list = source as IList<T> ?? source.ToList();
        return (list.Skip((page - 1) * pageSize).Take(pageSize).ToList(), list.Count, page, pageSize);
    }

    public async Task<ApiResponse<GroupSummaryRichResponse>> GetGroupSummaryRichAsync(Guid? branchId)
    {
        var groups = branchId.HasValue
            ? await _uow.Groups.GetByBranchAsync(branchId.Value)
            : await _uow.Groups.GetAllAsync();

        var groupList = groups.ToList();

        var byInstructor = groupList
            .GroupBy(g => g.Instructor?.Person is null
                ? "Unassigned"
                : $"{g.Instructor.Person.FirstName} {g.Instructor.Person.LastName}".Trim())
            .Select(gr => new NameCount(gr.Key, gr.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        var byLevel = groupList
            .GroupBy(g => g.LanguageLevel is null
                ? "Unspecified"
                : $"{g.LanguageLevel.Language?.Name ?? ""} {g.LanguageLevel.Level?.Code ?? ""}".Trim())
            .Select(gr => new NameCount(gr.Key, gr.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        var byType = groupList
            .GroupBy(g => g.GroupType?.Name ?? "Unspecified")
            .Select(gr => new NameCount(gr.Key, gr.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        var byCategory = groupList
            .GroupBy(g => g.GroupCategory?.Name ?? "Unspecified")
            .Select(gr => new NameCount(gr.Key, gr.Count()))
            .OrderByDescending(x => x.Count)
            .ToList();

        return ApiResponse<GroupSummaryRichResponse>.Ok(new GroupSummaryRichResponse(
            groupList.Count(g => g.GroupStatus?.Name == "ACTIVE"),
            groupList.Count(g => g.GroupStatus?.Name == "COMPLETED"),
            groupList.Count(g => g.GroupStatus?.Name == "SUSPENDED"),
            groupList.Count(g => g.DeliveryMode?.Name == "ONLINE"),
            groupList.Count(g => g.DeliveryMode?.Name == "OFFLINE"),
            byInstructor, byLevel, byType, byCategory,
            "All time"));
    }

    public async Task<ApiResponse<PaymentSummaryRichResponse>> GetPaymentSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page = 1, int pageSize = 10)
    {
        var (from, to, label) = ResolveRange(fromDate, toDate);

        // Helper to scope payments by branch/instructor
        List<Payment> ScopePayments(List<Payment> list)
        {
            if (branchId.HasValue)
                list = list.Where(p => p.Enrollment.Group.BranchId == branchId.Value).ToList();
            if (instructorId.HasValue)
                list = list.Where(p => p.Enrollment.Group.InstructorId == instructorId.Value).ToList();
            return list;
        }

        // ????????????????????????????????????????????????????????????????????????????????????
        // OPTIMIZATION: Run queries sequentially but efficiently
        // - Avoid Parallel.WhenAll (causes DbContext threading violations)
        // - Use batch queries to fetch multiple ranges in 1 DB query instead of looping
        // - Pre-fetch related data to avoid N+1 patterns
        // ????????????????????????????????????????????????????????????????????????????????????

        // 1. Main payment query for selected period
        var payments = ScopePayments((await _uow.Payments.GetByPeriodAsync(from, to)).ToList());
        var totalCollected = payments.Sum(p => p.AmountPaid);
        var totalExpected = payments.Sum(p => p.AmountDue);

        // 2. Commission ledgers for the period
        var allLedgers = (await _uow.CommissionLedgers.FindAsync(
            l => !l.IsAdjustment && l.CreatedAt >= from && l.CreatedAt <= to))
            .ToList();
        if (branchId.HasValue)
        {
            var branchGroupIds = (await _uow.Repository<Group>().Query()
                    .Where(g => g.BranchId == branchId.Value)
                    .Select(g => g.Id)
                    .ToListAsync())
                .ToHashSet();
            allLedgers = allLedgers.Where(l => branchGroupIds.Contains(l.GroupId)).ToList();
        }
        if (instructorId.HasValue)
            allLedgers = allLedgers.Where(l => l.InstructorId == instructorId.Value).ToList();

        var totalCommissions = allLedgers.Sum(l => l.CommissionAmount);
        var netRevenue = totalCollected - totalCommissions;

        // 3. Refunds query
        var refunds = await _uow.Repository<RefundRecord>().Query()
            .Include(r => r.Payment).ThenInclude(p => p.Enrollment).ThenInclude(e => e.Group)
            .Where(r => r.RefundDate >= from && r.RefundDate <= to &&
                        (!branchId.HasValue || r.Payment.Enrollment.Group.BranchId == branchId.Value) &&
                        (!instructorId.HasValue || r.Payment.Enrollment.Group.InstructorId == instructorId.Value))
            .ToListAsync();
        var totalRefunds = refunds.Sum(r => r.RefundAmount);

        // 4. Center deductions query
        var periodDeductions = (await _uow.Repository<CenterDeduction>().FindAsync(
                d => d.DeductionDate >= from && d.DeductionDate <= to &&
                     (!branchId.HasValue || d.BranchId == branchId.Value)))
            .Sum(d => d.Amount);

        var cashInDrawerAfterPeriod = totalCollected - periodDeductions - totalRefunds - totalCommissions;

        // 5. Debts/overdue query
        var debtsResult = await _paymentService.GetDebtsByBranchAsync(branchId, from, to);
        var debts = (debtsResult.Data ?? Enumerable.Empty<PaymentDebtResponse>()).ToList();
        if (instructorId.HasValue)
        {
            var instructorGroupIds = (await _uow.Repository<Group>().Query()
                    .Where(g => g.InstructorId == instructorId.Value)
                    .Select(g => g.Id)
                    .ToListAsync())
                .ToHashSet();
            debts = debts.Where(d => instructorGroupIds.Contains(d.GroupId)).ToList();
        }
        var overdueCount = debts.Count(d => d.IsOverdue);

        // ????????????????????????????????????????????????????????????????????????????????????
        // OPTIMIZATION: Batch queries for year and monthly trend data (instead of looping 9+ times)
        // ????????????????????????????????????????????????????????????????????????????????????

        var byMethod = payments
            .GroupBy(p => p.PaymentMethod?.Name ?? "Unknown")
            .ToDictionary(g => g.Key, g => g.Sum(p => p.AmountPaid));

        // Collected per group for the selected period (same grouping as before). Computed from the
        // payments already in memory, so it costs no extra query. The full list is returned and the
        // dashboard pages it on the client (its query key no longer includes the page).
        var byGroup = payments
            .GroupBy(p => p.Enrollment?.Group?.Name ?? "Unknown group")
            .Select(g => new NameAmount(g.Key, g.Sum(p => p.AmountPaid)))
            .OrderByDescending(x => x.Amount)
            .ToList();

        var byClosingType = allLedgers
            .GroupBy(l => string.IsNullOrWhiteSpace(l.PeriodLabel) ? "Uncategorized" : l.PeriodLabel)
            .Select(g => new NameAmount(g.Key, g.Sum(l => l.GrossPayment)))
            .OrderByDescending(x => x.Amount)
            .ToList();

        // Build all year/month date ranges upfront
        var yearRanges = new List<(DateTime from, DateTime to, string key)>();
        for (var y = DateTime.UtcNow.Year - 2; y <= DateTime.UtcNow.Year; y++)
        {
            var yFrom = AsUtc(new DateTime(y, 1, 1));
            var yTo = AsUtc(y == DateTime.UtcNow.Year
                ? DateTime.UtcNow
                : new DateTime(y, 12, 31, 23, 59, 59));
            yearRanges.Add((yFrom, yTo, $"year_{y}"));
        }

        var monthlyRanges = new List<(DateTime from, DateTime to, string key)>();
        for (var i = 5; i >= 0; i--)
        {
            var monthStart = AsUtc(new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-i));
            var monthEnd = AsUtc(monthStart.AddMonths(1).AddTicks(-1));
            monthlyRanges.Add((monthStart, monthEnd, $"month_{i}"));
        }

        // KEY OPTIMIZATION: Batch fetch all year and month payments in 1 query instead of 9 separate queries
        var yearMonthPayments = await _uow.Payments.GetPaymentsByMultipleRangeAsync(
            yearRanges.Concat(monthlyRanges).ToList(), branchId, instructorId);

        // YTD data. This is exactly the "year_<current>" range (Jan 1 -> now, same
        // branch/instructor scope) that the batch query above already fetched, so reuse
        // it instead of running a second, identical full payments query.
        var ytdPayments = yearMonthPayments.TryGetValue($"year_{DateTime.UtcNow.Year}", out var currentYearPayments)
            ? currentYearPayments
            : new List<Payment>();
        var byMonthYTD = ytdPayments
            .GroupBy(p => p.PaymentDate.Month)
            .OrderBy(g => g.Key)
            .Select(g => new MonthAmount(
                new DateTime(DateTime.UtcNow.Year, g.Key, 1).ToString("MMM"),
                g.Sum(p => p.AmountPaid)))
            .ToList();

        // Build year data
        var byYear = new List<YearAmount>();
        for (var y = DateTime.UtcNow.Year - 2; y <= DateTime.UtcNow.Year; y++)
        {
            var key = $"year_{y}";
            if (yearMonthPayments.TryGetValue(key, out var yearPayments) && yearPayments.Count > 0)
                byYear.Add(new YearAmount(y, yearPayments.Sum(p => p.AmountPaid)));
        }

        // KEY OPTIMIZATION: Fetch all 6-month refunds once instead of looping with individual queries
        var sixMonthsAgo = AsUtc(new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-5));
        var allRefundsForTrend = await _uow.Repository<RefundRecord>().Query()
            .Include(r => r.Payment).ThenInclude(p => p.Enrollment).ThenInclude(e => e.Group)
            .Where(r => r.RefundDate >= sixMonthsAgo && r.RefundDate <= DateTime.UtcNow &&
                        (!branchId.HasValue || r.Payment.Enrollment.Group.BranchId == branchId.Value) &&
                        (!instructorId.HasValue || r.Payment.Enrollment.Group.InstructorId == instructorId.Value))
            .ToListAsync();

        var monthlyTrend = new List<MonthlyTrendPoint>();
        for (var i = 5; i >= 0; i--)
        {
            var key = $"month_{i}";
            if (yearMonthPayments.TryGetValue(key, out var monthPayments))
            {
                var monthStart = AsUtc(new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1).AddMonths(-i));
                var monthEnd = monthStart.AddMonths(1).AddTicks(-1);

                // Filter refunds in memory for this month (no DB query needed)
                var monthRefunds = allRefundsForTrend
                    .Where(r => r.RefundDate >= monthStart && r.RefundDate <= monthEnd)
                    .Sum(r => r.RefundAmount);

                var monthCollected = monthPayments.Sum(p => p.AmountPaid);
                var monthOutstanding = Math.Max(0, monthPayments.Sum(p => p.AmountDue) - monthCollected);
                var monthOverdueCount = monthPayments.Count(p => p.AmountPaid < p.AmountDue && p.DueDate < DateTime.UtcNow);

                monthlyTrend.Add(new MonthlyTrendPoint(
                    monthStart.ToString("MMM"), monthCollected, monthOutstanding, monthRefunds, monthOverdueCount));
            }
        }

        // Every KPI is computed over the full filtered range.
        return ApiResponse<PaymentSummaryRichResponse>.Ok(new PaymentSummaryRichResponse(
            netRevenue, totalCollected, totalExpected, totalRefunds, totalCommissions,
            periodDeductions, cashInDrawerAfterPeriod, overdueCount,
            byMethod, byGroup, byClosingType, byMonthYTD, byYear, monthlyTrend, label, byGroup.Count));
    }

    public async Task<ApiResponse<InstructorSummaryRichResponse>> GetInstructorSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page, int pageSize)
    {
        var (from, to, label) = ResolveRange(fromDate, toDate);

        var ledgersInRange = (await _uow.CommissionLedgers.FindAsync(
                l => !l.IsAdjustment && l.CreatedAt >= from && l.CreatedAt <= to))
            .ToList();

        var sessionsInRange = (await _uow.Repository<Session>().FindAsync(
                s => s.ScheduledDate >= from && s.ScheduledDate <= to && s.Status != "CANCELLED"))
            .ToList();

        if (branchId.HasValue)
        {
            // IDs only: Groups.GetByBranchAsync loaded 11 joined tables plus every
            // enrollment of every group just to read g.Id.
            var branchGroupIds = (await _uow.Repository<Group>().Query()
                    .Where(g => g.BranchId == branchId.Value)
                    .Select(g => g.Id)
                    .ToListAsync())
                .ToHashSet();
            ledgersInRange = ledgersInRange.Where(l => branchGroupIds.Contains(l.GroupId)).ToList();
            sessionsInRange = sessionsInRange.Where(s => branchGroupIds.Contains(s.GroupId)).ToList();
        }

        var instructorIds = sessionsInRange.Select(s => s.InstructorId)
            .Union(ledgersInRange.Select(l => l.InstructorId))
            .Distinct()
            .ToList();

        // Optional single-instructor scope (commissions, sessions, closings).
        if (instructorId.HasValue)
        {
            ledgersInRange = ledgersInRange.Where(l => l.InstructorId == instructorId.Value).ToList();
            instructorIds = instructorIds.Where(id => id == instructorId.Value).ToList();
        }

        var nameById = new Dictionary<Guid, string>();

        // Fills nameById for any ids not resolved yet with ONE projection query
        // (previously one Instructors.GetWithDetailsAsync graph load per instructor).
        async Task ResolveInstructorNamesAsync(IEnumerable<Guid> ids)
        {
            var missing = ids.Where(id => !nameById.ContainsKey(id)).Distinct().ToList();
            if (missing.Count == 0) return;

            var found = (await _uow.Repository<Instructor>().Query()
                    .Where(i => missing.Contains(i.Id))
                    .Select(i => new { i.Id, i.Person.FirstName, i.Person.LastName })
                    .ToListAsync())
                .ToDictionary(x => x.Id);

            foreach (var id in missing)
                nameById[id] = found.TryGetValue(id, out var p)
                    ? $"{p.FirstName} {p.LastName}".Trim()
                    : "Unknown instructor";
        }

        await ResolveInstructorNamesAsync(instructorIds);

        var sessionCounts = sessionsInRange
            .GroupBy(s => s.InstructorId)
            .ToDictionary(g => g.Key, g => g.Count());

        var commissionByInstructor = ledgersInRange
            .GroupBy(l => l.InstructorId)
            .ToDictionary(g => g.Key, g => g.Sum(l => l.CommissionAmount));

        var instructorMonthly = instructorIds
            .Select(id => new InstructorSessionStat(
                nameById[id],
                sessionCounts.GetValueOrDefault(id, 0),
                commissionByInstructor.GetValueOrDefault(id, 0)))
            .OrderByDescending(x => x.Sessions)
            .ToList();

        var ledgersBySession = ledgersInRange
            .Where(l => l.SessionId.HasValue)
            .GroupBy(l => l.SessionId!.Value)
            .ToDictionary(g => g.Key, g => g.First().InstructorId);

        var closingSessionCounts = new Dictionary<Guid, int>();
        foreach (var s in sessionsInRange.Where(s => s.IsCommissionFullyDistributed))
        {
            var resolvedInstructorId = ledgersBySession.TryGetValue(s.Id, out var ledgerInstructorId)
                ? ledgerInstructorId
                : s.InstructorId;

            closingSessionCounts[resolvedInstructorId] =
                closingSessionCounts.GetValueOrDefault(resolvedInstructorId, 0) + 1;
        }

        if (instructorId.HasValue)
            closingSessionCounts = closingSessionCounts
                .Where(kv => kv.Key == instructorId.Value)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

        await ResolveInstructorNamesAsync(closingSessionCounts.Keys);

        var instructorClosing = closingSessionCounts
            .Select(kv => new InstructorSessionCount(nameById[kv.Key], kv.Value))
            .OrderByDescending(x => x.Sessions)
            .ToList();

        var totalCommissions = commissionByInstructor.Values.Sum();
        var totalCollectedInRange = (await _uow.Payments.GetByPeriodAsync(from, to))
            .Where(p => (!branchId.HasValue || p.Enrollment.Group.BranchId == branchId.Value) &&
                        (!instructorId.HasValue || p.Enrollment.Group.InstructorId == instructorId.Value))
            .Sum(p => p.AmountPaid);

        var pendingClosings = (await _uow.GenericClosings.GetByBranchAsync(branchId ?? Guid.Empty))
            .Count(c => c.Status != "PAID" &&
                        (!instructorId.HasValue || c.InstructorRows.Any(ir => ir.InstructorId == instructorId.Value)));

        // Both ranking lists are paged; totals/shares stay over the full set.
        var monthlyPage = Paginate(instructorMonthly, page, pageSize);
        var closingPage = Paginate(instructorClosing, page, pageSize);

        return ApiResponse<InstructorSummaryRichResponse>.Ok(new InstructorSummaryRichResponse(
            totalCommissions, totalCollectedInRange - totalCommissions, pendingClosings,
            monthlyPage.Items, closingPage.Items, label,
            monthlyPage.Total, closingPage.Total,
            instructorMonthly.Sum(x => x.Sessions), instructorClosing.Sum(x => x.Sessions),
            monthlyPage.Page, monthlyPage.PageSize));
    }

    public async Task<ApiResponse<ExamSummaryRichResponse>> GetExamSummaryRichAsync(
        Guid? branchId, DateTime? fromDate, DateTime? toDate, Guid? instructorId, int page, int pageSize)
    {
        var (from, to, label) = ResolveRange(fromDate, toDate);

        var exams = (await _uow.Repository<Exam>().FindAsync(
                e => e.ExamDate >= from && e.ExamDate <= to))
            .ToList();

        // IDs only (branch and/or instructor scope): no group graph load needed.
        HashSet<Guid>? scopedGroupIds = null;
        if (branchId.HasValue || instructorId.HasValue)
        {
            var scoped = (await _uow.Repository<Group>().Query()
                    .Where(g => (!branchId.HasValue || g.BranchId == branchId.Value) &&
                                (!instructorId.HasValue || g.InstructorId == instructorId.Value))
                    .Select(g => g.Id)
                    .ToListAsync())
                .ToHashSet();
            scopedGroupIds = scoped;
            exams = exams.Where(e => scoped.Contains(e.GroupId)).ToList();
        }

        var examIds = exams.Select(e => e.Id).ToHashSet();
        var examById = exams.ToDictionary(e => e.Id);

        var results = (await _uow.Repository<ExamResult>().FindAsync(
                r => examIds.Contains(r.ExamId) && !r.IsVoided))
            .ToList();

        var examsThisMonth = exams.Count;

        // One student counts once, and a retake never becomes a second student: the
        // pass rate used to be passing rows over all rows, so a student who failed once
        // and passed on the retake pushed the centre's reported rate down.
        var perStudentPerExam = results
            .GroupBy(r => new { r.StudentId, r.ExamId })
            .Select(g => g.Any(r => r.Passed))
            .ToList();

        double? avgPassRate = perStudentPerExam.Count > 0
            ? (double)perStudentPerExam.Count(passed => passed) / perStudentPerExam.Count
            : null;

        var failedFinals = results
            .Where(r => examById.TryGetValue(r.ExamId, out var ex) && ex.IsFinalExam)
            .GroupBy(r => new { r.StudentId, r.ExamId })
            .Count(g => !g.Any(r => r.Passed));

        var certificatesIssued = (await _uow.Certificates.GetByBranchAsync(branchId ?? Guid.Empty))
            .Count(c => c.IssuedAt >= from && c.IssuedAt <= to &&
                        (!instructorId.HasValue ||
                         (scopedGroupIds != null && c.ExamResult?.Exam != null &&
                          scopedGroupIds.Contains(c.ExamResult.Exam.GroupId))));

        var examsByType = new List<NameCount>
        {
            new("Final", exams.Count(e => e.IsFinalExam)),
            new("Regular", exams.Count(e => !e.IsFinalExam)),
        };

        var examsByResult = new List<NameCount>
        {
            new("Passed", results.Count(r => r.Passed)),
            new("Failed", results.Count(r => !r.Passed)),
        };

        var groupIds = exams.Select(e => e.GroupId).Distinct().ToList();
        // One query for all group names (previously one full Groups.GetWithDetailsAsync
        // graph load per group just to read g.Name).
        var groupNamesFound = groupIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _uow.Repository<Group>().Query()
                .Where(g => groupIds.Contains(g.Id))
                .Select(g => new { g.Id, g.Name })
                .ToDictionaryAsync(x => x.Id, x => x.Name);

        var groupNameById = groupIds.ToDictionary(
            gid => gid,
            gid => groupNamesFound.GetValueOrDefault(gid) ?? "Unknown group");

        var passedByGroup = results
            .Where(r => r.Passed)
            .GroupBy(r => examById.TryGetValue(r.ExamId, out var ex) ? ex.GroupId : Guid.Empty)
            .Where(g => g.Key != Guid.Empty)
            .Select(g => new GroupPassCount(groupNameById.GetValueOrDefault(g.Key, "Unknown group"), g.Count()))
            .OrderByDescending(x => x.Passed)
            .ToList();

        var studentIds = results.Select(r => r.StudentId).Distinct().ToList();
        // One query for all student names (previously one full Students.GetWithDetailsAsync
        // graph load per student just to read the Person name).
        var studentNamesFound = studentIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _uow.Repository<Student>().Query()
                .Where(s => studentIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Person.FirstName, s.Person.LastName })
                .ToDictionaryAsync(x => x.Id, x => $"{x.FirstName} {x.LastName}".Trim());

        var studentNameById = studentIds.ToDictionary(
            sid => sid,
            sid => studentNamesFound.GetValueOrDefault(sid) ?? "Unknown student");

        var studentPassRate = results
            .GroupBy(r => r.StudentId)
            .Select(g => new StudentPassRate(
                studentNameById.GetValueOrDefault(g.Key, "Unknown student"),
                (double)g.Count(r => r.Passed) / g.Count()))
            .OrderByDescending(x => x.Rate)
            .ToList();

        // Both ranking lists are paged; totals stay over the full set.
        var rankPage = Paginate(passedByGroup, page, pageSize);
        var studentPage = Paginate(studentPassRate, page, pageSize);

        return ApiResponse<ExamSummaryRichResponse>.Ok(new ExamSummaryRichResponse(
            examsThisMonth, avgPassRate, failedFinals, certificatesIssued,
            examsByType, examsByResult, rankPage.Items, studentPage.Items, label,
            rankPage.Total, studentPage.Total, passedByGroup.Sum(x => x.Passed),
            rankPage.Page, rankPage.PageSize));
    }

    public async Task<ApiResponse<WaitingSummaryRichResponse>> GetWaitingSummaryRichAsync(Guid? branchId)
    {
        var all = branchId.HasValue
            ? await _uow.WaitingLists.GetByBranchAsync(branchId.Value)
            : await _uow.WaitingLists.GetAllAsync();

        var list = all.ToList();
        var now = DateTime.UtcNow;

        var waiting = list.Where(w => w.Status == "WAITING").ToList();
        var enrolledThisMonth = list.Count(w =>
            w.Status == "ENROLLED" && w.ModifiedAt.Month == now.Month && w.ModifiedAt.Year == now.Year);
        var cancelled = list.Count(w => w.Status == "CANCELLED" || w.Status == "EXPIRED");

        var waitDays = waiting.Select(w => (int)(now - w.RegisteredAt).TotalDays).ToList();
        var avgWaitDays = waitDays.Count > 0 ? waitDays.Average() : 0;

        var waitingByDays = waitDays
            .GroupBy(d => d)
            .Select(g => new WaitingDayCount(g.Key, g.Count()))
            .OrderBy(x => x.Days)
            .ToList();

        var buckets = new List<WaitingBucket>
        {
            new("0-7 days", waitDays.Count(d => d <= 7)),
            new("8-14 days", waitDays.Count(d => d is > 7 and <= 14)),
            new("15-30 days", waitDays.Count(d => d is > 14 and <= 30)),
            new("31-60 days", waitDays.Count(d => d is > 30 and <= 60)),
            new("60+ days", waitDays.Count(d => d > 60)),
        };

        return ApiResponse<WaitingSummaryRichResponse>.Ok(new WaitingSummaryRichResponse(
            waiting.Count, enrolledThisMonth, cancelled, Math.Round(avgWaitDays, 1),
            waitingByDays, buckets, "Current"));
    }

    public async Task<ApiResponse<CashDrawerResponse>> GetCashDrawerAsync(
        Guid? branchId, DateTime? from = null, DateTime? to = null, decimal? countedCash = null)
    {
        var rangeStart = from.HasValue ? AsUtc(from.Value) : (DateTime?)null;
        var rangeEnd = to.HasValue ? AsUtc(to.Value) : (DateTime?)null;

        // ── Everything the drawer reads comes from Receipts ────────────────────
        // One row per movement of money, dated when it moved. The old version summed
        // Payment.AmountPaid (all time, every method mixed together) against every
        // commission row ever written, so the number could not be counted against a
        // physical drawer on any particular day.
        var receiptQuery = _uow.Repository<Receipt>().Query()
            .Include(r => r.PaymentMethod)
            .Where(r => !branchId.HasValue || r.BranchId == branchId.Value);

        var allReceipts = await receiptQuery
            .Select(r => new { r.Id, r.Amount, r.CollectedAt, MethodName = r.PaymentMethod.Name })
            .ToListAsync();

        var inRange = allReceipts
            .Where(r => (!rangeStart.HasValue || r.CollectedAt >= rangeStart.Value) &&
                        (!rangeEnd.HasValue || r.CollectedAt <= rangeEnd.Value))
            .ToList();

        var openingBalance = rangeStart.HasValue
            ? allReceipts.Where(r => r.CollectedAt < rangeStart.Value).Sum(r => r.Amount)
            : 0m;

        var collectedInRange = inRange.Where(r => r.Amount > 0).Sum(r => r.Amount);
        var refundedInRange = Math.Abs(inRange.Where(r => r.Amount < 0).Sum(r => r.Amount));

        // Every method stays in the total; the per-method split is what lets the cash
        // line be counted against the physical drawer while Visa/bank stay visible.
        var byMethod = inRange
            .GroupBy(r => r.MethodName)
            .Select(g => new CashDrawerMethodLine(
                g.Key,
                g.Where(r => r.Amount > 0).Sum(r => r.Amount),
                Math.Abs(g.Where(r => r.Amount < 0).Sum(r => r.Amount)),
                g.Sum(r => r.Amount)))
            .OrderByDescending(x => x.Net)
            .ToList();

        // ── Cash out that is not a refund: deductions and paid closings ────────
        var deductionsInRange = (await _uow.Repository<CenterDeduction>().FindAsync(d =>
                (!branchId.HasValue || d.BranchId == branchId.Value) &&
                (!rangeStart.HasValue || d.DeductionDate >= rangeStart.Value) &&
                (!rangeEnd.HasValue || d.DeductionDate <= rangeEnd.Value)))
            .Sum(d => d.Amount);

        var paidClosings = await _uow.GenericClosings.Query()
            .Include(c => c.InstructorRows)
            .Where(c => c.Status == "PAID" &&
                        (!branchId.HasValue || c.BranchId == branchId.Value) &&
                        (!rangeStart.HasValue || (c.PaidAt.HasValue && c.PaidAt >= rangeStart.Value)) &&
                        (!rangeEnd.HasValue || (c.PaidAt.HasValue && c.PaidAt <= rangeEnd.Value)))
            .ToListAsync();

        var instructorPaidInRange = paidClosings
            .SelectMany(c => c.InstructorRows)
            .Sum(ir => ir.NetPayable);

        var netMovement = collectedInRange - refundedInRange - deductionsInRange - instructorPaidInRange;
        var expectedClosingBalance = openingBalance + netMovement;

        // ── Accrued obligations: owed, not yet out of the drawer ───────────────
        // Kept separate from the cash movement on purpose. Commission is an obligation
        // until the closing it belongs to is actually paid; subtracting it from the
        // drawer made the expected count disagree with the physical cash.
        var paidLedgerIds = (await _uow.Repository<GenericClosingDetail>().Query()
                .Where(d => d.GenericClosingInstructor.GenericClosing.Status == "PAID")
                .Select(d => d.CommissionLedgerId)
                .ToListAsync())
            .ToHashSet();

        var ledgers = await _uow.CommissionLedgers.Query()
            .Where(l => !branchId.HasValue || l.Group.BranchId == branchId.Value)
            .Select(l => new { l.Id, l.CommissionAmount, l.IsAdjustment })
            .ToListAsync();

        var accruedCommission = ledgers
            .Where(l => !paidLedgerIds.Contains(l.Id))
            .Sum(l => l.IsAdjustment ? -Math.Abs(l.CommissionAmount) : l.CommissionAmount);

        var unpaidClosingRowIds = (await _uow.Repository<GenericClosingInstructor>().Query()
                .Where(ir => ir.GenericClosing.Status != "PAID" &&
                             (!branchId.HasValue || ir.GenericClosing.BranchId == branchId.Value))
                .Select(ir => ir.Id)
                .ToListAsync())
            .ToHashSet();

        var accruedBonuses = (await _uow.Repository<GenericClosingInstructorBonus>()
                .FindAsync(b => unpaidClosingRowIds.Contains(b.GenericClosingInstructorId)))
            .Sum(b => b.Amount);

        var accruedSalaryDeductions = (await _uow.Repository<GenericClosingInstructorSalaryDeduction>()
                .FindAsync(d => unpaidClosingRowIds.Contains(d.GenericClosingInstructorId)))
            .Sum(d => d.Amount);

        var totalAccrued = accruedCommission + accruedBonuses - accruedSalaryDeductions;

        // ── All-time totals, kept for the existing summary tiles ──────────────
        var allTimePayments = await _uow.Payments.Query()
            .Where(p => !branchId.HasValue || p.Enrollment.Group.BranchId == branchId.Value)
            .Select(p => new { p.AmountPaid, p.CommissionDistributionCompleted })
            .ToListAsync();

        var totalIncomeAllTime = allTimePayments.Sum(p => p.AmountPaid);

        var totalRefundsAllTime = (await _uow.Repository<RefundRecord>().Query()
                .Where(r => !branchId.HasValue || r.Payment.Enrollment.Group.BranchId == branchId.Value)
                .Select(r => r.RefundAmount)
                .ToListAsync())
            .Sum();

        var totalDeductionsAllTime = (await _uow.Repository<CenterDeduction>()
                .FindAsync(d => !branchId.HasValue || d.BranchId == branchId.Value))
            .Sum(d => d.Amount);

        var totalCommissionAllTime = ledgers
            .Sum(l => l.IsAdjustment ? -Math.Abs(l.CommissionAmount) : l.CommissionAmount);

        var allTimeClosingRowIds = (await _uow.Repository<GenericClosingInstructor>().Query()
                .Where(ir => !branchId.HasValue || ir.GenericClosing.BranchId == branchId.Value)
                .Select(ir => ir.Id)
                .ToListAsync())
            .ToHashSet();

        var totalBonusesAllTime = (await _uow.Repository<GenericClosingInstructorBonus>()
                .FindAsync(b => allTimeClosingRowIds.Contains(b.GenericClosingInstructorId)))
            .Sum(b => b.Amount);

        var totalSalaryDeductionsAllTime = (await _uow.Repository<GenericClosingInstructorSalaryDeduction>()
                .FindAsync(d => allTimeClosingRowIds.Contains(d.GenericClosingInstructorId)))
            .Sum(d => d.Amount);

        var cashInDrawerAllTime = totalIncomeAllTime - totalRefundsAllTime - totalDeductionsAllTime
            - totalCommissionAllTime - totalBonusesAllTime + totalSalaryDeductionsAllTime;

        return ApiResponse<CashDrawerResponse>.Ok(new CashDrawerResponse(
            totalIncomeAllTime, totalRefundsAllTime, totalDeductionsAllTime, totalCommissionAllTime,
            totalBonusesAllTime, totalSalaryDeductionsAllTime, cashInDrawerAllTime,
            accruedCommission, allTimePayments.Count(p => !p.CommissionDistributionCompleted),
            DateTime.UtcNow,
            rangeStart, rangeEnd,
            openingBalance, collectedInRange, refundedInRange,
            deductionsInRange, instructorPaidInRange, netMovement,
            expectedClosingBalance, countedCash,
            countedCash.HasValue ? countedCash.Value - expectedClosingBalance : (decimal?)null,
            byMethod,
            accruedCommission, accruedBonuses, accruedSalaryDeductions, totalAccrued));
    }
}