using LinguaCore.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace LinguaCore.Tests;

public class ModelMappingTests
{
    /// <summary>
    /// EF must not have to invent a foreign key.
    ///
    /// The startup warning this guards against was:
    ///   "The foreign key property 'RefundRecord.PaymentId1' was created in shadow state
    ///    because a conflicting property with the simple name 'PaymentId' exists..."
    ///
    /// Cause: Payment carried a single-valued RefundRecord navigation while
    /// RefundRecord.PaymentId was already mapped as the many-refunds relationship from
    /// the other side. EF saw a second, unconfigured Payment -> RefundRecord relationship,
    /// looked for a foreign key on RefundRecord, found PaymentId taken, and silently
    /// added a shadow PaymentId1 column that does not exist in the database.
    /// </summary>
    [Fact]
    public void The_model_invents_no_shadow_foreign_keys()
    {
        var warnings = new List<string>();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("model-mapping")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .LogTo(m => warnings.Add(m), LogLevel.Warning)
            .Options;

        using var context = new AppDbContext(options);

        // Building the model is what runs validation and emits the warning.
        var entityCount = context.Model.GetEntityTypes().Count();
        Assert.True(entityCount > 0);

        var shadowForeignKeys = context.Model.GetEntityTypes()
            .SelectMany(t => t.GetForeignKeys())
            .Where(fk => fk.Properties.Any(p => p.IsShadowProperty()))
            .Select(fk => $"{fk.DeclaringEntityType.DisplayName()}.{string.Join(",", fk.Properties.Select(p => p.Name))}")
            .ToList();

        Assert.Empty(shadowForeignKeys);
        Assert.DoesNotContain(warnings, w => w.Contains("shadow state"));
    }

    [Fact]
    public void A_payment_maps_only_the_refunds_relationship_that_exists()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("model-refunds")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        using var context = new AppDbContext(options);

        var refundEntity = context.Model.FindEntityType(typeof(LinguaCore.Domain.Entities.RefundRecord))!;

        Assert.Equal(
            new[] { "PaymentId" },
            refundEntity.GetForeignKeys()
                .Where(fk => fk.PrincipalEntityType.ClrType == typeof(LinguaCore.Domain.Entities.Payment))
                .SelectMany(fk => fk.Properties.Select(p => p.Name))
                .ToArray());

        Assert.Null(refundEntity.FindProperty("PaymentId1"));
    }
}
