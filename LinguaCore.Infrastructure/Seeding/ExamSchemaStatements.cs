namespace LinguaCore.Infrastructure.Seeding;

/// <summary>
/// Idempotent schema statements for the exam-module change set.
///
/// Same rule as the money change set: this repo carries no EF migrations, so every
/// schema step is guarded DDL that is safe to run on every startup, on a fresh
/// database and on a database that already holds marks and certificates.
///
/// Each block is separate so a failure in one is logged and the rest still run.
/// </summary>
internal static class ExamSchemaStatements
{
    /// <summary>
    /// The pass mark moves to the level, so a new exam inherits one number instead of
    /// every exam retyping its own. Existing exams keep the value already on the exam.
    /// </summary>
    public const string AddLevelPassPercentage = """
        ALTER TABLE "Levels" ADD COLUMN IF NOT EXISTS "PassPercentage" numeric(5,2) NOT NULL DEFAULT 50;
        """;

    /// <summary>
    /// Correction and delete trail on a mark. A corrected mark keeps who corrected it and
    /// why; a deleted mark keeps its row with IsVoided set, so the attempt history stays
    /// readable and a certificate that points at the row keeps its referent.
    /// </summary>
    public const string AddExamResultAuditColumns = """
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "CorrectedAt" timestamp with time zone NULL;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "CorrectedBy" uuid NULL;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "CorrectionReason" text NULL;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "IsVoided" boolean NOT NULL DEFAULT false;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "VoidedAt" timestamp with time zone NULL;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "VoidedBy" uuid NULL;
        ALTER TABLE "ExamResults" ADD COLUMN IF NOT EXISTS "VoidReason" text NULL;

        CREATE INDEX IF NOT EXISTS "IX_ExamResults_IsVoided"
            ON "ExamResults" ("IsVoided");
        """;

    /// <summary>
    /// One attempt number per student per exam, enforced by the database. The application
    /// guard alone loses the double-submit race: two requests both read "no existing
    /// attempt" before either inserts, and one exam produces two attempt 1 rows and, on a
    /// final exam, two certificates.
    ///
    /// On a database that already contains duplicates the index is skipped and a warning
    /// is raised with the count, so startup is never blocked by historic data.
    /// </summary>
    public const string UniqueAttemptPerExam = """
        DO $$
        DECLARE
            duplicate_groups integer;
            already_unique boolean;
        BEGIN
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE tablename = 'ExamResults'
                  AND indexname = 'IX_ExamResult_ExamId_StudentId_AttemptNumber'
                  AND indexdef LIKE '%UNIQUE%'
            ) INTO already_unique;

            IF NOT already_unique THEN
                SELECT count(*) INTO duplicate_groups FROM (
                    SELECT "ExamId", "StudentId", "AttemptNumber"
                    FROM "ExamResults"
                    WHERE "IsVoided" = false
                    GROUP BY "ExamId", "StudentId", "AttemptNumber"
                    HAVING count(*) > 1
                ) d;

                IF duplicate_groups = 0 THEN
                    DROP INDEX IF EXISTS "IX_ExamResult_ExamId_StudentId_AttemptNumber";
                    CREATE UNIQUE INDEX "IX_ExamResult_ExamId_StudentId_AttemptNumber"
                        ON "ExamResults" ("ExamId", "StudentId", "AttemptNumber")
                        WHERE "IsVoided" = false;
                ELSE
                    RAISE WARNING
                        'Skipped unique index on ExamResults: % duplicate (ExamId, StudentId, AttemptNumber) group(s) exist',
                        duplicate_groups;
                END IF;
            END IF;
        END $$;
        """;

    /// <summary>
    /// One level certificate per student. Two final exams in the same level used to mint
    /// two certificates for the same achievement, both printable.
    /// Skipped with a warning when historic duplicates already exist.
    /// </summary>
    public const string UniqueCertificatePerLevel = """
        DO $$
        DECLARE
            duplicate_groups integer;
            already_unique boolean;
        BEGIN
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE tablename = 'Certificates'
                  AND indexname = 'IX_Certificate_StudentId_LanguageLevelId'
                  AND indexdef LIKE '%UNIQUE%'
            ) INTO already_unique;

            IF NOT already_unique THEN
                SELECT count(*) INTO duplicate_groups FROM (
                    SELECT "StudentId", "LanguageLevelId"
                    FROM "Certificates"
                    GROUP BY "StudentId", "LanguageLevelId"
                    HAVING count(*) > 1
                ) d;

                IF duplicate_groups = 0 THEN
                    DROP INDEX IF EXISTS "IX_Certificate_StudentId_LanguageLevelId";
                    CREATE UNIQUE INDEX "IX_Certificate_StudentId_LanguageLevelId"
                        ON "Certificates" ("StudentId", "LanguageLevelId");
                ELSE
                    RAISE WARNING
                        'Skipped unique index on Certificates: % duplicate (StudentId, LanguageLevelId) group(s) exist',
                        duplicate_groups;
                END IF;
            END IF;
        END $$;
        """;

    /// <summary>One certificate per exam result, so a double submit cannot mint two.</summary>
    public const string UniqueCertificatePerResult = """
        DO $$
        DECLARE
            duplicate_groups integer;
            already_unique boolean;
        BEGIN
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE tablename = 'Certificates'
                  AND indexname = 'IX_Certificate_ExamResultId'
                  AND indexdef LIKE '%UNIQUE%'
            ) INTO already_unique;

            IF NOT already_unique THEN
                SELECT count(*) INTO duplicate_groups FROM (
                    SELECT "ExamResultId"
                    FROM "Certificates"
                    WHERE "ExamResultId" IS NOT NULL
                    GROUP BY "ExamResultId"
                    HAVING count(*) > 1
                ) d;

                IF duplicate_groups = 0 THEN
                    DROP INDEX IF EXISTS "IX_Certificate_ExamResultId";
                    CREATE UNIQUE INDEX "IX_Certificate_ExamResultId"
                        ON "Certificates" ("ExamResultId")
                        WHERE "ExamResultId" IS NOT NULL;
                ELSE
                    RAISE WARNING
                        'Skipped unique index on Certificates: % duplicate ExamResultId group(s) exist',
                        duplicate_groups;
                END IF;
            END IF;
        END $$;
        """;
}
