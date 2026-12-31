using LinguaCore.Application.DTOs.Request;
using LinguaCore.Application.DTOs.Response;
using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Application.Services.Money;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace LinguaCore.Application.Services;

public class SessionService : ISessionService
{
    private readonly IUnitOfWork _uow;
    private readonly INotificationService _notifications;
    private readonly IPaymentService _payments;

    public SessionService(
        IUnitOfWork uow, INotificationService notifications, IPaymentService payments)
    {
         _uow = uow;
         _notifications = notifications;                        // ? ADD
         _payments = payments;                                  // the owes rule, not a copy
    }

    // LinguaCore.Application.Services/SessionService.cs � CreateAsync method replacement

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
    /*
    public async Task<ApiResponse<SessionResponse>> CreateAsync(CreateSessionRequest req)
    {
        // ?? 1. Validate group ?????????????????????????????????????????????????
        var group = await _uow.Groups.GetByIdAsync(req.GroupId);
        if (group is null) return ApiResponse<SessionResponse>.Fail("Group not found.");

        // ?? 2. Validate period label ??????????????????????????????????????????
        var periodLabel = await _uow.Repository<PeriodLabel>().GetByIdAsync(req.PeriodLabelId);
        if (periodLabel is null)
            return ApiResponse<SessionResponse>.Fail("Invalid period label.");

        // ?? 3. Ensure GroupPeriod exists ??????????????????????????????????????
        // GroupPeriod is the source of truth for ExpectedSessionsCount per period.
        // Auto-created on the first session of a new (Group, PeriodLabel) pair
        // using Group.SessionsPerMonth as the default. Staff can override via the
        // GroupPeriod endpoint for short final periods (e.g. 3 sessions).
        var groupPeriod = await _uow.GroupPeriods.GetAsync(req.GroupId, req.PeriodLabelId);
        if (groupPeriod is null)
        {
            groupPeriod = new GroupPeriod
            {
                GroupId = req.GroupId,
                PeriodLabelId = req.PeriodLabelId,
                ExpectedSessionsCount = group.SessionsPerMonth,
            };
            await _uow.GroupPeriods.AddAsync(groupPeriod);
            await _uow.SaveChangesAsync();
        }

        var expectedSessionCount = groupPeriod.ExpectedSessionsCount;

        // ?? 4. Create the session ?????????????????????????????????????????????
        var session = new Session
        {
            GroupId = req.GroupId,
            //InstructorId = group.InstructorId,
            InstructorId = req.InstructorId,
            SessionNumber = req.SessionNumber,
            PeriodLabelId = periodLabel.Id,
            ScheduledDate = req.ScheduledDate,
            Topic = req.Topic,
            HallId = req.HallId,
            ZoomAccountId = req.ZoomAccountId,
            Status = "SCHEDULED",
        };
        await _uow.Sessions.AddAsync(session);
        await _uow.SaveChangesAsync(); // flush to get session.Id

        // ?? 5. Load commission rate ???????????????????????????????????????????
        var groupWithDetails = await _uow.Groups.GetWithDetailsAsync(req.GroupId);
        var commissionPct = groupWithDetails!.InstructorCommissionPct;

        // ?? 6. Find matching payments (same group + period, not yet complete) ?
        // Period-scoped: only payments for this specific (GroupId + PeriodLabelId).
        // A student enrolled in the group but who hasn't paid for this period yet
        // will NOT appear here � that is intentional and correct. Their absence
        // causes ledgerCount < expectedPayerCount, keeping the flag false.
        var matchingPayments = (await _uow.Payments.FindAsync(p =>
                p.Enrollment.GroupId == req.GroupId &&
                p.PeriodLabelId == req.PeriodLabelId &&
                !p.CommissionDistributionCompleted))
            .ToList();

        // ?? 7. Create one CommissionLedger entry per matching payment ?????????
        var ledgersToAdd = new List<CommissionLedger>();

        foreach (var payment in matchingPayments)
        {
            // Duplicate guard � mirrors DB unique index (PaymentId, SessionId).
            var alreadyExists = (await _uow.CommissionLedgers
                .FindAsync(l => l.PaymentId == payment.Id && l.SessionId == session.Id))
                .Any();

            if (alreadyExists) continue;

            // Rounding: the final session of the payment period absorbs the remainder
            // so that SUM(GrossPayment) == Payment.AmountPaid exactly.
            // e.g. 1000 / 3 = 333.33 + 333.33 + 333.34 = 1000.00
            // This is the ONLY place remainder adjustment is applied.
            // PaymentService.CreateAsync catch-up uses flat amount only.
            var isLastSession = (payment.ProcessedSessionsCount + 1) >= expectedSessionCount;

            decimal perSessionGross;
            if (isLastSession)
            {
                var alreadyDistributed = (await _uow.CommissionLedgers
                    .FindAsync(l => l.PaymentId == payment.Id && !l.IsAdjustment))
                    .Sum(l => l.GrossPayment);

                perSessionGross = payment.AmountPaid - alreadyDistributed;
            }
            else
            {
                perSessionGross = Math.Round(payment.AmountPaid / expectedSessionCount, 2);
            }

            var commissionAmount = Math.Round(perSessionGross * commissionPct / 100, 2);

            ledgersToAdd.Add(new CommissionLedger
            {
                PaymentId = payment.Id,
                SessionId = session.Id,
                InstructorId = session.InstructorId,
                GroupId = req.GroupId,
                CommissionPct = commissionPct,
                GrossPayment = perSessionGross,
                CommissionAmount = commissionAmount,
                CentreAmount = perSessionGross - commissionAmount,
                PeriodLabel = periodLabel.Name,
                IsAdjustment = false,
            });

            payment.ProcessedSessionsCount++;
            if (payment.ProcessedSessionsCount >= expectedSessionCount)
                payment.CommissionDistributionCompleted = true;

            _uow.Payments.Update(payment);
        }

        if (ledgersToAdd.Count > 0)
            await _uow.CommissionLedgers.AddRangeAsync(ledgersToAdd);

        // ?? 8. Determine Session.IsCommissionFullyDistributed ?????????????????
        //
        // Question: "Have all students who are expected to pay for this group
        //            generated a CommissionLedger entry for this session?"
        //
        // ExpectedPayerCount = enrollments NOT in (DROPPED, EXITED_REFUNDED,
        //   CANCELLED, COMPLETED). Includes PENDING, ACTIVE, PARTIAL, SUSPENDED.
        //   This is group-scoped because enrollment is the record of group membership.
        //
        // LedgerCountForSession = ledgersToAdd.Count (created right now for this session).
        //   Students who haven't paid yet have no payment, so no ledger entry,
        //   so ledgerCount < expectedPayerCount ? flag stays false. Correct.
        //
        // Example:
        //   Group = 10 enrolled (8 ACTIVE, 2 PENDING who haven't paid yet)
        //   ExpectedPayerCount = 10
        //   5 students paid this period ? matchingPayments = 5 ? ledgersToAdd = 5
        //   IsCommissionFullyDistributed = (5 >= 10) = false  ? correct
        //
        //   Later when all 10 have paid and their session ledgers are created:
        //   ledgersToAdd = 10
        //   IsCommissionFullyDistributed = (10 >= 10) = true  ? correct
        var allGroupEnrollments = await _uow.Enrollments.GetByGroupAsync(req.GroupId);
        var expectedPayerCount = GetExpectedPayerCount(allGroupEnrollments);

        session.IsCommissionFullyDistributed =
            expectedPayerCount > 0 &&
            ledgersToAdd.Count >= expectedPayerCount;

        _uow.Sessions.Update(session);
        await _uow.SaveChangesAsync();

        var saved = await _uow.Sessions.GetByIdAsync(session.Id);
        return ApiResponse<SessionResponse>.Ok(await MapAsync(saved!));
    }
    */
    public async Task<ApiResponse<SessionResponse>> CreateAsync(CreateSessionRequest req)
    {
        // ?? 1. Validate group ?????????????????????????????????????????????????
        var group = await _uow.Groups.GetByIdAsync(req.GroupId);
        if (group is null) return ApiResponse<SessionResponse>.Fail("Group not found.");

        // ?? 2. Validate period label ??????????????????????????????????????????
        var periodLabel = await _uow.Repository<PeriodLabel>().GetByIdAsync(req.PeriodLabelId);
        if (periodLabel is null)
            return ApiResponse<SessionResponse>.Fail("Invalid period label.");

        // ?? 2.5. Conflict check ???????????????????????????????????????????????
        // No two sessions in the same group+period may be scheduled within
        // 30 minutes of each other. CANCELLED sessions release their slot.
        var existingSessions = await _uow.Sessions.FindAsync(s =>
            s.GroupId == req.GroupId &&
            s.PeriodLabelId == req.PeriodLabelId &&
            s.Status != "CANCELLED");

        var conflict = existingSessions.FirstOrDefault(s =>
            Math.Abs((s.ScheduledDate - req.ScheduledDate).TotalMinutes) < 30);

        if (conflict is not null)
            return ApiResponse<SessionResponse>.Fail(
                $"A session (#{conflict.SessionNumber}) is already scheduled at " +
                $"{conflict.ScheduledDate:yyyy-MM-dd HH:mm} for this group and period. " +
                $"Sessions must be at least 30 minutes apart.");

        // ?? 3. Ensure GroupPeriod exists ??????????????????????????????????????
        // Auto-created on the first session of a new (Group, PeriodLabel) pair
        // using Group.SessionsPerMonth as the default.
        var groupPeriod = await _uow.GroupPeriods.GetAsync(req.GroupId, req.PeriodLabelId);
        if (groupPeriod is null)
        {
            groupPeriod = new GroupPeriod
            {
                GroupId = req.GroupId,
                PeriodLabelId = req.PeriodLabelId,
                ExpectedSessionsCount = group.SessionsPerMonth,
            };
            await _uow.GroupPeriods.AddAsync(groupPeriod);
            await _uow.SaveChangesAsync();
        }

        // ?? 4. Create the session ?????????????????????????????????????????????
        var session = new Session
        {
            GroupId = req.GroupId,
            InstructorId = req.InstructorId,
            SessionNumber = req.SessionNumber,
            PeriodLabelId = periodLabel.Id,
            ScheduledDate = req.ScheduledDate.ToUniversalTime(),
            Topic = req.Topic,
            HallId = req.HallId,
            ZoomAccountId = req.ZoomAccountId,
            Status = "SCHEDULED",
        };
        await _uow.Sessions.AddAsync(session);
        await _uow.SaveChangesAsync();

        var saved = await _uow.Sessions.GetByIdAsync(session.Id);
        return ApiResponse<SessionResponse>.Ok(await MapAsync(saved!));
    }
    /*
    public async Task<ApiResponse<SessionResponse>> UpdateAsync(UpdateSessionRequest req)
    {
        var session = await _uow.Sessions.GetByIdAsync(req.Id);
        if (session is null) return ApiResponse<SessionResponse>.Fail("Session not found.");

        // ?? Financial lock guard ??????????????????????????????????????????????
        // Once a session has generated CommissionLedger entries it is financially
        // frozen. Status cannot be changed to CANCELLED and the session cannot be
        // soft-deleted through an update.
        if (req.Status == "CANCELLED" && session.Status != "CANCELLED")
        {
            var hasLedger = (await _uow.CommissionLedgers
                .FindAsync(l => l.SessionId == session.Id)).Any();

            if (hasLedger)
                return ApiResponse<SessionResponse>.Fail(
                    "This session has commission ledger entries and cannot be cancelled. " +
                    "Use an adjustment ledger entry to correct commissions instead.");
        }
        session.InstructorId = req.InstructorId;
        session.ScheduledDate = req.ScheduledDate;
        session.Topic = req.Topic;
        session.HallId = req.HallId;
        session.ZoomAccountId = req.ZoomAccountId;
        session.Status = req.Status;
        session.CancelledReason = req.CancelledReason;

        _uow.Sessions.Update(session);
        await _uow.SaveChangesAsync();
        return ApiResponse<SessionResponse>.Ok(await MapAsync(session));
    }
    */
    public async Task<ApiResponse<SessionResponse>> UpdateAsync(UpdateSessionRequest req)
    {
        var session = await _uow.Sessions.GetByIdAsync(req.Id);
        if (session is null) return ApiResponse<SessionResponse>.Fail("Session not found.");

        var isCompletingNow = req.Status == "COMPLETED" && session.Status != "COMPLETED";
        var isCancellingNow = req.Status == "CANCELLED" && session.Status != "CANCELLED";

        session.InstructorId = req.InstructorId;
        session.ScheduledDate = req.ScheduledDate.ToUniversalTime();
        session.Topic = req.Topic;
        session.HallId = req.HallId;
        session.ZoomAccountId = req.ZoomAccountId;
        session.Status = req.Status;
        session.CancelledReason = req.CancelledReason;

        if (!isCompletingNow && !isCancellingNow)
        {
            _uow.Sessions.Update(session);
            await _uow.SaveChangesAsync();
            return ApiResponse<SessionResponse>.Ok(await MapAsync(session));
        }

        // ── Money moves inside one transaction ────────────────────────────────
        // Completing a session distributes commission for it; cancelling a session that
        // already carries commission posts a reversing adjustment row.
        //
        // Cancelling used to be refused outright ("this session has commission ledger
        // entries and cannot be cancelled"), which left the front desk with no way to
        // record a session that was called off after the money came in. The original
        // ledger rows stay exactly as booked; the adjustment records the correction.
        await _uow.BeginTransactionAsync();
        try
        {
            if (isCancellingNow)
                await ReverseSessionCommissionAsync(session);

            if (isCompletingNow)
                await DistributeCommissionAsync(session);

            _uow.Sessions.Update(session);
            await _uow.SaveChangesAsync();

            await _uow.CommitTransactionAsync();
        }
        catch
        {
            await _uow.RollbackTransactionAsync();
            throw;
        }

        if (isCompletingNow)
        {
            // ── Absent notifications — fire after commit, best-effort ─────────────
            // Runs outside the transaction so a notification failure never rolls back
            // the financial data.
            try
            {
                await _notifications.SendAbsentStudentsAsync(session.Id);
            }
            catch (Exception)
            {
                // Attendance notifications are non-critical: never surface this.
            }
        }

        var saved = await _uow.Sessions.GetByIdAsync(session.Id);
        return ApiResponse<SessionResponse>.Ok(await MapAsync(saved!));
    }

