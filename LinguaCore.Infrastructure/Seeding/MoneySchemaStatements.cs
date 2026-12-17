namespace LinguaCore.Infrastructure.Seeding;

/// <summary>
/// Idempotent schema statements for the money-logic change set.
///
/// This repo carries no EF migrations (SeedAsync calls MigrateAsync, which is a no-op
/// without a Migrations folder, and every schema step after that is written as guarded
/// DDL). These statements follow the same pattern: every one of them is safe to run on
/// every startup, on a fresh database and on a database that already has live money in it.
///
/// Each block is separate so a failure in one is logged and the rest still run.
/// </summary>
internal static class MoneySchemaStatements
{
    /// <summary>
    /// Receipts: one row per movement of money. Backfills one COLLECTION receipt per
    /// existing payment, dated at that payment's PaymentDate, so historic closings keep
    /// reconciling and the cash drawer has a full history from day one.
    /// </summary>
    public const string CreateReceipts = """
        CREATE TABLE IF NOT EXISTS "Receipts" (
            "Id" uuid NOT NULL,
            "PaymentId" uuid NOT NULL,
            "RefundRecordId" uuid NULL,
            "BranchId" uuid NOT NULL,
            "StudentId" uuid NOT NULL,
            "GroupId" uuid NOT NULL,
            "PaymentMethodId" uuid NOT NULL,
            "RecordedBy" uuid NOT NULL,
            "Amount" numeric NOT NULL,
            "CollectedAt" timestamp with time zone NOT NULL,
            "Kind" text NOT NULL,
            "Notes" text NULL,
            "CreatedAt" timestamp with time zone NOT NULL,
            "ModifiedAt" timestamp with time zone NOT NULL,
            CONSTRAINT "PK_Receipts" PRIMARY KEY ("Id"),
            CONSTRAINT "FK_Receipts_Payments_PaymentId"
                FOREIGN KEY ("PaymentId") REFERENCES "Payments" ("Id") ON DELETE RESTRICT,
            CONSTRAINT "FK_Receipts_PaymentMethods_PaymentMethodId"
                FOREIGN KEY ("PaymentMethodId") REFERENCES "PaymentMethods" ("Id") ON DELETE RESTRICT,
            CONSTRAINT "FK_Receipts_Branches_BranchId"
                FOREIGN KEY ("BranchId") REFERENCES "Branches" ("Id") ON DELETE RESTRICT
        );

        CREATE INDEX IF NOT EXISTS "IX_Receipt_BranchId_CollectedAt_Id"
            ON "Receipts" ("BranchId", "CollectedAt", "Id");

        CREATE INDEX IF NOT EXISTS "IX_Receipt_PaymentId"
            ON "Receipts" ("PaymentId");

        INSERT INTO "Receipts"
            ("Id", "PaymentId", "RefundRecordId", "BranchId", "StudentId", "GroupId",
             "PaymentMethodId", "RecordedBy", "Amount", "CollectedAt", "Kind", "Notes",
             "CreatedAt", "ModifiedAt")
        SELECT
            (md5(random()::text || clock_timestamp()::text))::uuid,
            p."Id", NULL, g."BranchId", e."StudentId", e."GroupId",
            p."PaymentMethodId", p."RecordedBy", p."AmountPaid", p."PaymentDate",
            'COLLECTION', 'Backfilled from Payment.PaymentDate', now(), now()
        FROM "Payments" p
        JOIN "Enrollments" e ON e."Id" = p."EnrollmentId"
        JOIN "Groups" g ON g."Id" = e."GroupId"
        WHERE p."AmountPaid" <> 0
          AND NOT EXISTS (
              SELECT 1 FROM "Receipts" r
              WHERE r."PaymentId" = p."Id" AND r."Kind" = 'COLLECTION'
          );
        """;

    /// <summary>Columns frozen onto Payment so the per-session split no longer follows live group settings.</summary>
    public const string AddPaymentSplitColumns = """
        ALTER TABLE "Payments" ADD COLUMN IF NOT EXISTS "CommissionPct" numeric NOT NULL DEFAULT 0;
        ALTER TABLE "Payments" ADD COLUMN IF NOT EXISTS "ExpectedSessionsCountAtPayment" integer NOT NULL DEFAULT 0;

        UPDATE "Payments" p
        SET "CommissionPct" = COALESCE(g."InstructorCommissionPct", 0)
        FROM "Enrollments" e
        JOIN "Groups" g ON g."Id" = e."GroupId"
        WHERE e."Id" = p."EnrollmentId" AND p."CommissionPct" = 0;
        """;

