using LinguaCore.Application.Interfaces.Services;
using LinguaCore.Domain.Entities;

namespace LinguaCore.Tests;

/// <summary>
/// Exam fixtures: students, enrollments and exams on the same world the money tests use,
/// plus the outbound channels stubbed so a message can be inspected instead of sent.
/// </summary>
public sealed partial class TestWorld
{
    public Guid AddStudent(
        string first, string last,
        Guid? groupId = null, Guid? enrollStatusId = null, DateTime? enrollDate = null)
    {
        var person = new Person
        {
            FirstName = first,
            LastName = last,
            Email = $"{first}.{last}@example.test".ToLowerInvariant(),
            Phone = "+491700000000",
        };
        Context.Persons.Add(person);

        var student = new Student { BranchId = BranchId, PersonId = person.Id };
        Context.Students.Add(student);

        Context.Enrollments.Add(new Enrollment
        {
            StudentId = student.Id,
            GroupId = groupId ?? GroupId,
            EnrollStatusId = enrollStatusId ?? ActiveStatus,
            EnrollDate = enrollDate ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EffectiveFee = 2400m,
        });

        Context.SaveChanges();
        return student.Id;
    }

    /// <summary>Another group in the same language level, e.g. a second run of the level.</summary>
    public Guid AddGroup(string name)
    {
        var group = new Group
        {
            BranchId = BranchId,
            LanguageLevelId = LanguageLevelId,
            InstructorId = InstructorId,
            GroupCategoryId = Context.GroupCategories.First().Id,
            GroupTypeId = Context.GroupTypes.First().Id,
            DeliveryModeId = Context.DeliveryModes.First().Id,
            GroupStatusId = Context.GroupStatuses.First().Id,
            Name = name,
            FeeAmount = 2400m,
            StartDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        Context.Groups.Add(group);
        Context.SaveChanges();
        return group.Id;
    }

    /// <summary>A second enrollment for the same student, e.g. a later re-enrollment.</summary>
    public Guid AddStudentEnrollment(Guid studentId, Guid groupId, Guid statusId, DateTime enrollDate)
    {
        var enrollment = new Enrollment
        {
            StudentId = studentId,
            GroupId = groupId,
            EnrollStatusId = statusId,
            EnrollDate = enrollDate,
            EffectiveFee = 2400m,
        };
        Context.Enrollments.Add(enrollment);
        Context.SaveChanges();
        return enrollment.Id;
    }

    public Exam AddExam(
        decimal totalMarks = 100m,
        decimal passPercentage = 60m,
        bool isFinalExam = true,
        Guid? groupId = null,
        string title = "Final",
        DateTime? examDate = null)
    {
        var exam = new Exam
        {
            GroupId = groupId ?? GroupId,
            CreatedBy = UserId,
            IsFinalExam = isFinalExam,
            Title = title,
            TotalMarks = totalMarks,
            PassPercentage = passPercentage,
            ExamDate = examDate ?? new DateTime(2026, 1, 15, 9, 0, 0, DateTimeKind.Utc),
            DurationMins = 60,
            IsCustom = !isFinalExam,
        };

        Context.Exams.Add(exam);
        Context.SaveChanges();
        return exam;
    }

    public ExamResult? FindResult(Guid studentId, Guid examId, int attemptNumber = 1)
        => Context.ExamResults
            .FirstOrDefault(r => r.StudentId == studentId && r.ExamId == examId && r.AttemptNumber == attemptNumber);

    public Enrollment EnrollmentOf(Guid studentId, Guid? groupId = null)
        => Context.Enrollments.First(e => e.StudentId == studentId && e.GroupId == (groupId ?? GroupId));

    public string StatusNameOf(Guid studentId, Guid? groupId = null)
    {
        var enrollment = EnrollmentOf(studentId, groupId);
        return Context.EnrollStatuses.First(s => s.Id == enrollment.EnrollStatusId).Name;
    }

    public IReadOnlyList<Certificate> CertificatesOf(Guid studentId)
        => Context.Certificates.Where(c => c.StudentId == studentId).ToList();
}

/// <summary>Keeps the e-mail that would have gone out, so a test can read it.</summary>
public sealed class CapturingSmtp : ISmtpService
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];

    public Task SendAsync(string to, string subject, string body)
    {
        Sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
}

/// <summary>WhatsApp delivery is a no-op in these tests; the message body is asserted on e-mail.</summary>
public sealed class NoWhatsApp : IWhatsAppService
{
    public Task SendAsync(string phone, string message) => Task.CompletedTask;

    public Task SendBulkAsync(IEnumerable<(string phone, string message)> messages) => Task.CompletedTask;
}