    /// <summary>
    /// Posts one reversing adjustment row per payment that had commission booked
    /// against this session, so the instructor is not paid for a session that did
    /// not happen. Idempotent: a second cancellation pass finds nothing outstanding.
    /// </summary>
    private async Task ReverseSessionCommissionAsync(Session session)
    {
        var rows = (await _uow.CommissionLedgers
            .FindAsync(l => l.SessionId == session.Id && !l.IsAdjustment))
            .ToList();

        if (rows.Count == 0) return;

        foreach (var paymentId in rows.Select(l => l.PaymentId).Distinct())
        {
            var payment = await _uow.Payments.Query()
                .Include(p => p.Enrollment).ThenInclude(e => e.Group)
                .Include(p => p.PeriodLabel)
                .FirstOrDefaultAsync(p => p.Id == paymentId);

            if (payment is null) continue;

            await CommissionAdjustmentWriter.ReverseSessionAsync(
                _uow, payment, session,
                CommissionAdjustmentWriter.ReasonSessionCancelled,
                payment.RecordedBy);
        }
    }

    /// <summary>
    /// Generates CommissionLedger entries for a session being marked COMPLETED.
    /// One entry per (Payment, Session) for payments in this Group+PeriodLabel
    /// that haven't fully distributed their commission yet AND are not blocked
    /// by an early exit refund (IsCommissionDistributionBlocked = false).
    /// Also updates Session.IsCommissionFullyDistributed.
    ///
    /// The split — percentage and session count — comes from the Payment row, not
    /// from the group. Editing a group's commission rate or a period's session count
    /// after money was taken used to silently re-split that money; now the numbers
    /// frozen at payment time are the ones used.
    /// </summary>
    private async Task DistributeCommissionAsync(Session session)
    {
        // ?? Load expected session count for this group+period ?????????????????
        var groupPeriod = await _uow.GroupPeriods.GetAsync(session.GroupId, session.PeriodLabelId);
        var group = await _uow.Groups.GetByIdAsync(session.GroupId);

        var groupExpectedSessionCount = groupPeriod?.ExpectedSessionsCount
            ?? group?.SessionsPerMonth
            ?? 1;

        // ?? Load commission rate ??????????????????????????????????????????????
        var groupWithDetails = await _uow.Groups.GetWithDetailsAsync(session.GroupId);
        var groupCommissionPct = groupWithDetails!.InstructorCommissionPct;
        var branchId = groupWithDetails.BranchId;

        // ?? Find matching payments ????????????????????????????????????????????
        // Conditions (ALL must be true):
        //   1. Same group + period label
        //   2. CommissionDistributionCompleted = false  (still has sessions to distribute)
        //   3. IsCommissionDistributionBlocked = false  → NEW: skip refunded payments
        //
        // When a student exits early, ProcessEarlyExitRefundAsync sets
        // IsCommissionDistributionBlocked = true on their latest payment.
        // That payment is permanently invisible to this query from that point on.
        // Historical ledger entries already created for Sessions 1, 2, etc. are untouched.
        var matchingPayments = (await _uow.Payments.FindAsync(p =>
                p.Enrollment.GroupId == session.GroupId &&
                p.PeriodLabelId == session.PeriodLabelId &&
                !p.CommissionDistributionCompleted &&
                !p.IsCommissionDistributionBlocked))            // ? KEY GUARD
            .ToList();

        var ledgersToAdd = new List<CommissionLedger>();


        foreach (var payment in matchingPayments)
        {
            // Duplicate guard � mirrors DB unique index (PaymentId, SessionId).
            var alreadyExists = (await _uow.CommissionLedgers
                .FindAsync(l => l.PaymentId == payment.Id && l.SessionId == session.Id))
                .Any();

            if (alreadyExists) continue;

            // Frozen at payment time; the group values are only a fallback for
            // payments taken before the split was snapshotted.
            var expectedSessionCount = CommissionMath.ResolveExpectedSessions(
                payment.ExpectedSessionsCountAtPayment, groupExpectedSessionCount);
            if (expectedSessionCount <= 0) expectedSessionCount = 1; // guard divide-by-zero

            var commissionPct = CommissionMath.ResolveCommissionPct(
                payment.CommissionPct,
                payment.ExpectedSessionsCountAtPayment,
                groupCommissionPct);

            // Rounding: the final session absorbs the remainder so that
            // SUM(GrossPayment) == Payment.AmountPaid exactly.
            // e.g. 1000 / 3 = 333.33 + 333.33 + 333.34 = 1000.00
            var isLastSession = (payment.ProcessedSessionsCount + 1) >= expectedSessionCount;

            decimal perSessionGross;
            if (isLastSession)
            {
                var alreadyDistributed = (await _uow.CommissionLedgers
                    .FindAsync(l => l.PaymentId == payment.Id && !l.IsAdjustment))
                    .Sum(l => l.GrossPayment);

                perSessionGross = CommissionMath.RemainderGross(payment.AmountPaid, alreadyDistributed);
            }
            else
            {
                perSessionGross = CommissionMath.FlatPerSessionGross(
                    payment.AmountPaid, expectedSessionCount);
            }

            var commissionAmount = CommissionMath.CommissionFor(perSessionGross, commissionPct);

            ledgersToAdd.Add(new CommissionLedger
            {
                PaymentId = payment.Id,
                SessionId = session.Id,
                InstructorId = session.InstructorId,
                GroupId = session.GroupId,
                CommissionPct = commissionPct,
                GrossPayment = perSessionGross,
                CommissionAmount = commissionAmount,
                CentreAmount = perSessionGross - commissionAmount,
                IsAdjustment = false,
                // One recognition date for income and commission: the date the money
                // behind this payment was collected, unless that date already sits in
                // a confirmed closing (see RecognitionDateResolver).
                RecognizedAt = await RecognitionDateResolver.ResolveAsync(
                    _uow, branchId, payment.PaymentDate),
            });

            payment.ProcessedSessionsCount++;

            // A blocked payment never reaches this line, so CommissionDistributionCompleted
            // is only set true for payments that legitimately completed all sessions.
            if (payment.ProcessedSessionsCount >= expectedSessionCount)
                payment.CommissionDistributionCompleted = true;

            _uow.Payments.Update(payment);
        }

        if (ledgersToAdd.Count > 0)
            await _uow.CommissionLedgers.AddRangeAsync(ledgersToAdd);

        await _uow.SaveChangesAsync(); // flush payments + ledgers before recomputing flag

        // ?? Determine Session.IsCommissionFullyDistributed ????????????????????
        //
        // ExpectedPayerCount = enrollments NOT in (DROPPED, EXITED_REFUNDED,
        //   CANCELLED, COMPLETED). These students have left � their payments are
        //   either blocked or never existed for this period, so they don't count.
        //
        // Note: EXITED_REFUNDED is already in _excludedFromExpected, so exited
        // students are correctly removed from the expected payer count, and their
        // blocked payment never contributed a ledger entry. Both sides are
        // consistent � the flag calculates correctly without any extra logic.
        var allGroupEnrollments = await _uow.Enrollments.GetByGroupAsync(session.GroupId);
        var expectedPayerCount = GetExpectedPayerCount(allGroupEnrollments);

        // Count ALL non-adjustment ledger entries for this session (not just
        // ones just added), in case some already existed from a previous attempt.
        var totalLedgersForSession = (await _uow.CommissionLedgers
            .FindAsync(l => l.SessionId == session.Id && !l.IsAdjustment))
            .Count();

        session.IsCommissionFullyDistributed =
            expectedPayerCount > 0 &&
            totalLedgersForSession >= expectedPayerCount;
    }

