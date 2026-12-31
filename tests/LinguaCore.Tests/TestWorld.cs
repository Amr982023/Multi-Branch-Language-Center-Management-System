using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Application.Services;
using LinguaCore.Domain.Entities;
using LinguaCore.Domain.Interfaces;
using LinguaCore.Infrastructure;
using LinguaCore.Infrastructure.Data;
using LinguaCore.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LinguaCore.Tests;

/// <summary>
/// A small, real world for the money tests: the actual AppDbContext (on EF Core's
/// in-memory provider), the actual UnitOfWork and the actual services. Only the
/// outbound notification channel and the HTTP context are stubbed.
/// </summary>
public sealed partial class TestWorld : IDisposable
{
    public static readonly Guid PendingStatus = Guid.Parse("10000005-0000-0000-0000-000000000001");
    public static readonly Guid ActiveStatus = Guid.Parse("10000005-0000-0000-0000-000000000002");
    public static readonly Guid SuspendedStatus = Guid.Parse("10000005-0000-0000-0000-000000000003");
    public static readonly Guid CompletedStatus = Guid.Parse("10000005-0000-0000-0000-000000000004");
    public static readonly Guid DroppedStatus = Guid.Parse("10000005-0000-0000-0000-000000000005");
    public static readonly Guid ExitedRefundedStatus = Guid.Parse("10000005-0000-0000-0000-000000000006");
    public static readonly Guid PartialStatus = Guid.Parse("10000005-0000-0000-0000-000000000007");
    public static readonly Guid CancelledStatus = Guid.Parse("10000005-0000-0000-0000-000000000008");

    public AppDbContext Context { get; }
    public IUnitOfWork Uow { get; }

    public Guid BranchId { get; private set; }
    public Guid GroupId { get; private set; }
    public Guid InstructorId { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid EnrollmentId { get; private set; }
    public Guid PeriodLabelId { get; private set; }
    public Guid PaymentMethodId { get; private set; }
    public Guid VisaMethodId { get; private set; }
    public Guid UserId { get; private set; }
    public Guid LevelId { get; private set; }
    public Guid LanguageLevelId { get; private set; }

    public StudentService Students { get; }
    public PaymentService Payments { get; }
    public SessionService Sessions { get; }
    public ClosingService Closings { get; }
    public CenterDeductionService Deductions { get; }
    public EnrollmentService Enrollments { get; }
    public DashboardService Dashboard { get; }
    public ExamService Exams { get; }
    public GroupService Groups { get; }
    public NotificationService Notifications { get; }
    public CapturingSmtp Smtp { get; }

    public TestWorld(string? name = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name ?? Guid.NewGuid().ToString())
            // The services wrap their writes in a transaction. The in-memory store has
            // no transactions and reports that as an error by default; every other part
            // of the pipeline behaves the same, so ignoring it keeps the services under
            // test unchanged rather than making them transaction-free just for tests.
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        Context = new AppDbContext(options);
        Context.Database.EnsureCreated(); // brings in the HasData lookups
        Uow = new UnitOfWork(Context);

        var http = new StubHttpContextAccessor();
        Payments = new PaymentService(Uow, http);
        Students = new StudentService(Uow);
        Sessions = new SessionService(Uow, new NoNotifications(), Payments);
        Closings = new ClosingService(Uow);
        Deductions = new CenterDeductionService(Uow);
        Enrollments = new EnrollmentService(Uow, http);
        Dashboard = new DashboardService(Uow, Payments);
        Exams = new ExamService(Uow);
        Groups = new GroupService(Uow);
        Smtp = new CapturingSmtp();
        Notifications = new NotificationService(
            new NoWhatsApp(), Smtp, Context,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NotificationService>.Instance);
    }