    /// <summary>
    /// RecognizedAt on the commission ledger, backfilled from CreatedAt so historic rows
    /// keep landing in the closing they already landed in. Added nullable, filled, then
    /// tightened, so an existing database never fails the NOT NULL step.
    /// </summary>
    public const string AddLedgerRecognitionDate = """
        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_name = 'CommissionLedgers' AND column_name = 'RecognizedAt')
            THEN
                ALTER TABLE "CommissionLedgers" ADD COLUMN "RecognizedAt" timestamp with time zone NULL;
                UPDATE "CommissionLedgers" SET "RecognizedAt" = "CreatedAt" WHERE "RecognizedAt" IS NULL;
                ALTER TABLE "CommissionLedgers" ALTER COLUMN "RecognizedAt" SET NOT NULL;
                ALTER TABLE "CommissionLedgers" ALTER COLUMN "RecognizedAt" SET DEFAULT now();
            END IF;
        END $$;

        ALTER TABLE "CommissionLedgers" ADD COLUMN IF NOT EXISTS "AdjustmentReason" text NULL;
        """;

    /// <summary>Correction trail on the closing header, plus the receipt link on income rows.</summary>
    public const string AddClosingCorrectionColumns = """
        ALTER TABLE "GenericClosings" ADD COLUMN IF NOT EXISTS "CorrectionCount" integer NOT NULL DEFAULT 0;
        ALTER TABLE "GenericClosings" ADD COLUMN IF NOT EXISTS "LastCorrectedAt" timestamp with time zone NULL;
        ALTER TABLE "GenericClosings" ADD COLUMN IF NOT EXISTS "LastCorrectionReason" text NULL;

        ALTER TABLE "GenericClosingIncomeRecords" ADD COLUMN IF NOT EXISTS "ReceiptId" uuid NULL;

        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_name = 'GenericClosingIncomeRecords' AND column_name = 'CollectedAt')
            THEN
                ALTER TABLE "GenericClosingIncomeRecords"
                    ADD COLUMN "CollectedAt" timestamp with time zone NULL;
                UPDATE "GenericClosingIncomeRecords"
                    SET "CollectedAt" = "PaymentDate" WHERE "CollectedAt" IS NULL;
                ALTER TABLE "GenericClosingIncomeRecords" ALTER COLUMN "CollectedAt" SET NOT NULL;
                ALTER TABLE "GenericClosingIncomeRecords" ALTER COLUMN "CollectedAt" SET DEFAULT now();
            END IF;
        END $$;
        """;

    /// <summary>
    /// One payment per enrollment per period, enforced by the database.
    ///
    /// The application guard alone loses the double-click race: two requests both read
    /// "no existing payment" before either inserts. This index is the part that holds.
    ///
    /// On a database that already contains duplicates the index is skipped and a warning
    /// is raised with the count, so startup is never blocked by historic data — the rows
    /// still need cleaning up by hand before the index can be added.
    /// </summary>
    public const string UniquePaymentPerPeriod = """
        DO $$
        DECLARE
            duplicate_groups integer;
            already_unique boolean;
        BEGIN
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE tablename = 'Payments'
                  AND indexname = 'IX_Payment_EnrollmentId_PeriodLabelId'
                  AND indexdef LIKE '%UNIQUE%'
            ) INTO already_unique;

            IF NOT already_unique THEN
                SELECT count(*) INTO duplicate_groups FROM (
                    SELECT "EnrollmentId", "PeriodLabelId"
                    FROM "Payments"
                    GROUP BY "EnrollmentId", "PeriodLabelId"
                    HAVING count(*) > 1
                ) d;

                IF duplicate_groups = 0 THEN
                    DROP INDEX IF EXISTS "IX_Payment_EnrollmentId_PeriodLabelId";
                    CREATE UNIQUE INDEX "IX_Payment_EnrollmentId_PeriodLabelId"
                        ON "Payments" ("EnrollmentId", "PeriodLabelId");
                ELSE
                    RAISE WARNING
                        'Skipped unique index on Payments: % duplicate (EnrollmentId, PeriodLabelId) group(s) exist',
                        duplicate_groups;
                END IF;
            END IF;
        END $$;
        """;
}