    public async Task<ApiResponse<IEnumerable<SessionResponse>>> GetByGroupAsync(Guid groupId)
    {
        var sessions = await _uow.Sessions.GetByGroupAsync(groupId);
        var mapped = new List<SessionResponse>();
        foreach (var s in sessions) mapped.Add(await MapAsync(s));
        return ApiResponse<IEnumerable<SessionResponse>>.Ok(mapped);
    }

    public async Task<ApiResponse<IEnumerable<SessionResponse>>> GetByHallAsync(Guid hallId, DateTime? from, DateTime? to)
    {
        var sessions = await _uow.Sessions.GetByHallAsync(hallId, from, to);
        var mapped = new List<SessionResponse>();
        foreach (var s in sessions) mapped.Add(await MapAsync(s));
        return ApiResponse<IEnumerable<SessionResponse>>.Ok(mapped);
    }

    public async Task<ApiResponse<IEnumerable<SessionResponse>>> GetByZoomAccountAsync(Guid zoomId, DateTime? from, DateTime? to)
    {
        var sessions = await _uow.Sessions.GetByZoomAccountAsync(zoomId, from, to);
        var mapped = new List<SessionResponse>();
        foreach (var s in sessions) mapped.Add(await MapAsync(s));
        return ApiResponse<IEnumerable<SessionResponse>>.Ok(mapped);
    }
    public async Task<ApiResponse<bool>> DeleteAsync(Guid sessionId)
    {
        var session = await _uow.Sessions.GetByIdAsync(sessionId);
        if (session is null) return ApiResponse<bool>.Fail("Session not found.");

        var hasLedger = (await _uow.CommissionLedgers
            .FindAsync(l => l.SessionId == session.Id)).Any();

        if (hasLedger)
            return ApiResponse<bool>.Fail(
                "This session cannot be deleted because it has commission ledger entries. " +
                "Financial records are immutable once generated.");

        await _uow.Sessions.DeleteAsync(session);
        await _uow.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true);
    }

    public async Task<ApiResponse<AttendanceResponse>> MarkAttendanceAsync(MarkAttendanceRequest req)
    {
        var status = (req.Status ?? "").Trim().ToUpperInvariant();
        if (status != "PRESENT" && status != "ABSENT")
            return ApiResponse<AttendanceResponse>.Fail(
                "Status must be PRESENT or ABSENT.");

        // One row per student per session (the unique index enforces it). A second mark
        // corrects the first instead of failing, and a reverted row is reused rather
        // than inserted again - which is what used to throw on the unique index.
        var existing = await _uow.Repository<AttendanceRecord>()
            .FirstOrDefaultAsync(a => a.SessionId == req.SessionId && a.StudentId == req.StudentId);

        if (existing is not null)
        {
            existing.Status = status;
            if (!string.IsNullOrWhiteSpace(req.Method)) existing.Method = req.Method;
            existing.RecordedAt = DateTime.UtcNow;
            existing.RecordedBy = req.RecordedBy;
            existing.Reverted = false;
            existing.RevertReason = null;
            existing.RevertedBy = null;
            _uow.Attendances.Update(existing);
            await _uow.SaveChangesAsync();

            var existingName = await _uow.Repository<Student>().Query()
                .AsNoTracking()
                .Where(s => s.Id == req.StudentId)
                .Select(s => new { s.Person.FirstName, s.Person.LastName })
                .FirstOrDefaultAsync();
            var existingNameStr = existingName is null
                ? ""
                : $"{existingName.FirstName} {existingName.LastName}";

            return ApiResponse<AttendanceResponse>.Ok(new AttendanceResponse(
                existing.Id, existing.SessionId, existing.StudentId,
                existingNameStr,
                existing.Status, existing.Method, existing.RecordedAt,
                existing.Reverted, existing.RevertReason));
        }

        var record = new AttendanceRecord
        {
            SessionId = req.SessionId,
            StudentId = req.StudentId,
            Status = status,
            Method = req.Method,
            RecordedAt = DateTime.UtcNow,
            RecordedBy = req.RecordedBy, // ?  req.StudentId
        };
        await _uow.Attendances.AddAsync(record);
        await _uow.SaveChangesAsync();

        // OPTIMIZATION: Fetch only name instead of full Student graph (GetWithDetailsAsync).
        // Saves ~40 joins and 15+ included entities (Branch, Goal, Enrollments, Certificates, etc.).
        var studentName = await _uow.Repository<Student>().Query()
            .AsNoTracking()
            .Where(s => s.Id == req.StudentId)
            .Select(s => new { s.Person.FirstName, s.Person.LastName })
            .FirstOrDefaultAsync();

        var nameStr = studentName is null ? "" : $"{studentName.FirstName} {studentName.LastName}";
        return ApiResponse<AttendanceResponse>.Ok(new AttendanceResponse(
            record.Id, record.SessionId, record.StudentId,
            nameStr,
            record.Status, record.Method, record.RecordedAt, record.Reverted, record.RevertReason));
    }

    /// <summary>
    /// One card scan. A student who owes nothing is marked present here and now.
    /// A student who owes money is left unmarked - the scan only reports the debt,
    /// and the secretary decides whether to register him by hand.
    /// The debt comes from the same rule the debts list and the profile use.
    /// </summary>
    public async Task<ApiResponse<QrAttendanceResponse>> QrAttendanceAsync(QrAttendanceRequest req)
    {
        var student = await _uow.Students.GetByQrCodeAsync(req.QrCode);
        if (student is null)
            return ApiResponse<QrAttendanceResponse>.Fail("Invalid QR code.");

        var session = await _uow.Sessions.GetByIdAsync(req.SessionId);
        if (session is null)
            return ApiResponse<QrAttendanceResponse>.Fail("Session not found.");
        if (session.Status != "SCHEDULED")
            return ApiResponse<QrAttendanceResponse>.Fail("Session is not open for attendance.");

        var enrolled = await _uow.Enrollments
            .AnyAsync(e => e.StudentId == student.Id && e.GroupId == session.GroupId);
        if (!enrolled)
            return ApiResponse<QrAttendanceResponse>.Fail("Student is not enrolled in this group.");

        var studentName = student.Person is null
            ? ""
            : string.Join(" ", new[]
                {
                    student.Person.FirstName, student.Person.SecondName, student.Person.LastName,
                }.Where(n => !string.IsNullOrWhiteSpace(n)));

        // What he owes, by the one rule. Nothing is written for a debtor.
        var debts = await _payments.GetDebtsByStudentAsync(student.Id);
        var rows = debts.Data ?? Enumerable.Empty<PaymentDebtResponse>();
        var balance = rows.Sum(d => d.Balance);
        var overdue = rows.Where(d => d.IsOverdue).Sum(d => d.Balance);

        if (balance > 0)
        {
            return ApiResponse<QrAttendanceResponse>.Ok(new QrAttendanceResponse(
                false, student.Id, studentName, balance, overdue,
                "Outstanding balance - attendance was not marked."));
        }

        var marked = await MarkAttendanceAsync(new MarkAttendanceRequest(
            req.SessionId, student.Id, "PRESENT", "QR_SCAN", req.RecordedBy));

        if (!marked.Success)
            return ApiResponse<QrAttendanceResponse>.Fail(marked.Message ?? "Attendance was not recorded.");

        return ApiResponse<QrAttendanceResponse>.Ok(new QrAttendanceResponse(
            true, student.Id, studentName, 0, 0, "Marked present."));
    }

    public async Task<ApiResponse<bool>> RevertAttendanceAsync(RevertAttendanceRequest req)
    {
        var record = await _uow.Attendances.GetByIdAsync(req.AttendanceId);
        if (record is null) return ApiResponse<bool>.Fail("Attendance record not found.");

        record.Reverted     = true;
        record.RevertReason = req.RevertReason;
        record.RevertedBy   = req.RevertedBy;
        _uow.Attendances.Update(record);
        await _uow.SaveChangesAsync();
        return ApiResponse<bool>.Ok(true);
    }

    public async Task<ApiResponse<IEnumerable<AttendanceResponse>>> GetAttendanceBySessionAsync(Guid sessionId)
    {
        // Keep the original contract: an unknown session id is a failure, not an empty list.
        // The group and the period come from the same read, so the money query below
        // needs no second trip for them.
        var sessionInfo = await _uow.Repository<Session>().Query()
            .AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new { s.GroupId, s.PeriodLabelId })
            .FirstOrDefaultAsync();
        if (sessionInfo is null)
            return ApiResponse<IEnumerable<AttendanceResponse>>.Fail("Session not found.");

        // FIX: Pure SQL projections - NO entity materialization, NO ChangeTracker.

        // Query 1: the group's open enrollments. ACTIVE and PENDING: a student who is
        // enrolled but has not paid yet still sits in this group, so they belong on the
        // list (and, when they owe, in the banner).
        var enrollmentData = await _uow.Repository<Enrollment>().Query()
            .AsNoTracking()
            .Where(e => e.GroupId == sessionInfo.GroupId &&
                        (e.EnrollStatus.Name == "ACTIVE" || e.EnrollStatus.Name == "PENDING"))
            .Select(e => new
            {
                e.Id,
                e.StudentId,
                FirstName = e.Student.Person.FirstName,
                LastName = e.Student.Person.LastName,
                e.EffectiveFee,
                e.EnrollDate,
            })
            .OrderBy(x => x.FirstName).ThenBy(x => x.LastName).ThenBy(x => x.StudentId)
            .ToListAsync();

        // One row per student, as before: when a student holds more than one open
        // enrollment in the group, the newest one is the one that counts for money.
        var enrollments = enrollmentData
            .GroupBy(e => e.StudentId)
            .Select(g => g.OrderByDescending(e => e.EnrollDate).ThenByDescending(e => e.Id).First())
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ThenBy(e => e.StudentId)
            .ToList();

        // Query 2: Get attendance records as pure projections (no entities)
        var attendanceData = await _uow.Repository<AttendanceRecord>().Query()
            .AsNoTracking()
            .Where(a => a.SessionId == sessionId)
            .Select(a => new
            {
                a.Id,
                a.SessionId,
                a.StudentId,
                a.Status,
                a.Method,
                a.RecordedAt,
                a.Reverted,
                a.RevertReason
            })
            .ToListAsync();

        // Query 3: what the group was billed and what it actually received for this
        // session's period. Same rule as the debts list: money received counts by
        // AmountPaid, compared against AmountDue (never the group fee), so a discount is
        // already inside the numbers. A session with no period answers nothing, so every
        // student stays at 0/0 and the screen shows no banner instead of flagging all.
        var moneyByEnrollment = new Dictionary<Guid, (decimal Due, decimal Paid)>();
        var invoiceDueByEnrollment = new Dictionary<Guid, DateTime>();
        DateTime? periodFirstSession = null;
        var graceDays = await PeriodDueDate.ReadGraceDaysAsync(_uow);
        if (sessionInfo.PeriodLabelId != Guid.Empty)
        {
            // The period's first non-cancelled session: one of the two things the shared
            // due-date rule counts from. One query for the request, not per student.
            periodFirstSession = await _uow.Repository<Session>().Query()
                .AsNoTracking()
                .Where(s => s.GroupId == sessionInfo.GroupId &&
                            s.PeriodLabelId == sessionInfo.PeriodLabelId &&
                            s.Status != "CANCELLED")
                .Select(s => (DateTime?)s.ScheduledDate)
                .MinAsync();

            var periodPayments = await _uow.Repository<Payment>().Query()
                .AsNoTracking()
                .Where(p => p.Enrollment.GroupId == sessionInfo.GroupId &&
                            p.PeriodLabelId == sessionInfo.PeriodLabelId)
                .Select(p => new { p.EnrollmentId, p.AmountDue, p.AmountPaid, p.DueDate })
                .ToListAsync();

            moneyByEnrollment = periodPayments
                .GroupBy(p => p.EnrollmentId)
                .ToDictionary(
                    g => g.Key,
                    g => (Due: g.Sum(x => x.AmountDue), Paid: g.Sum(x => x.AmountPaid)));

            // The earliest due date on the period's invoices, when there is one.
            invoiceDueByEnrollment = periodPayments
                .Where(p => p.DueDate != default(DateTime))
                .GroupBy(p => p.EnrollmentId)
                .ToDictionary(g => g.Key, g => g.Min(x => x.DueDate));
        }

        // Build result from pure projections (zero entity tracking)
        var attendanceMap = attendanceData.ToDictionary(a => a.StudentId);
        var result = new List<AttendanceResponse>();

        foreach (var enrollment in enrollments)
        {
            var studentName = $"{enrollment.FirstName} {enrollment.LastName}";

            // No invoice for the period yet: the student owes their effective fee, which
            // is what the debts list does for a student who has paid nothing. A fee of 0
            // (a scholarship, or a group with no fee such as an exams-only group) owes
            // nothing and never appears in the banner. A session with no period has no
            // month to owe for, so it reports 0/0 and the banner stays hidden.
            // Same rule as the debts list: the month belongs to the group, so every
            // student enrolled in it carries it, including one who joined after its
            // first session.
            var (due, paid) = sessionInfo.PeriodLabelId == Guid.Empty
                ? (0m, 0m)
                : moneyByEnrollment.TryGetValue(enrollment.Id, out var money)
                    ? money
                    : (enrollment.EffectiveFee, 0m);

            // Same helper the debts list calls, so the badge and the debts row can never
            // disagree about when this student's money became late.
            var invoiceDue = invoiceDueByEnrollment.TryGetValue(enrollment.Id, out var d)
                ? d
                : (DateTime?)null;
            var dueDate = Money.PeriodDueDate.Base(
                invoiceDue, periodFirstSession, enrollment.EnrollDate);
            var lateAfter = dueDate?.AddDays(graceDays);

            if (attendanceMap.TryGetValue(enrollment.StudentId, out var attendance))
            {
                result.Add(new AttendanceResponse(
                    attendance.Id, attendance.SessionId, attendance.StudentId,
                    studentName, attendance.Status, attendance.Method,
                    attendance.RecordedAt, attendance.Reverted, attendance.RevertReason,
                    due, paid, dueDate, lateAfter));
            }
            else
            {
                result.Add(new AttendanceResponse(
                    Guid.Empty, sessionId, enrollment.StudentId,
                    studentName, "ABSENT", "MANUAL", DateTime.UtcNow, false, null,
                    due, paid, dueDate, lateAfter));
            }
        }

        return ApiResponse<IEnumerable<AttendanceResponse>>.Ok(result);
    }

    private async Task<SessionResponse> MapAsync(Session s)
    {
        // FIX: Use safe navigation with fallback queries. AsNoTracking prevents 
        // ChangeTracker loops when navigation properties are accessed.

        string instructorName = "";
        if (s.Instructor?.Person is not null)
        {
            instructorName = $"{s.Instructor.Person.FirstName} {s.Instructor.Person.LastName}";
        }
        else if (s.InstructorId != Guid.Empty)
        {
            // Fallback: minimal query for name only (no full GetWithDetailsAsync)
            var inst = await _uow.Repository<Instructor>().Query()
                .AsNoTracking()
                .Where(i => i.Id == s.InstructorId)
                .Select(i => new { i.Person.FirstName, i.Person.LastName })
                .FirstOrDefaultAsync();
            instructorName = inst is null ? "" : $"{inst.FirstName} {inst.LastName}";
        }

        // FIX: Fallback for PeriodLabel with AsNoTracking
        string periodLabelName = s.PeriodLabel?.Name
            ?? (await _uow.Repository<PeriodLabel>().Query()
                .AsNoTracking()
                .Where(pl => pl.Id == s.PeriodLabelId)
                .Select(pl => pl.Name)
                .FirstOrDefaultAsync())
            ?? "";

        return new SessionResponse(
            s.Id, s.GroupId, s.Group?.Name ?? "",
            s.InstructorId, instructorName,
            s.HallId,
            s.Hall?.Name ?? s.Group?.Hall?.Name,
            s.ZoomAccountId,
            s.ZoomAccount?.DisplayName ?? s.Group?.ZoomAccount?.DisplayName,
            s.SessionNumber,
            s.PeriodLabelId,        
            periodLabelName,
            s.ScheduledDate, s.ActualDate, s.Topic, s.Status, s.CancelledReason,
            s.CreatedAt, s.ModifiedAt);
    }

    // SessionService
    public async Task<ApiResponse<int>> GetNextSessionNumberAsync(Guid groupId, Guid periodLabelId)
    {
        var sessions = await _uow.Sessions.FindAsync(s =>
            s.GroupId == groupId &&
            s.PeriodLabelId == periodLabelId &&
            s.Status != "CANCELLED");

        var next = sessions.Any() ? sessions.Max(s => s.SessionNumber) + 1 : 1;
        return ApiResponse<int>.Ok(next);
    }

    public async Task<ApiResponse<PagedResponse<SessionResponse>>> GetByBranchPagedAsync(Guid branchId,
        SessionQueryParams filter)
    {
        var (items, totalCount) = await _uow.Sessions.GetByBranchPagedAsync(
            branchId, filter.Page, filter.PageSize, filter.Status, filter.GroupId, filter.PeriodLabelId, filter.Search);

        var mapped = new List<SessionResponse>();
        foreach (var s in items)
            mapped.Add(await MapAsync(s));

        var totalPages = (int)Math.Ceiling(totalCount / (double)filter.PageSize);

        return ApiResponse<PagedResponse<SessionResponse>>.Ok(
            new PagedResponse<SessionResponse>(mapped, totalCount, filter.Page, filter.PageSize, totalPages));
    }

    public async Task<ApiResponse<SessionStatsResponse>> GetBranchStatsAsync(Guid branchId)
    {
        var (scheduled, completed, cancelled) = await _uow.Sessions.GetStatsByBranchAsync(branchId);
        return ApiResponse<SessionStatsResponse>.Ok(new SessionStatsResponse(scheduled, completed, cancelled));
    }
}