    /// <summary>
    /// Builds a branch, a group with the given commission rate and expected session
    /// count, one active student enrolled in it, and two payment methods.
    /// </summary>
    public TestWorld WithGroup(decimal commissionPct = 50m, int sessionsPerMonth = 8, int expectedSessions = 8)
    {
        var branch = new Branch { Name = "Main" };
        Context.Branches.Add(branch);

        var language = new Language { BranchId = branch.Id, Name = "English" };
        var level = new Level { BranchId = branch.Id, Code = "A1", DisplayOrder = 1 };
        Context.Languages.Add(language);
        Context.Levels.Add(level);

        var languageLevel = new LanguageLevel
        {
            BranchId = branch.Id,
            LanguageId = language.Id,
            LevelId = level.Id,
        };
        Context.LanguageLevels.Add(languageLevel);

        var instructorPerson = new Person { FirstName = "Nour", LastName = "Hassan" };
        Context.Persons.Add(instructorPerson);
        var instructor = new Instructor { BranchId = branch.Id, PersonId = instructorPerson.Id };
        Context.Instructors.Add(instructor);

        var userPerson = new Person { FirstName = "Front", LastName = "Desk" };
        Context.Persons.Add(userPerson);
        var user = new User
        {
            BranchId = branch.Id,
            PersonId = userPerson.Id,
            RoleId = Guid.NewGuid(),
            Name = "Front Desk",
            Email = "desk@example.test",
        };
        Context.Users.Add(user);

        var studentPerson = new Person { FirstName = "Mariam", LastName = "Adel" };
        Context.Persons.Add(studentPerson);
        var student = new Student
        {
            BranchId = branch.Id,
            PersonId = studentPerson.Id,
        };
        Context.Students.Add(student);

        var periodLabel = new PeriodLabel { BranchId = branch.Id, Name = "First Month" };
        Context.PeriodLabels.Add(periodLabel);

        var cash = new PaymentMethod { BranchId = branch.Id, Name = "Cash" };
        var visa = new PaymentMethod { BranchId = branch.Id, Name = "Visa" };
        Context.PaymentMethods.Add(cash);
        Context.PaymentMethods.Add(visa);

        var group = new Group
        {
            BranchId = branch.Id,
            LanguageLevelId = languageLevel.Id,
            InstructorId = instructor.Id,
            GroupCategoryId = Context.GroupCategories.First().Id,
            GroupTypeId = Context.GroupTypes.First().Id,
            DeliveryModeId = Context.DeliveryModes.First().Id,
            GroupStatusId = Context.GroupStatuses.First().Id,
            Name = "A1 Evening",
            InstructorCommissionPct = commissionPct,
            SessionsPerMonth = sessionsPerMonth,
            ExpectedSessionsCount = expectedSessions,
            FeeAmount = 2400m,
            StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        Context.Groups.Add(group);

        Context.GroupPeriods.Add(new GroupPeriod
        {
            GroupId = group.Id,
            PeriodLabelId = periodLabel.Id,
            ExpectedSessionsCount = expectedSessions,
        });

        var enrollment = new Enrollment
        {
            StudentId = student.Id,
            GroupId = group.Id,
            EnrollStatusId = ActiveStatus,
            EnrollDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = 2400m,
        };
        Context.Enrollments.Add(enrollment);

        Context.SaveChanges();

        BranchId = branch.Id;
        GroupId = group.Id;
        InstructorId = instructor.Id;
        StudentId = student.Id;
        EnrollmentId = enrollment.Id;
        PeriodLabelId = periodLabel.Id;
        PaymentMethodId = cash.Id;
        VisaMethodId = visa.Id;
        UserId = user.Id;
        LevelId = level.Id;
        LanguageLevelId = languageLevel.Id;

        return this;
    }

    public Session AddSession(int number, string status = "SCHEDULED", DateTime? scheduled = null)
    {
        var session = new Session
        {
            GroupId = GroupId,
            InstructorId = InstructorId,
            PeriodLabelId = PeriodLabelId,
            SessionNumber = number,
            ScheduledDate = scheduled ?? new DateTime(2026, 1, number, 9, 0, 0, DateTimeKind.Utc),
            Status = status,
        };
        Context.Sessions.Add(session);
        Context.SaveChanges();
        return session;
    }

    public async Task<Guid> TakePaymentAsync(
        decimal amountPaid, decimal? amountDue = null, DateTime? dueDate = null,
        Guid? paymentMethodId = null)
    {
        var result = await Payments.CreateAsync(
            new LinguaCore.Application.DTOs.Request.CreatePaymentRequest(
                EnrollmentId,
                paymentMethodId ?? PaymentMethodId,
                PeriodLabelId,
                amountDue ?? 2400m,
                amountPaid,
                dueDate ?? new DateTime(2026, 1, 31, 0, 0, 0, DateTimeKind.Utc),
                null),
            UserId);

        if (!result.Success)
            throw new InvalidOperationException(result.Message);

        return result.Data!.Id;
    }

    public Task<ApiResponseAlias> CompleteSessionAsync(Session session)
        => CompleteSessionCore(session);

    private async Task<ApiResponseAlias> CompleteSessionCore(Session session)
    {
        var response = await Sessions.UpdateAsync(new LinguaCore.Application.DTOs.Request.UpdateSessionRequest(
            session.Id,
            session.ScheduledDate,
            session.InstructorId,
            session.Topic,
            session.HallId,
            session.ZoomAccountId,
            "COMPLETED",
            null));

        return new ApiResponseAlias(response.Success, response.Message);
    }

    public void Dispose()
    {
        Uow.Dispose();
        Context.Dispose();
    }
}

public record ApiResponseAlias(bool Success, string? Message);

internal sealed class StubHttpContextAccessor : IHttpContextAccessor
{
    public HttpContext? HttpContext { get; set; }
}

/// <summary>Every notification call is a no-op: these tests are about money, not messages.</summary>
internal sealed class NoNotifications : INotificationService
{
    public Task SendToGroupAsync(Guid groupId, string message, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendToLanguageAsync(Guid languageId, string message, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendToStudentsAsync(List<Guid> studentIds, string message, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendToAllAsync(Guid branchId, string message, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendToWaitingListAsync(Guid branchId, string message, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendAttendanceAsync(Guid sessionId, string message, string? statusFilter = null, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendCustomAsync(LinguaCore.Application.DTOs.CustomNotificationDto dto, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendPaymentDueReminderAsync(Guid enrollmentId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendPaymentReceivedAsync(Guid paymentId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendPaymentOverdueAsync(Guid enrollmentId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendEnrollmentConfirmedAsync(Guid enrollmentId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendExamReminderAsync(Guid examId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendExamMarksPublishedAsync(Guid examResultId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendFailedFinalExamAsync(Guid examResultId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendLevelCertificationAsync(Guid certificateId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendSessionCancelledAsync(Guid sessionId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendEarlyExitRefundAsync(Guid refundId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task SendWaitingListAlarmAsync(Guid waitingListId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task<IEnumerable<LinguaCore.Application.DTOs.NotificationSettingDto>> GetSettingsAsync() => Task.FromResult<IEnumerable<LinguaCore.Application.DTOs.NotificationSettingDto>>([]);
    public Task SendAbsentStudentsAsync(Guid sessionId, bool sendSmtp = true, bool sendWhatsApp = true) => Task.CompletedTask;
    public Task UpdateSettingAsync(string key, bool enabled) => Task.CompletedTask;
}
